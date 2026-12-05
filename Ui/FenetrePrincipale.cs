using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using ScoutLink.Ui.Pages;
using Forms = System.Windows.Forms;

namespace ScoutLink.Ui;

/// <summary>
/// Fenêtre principale native (WPF) : barre latérale, barre supérieure contextuelle, zone de page,
/// notifications, dialogues, palette de commandes (Ctrl+K), zone de notification Windows et raccourci global de jeu.
/// </summary>
public sealed class FenetrePrincipale : Window, IDisposable
{
    public static FenetrePrincipale? Instance { get; private set; }

    private static readonly string CheminPosition = Emplacements.Chemin("fenetre.json");
    private readonly Dictionary<string, RadioButton> _nav = new();
    private readonly Border _zonePage = new();
    private readonly TextBlock _titre = U.Titre("", Theme.TailleXl);
    private readonly TextBlock _sousTitre = U.Sous("");
    private readonly Button _retour;
    private readonly Border _puceMonde = new();
    private readonly Border _puceJeu = new();
    private readonly Border _compteurAlertes = new() { Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
    private bool _ballonAlertes;
    private readonly List<RegisteredWaitHandle> _attentes = new();
    private WindowState _etatHorsReduction = WindowState.Normal;
    private readonly Stack<Func<PageBase>> _historique = new();
    private Func<PageBase>? _fabriqueCourante;
    private PageBase? _page;
    private Forms.NotifyIcon? _barre;
    private RaccourciGlobal? _raccourci;
    private CommandeVocale? _voix;
    private Button? _boutonVoix;
    private bool _quitter;

    public IDepot Depot { get; }

    public FenetrePrincipale(IDepot depot)
    {
        Instance = this;
        Depot = depot;
        Title = "ScoutLink";
        MinWidth = 1000; MinHeight = 640;
        Width = 1360; Height = 860;
        FontFamily = Theme.Police;
        FontSize = Theme.TailleMd;
        SetResourceReference(BackgroundProperty, "Fond");
        SetResourceReference(ForegroundProperty, "Texte");
        TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
        UseLayoutRounding = true;
        try { Icon = System.Windows.Media.Imaging.BitmapFrame.Create(new Uri(Path.Combine(AppContext.BaseDirectory, "ScoutLink.ico"))); } catch (Exception ex) when (ex is IOException or NotSupportedException or UriFormatException) { }

        _retour = U.BoutonIcone(Ic.Retour, L.T("Retour (Alt+←)"), Retour);
        Content = Construire();
        ChargerPosition();

        SourceInitialized += (_, _) => { AppliquerBarreTitre(); BrancherSysteme(); };
        Loaded += (_, _) => Demarrer();
        Closing += (_, e) =>
        {
            SauverPosition();
            if (!_quitter) { e.Cancel = true; Hide(); _barre?.ShowBalloonTip(2500, "ScoutLink", L.T("ScoutLink reste actif dans la zone de notification (raccourci de jeu disponible)."), Forms.ToolTipIcon.Info); }
        };
        Closed += (_, _) => Liberer();
        PreviewKeyDown += Raccourcis;
        MouseUp += (_, e) => { if (e.ChangedButton == MouseButton.XButton1) Retour(); };
        Theme.Change += AppliquerBarreTitre;
    }

    // ------------------------------------------------------------------ construction

    private Grid Construire()
    {
        var racine = new Grid();
        racine.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(236) });
        racine.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        racine.Children.Add(BarreLaterale());

        var droite = new Grid().Col(1);
        droite.RowDefinitions.Add(new RowDefinition { Height = new GridLength(68) });
        droite.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        droite.Children.Add(BarreSuperieure());
        _zonePage.Lig(1);
        droite.Children.Add(_zonePage);
        racine.Children.Add(droite);

