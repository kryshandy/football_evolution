using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;

namespace ScoutLink.Ui.Pages;

/// <summary>
/// Mode jeu : détection du jeu en cours, capture de l'écran de statistiques (PC : raccourci global ;
/// consoles et mobile : import d'une capture ou d'une photo), validation et historique des sessions de style.
/// </summary>
public sealed class PageJeu : PageBase
{
    private readonly bool _captureImmediate;
    public PageJeu(bool captureImmediate = false) { _captureImmediate = captureImmediate; }
    public override string Titre => L.T("Mode jeu & style");
    public override string SousTitre => L.T("EA SPORTS FC, eFootball, UFL… : vos stats de fin de match transformées en profil de style");
    public override string Cle => "jeu";

    private static string _cote = "gauche";
    private readonly StackPanel _captures = new();
    private readonly StackPanel _etat = new();

    private static readonly string[] TagsOcr = { "ocr" }, TagsManuel = { "manuel" };
    private static readonly string[] Axes = { L.T("Construction"), L.T("Pression"), L.T("Possession"), L.T("Transition"), L.T("Finition"), L.T("Créativité"), L.T("Discipline") };

    public override Task ChargerAsync()
    {
        CompagnonMobile.Cote = () => _cote;
        var aide = U.Carte(U.Pile(10,
            U.Section(L.T("Comment ça marche")),
            U.Grille("*,*,*", 16,
                Etape("1", L.T("Jouez"), L.T("Activez la détection ci-dessous : ScoutLink reconnaît alors le jeu (FC 26, FC 25, eFootball, UFL, Football Manager…). Rien n'est injecté dans le jeu : aucune lecture mémoire, compatible anti-triche.")),
                Etape("2", L.T("Capturez l'écran de stats"), L.F("Sur PC : {0} à la fin du match (jeu en fenêtré sans bordure). Console/mobile : importez une capture ou une photo de la TV.", ServiceJeu.Raccourci)),
                Etape("3", L.T("Validez"), L.T("L'OCR local lit possession, tirs, passes, tacles… et calcule 7 indicateurs de style. Associez la session à un joueur pour suivre son profil.")))));

        var cote = U.Segments(
            U.Segment(L.T("Mon équipe à gauche"), "cote", _cote == "gauche", () => _cote = "gauche"),
            U.Segment(L.T("Mon équipe à droite"), "cote", _cote == "droite", () => _cote = "droite"));
        var zone = OcrEcran.ZoneConfiguree();
        var capture = U.Carte(U.Pile(12,
            U.Section(L.T("Capturer maintenant")),
            cote,
            U.Flux(10,
                U.BoutonAsync(L.F("Capturer l'écran ({0} s)", Config.OcrDelaiSecondes), CapturerEcran, "BoutonPrimaire", Ic.Camera)
                    .Bulle(L.T("ScoutLink se réduit, attend le délai pour que vous affichiez l'écran de stats, puis capture.")),
                U.BoutonAsync(L.T("Importer une image (console, mobile)"), ImporterImage, "", Ic.Image),
                U.Bouton(zone == null ? L.T("Définir une zone") : L.T("Modifier la zone"), ChoisirZone, "", Ic.Zone).Bulle(L.T("Restreindre la capture au tableau de statistiques améliore la lecture")),
                zone != null ? U.Bouton(L.T("Plein écran"), () => { Config.Enregistrer(new ParametresEntree(OcrZoneX: 0, OcrZoneY: 0, OcrZoneLargeur: 0, OcrZoneHauteur: 0)); Shell.Recharger(); }, "BoutonFantome") : null),
            U.Sous(zone is System.Drawing.Rectangle z ? L.F("Zone de capture : {0}×{1} px à ({2}, {3}).", z.Width, z.Height, z.X, z.Y) : L.T("Zone : écran principal entier.")),
            OcrEcran.Disponible ? null : U.T(L.T("OCR Windows indisponible : installez un module de langue (Paramètres Windows › Langue) pour lire les captures."), Theme.TailleSm, null, "Danger")));

        Actualiser();
        var sessions = Sessions();
        Contenu(U.Pile(18, aide, U.Grille("*,*", 18, _etat.Repere("jeu.etat"), capture.Repere("jeu.capture")), new CarteCompagnon().Repere("jeu.compagnon"), _captures, Manuelle().Repere("jeu.manuelle"), CarteAnalyseJeu.Construire().Repere("jeu.analyse"), sessions));
        if (_captureImmediate) _ = Dispatcher.BeginInvoke(async () => { try { await CapturerEcran(); } catch (Exception ex) { Notif.Erreur(ex.Message); } });
        return Task.CompletedTask;
    }

