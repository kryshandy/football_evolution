using System.Globalization;
using ScoutLink.Ui;

/// <summary>
/// Orchestration de l'Observatoire mondial : import en arrière-plan (une seule exécution à la fois),
/// progression diffusée à l'interface, suivi d'un joueur réel et synchronisation des fiches suivies.
/// </summary>
public static class ServiceMonde
{
    private static readonly SemaphoreSlim _unSeul = new(1, 1);
    private static readonly object _verrou = new();
    private static ProgressionImport? _progression;
    private static string _derniereErreur = "";
    private static DateTime? _dernierImport;

    public static BaseMonde Base { get; private set; } = new();

    /// <summary>Canal vers l'interface (posé par la fenêtre). Null en tests.</summary>
    public static Action<string, object?>? Emettre { get; set; }

    public static string Licence =>
        L.T("Données : transfermarkt-datasets (dcaribou, licence CC0) dérivées de Transfermarkt.com. ") +
        L.T("Usage personnel d'analyse ; citez la source en cas de diffusion.");

    /// <summary>Remplace la base (tests).</summary>
    public static void DefinirBase(BaseMonde b) => Base = b;

    public static bool EnCours => _unSeul.CurrentCount == 0;

    /// <summary>Message de fin quand rien n'a changé (non notifié lors d'une vérification automatique).</summary>
    public const string MessageAJour = "Données déjà à jour.";

    /// <summary>Vrai si le dernier import a été lancé automatiquement (démarrage, vérification périodique) : l'interface reste discrète.</summary>
    public static bool Silencieux { get; private set; }

    public static object Etat()
    {
        var meta = Base.Meta();
        lock (_verrou)
        {
            return new
            {
                importe = Base.Existe,
                enCours = EnCours,
                progression = _progression,
                erreur = _derniereErreur,
                dateReference = meta.GetValueOrDefault("date_reference", ""),
                dateImport = meta.GetValueOrDefault("date_import", ""),
                joueurs = long.TryParse(meta.GetValueOrDefault("joueurs", "0"), out long n) ? n : 0,
                apparitions = long.TryParse(meta.GetValueOrDefault("apparitions", "0"), out long a) ? a : 0,
                source = meta.GetValueOrDefault("source", ""),
                urlSource = Config.MondeUrlBase,
                actualisationAuto = Config.MondeActualisationAutoJours,
                licence = Licence
            };
        }
    }

    private static void Rapporter(ProgressionImport p)
    {
        lock (_verrou) _progression = p;
        Emettre?.Invoke("monde", p);
    }

    /// <summary>Lance l'import en arrière-plan. Retourne false si un import tourne déjà.</summary>
    public static bool Demarrer(string? dossierLocal, IDepot depot, bool silencieux = false)
    {
        if (!_unSeul.Wait(0)) return false;
        Silencieux = silencieux;
        lock (_verrou) { _derniereErreur = ""; _progression = new ProgressionImport("demarrage", 0, L.T("Préparation…")); }
        _ = Task.Run(async () =>
        {
            var progres = new Progress<ProgressionImport>(Rapporter);
            try
            {
                await ExecuterAsync(dossierLocal, depot, progres, CancellationToken.None).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                string msg = ex switch
                {
                    HttpRequestException => L.F("Téléchargement impossible : {0}", ex.Message),
                    TaskCanceledException => L.T("Téléchargement trop long : vérifiez votre connexion."),
                    FileNotFoundException or InvalidDataException => ex.Message,
                    _ => L.F("Import impossible : {0}", ex.Message)
                };
                Journal.Erreur("Import Observatoire mondial", ex);
                lock (_verrou) _derniereErreur = msg;
                Rapporter(new ProgressionImport("erreur", 0, msg));
            }
            finally { _unSeul.Release(); }
        });
        return true;
    }