        var zoneNotif = new StackPanel { VerticalAlignment = VerticalAlignment.Bottom, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 0, 24, 24) };
        Grid.SetColumnSpan(zoneNotif, 2);
        racine.Children.Add(zoneNotif);
        Notif.Zone = zoneNotif;

        var couche = new Grid { Visibility = Visibility.Collapsed };
        Grid.SetColumnSpan(couche, 2);
        racine.Children.Add(couche);
        Dialogue.Couche = couche;

        // Visite guidée : au-dessus de tout (notifications et dialogues compris).
        var visite = new Grid { Visibility = Visibility.Collapsed };
        Grid.SetColumnSpan(visite, 2);
        racine.Children.Add(visite);
        Visite.Couche = visite;
        return racine;
    }

    private Border BarreLaterale()
    {
        var p = new StackPanel { Margin = new Thickness(14, 18, 14, 14) };
        var logo = U.Ligne(10,
            new Border { Width = 34, Height = 34, CornerRadius = new CornerRadius(9), Child = U.Icone(Ic.Trophee, 17, "AccentTexte").Centre() }.Fond("Accent"),
            U.Pile(0, new TextBlock { Text = "ScoutLink", FontSize = 18, FontWeight = FontWeights.Bold, FontFamily = Theme.PoliceTitre }.Couleur("Texte"),
                      U.T(L.T("Observatoire du football"), Theme.TailleXs, null, "Texte2")));
        logo.Margin = new Thickness(6, 0, 0, 22);
        p.Children.Add(logo);

        void Section(string t) => p.Children.Add(U.T(t.ToUpperInvariant(), 10.5, FontWeights.SemiBold, "Texte2").Marge(12, 16, 0, 6));
        void Entree(string cle, string glyphe, string texte, string raccourci, Func<PageBase> page)
        {
            var r = new RadioButton { GroupName = "nav", ToolTip = raccourci.Length > 0 ? texte + " (" + raccourci + ")" : texte };
            r.SetResourceReference(StyleProperty, "Nav");
            r.Content = U.Ligne(12, U.Icone(glyphe, 16).Couleur("Texte2"), new TextBlock { Text = texte });
            ((TextBlock)((StackPanel)r.Content).Children[0]).SetBinding(TextBlock.ForegroundProperty, new System.Windows.Data.Binding("Foreground") { Source = r });
            r.Click += (_, _) => Aller(page);
            System.Windows.Automation.AutomationProperties.SetName(r, texte);
            r.Repere("nav." + cle);
            _nav[cle] = r;
            p.Children.Add(r);
        }

        Section(L.T("Observatoire mondial"));
        Entree("accueil", Ic.Accueil, L.T("Tableau de bord"), "Ctrl+1", () => new PageAccueil());
        Entree("classement", Ic.Monde, L.T("Classement mondial"), "Ctrl+2", () => new PageClassement());
        Entree("alertes", VuesHistorique.Cloche, L.T("Alertes"), "", () => new PageAlertes());
        ((StackPanel)_nav["alertes"].Content).Children.Add(_compteurAlertes);
        Entree("clubs", Ic.Trophee, L.T("Clubs & championnats"), "", () => new PageClubsCompetitions());
        Entree("pepites", Ic.Etoile, L.T("Pépites"), "", () => new PagePepites());
        Section(L.T("Mon scouting"));
        Entree("joueurs", Ic.Groupe, L.T("Mes joueurs"), "Ctrl+3", () => new PageJoueurs());
        Entree("comparer", Ic.Comparer, L.T("Comparer"), "Ctrl+4", () => new PageComparer());
        Entree("recherche", Ic.Web, L.T("Recherche en ligne"), "Ctrl+5", () => new PageRecherche());
        Section(L.T("Jeu vidéo"));
        Entree("jeu", Ic.Manette, L.T("Mode jeu & style"), "Ctrl+6", () => new PageJeu());

        var bas = new StackPanel { Margin = new Thickness(14, 6, 14, 14) };
        void EntreeBas(string cle, string glyphe, string texte, string raccourci, Func<PageBase> page)
        {
            var r = new RadioButton { GroupName = "nav", ToolTip = texte + " (" + raccourci + ")" };
            r.SetResourceReference(StyleProperty, "Nav");
            r.Content = U.Ligne(12, U.Icone(glyphe, 16), new TextBlock { Text = texte });
            ((TextBlock)((StackPanel)r.Content).Children[0]).SetBinding(TextBlock.ForegroundProperty, new System.Windows.Data.Binding("Foreground") { Source = r });
            r.Click += (_, _) => Aller(page);
            System.Windows.Automation.AutomationProperties.SetName(r, texte);
            r.Repere("nav." + cle);
            _nav[cle] = r;
            bas.Children.Add(r);
        }
        EntreeBas("aide", Ic.Info, L.T("Aide & visite guidée"), "F1", () => new PageAide());
        EntreeBas("parametres", Ic.Reglages, L.T("Paramètres"), "Ctrl+7", () => new PageParametres());
        _boutonVoix = U.Bouton(L.T("Voix"), BasculerVoix, "BoutonFantome", Ic.Micro);
        _boutonVoix.HorizontalContentAlignment = HorizontalAlignment.Left;
        _boutonVoix.ToolTip = L.T("Commande vocale locale (Windows)");
        var theme = U.BoutonIcone(Ic.Lune, L.T("Basculer thème clair / sombre"), BasculerTheme);
        bas.Children.Add(U.Grille("*,Auto", 0, _boutonVoix.Repere("nav.voix"), theme.Repere("nav.theme")).Marge(0, 6, 0, 0));
        bas.Children.Add(U.T(L.F("Version {0}", Config.Version), Theme.TailleXs, null, "Texte2").Marge(12, 8, 0, 0));

        // Le menu défile si la fenêtre est basse ; le bas (aide, paramètres, voix, thème) reste toujours visible.
        var g = new Grid();
        g.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var defilant = new ScrollViewer { Content = p, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false };
        g.Children.Add(defilant.Repere("nav"));
        var separation = new Border { BorderThickness = new Thickness(0, 1, 0, 0), Child = bas }.Lig(1);
        separation.SetResourceReference(Border.BorderBrushProperty, "Bordure");
        g.Children.Add(separation);
        var b = new Border { BorderThickness = new Thickness(0, 0, 1, 0), Child = g };
        b.SetResourceReference(Border.BackgroundProperty, "Fond2");
        b.SetResourceReference(Border.BorderBrushProperty, "Bordure");
        return b;
    }

    private Border BarreSuperieure()
    {
        var recherche = new Button { Padding = new Thickness(12, 7, 12, 7), MinWidth = 300 };
        recherche.Content = U.Grille("Auto,*,Auto", 0, U.Icone(Ic.Recherche, 14, "Texte2").Marge(0, 0, 10, 0),
            U.T(L.T("Rechercher un joueur, une page…"), Theme.TailleMd, null, "Texte2").Col(1),
            U.Pastille("Ctrl+K", "Info").Col(2));
        recherche.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        recherche.Click += (_, _) => Palette.Ouvrir(this);
        recherche.Repere("barre.recherche");
        _puceMonde.Repere("barre.donnees");
        _puceJeu.Repere("barre.jeu");
        System.Windows.Automation.AutomationProperties.SetName(recherche, L.T("Recherche globale (Ctrl+K)"));

        _puceMonde.Cursor = Cursors.Hand;
        _puceMonde.MouseLeftButtonUp += (_, _) => Aller(() => new PageAccueil());
        _puceJeu.Cursor = Cursors.Hand;
        _puceJeu.MouseLeftButtonUp += (_, _) => Aller(() => new PageJeu());

        var g = U.Grille("Auto,*,Auto,Auto,Auto", 0,
            _retour.Marge(0, 0, 8, 0),
            U.Pile(0, _titre, _sousTitre).Col(1),
            _puceJeu.Marge(0, 0, 10, 0),
            _puceMonde.Marge(0, 0, 14, 0),
            recherche);
        g.VerticalAlignment = VerticalAlignment.Center;
        var b = new Border { Padding = new Thickness(20, 0, 24, 0), BorderThickness = new Thickness(0, 0, 0, 1), Child = g };
        b.SetResourceReference(Border.BorderBrushProperty, "Bordure");
        return b;
    }

    // ------------------------------------------------------------------ navigation

    public void Aller(Func<PageBase> fabrique) => Aller(fabrique, true);

    private async void Aller(Func<PageBase> fabrique, bool historique)
    {
        if (historique && _fabriqueCourante != null) _historique.Push(_fabriqueCourante);
        _fabriqueCourante = fabrique;
        var page = fabrique();
        _page = page;
        _titre.Text = page.Titre;
        _sousTitre.Text = page.SousTitre;
        _sousTitre.Visibility = page.SousTitre.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        Title = "ScoutLink — " + page.Titre;
        _retour.Visibility = _historique.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        foreach (var (cle, r) in _nav) r.IsChecked = cle == page.Cle;
        _zonePage.Child = page;
        Anim.Apparition(page);
        try { await page.ChargerAsync(); }
        catch (Exception ex)
        {
            Journal.Erreur("Chargement de la page " + page.Titre, ex);
            if (_page == page)
                page.Child = new Border { Padding = new Thickness(28), Child = U.Vide(Ic.Alerte, L.T("Cette page n'a pas pu se charger"), ex.Message, U.Bouton(L.T("Réessayer"), Recharger, "BoutonPrimaire", Ic.Actualiser)) };
        }
    }

    /// <summary>Le titre peut dépendre des données (fiche joueur) : la page le met à jour.</summary>
    public void DefinirTitre(string titre, string sousTitre = "")
    {
        _titre.Text = titre; _sousTitre.Text = sousTitre;
        _sousTitre.Visibility = sousTitre.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        Title = "ScoutLink — " + titre;
    }

    public void Recharger() { if (_fabriqueCourante != null) Aller(_fabriqueCourante, false); }

    public void Retour()
    {
        if (_historique.Count == 0) return;
        Aller(_historique.Pop(), false);
    }

    public bool PageActive(string cle) => _page?.Cle == cle;
    public PageBase? PageCourante => _page;

    private void Raccourcis(object sender, KeyEventArgs e)
    {
        bool ctrl = Keyboard.Modifiers.HasFlag(ModifierKeys.Control);
        var touche = e.Key == Key.System ? e.SystemKey : e.Key;
        if (Visite.Active || Dialogue.Couche?.Visibility == Visibility.Visible) return;
        if (touche == Key.F1) { Aller(() => new PageAide()); e.Handled = true; }
        else if (ctrl && touche == Key.K) { Palette.Ouvrir(this); e.Handled = true; }
        else if (ctrl && touche == Key.N) { PageJoueurs.NouveauJoueur(this); e.Handled = true; }
        else if (ctrl && touche == Key.Q) { Quitter(); e.Handled = true; }
        else if (touche == Key.F5) { Recharger(); e.Handled = true; }
        else if (Keyboard.Modifiers == ModifierKeys.Alt && touche == Key.Left) { Retour(); e.Handled = true; }
        else if (ctrl && touche is >= Key.D1 and <= Key.D7)
        {
            string[] ordre = { "accueil", "classement", "joueurs", "comparer", "recherche", "jeu", "parametres" };
            string cle = ordre[touche - Key.D1];
            if (_nav.TryGetValue(cle, out var r)) { r.IsChecked = true; r.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent)); }
            e.Handled = true;
        }
    }

    // ------------------------------------------------------------------ état global (puces)

    public void MajPuces()
    {
        var etat = ServiceMonde.Base.Existe ? ServiceMonde.Base.Meta() : new Dictionary<string, string>();
        UIElement contenu;
        if (ServiceMonde.EnCours)
            contenu = U.Pastille(L.T("Import des données…"), "Info", Ic.Actualiser);
        else if (etat.TryGetValue("date_reference", out var d))
            contenu = U.Pastille(L.F("Données réelles au {0}", d), "Accent", Ic.Monde);
        else
            contenu = U.Pastille(L.T("Données réelles : à télécharger"), "Attention", Ic.Telecharger);
        _puceMonde.Child = contenu;
        _puceMonde.ToolTip = L.T("Observatoire mondial — cliquer pour ouvrir le tableau de bord");

        var jeu = ServiceJeu.Surveillance?.Actuel;
        _puceJeu.Child = jeu == null ? null : U.Pastille(jeu.Nom + " · " + ServiceJeu.Raccourci, "Info", Ic.Manette);
        _puceJeu.ToolTip = jeu == null ? null : L.F("Jeu détecté : appuyez sur {0} sur l'écran de statistiques de fin de match.", ServiceJeu.Raccourci);
    }

    // ------------------------------------------------------------------ démarrage et services système

    private void Demarrer()
    {
        ServiceMonde.Emettre = (canal, donnees) => Dispatcher.BeginInvoke(() =>
        {
            MajPuces();
            if (donnees is ProgressionImport p && p.Etape is "termine" or "erreur")
            {
                // Vérification automatique : ni « déjà à jour » ni erreur réseau à l'écran (journalisée).
                bool discret = ServiceMonde.Silencieux && (p.Etape == "erreur" || p.Message == ServiceMonde.MessageAJour);
                if (!discret) { if (p.Etape == "termine") Notif.Info(p.Message); else Notif.Erreur(p.Message); }
                if (_page is PageAccueil or PageClassement or PageJoueurs or PageAlertes) Recharger();
            }
            if (_page is PageAccueil pa && donnees is ProgressionImport pr) pa.Progression(pr);
        });
        ServiceJeu.Emettre = (_, donnees) => Dispatcher.BeginInvoke(() => { if (_page is PageJeu pj) pj.Actualiser(); });
        ServiceJeu.Notifier = (titre, msg) => Dispatcher.BeginInvoke(() =>
        {
            if (IsActive) Notif.Info(titre + " — " + msg);
            else if (_barre != null) { _ballonAlertes = false; _barre.ShowBalloonTip(4000, titre, msg, Forms.ToolTipIcon.Info); }
        });

        AppliquerSurveillance();

        try { MajPuces(); } catch (Exception ex) { Journal.Erreur("Puces d'état", ex); }
        Aller(() => new PageAccueil(), false);
        if (!string.IsNullOrWhiteSpace(Depot.ErreurChargement)) Notif.Erreur(Depot.ErreurChargement);
        ServiceMonde.ActualiserSiNecessaire(Depot);
        DemarrerAlertes();

        if (DemarrerReduit) { Hide(); return; }
        // Visite guidée : à la demande (--visite, installateur, raccourci « Guide ») ou au tout premier lancement.
        if (Program.Option("--visite") || !Visite.DejaVue)
            LancerVisiteDifferee();
    }

    /// <summary>Démarré avec Windows (--reduit) : la fenêtre reste dans la zone de notification.</summary>
    public bool DemarrerReduit { get; init; }

    /// <summary>Laisse la première page se charger avant de lancer la visite.</summary>
    public void LancerVisiteDifferee() =>
        _ = Dispatcher.InvokeAsync(async () =>
        {
            try { await Task.Delay(700); Afficher(); Visite.Demarrer(); }
            catch (Exception ex) { Journal.Erreur("Visite guidée", ex); Visite.Terminer(); }
        }, DispatcherPriority.ApplicationIdle);

    /// <summary>Alertes de l'Observatoire : compteur du menu, notifications, historique initial et vérification périodique.</summary>
    private void DemarrerAlertes()
    {
        ServiceAlertes.Notifier = (titre, msg) => Dispatcher.BeginInvoke(() =>
        {
            if (IsActive) Notif.Info(titre + " — " + msg, L.T("Voir"), () => Aller(() => new PageAlertes()));
            else if (_barre != null) { _ballonAlertes = true; _barre.ShowBalloonTip(6000, titre, msg, Forms.ToolTipIcon.Info); }
        });
        ServiceAlertes.Change += () => Dispatcher.BeginInvoke(MajCompteurAlertes);
        if (_barre != null)
        {
            _barre.BalloonTipClicked += (_, _) => { if (_ballonAlertes) { _ballonAlertes = false; Afficher(); Aller(() => new PageAlertes()); } };
            _barre.BalloonTipClosed += (_, _) => _ballonAlertes = false;
        }
        MajCompteurAlertes();
        ServiceAlertes.DemarrerArrierePlan(Depot);
    }

    public void MajCompteurAlertes()
    {
        int n;
        try { n = ServiceAlertes.NonLues(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Journal.Erreur("Compteur d'alertes", ex); n = 0; }
        _compteurAlertes.Child = n > 0 ? U.Pastille(n > 99 ? "99+" : n.ToString(System.Globalization.CultureInfo.InvariantCulture), "Danger") : null;
        _compteurAlertes.Visibility = n > 0 ? Visibility.Visible : Visibility.Collapsed;
        if (_nav.TryGetValue("alertes", out var r)) System.Windows.Automation.AutomationProperties.SetName(r, n > 0 ? L.F("Alertes, {0} non lue(s)", n) : L.T("Alertes"));
    }

    /// <summary>Démarre ou arrête la détection des jeux selon le réglage (appelé aussi quand il change).</summary>
    public void AppliquerSurveillance()
    {
        if (!Config.JeuSurveillanceActive)
        {
            ServiceJeu.Surveillance?.Dispose();
            ServiceJeu.Surveillance = null;
            MajPuces();
            return;
        }
        if (ServiceJeu.Surveillance != null) return;
        {
            var s = new SurveillanceJeux(() => Config.JeuxConnus);
            s.JeuDemarre += j => Dispatcher.BeginInvoke(() =>
            {
                MajPuces();
                _ballonAlertes = false;
                _barre?.ShowBalloonTip(5000, L.F("{0} détecté", j.Nom), L.F("Sur l'écran de statistiques de fin de match, appuyez sur {0} pour l'analyser.", ServiceJeu.Raccourci), Forms.ToolTipIcon.Info);
            });
            s.JeuArrete += _ => Dispatcher.BeginInvoke(MajPuces);
            ServiceJeu.Surveillance = s;
        }
    }

    private void BrancherSysteme()
    {
        // Instance unique : une seconde instance déclenche un signal nommé pour nous réafficher.
        if (Program.SignalAfficher != null)
            _attentes.Add(ThreadPool.RegisterWaitForSingleObject(Program.SignalAfficher, (_, _) => Dispatcher.BeginInvoke(Afficher), null, Timeout.Infinite, false));
        if (Program.SignalVisite != null)
            _attentes.Add(ThreadPool.RegisterWaitForSingleObject(Program.SignalVisite,
                (_, _) => Dispatcher.BeginInvoke(() => { Afficher(); if (!Visite.Active) LancerVisiteDifferee(); }), null, Timeout.Infinite, false));

        _barre = new Forms.NotifyIcon { Text = "ScoutLink", Visible = true, ContextMenuStrip = new Forms.ContextMenuStrip() };
        try { _barre.Icon = System.Drawing.Icon.ExtractAssociatedIcon(Environment.ProcessPath ?? "") ?? System.Drawing.SystemIcons.Application; }
        catch (Exception ex) when (ex is ArgumentException or IOException) { _barre.Icon = System.Drawing.SystemIcons.Application; }
        _barre.ContextMenuStrip.Items.Add("Afficher ScoutLink", null, (_, _) => Afficher());
        _barre.ContextMenuStrip.Items.Add(L.T("Capturer les stats du jeu"), null, (_, _) => ServiceJeu.CaptureMenu());
        _barre.ContextMenuStrip.Items.Add(L.T("Visite guidée"), null, (_, _) => { Afficher(); if (!Visite.Active) LancerVisiteDifferee(); });
        _barre.ContextMenuStrip.Items.Add("-");
        _barre.ContextMenuStrip.Items.Add("Quitter", null, (_, _) => Quitter());
        _barre.DoubleClick += (_, _) => Afficher();
        _barre.BalloonTipClicked += (_, _) => { if (_ballonAlertes) return; Afficher(); if (ServiceJeu.Surveillance?.Actuel != null) Aller(() => new PageJeu()); };

        _raccourci = new RaccourciGlobal(Forms.Keys.S, ctrl: true, shift: true);
        _raccourci.Presse += ServiceJeu.CaptureRaccourci;
        ServiceJeu.Raccourci = L.T("Ctrl+Maj+S");
        ServiceJeu.RaccourciActif = _raccourci.Actif;

        _voix = new CommandeVocale((canal, donnees) => Dispatcher.BeginInvoke(() => TraiterVoix(donnees)));
        Serveur.Voix = _voix;
    }

    protected override void OnStateChanged(EventArgs e)
    {
        if (WindowState != WindowState.Minimized) _etatHorsReduction = WindowState;
        base.OnStateChanged(e);
    }

    public void Afficher()
    {
        Show();
        if (WindowState == WindowState.Minimized) WindowState = _etatHorsReduction; // garde « agrandie » après un démarrage réduit
        Activate();
    }

    public void Quitter()
    {
        _quitter = true;
        Close();
        Application.Current.Shutdown();
    }

    public void Dispose() => Liberer();

    private void Liberer()
    {
        Theme.Change -= AppliquerBarreTitre;
        foreach (var a in _attentes) a.Unregister(null);
        _attentes.Clear();
        ServiceAlertes.Arreter();
        _raccourci?.Dispose();
        _voix?.Dispose();
        ServiceJeu.Surveillance?.Dispose();
        CompagnonMobile.Arreter();
        if (_barre != null) { _barre.Visible = false; _barre.Dispose(); }
    }

    // ------------------------------------------------------------------ voix

    private void BasculerVoix()
    {
        if (_voix == null) return;
        if (!_voix.Disponible) { Notif.Erreur(string.IsNullOrEmpty(_voix.Erreur) ? L.T("Commande vocale indisponible sur ce PC.") : _voix.Erreur); return; }
        if (_voix.Ecoute) _voix.Arreter(); else _voix.Demarrer();
        MajVoix();
    }

    private void MajVoix()
    {
        if (_boutonVoix == null || _voix == null) return;
        ((TextBlock)((StackPanel)_boutonVoix.Content).Children[1]).Text = _voix.Ecoute ? L.T("Écoute en cours…") : L.T("Voix");
        _boutonVoix.SetResourceReference(StyleProperty, _voix.Ecoute ? "BoutonPrimaire" : "BoutonFantome");
    }

    private void TraiterVoix(object? donnees)
    {
        MajVoix();
        using var doc = JsonDocument.Parse(JsonSerializer.Serialize(donnees));
        var r = doc.RootElement;
        string type = r.TryGetProperty("type", out var t) ? t.GetString() ?? "" : "";
        string message = r.TryGetProperty("message", out var m) ? m.GetString() ?? "" : "";
        if (type != "commande")
        {
            if (message.Length > 0) { if (type == "rejet") Notif.Attention(message); else Notif.Info(message); }
            return;
        }
        string action = r.GetProperty("action").GetString() ?? "";
        string p = r.TryGetProperty("parametre", out var pp) && pp.ValueKind == JsonValueKind.String ? pp.GetString() ?? "" : "";
        Notif.Info(L.F("Voix : {0}", r.TryGetProperty("texte", out var tx) ? tx.GetString() : action));
        switch (action)
        {
            case "ouvrir":
                Aller(p switch
                {
                    "talents" => () => new PageJoueurs(),
                    "carriere" => () => new PageJoueurs(),
                    "ajout" => () => { PageJoueurs.NouveauJoueur(this); return new PageJoueurs(); },
                    "reels" => () => new PageRecherche(),
                    "comparer" => () => new PageComparer(),
                    "style" => () => new PageJeu(),
                    _ => () => new PageAccueil()
                });
                break;
            case "aide": Palette.Ouvrir(this); break;
            case "apropos": Aller(() => new PageParametres()); break;
            case "exporter-json": Tache.Lancer(() => PageJoueurs.ExporterJson(Depot)); break;
            case "exporter-csv": Tache.Lancer(() => PageJoueurs.ExporterCsv(Depot)); break;
            case "importer": Tache.Lancer(() => PageJoueurs.ImporterJson(Depot)); break;
            case "actualiser": Recharger(); break;
            case "maj-web": Tache.Lancer(() => PageJoueurs.MajWeb(Depot)); break;
            case "ocr-style": Aller(() => new PageJeu(captureImmediate: true)); break;
            case "rechercher": Aller(() => new PageRecherche(p)); break;
            case "ouvrir-joueur":
            case "comparer":
                var noms = p.Split('|', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                var cibles = noms.Select(n => Depot.Tous().FirstOrDefault(j => IdentiteJoueur.MemeNom(j.Nom, n)) ??
                                              Depot.Tous().FirstOrDefault(j => IdentiteJoueur.Normaliser(j.Nom).Contains(IdentiteJoueur.Normaliser(n), StringComparison.Ordinal)))
                                 .Where(j => j != null).Select(j => j!).ToList();
                if (cibles.Count == 0) { Notif.Erreur(L.F("Joueur introuvable : {0}", p.Replace('|', ' '))); break; }
                if (action == "ouvrir-joueur") Aller(() => new PageFicheJoueur(cibles[0].Id));
                else { PageComparer.Selection.Clear(); PageComparer.Selection.AddRange(cibles.Take(3).Select(c => c.Id)); Aller(() => new PageComparer()); }
                break;
        }
    }

    // ------------------------------------------------------------------ thème, fenêtre

    public static void BasculerTheme()
    {
        var p = Theme.Actuelle == Theme.Stade ? Theme.Clair : Theme.Stade;
        Theme.Appliquer(p, Application.Current.Resources);
        Preferences.Theme = p.Nom;
    }

    [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int val, int taille);

    /// <summary>Barre de titre Windows sombre ou claire assortie au thème (Windows 10 20H1+ / 11).</summary>
    private void AppliquerBarreTitre()
    {
        var h = new WindowInteropHelper(this).Handle;
        if (h == IntPtr.Zero) return;
        int sombre = Theme.Actuelle == Theme.Stade ? 1 : 0;
        _ = DwmSetWindowAttribute(h, 20, ref sombre, sizeof(int));
    }

    private void ChargerPosition()
    {
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        if (!File.Exists(CheminPosition)) return;
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(CheminPosition));
            var r = doc.RootElement;
            double N(string n, double d) => r.TryGetProperty(n, out var v) && v.TryGetDouble(out double x) ? x : d;
            double l = N("left", Left), t = N("top", Top), w = Math.Max(MinWidth, N("width", Width)), h = Math.Max(MinHeight, N("height", Height));
            // On ne restaure que si la fenêtre reste visible sur l'écran virtuel.
            // On ne restaure que si au moins 100 × 100 DIP de la fenêtre restent sur l'écran virtuel
            // (un moniteur débranché ne doit pas rendre la fenêtre inaccessible).
            double vg = SystemParameters.VirtualScreenLeft, vh = SystemParameters.VirtualScreenTop;
            double vd = vg + SystemParameters.VirtualScreenWidth, vb = vh + SystemParameters.VirtualScreenHeight;
            if (Math.Min(l + w, vd) - Math.Max(l, vg) >= 100 && Math.Min(t + h, vb) - Math.Max(t, vh) >= 100 && t >= vh - 10)
            {
                WindowStartupLocation = WindowStartupLocation.Manual;
                Left = l; Top = t;
            }
            Width = w; Height = h;
            if (N("state", 0) == 2) WindowState = _etatHorsReduction = WindowState.Maximized;
        }
        catch (Exception ex) when (ex is JsonException or IOException) { Journal.Erreur("Position de la fenêtre illisible.", ex); }
    }

    private void SauverPosition()
    {
        try
        {
            var r = WindowState == WindowState.Normal ? new Rect(Left, Top, Width, Height) : RestoreBounds;
            if (r.IsEmpty) return;
            File.WriteAllText(CheminPosition, JsonSerializer.Serialize(new
            {
                left = r.Left, top = r.Top, width = r.Width, height = r.Height,
                state = (WindowState == WindowState.Minimized ? _etatHorsReduction : WindowState) == WindowState.Maximized ? 2 : 0
            }));
        }
        catch (IOException ex) { Journal.Erreur("Position de la fenêtre non sauvegardée.", ex); }
    }
}