    private static Grid Etape(string n, string titre, string texte) => U.Grille("Auto,*", 12,
        U.Nombre(n, Theme.Taille2Xl, "Accent"), U.Pile(4, U.T(titre, Theme.TailleMd, FontWeights.SemiBold), U.T(texte, Theme.TailleSm, null, "Texte2")));

    /// <summary>Rafraîchit l'état du jeu et la liste des captures (appelé par la fenêtre à chaque capture).</summary>
    public void Actualiser()
    {
        var jeu = ServiceJeu.Surveillance?.Actuel;
        _etat.Children.Clear();
        _etat.Children.Add(U.Carte(U.Pile(12,
            U.Section(L.T("Session de jeu")),
            U.Ligne(12, U.Icone(Ic.Manette, 26, jeu != null ? "Accent" : "Texte2"),
                U.Pile(2, U.T(jeu != null ? L.F("{0} en cours", jeu.Nom) : L.T("Aucun jeu détecté"), Theme.TailleLg, FontWeights.SemiBold),
                    U.Sous(jeu != null ? L.F("Depuis {0:HH:mm} · {1}.exe", jeu.Depuis, jeu.Exe) : Config.JeuSurveillanceActive ? L.T("Surveillance active : lancez votre jeu.") : L.T("Surveillance désactivée.")))),
            U.Pastille(ServiceJeu.RaccourciActif ? L.F("Raccourci global {0} actif", ServiceJeu.Raccourci) : L.F("Raccourci {0} indisponible (utilisé par une autre application)", ServiceJeu.Raccourci),
                ServiceJeu.RaccourciActif ? "Accent" : "Attention", Ic.Clavier),
            U.Interrupteur(L.T("Détecter automatiquement les jeux"), Config.JeuSurveillanceActive, v => { Config.Enregistrer(new ParametresEntree(JeuSurveillanceActive: v)); Shell.AppliquerSurveillance(); }),
            U.Interrupteur(L.F("Enregistrer automatiquement si confiance ≥ {0} %", Config.JeuConfianceMin), Config.JeuEnregistrementAuto, v => Config.Enregistrer(new ParametresEntree(JeuEnregistrementAuto: v))))));

        _captures.Children.Clear();
        var liste = ServiceJeu.Captures();
        if (liste.Count == 0) return;
        var p = new StackPanel();
        foreach (var c in liste.Take(10)) p.Children.Add(CarteCapture(c).Marge(0, 0, 0, 12));
        _captures.Children.Add(U.Pile(10, U.Section(L.T("Captures de cette session")), p));
    }

