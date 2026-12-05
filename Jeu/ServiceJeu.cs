using System.Drawing;
using System.Drawing.Imaging;
using System.Globalization;
using ScoutLink.Ui;

/// <summary>Capture effectuée pendant une session de jeu, en attente de validation ou déjà enregistrée.</summary>
public sealed record CaptureJeu(int Id, string Date, string Jeu, string Origine, AnalyseStyleJeuOcr? Analyse, int Confiance, bool Enregistree, int? SessionId, string? Erreur);

/// <summary>
/// « Mode jeu » : quand un jeu de football tourne, le raccourci global capture la fenêtre du jeu
/// (écran de statistiques de fin de match), lance l'OCR local, puis enregistre la fiche
/// automatiquement si la confiance est suffisante, ou la met en attente de validation.
/// </summary>
public static class ServiceJeu
{
    private static readonly object _verrou = new();
    private static readonly List<CaptureJeu> _captures = new();
    private static int _prochainId = 1;
    private static int _enCours;
    private static readonly string[] TagsAuto = { "auto" };

    public static SurveillanceJeux? Surveillance { get; set; }
    public static string Raccourci { get; set; } = "Ctrl+Maj+S";
    public static bool RaccourciActif { get; set; }
    public static Action<string, object?>? Emettre { get; set; }
    public static Action<string, string>? Notifier { get; set; }

    public static object Etat()
    {
        var jeu = Surveillance?.Actuel;
        lock (_verrou)
            return new
            {
                surveillance = Config.JeuSurveillanceActive,
                jeu = jeu == null ? null : new { jeu.Nom, jeu.Exe, depuis = jeu.Depuis.ToString("HH:mm", CultureInfo.InvariantCulture) },
                raccourci = Raccourci,
                raccourciActif = RaccourciActif,
                enregistrementAuto = Config.JeuEnregistrementAuto,
                confianceMin = Config.JeuConfianceMin,
                jeuxConnus = Config.JeuxConnus,
                captures = _captures.AsEnumerable().Reverse().Take(20).ToList()
            };
    }

    /// <summary>Appelé par le raccourci global, sur le thread UI : capture puis traitement en tâche de fond.</summary>
    public static void CaptureRaccourci() => Capturer(depuisMenu: false);

    /// <summary>
    /// Depuis le menu de la zone de notification, la fenêtre au premier plan est la barre des tâches :
    /// on vise alors la fenêtre principale du jeu détecté.
    /// </summary>
    public static void CaptureMenu() => Capturer(depuisMenu: true);

    private static void Capturer(bool depuisMenu)
    {
        var detecte = Surveillance?.Actuel;
        IntPtr hwnd; int pid;
        if (depuisMenu)
        {
            hwnd = detecte != null ? CaptureFenetre.FenetreDuProcessus(detecte.Pid) : IntPtr.Zero;
            pid = detecte?.Pid ?? 0;
            if (hwnd == IntPtr.Zero)
            {
                Notifier?.Invoke(L.T("Aucun jeu détecté"), L.F("Affichez l'écran de statistiques dans le jeu puis appuyez sur {0}.", Raccourci));
                return;
            }
        }
        else (hwnd, pid) = CaptureFenetre.PremierPlan();
        if (Interlocked.Exchange(ref _enCours, 1) == 1) return; // pas de double capture
        // La fenêtre visée est relevée immédiatement ; la capture (Windows.Graphics.Capture peut attendre
        // une trame) et l'OCR se font en tâche de fond pour ne pas figer l'interface.
        string jeu = detecte != null && detecte.Pid == pid ? detecte.Nom : "Jeu (fenêtre au premier plan)";
        _ = Task.Run(async () =>
        {
            Bitmap image;
            try { image = CaptureFenetre.Capturer(hwnd); }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                Interlocked.Exchange(ref _enCours, 0);
                Ajouter(new CaptureJeu(0, Maintenant(), "?", "raccourci", null, 0, false, null, ex.Message));
                Notifier?.Invoke(L.T("Capture impossible"), ex.Message);
                return;
            }
            try { await TraiterAsync(image, jeu, "raccourci", null).ConfigureAwait(false); }
            finally { image.Dispose(); Interlocked.Exchange(ref _enCours, 0); }
        });
    }

    /// <summary>OCR + analyse d'une image (capture de jeu, photo de TV, capture console).</summary>
    public static async Task<CaptureJeu> TraiterAsync(Bitmap image, string jeu, string origine, string? cote, string? nomJoueur = null)
    {
        try
        {
            // OCR multi-variantes (brute, contraste, Otsu…) + contrôles de cohérence.
            var analyse = await LectureStatsRobuste.LireAsync(image, cote).ConfigureAwait(false);
            int? sessionId = null;
            // Jamais d'enregistrement automatique si des incohérences restent à vérifier.
            bool auto = Config.JeuEnregistrementAuto && analyse.Ok && analyse.Confiance >= Config.JeuConfianceMin && analyse.Incoherences.Count == 0;
            if (auto)
            {
                var i = analyse.Indicateurs;
                var eval = new NouvelleEvaluation(nomJoueur ?? "Mes matchs", jeu.Length > 20 ? jeu[..20] : jeu, origine == "raccourci" ? "PC" : "Console/Mobile", 1,
                    i.Construction, i.Pression, i.Possession, i.Transition, i.Finition, i.Creativite, i.Discipline,
                    "Capture automatique (" + origine + ")", TagsAuto, null, analyse.Confiance);
                sessionId = StyleJeuService.Ajouter(eval, 0, eval.NomJoueur!).Id;
            }
            var c = Ajouter(new CaptureJeu(0, Maintenant(), jeu, origine, analyse, analyse.Confiance, auto, sessionId, null));
            Notifier?.Invoke(auto ? L.T("Statistiques enregistrées") : L.T("Statistiques lues — à valider"),
                L.F("{0} · confiance {1} %", jeu, analyse.Confiance) + (analyse.Incoherences.Count > 0 ? L.F(" · {0} incohérence(s)", analyse.Incoherences.Count) : "")
                + (auto ? "" : L.T(" · ouvrez ScoutLink › Mode jeu pour valider.")));
            return c;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            Journal.Erreur("Traitement capture de jeu", ex);
            var c = Ajouter(new CaptureJeu(0, Maintenant(), jeu, origine, null, 0, false, null, L.F("Lecture OCR impossible : {0}", ex.Message)));
            Notifier?.Invoke(L.T("Lecture impossible"), ex.Message);
            return c;
        }
    }

    private static CaptureJeu Ajouter(CaptureJeu c)
    {
        CaptureJeu finale;
        lock (_verrou)
        {
            finale = c with { Id = _prochainId++ };
            _captures.Add(finale);
            if (_captures.Count > 50) _captures.RemoveAt(0);
        }
        Emettre?.Invoke("jeu", new { type = "capture", capture = finale });
        return finale;
    }

    /// <summary>Marque une capture comme enregistrée (après validation manuelle).</summary>
    public static void MarquerEnregistree(int id, int sessionId)
    {
        lock (_verrou)
        {
            int i = _captures.FindIndex(c => c.Id == id);
            if (i >= 0) _captures[i] = _captures[i] with { Enregistree = true, SessionId = sessionId };
        }
    }

    public static IReadOnlyList<CaptureJeu> Captures() { lock (_verrou) return _captures.AsEnumerable().Reverse().ToList(); }

    public static bool Supprimer(int id)
    {
        lock (_verrou) return _captures.RemoveAll(c => c.Id == id) > 0;
    }

    private static string Maintenant() => DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
}