/// <summary>
/// Préférences d'interface (thème, langue, visite guidée…) dans %LOCALAPPDATA%\ScoutLink\interface.json.
/// Chaque clé est lue et écrite indépendamment : écrire le thème ne fait pas perdre la langue.
/// </summary>
public static class Preferences
{
    private static readonly string Chemin = Emplacements.Chemin("interface.json");
    private static readonly object Verrou = new();

    public static string Theme
    {
        get => Lire("theme") ?? "stade";
        set => Ecrire("theme", value);
    }

    public static string? Lire(string cle)
    {
        lock (Verrou) return Tout().TryGetValue(cle, out var v) ? v : null;
    }

    public static void Ecrire(string cle, string valeur)
    {
        lock (Verrou)
        {
            var d = Tout();
            d[cle] = valeur;
            try { Emplacements.EcrireAtomique(Chemin, JsonSerializer.Serialize(d)); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Journal.Erreur("Préférences non enregistrées.", ex); }
        }
    }

    private static Dictionary<string, string> Tout()
    {
        try
        {
            if (!File.Exists(Chemin)) return new();
            using var doc = JsonDocument.Parse(File.ReadAllText(Chemin));
            var d = new Dictionary<string, string>();
            if (doc.RootElement.ValueKind != JsonValueKind.Object) return d;
            foreach (var p in doc.RootElement.EnumerateObject())
                if (p.Value.ValueKind == JsonValueKind.String) d[p.Name] = p.Value.GetString() ?? "";
            return d;
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException) { return new(); }
    }
}