    private Border CarteCapture(CaptureJeu c)
    {
        var entete = U.Grille("*,Auto", 0,
            U.Pile(2, U.T($"{c.Jeu} · {c.Date[^8..^3]}", Theme.TailleMd, FontWeights.SemiBold), U.Sous(c.Origine == "raccourci" ? L.T("Capture pendant le jeu") : c.Origine == "image" ? L.T("Image importée") : c.Origine == "mobile" ? L.T("Photo reçue du téléphone") : L.T("Capture d'écran"))),
            U.Ligne(8,
                c.Erreur != null ? U.Pastille(L.T("Échec"), "Danger", Ic.Alerte) : U.Pastille(L.F("Confiance {0} %", c.Confiance), c.Confiance >= 70 ? "Accent" : c.Confiance >= 40 ? "Attention" : "Danger"),
                c.Enregistree ? U.Pastille(L.T("Enregistrée"), "Accent", Ic.Valider) : null,
                U.BoutonIcone(Ic.Supprimer, L.T("Retirer cette capture"), () => { ServiceJeu.Supprimer(c.Id); Actualiser(); })).Col(1));
        if (c.Erreur != null || c.Analyse == null)
            return U.Carte(U.Pile(8, entete, U.T(c.Erreur ?? L.T("Lecture impossible."), Theme.TailleSm, null, "Danger")), 16);

        var a = c.Analyse;
        var stats = U.Flux(6, a.Stats.Take(14).Select(kv => (UIElement)U.Pastille($"{kv.Key} {kv.Value.ToString("0.#", L.Culture)}", "Info")).ToArray());
        var avert = a.Avertissements.Count > 0 ? U.T("⚠ " + string.Join(" · ", a.Avertissements), Theme.TailleSm, null, "Attention") : null;
        var corps = U.Grille("Auto,*", 18,
            new Radar(Axes, new (string, IReadOnlyList<double>)[] { ("Accent", PageFicheJoueur.ValeursStyle(a.Indicateurs)) }, 210),
            U.Pile(10, U.T(StyleJeuEvaluator.Resume(a.Indicateurs), Theme.TailleMd), stats, avert, DialogueCorrectionStats.Alertes(a.Incoherences, a.Corrections),
                c.Enregistree ? null : U.Ligne(8,
                    U.Bouton(L.T("Valider et enregistrer…"), () => Enregistrer(a.Indicateurs, c.Jeu, c.Origine == "raccourci" ? "PC" : L.T("Console/Mobile"), a.Confiance, c.Id, a.Incoherences), "BoutonPrimaire", Ic.Valider),
                    U.Bouton(L.T("Corriger les statistiques…"), () => DialogueCorrectionStats.Ouvrir(a, n => Enregistrer(n.Indicateurs, c.Jeu, c.Origine == "raccourci" ? "PC" : L.T("Console/Mobile"), n.Confiance, c.Id, n.Incoherences)), a.Incoherences.Count > 0 ? "BoutonPrimaire" : "", Ic.Alerte))));
        return U.Carte(U.Pile(12, entete, corps), 16);
    }

    /// <summary>Dialogue d'enregistrement : joueur associé, jeu, plateforme, indicateurs modifiables.</summary>
    private static void Enregistrer(StyleJeu s, string jeu, string plateforme, int? confiance, int? captureId, IReadOnlyList<string>? incoherences = null)
    {
        var joueurs = Shell.Depot.Tous().OrderBy(j => j.Nom, StringComparer.CurrentCultureIgnoreCase).ToList();
        var options = new List<U.Choix> { new("0", L.T("Mes matchs (aucun joueur)")) };
        options.AddRange(joueurs.Select(j => new U.Choix(j.Id.ToString(CultureInfo.InvariantCulture), j.Nom)));
        var joueur = U.Liste(options, "0", null, double.NaN);
        var champJeu = U.Champ(L.T("Jeu"), jeu.Length > 20 ? jeu[..20] : jeu);
        var champPf = U.Champ(L.T("Plateforme"), plateforme);
        int[] v = { s.Construction, s.Pression, s.Possession, s.Transition, s.Finition, s.Creativite, s.Discipline };
        var champs = v.Select(x => U.ChampNombre(x, 0, 100, double.NaN)).ToArray();
        var commentaire = U.Champ(L.T("Commentaire (facultatif)"));
        var erreur = U.T("", Theme.TailleSm, null, "Danger");
        var grille = new UniformGridLite(4, Axes.Select((ax, i) => (UIElement)U.Etiquette(ax, champs[i])).ToArray());
        var corps = U.Pile(12, incoherences is { Count: > 0 } ? DialogueCorrectionStats.Alertes(incoherences) : null, U.Etiquette(L.T("Joueur"), joueur), U.Grille("*,*", 12, U.Etiquette(L.T("Jeu"), champJeu), U.Etiquette(L.T("Plateforme"), champPf)), grille, U.Etiquette(L.T("Commentaire"), commentaire), erreur);
        Dialogue.Ouvrir(L.T("Enregistrer la session de style"), corps, new (string, string, Func<bool>)[]
        {
            (L.T("Enregistrer"), "BoutonPrimaire", () =>
            {
                int id = U.Entier(joueur.Valeur());
                string nom = id == 0 ? L.T("Mes matchs") : joueurs.First(j => j.Id == id).Nom;
                int[] n = champs.Select(c => Math.Clamp(U.Entier(c.Text), 0, 100)).ToArray();
                var e = new NouvelleEvaluation(nom, champJeu.Text.Trim(), champPf.Text.Trim(), 1, n[0], n[1], n[2], n[3], n[4], n[5], n[6],
                    commentaire.Text.Trim(), captureId != null ? TagsOcr : TagsManuel, id == 0 ? null : id, confiance);
                if (string.IsNullOrWhiteSpace(e.Jeu)) { erreur.Text = L.T("Indiquez le jeu."); return false; }
                if (!Serveur.Valider(e, out string m)) { erreur.Text = m; return false; }
                var session = StyleJeuService.Ajouter(e, id, nom);
                if (captureId is int cid) ServiceJeu.MarquerEnregistree(cid, session.Id);
                Notif.Info(id == 0 ? L.T("Session enregistrée.") : L.F("Session enregistrée pour {0}.", nom), id == 0 ? null : L.T("Voir la fiche"), id == 0 ? null : () => Shell.Aller(() => new PageFicheJoueur(id)));
                Shell.Recharger();
                return true;
            }),
            (L.T("Annuler"), "", () => true)
        }, null, joueur, 620);
    }

    private static Border Manuelle() => U.Carte(U.Grille("*,Auto", 16,
        U.Pile(4, U.T(L.T("Saisie manuelle"), Theme.TailleLg, FontWeights.SemiBold), U.Sous(L.T("Pas d'écran de stats ? Notez vous-même les 7 indicateurs, ou partez d'un profil type."))),
        U.Ligne(8,
            U.Liste(StyleJeuEvaluator.NomsProfils.Select(n => new U.Choix(n, L.F("Profil : {0}", L.T(n)))).Prepend(new U.Choix("", L.T("Profil de départ…"))), "",
                n => { if (n.Length > 0) Enregistrer(StyleJeuEvaluator.Profil(n), "EA FC", "PC", null, null); }, 220),
            U.Bouton(L.T("Nouvelle évaluation"), () => Enregistrer(new StyleJeu { Construction = 50, Pression = 50, Possession = 50, Transition = 50, Finition = 50, Creativite = 50, Discipline = 50 }, "EA FC", "PC", null, null), "", Ic.Ajouter)).Col(1)), 18);

    private static Border Sessions()
    {
        var toutes = StyleJeuService.Toutes().OrderByDescending(s => s.Date).ToList();
        var actions = U.Ligne(8,
            U.BoutonIcone(Ic.Exporter, L.T("Exporter les sessions (JSON)"), () =>
            {
                var d = new Microsoft.Win32.SaveFileDialog { Filter = "JSON|*.json", FileName = $"scoutlink-style-{DateTime.Now:yyyy-MM-dd}.json" };
                if (d.ShowDialog(Shell) != true) return;
                File.WriteAllText(d.FileName, StyleJeuService.ExporterJson());
                Notif.Info(L.T("Sessions exportées."));
            }),
            U.BoutonIcone(Ic.Importer, L.T("Importer des sessions (JSON)"), async () =>
            {
                var d = new Microsoft.Win32.OpenFileDialog { Filter = "JSON|*.json" };
                if (d.ShowDialog(Shell) != true) return;
                if (new FileInfo(d.FileName).Length > 20_000_000) { Notif.Erreur(L.T("Fichier trop volumineux.")); return; }
                if (!await Dialogue.Confirmer(L.T("Importer les sessions ?"), L.T("Les sessions actuelles seront remplacées par celles du fichier."), L.T("Importer"), true)) return;
                if (StyleJeuService.ImporterJson(await File.ReadAllTextAsync(d.FileName))) { Notif.Info(L.T("Sessions importées.")); Shell.Recharger(); }
                else Notif.Erreur(L.T("Fichier de sessions invalide."));
            }));
        var entete = U.Grille("*,Auto", 0, U.Section(L.F("Historique des sessions ({0})", toutes.Count)), actions.Col(1));
        if (toutes.Count == 0) return U.Carte(U.Pile(8, entete, U.Sous(L.T("Aucune session enregistrée."))));

        var t = new Tableau(new Colonne[] { new(L.T("Date"), "120"), new(L.T("Joueur"), "1.4*"), new(L.T("Jeu"), "*"), new(L.T("Score"), "64", true), new(L.T("Style"), "2.4*"), new(L.T("Profil"), "70"), new("", "48") }, null, 520);
        foreach (var s in toutes.Take(200))
        {
            int id = s.Id;
            t.Ajouter(s.JoueurId > 0 ? () => Shell.Aller(() => new PageFicheJoueur(s.JoueurId)) : null,
                Tableau.Txt(s.Date.ToString("dd/MM/yy HH:mm", CultureInfo.InvariantCulture), "Texte2"),
                Tableau.Txt(L.T(s.NomJoueur), "Texte", true),
                Tableau.Txt($"{s.Jeu} · {s.Plateforme}", "Texte2"),
                Tableau.Txt(s.Indicateurs.ScoreGlobal.ToString(CultureInfo.InvariantCulture), "Texte", true),
                Tableau.Txt(StyleJeuEvaluator.Resume(s.Indicateurs), "Texte2"),
                new Sparkline(PageFicheJoueur.ValeursStyle(s.Indicateurs), "Serie2", 60, 22),
                U.BoutonIcone(Ic.Supprimer, L.T("Supprimer la session"), async () =>
                {
                    if (!await Dialogue.Confirmer(L.T("Supprimer la session ?"), L.F("Session du {0:dd/MM/yyyy} ({1}).", s.Date, s.NomJoueur), L.T("Supprimer"), true)) return;
                    StyleJeuService.Supprimer(id);
                    Shell.Recharger();
                }, "Danger"));
        }
        return U.Carte(U.Pile(10, entete, t), 16);
    }

    // ---------------------------------------------------------------- capture

    private async Task CapturerEcran()
    {
        if (!OcrEcran.Disponible) { Notif.Erreur(L.T("OCR Windows indisponible sur ce poste.")); return; }
        int delai = Config.OcrDelaiSecondes;
        var f = Shell;
        f.WindowState = WindowState.Minimized;
        System.Drawing.Bitmap image;
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(Math.Max(delai, 1)));
            image = await Task.Run(() => OcrEcran.Capturer(OcrEcran.ZoneConfiguree()));
        }
        finally { f.Afficher(); }
        Notif.Info(L.T("Lecture de la capture…"));
        using (image)
        {
            var c = await Task.Run(() => ServiceJeu.TraiterAsync(image, ServiceJeu.Surveillance?.Actuel?.Nom ?? "EA FC", "ecran", _cote));
            if (c.Erreur != null) Notif.Erreur(c.Erreur);
        }
        Actualiser();
    }

    private async Task ImporterImage()
    {
        var d = new Microsoft.Win32.OpenFileDialog { Title = L.T("Capture console ou photo de l'écran de stats"), Filter = L.T("Images|*.png;*.jpg;*.jpeg;*.bmp|Tous les fichiers|*.*") };
        if (d.ShowDialog(Shell) != true) return;
        if (new FileInfo(d.FileName).Length > 15_000_000) { Notif.Erreur(L.T("Image trop volumineuse (15 Mo maximum).")); return; }
        System.Drawing.Bitmap image;
        try { image = new System.Drawing.Bitmap(d.FileName); }
        catch (ArgumentException) { Notif.Erreur(L.T("Ce fichier n'est pas une image lisible.")); return; }
        Notif.Info(L.T("Lecture de l'image…"));
        using (image)
        {
            var c = await Task.Run(() => ServiceJeu.TraiterAsync(image, ServiceJeu.Surveillance?.Actuel?.Nom ?? "EA FC", "image", _cote));
            if (c.Erreur != null) Notif.Erreur(c.Erreur);
        }
        Actualiser();
    }

    private void ChoisirZone()
    {
        var f = Shell;
        f.WindowState = WindowState.Minimized;
        var r = SelecteurZone.Choisir();
        f.Afficher();
        if (r is not System.Drawing.Rectangle z) return;
        Config.Enregistrer(new ParametresEntree(OcrZoneX: z.X, OcrZoneY: z.Y, OcrZoneLargeur: z.Width, OcrZoneHauteur: z.Height));
        Notif.Info(L.F("Zone enregistrée : {0}×{1} px.", z.Width, z.Height));
        f.Recharger();
    }
}

/// <summary>Grille simple à N colonnes égales (évite un XAML pour un UniformGrid espacé).</summary>
internal sealed class UniformGridLite : Grid
{
    public UniformGridLite(int colonnes, UIElement[] enfants, double espace = 10)
    {
        for (int c = 0; c < colonnes; c++) ColumnDefinitions.Add(new ColumnDefinition());
        int lignes = (enfants.Length + colonnes - 1) / colonnes;
        for (int l = 0; l < lignes; l++) RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        for (int i = 0; i < enfants.Length; i++)
        {
            if (enfants[i] is FrameworkElement fe) fe.Margin = new Thickness(i % colonnes == 0 ? 0 : espace / 2, i < colonnes ? 0 : espace, i % colonnes == colonnes - 1 ? 0 : espace / 2, 0);
            SetColumn(enfants[i], i % colonnes);
            SetRow(enfants[i], i / colonnes);
            Children.Add(enfants[i]);
        }
    }
}

/// <summary>
/// Sélection d'une zone de l'écran principal : fenêtre plein écran translucide, glisser pour tracer
/// le rectangle, Échap pour annuler. Les coordonnées sont converties en pixels physiques (DPI).
/// </summary>
internal static class SelecteurZone
{
    public static System.Drawing.Rectangle? Choisir()
    {
        var ecran = System.Windows.Forms.Screen.PrimaryScreen!.Bounds;
        var w = new Window
        {
            WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, AllowsTransparency = true, Topmost = true, ShowInTaskbar = false,
            Background = new SolidColorBrush(Color.FromArgb(90, 0, 0, 0)), Cursor = Cursors.Cross, WindowStartupLocation = WindowStartupLocation.Manual,
            Left = 0, Top = 0, Width = SystemParameters.PrimaryScreenWidth, Height = SystemParameters.PrimaryScreenHeight
        };
        var canvas = new Canvas { Background = Brushes.Transparent };
        var rect = new Rectangle { Stroke = new SolidColorBrush(Color.FromRgb(0x3D, 0xDC, 0x84)), StrokeThickness = 2, Fill = new SolidColorBrush(Color.FromArgb(40, 0x3D, 0xDC, 0x84)), Visibility = Visibility.Collapsed };
        var consigne = new TextBlock
        {
            Text = L.T("Tracez un rectangle autour du tableau de statistiques — Échap pour annuler"), Foreground = Brushes.White, FontSize = 18,
            Background = new SolidColorBrush(Color.FromArgb(180, 0, 0, 0)), Padding = new Thickness(14, 8, 14, 8)
        };
        Canvas.SetLeft(consigne, 40); Canvas.SetTop(consigne, 40);
        canvas.Children.Add(rect); canvas.Children.Add(consigne);
        w.Content = canvas;

        Point? debut = null;
        Rect? resultat = null;
        canvas.MouseLeftButtonDown += (_, e) => { debut = e.GetPosition(canvas); rect.Visibility = Visibility.Visible; canvas.CaptureMouse(); };
        canvas.MouseMove += (_, e) =>
        {
            if (debut is not Point d) return;
            var p = e.GetPosition(canvas);
            var r = new Rect(d, p);
            Canvas.SetLeft(rect, r.X); Canvas.SetTop(rect, r.Y); rect.Width = r.Width; rect.Height = r.Height;
        };
        canvas.MouseLeftButtonUp += (_, e) =>
        {
            if (debut is not Point d) return;
            canvas.ReleaseMouseCapture();
            var r = new Rect(d, e.GetPosition(canvas));
            if (r.Width >= 40 && r.Height >= 40) { resultat = r; w.Close(); }
            else { debut = null; rect.Visibility = Visibility.Collapsed; }
        };
        w.KeyDown += (_, e) => { if (e.Key == Key.Escape) w.Close(); };
        w.ShowDialog();
        if (resultat is not Rect sel) return null;

        // Pixels logiques (DIP) → pixels physiques de l'écran principal.
        double sx = ecran.Width / SystemParameters.PrimaryScreenWidth, sy = ecran.Height / SystemParameters.PrimaryScreenHeight;
        return new System.Drawing.Rectangle((int)Math.Round(sel.X * sx) + ecran.X, (int)Math.Round(sel.Y * sy) + ecran.Y,
            (int)Math.Round(sel.Width * sx), (int)Math.Round(sel.Height * sy));
    }
}