    /// <summary>Exécution synchrone de bout en bout (utilisée aussi par les tests).</summary>
    public static async Task<StatsImport?> ExecuterAsync(string? dossierLocal, IDepot depot, IProgress<ProgressionImport>? p, CancellationToken ct)
    {
        string dossier = dossierLocal ?? Emplacements.SousDossier(Path.Combine("monde", "sources"));
        string source = dossierLocal != null ? L.F("Dossier local : {0}", dossierLocal) : Config.MondeUrlBase;
        if (dossierLocal == null)
        {
            bool change = await ImportMonde.TelechargerAsync(Config.MondeUrlBase, dossier, p, ct).ConfigureAwait(false);
            // ClubElo : étape facultative, un échec n'interrompt jamais l'import.
            if (Config.MondeClubElo)
            {
                p?.Report(new ProgressionImport("telechargement", 44, L.T("Force des clubs (ClubElo)…")));
                try
                {
                    int n = await ClubElo.TelechargerAsync(dossier, ct).ConfigureAwait(false);
                    // Première activation : la base n'a pas encore d'Elo, on la reconstruit.
                    if (n > 0 && Base.Existe && !Base.Meta().ContainsKey("clubelo_date")) change = true;
                }
                catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
                {
                    Journal.Erreur("ClubElo indisponible (import poursuivi sans)", ex);
                }
            }
            else if (Base.Existe && Base.Meta().ContainsKey("clubelo_date"))
            {
                // ClubElo désactivé alors que la base en contient encore : reconstruction pour les retirer.
                change = true;
            }
            // Si une construction précédente a échoué après le téléchargement, les fichiers sont plus
            // récents que la base : on reconstruit même si le serveur répond « non modifié ».
            bool sourcesPlusRecentes = Base.Existe && ImportMonde.Fichiers
                .Select(f => ImportMonde.Trouver(dossier, f)).OfType<string>()
                .Any(f => File.GetLastWriteTimeUtc(f) > File.GetLastWriteTimeUtc(Base.Chemin));
            if (!change && Base.Existe && !sourcesPlusRecentes)
            {
                lock (_verrou) _dernierImport = DateTime.Now;
                ServiceAlertes.TraiterImport(Base, depot, remplacer: false);
                p?.Report(new ProgressionImport("termine", 100, MessageAJour));
                return null;
            }
        }
        var stats = ImportMonde.Construire(dossier, Base.Chemin, source, p, ct, Config.MondeClubElo);
        lock (_verrou) _dernierImport = DateTime.Now;
        int synchro = SynchroniserSuivis(depot);
        var alertes = ServiceAlertes.TraiterImport(Base, depot);
        p?.Report(new ProgressionImport("termine", 100,
            L.F("{0:N0} joueurs réels, {1:N0} matchs analysés · {2} fiche(s) suivie(s) synchronisée(s)", stats.Joueurs, stats.Apparitions, synchro) +
            (alertes.NouvellesAlertes > 0 ? L.F(" · {0} nouvelle(s) alerte(s).", alertes.NouvellesAlertes) : ".")));
        return stats;
    }

    /// <summary>Actualisation automatique au démarrage si les données sont plus vieilles que N jours.</summary>
    public static void ActualiserSiNecessaire(IDepot depot)
    {
        int jours = Config.MondeActualisationAutoJours;
        if (jours <= 0 || !Base.Existe) return;
        var meta = Base.Meta();
        if (DateTime.TryParse(meta.GetValueOrDefault("date_import", ""), CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)
            && DateTime.Now - d < TimeSpan.FromDays(jours)) return;
        Demarrer(null, depot, silencieux: true);
    }

    public const string PrefixeId = "tm:";

    /// <summary>Construit les données de synchronisation d'une fiche à partir de la base mondiale.</summary>
    public static SynchroReelle? Construire(long idMonde)
    {
        var fiche = Base.Fiche(idMonde);
        if (fiche == null) return null;
        var j = fiche.Joueur;
        var famille = IndiceForme.Famille(j.Poste);
        var saisons = fiche.Saisons.TakeLast(8).Select(s => new Saison
        {
            Periode = s.Saison,
            Club = "",
            Matchs = s.Matchs,
            Buts = s.Buts,
            PassesDecisives = s.Passes,
            Note = IndiceForme.NoteSaison(s.Matchs, s.Minutes, s.Buts, s.Passes, famille)
        }).ToList();
        if (saisons.Count > 0) saisons[^1].Club = j.Club;
        return new SynchroReelle(j.Club, j.Age, j.Poste, j.Pays, j.Photo, j.Indice, j.ValeurEur, saisons);
    }

    /// <summary>Crée (ou retrouve) la fiche locale d'un joueur réel et la marque comme suivie.</summary>
    public static Joueur? Suivre(long idMonde, IDepot depot)
    {
        var fiche = Base.Fiche(idMonde);
        if (fiche == null) return null;
        string idExterne = PrefixeId + idMonde.ToString(CultureInfo.InvariantCulture);
        var existant = depot.TrouverReel(idExterne, null);
        var j = fiche.Joueur;
        if (existant == null)
        {
            existant = depot.Ajouter(new Joueur
            {
                Nom = j.Nom, Pays = j.Pays, Age = j.Age, Poste = j.Poste, Club = j.Club, Reel = true, Suivi = true,
                IdExterne = idExterne, Photo = j.Photo,
                Commentaires = { new Commentaire { Date = DateTime.Now.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture), Texte = L.T("Suivi depuis l'Observatoire mondial (données réelles).") } }
            });
        }
        else if (!existant.Suivi) existant = depot.Basculer(existant.Id) ?? existant;
        var s = Construire(idMonde);
        return s == null ? existant : depot.Synchroniser(existant.Id, s);
    }

    /// <summary>Met à jour toutes les fiches liées à un identifiant de la base mondiale.</summary>
    public static int SynchroniserSuivis(IDepot depot)
    {
        int n = 0;
        foreach (var j in depot.Tous().Where(x => x.Reel && x.IdExterne.StartsWith(PrefixeId, StringComparison.Ordinal)))
        {
            if (!long.TryParse(j.IdExterne[PrefixeId.Length..], NumberStyles.Integer, CultureInfo.InvariantCulture, out long id)) continue;
            var s = Construire(id);
            if (s != null && depot.Synchroniser(j.Id, s) != null) n++;
        }
        return n;
    }
}
