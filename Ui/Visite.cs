using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Formes = System.Windows.Shapes;

namespace ScoutLink.Ui;

/// <summary>Une étape de la visite guidée.</summary>
/// <param name="Chapitre">Regroupement affiché dans l'aide (« Observatoire mondial », « Mode jeu »…).</param>
/// <param name="Titre">Titre de la bulle.</param>
/// <param name="Texte">Explication (2 à 4 phrases).</param>
/// <param name="TypePage">Nom du type de la page à afficher (ex. « PageAccueil »), ou null pour rester sur la page courante.</param>
/// <param name="Page">Fabrique de la page à ouvrir si elle n'est pas déjà affichée.</param>
/// <param name="Cible">Repère de l'élément à mettre en lumière (<see cref="Visite.Repere{T}"/>), ou null pour une bulle centrée.</param>
/// <param name="Raccourci">Raccourci clavier à mettre en avant (facultatif).</param>
/// <param name="Condition">L'étape n'est montrée que si cette condition est vraie (ex. base mondiale importée).</param>
public sealed record EtapeVisite(
    string Chapitre, string Titre, string Texte,
    string? TypePage = null, Func<PageBase>? Page = null,
    string? Cible = null, string? Raccourci = null, Func<bool>? Condition = null);

/// <summary>
/// Visite guidée : voile sombre percé autour de l'élément expliqué, bulle positionnée à côté,
/// navigation automatique entre les pages, clavier (→/Entrée suivant, ← précédent, Échap quitter),
/// annonce aux lecteurs d'écran. Les éléments sont repérés par une propriété attachée (<see cref="Repere{T}"/>).
/// </summary>
public static class Visite
{
    public static readonly DependencyProperty CleProperty =
        DependencyProperty.RegisterAttached("Cle", typeof(string), typeof(Visite), new PropertyMetadata(null));

    /// <summary>Marque un élément pour que la visite puisse le mettre en lumière.</summary>
    public static T Repere<T>(this T e, string cle) where T : FrameworkElement { e.SetValue(CleProperty, cle); return e; }
    public static string? LireCle(DependencyObject d) => d.GetValue(CleProperty) as string;

    /// <summary>Couche plein écran fournie par la fenêtre principale.</summary>
    internal static Grid? Couche { get; set; }

    /// <summary>Étapes de la visite (définies dans <see cref="VisiteEtapes"/>).</summary>
    public static Func<IReadOnlyList<EtapeVisite>> Etapes { get; set; } = VisiteEtapes.Liste;

    public static bool Active { get; private set; }

    /// <summary>Version de la visite : l'incrémenter la remontre une fois aux utilisateurs existants.</summary>
    public const string VersionVisite = "2.1";

    public static bool DejaVue => Preferences.Lire("visite") == VersionVisite;

    private static List<EtapeVisite> _etapes = new();
    private static int _index;
    private static int _jeton;
    private static FrameworkElement? _cible;

    /// <summary>Chapitres et index de leur première étape (pour l'aide).</summary>
    public static IReadOnlyList<(string Chapitre, int Index, int Nombre)> Chapitres()
    {
        var etapes = EtapesVisibles();
        return etapes.Select((e, i) => (e.Chapitre, i)).GroupBy(x => x.Chapitre)
            .Select(g => (g.Key, g.First().i, g.Count())).ToList();
    }

    private static List<EtapeVisite> EtapesVisibles()
    {
        var r = new List<EtapeVisite>();
        foreach (var e in Etapes())
        {
            bool ok;
            try { ok = e.Condition?.Invoke() ?? true; }
            catch (Exception ex) when (ex is not OutOfMemoryException) { ok = false; }
            if (ok) r.Add(e);
        }
        return r;
    }

    public static void Demarrer(int depart = 0)
    {
        if (Couche == null) return;
        _etapes = EtapesVisibles();
        if (_etapes.Count == 0) return;
        Active = true;
        Couche.Visibility = Visibility.Visible;
        Couche.Focusable = true;
        Couche.PreviewKeyDown -= Touches;
        Couche.PreviewKeyDown += Touches;
        Couche.SizeChanged -= Redessiner;
        Couche.SizeChanged += Redessiner;
        Aller(Math.Clamp(depart, 0, _etapes.Count - 1));
    }

    /// <summary>Démarre la visite à partir d'un chapitre.</summary>
    public static void DemarrerChapitre(string chapitre)
    {
        var c = Chapitres().FirstOrDefault(x => x.Chapitre == chapitre);
        Demarrer(c.Chapitre == null ? 0 : c.Index);
    }

    public static void Terminer()
    {
        if (!Active) return;
        Active = false;
        _jeton++;
        _cible = null;
        Preferences.Ecrire("visite", VersionVisite);
        if (Couche != null)
        {
            Couche.Children.Clear();
            Couche.Visibility = Visibility.Collapsed;
            Couche.PreviewKeyDown -= Touches;
            Couche.SizeChanged -= Redessiner;
        }
    }

    private static void Touches(object sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Escape: Terminer(); e.Handled = true; break;
            case Key.Right or Key.PageDown: Suivant(); e.Handled = true; break;
            case Key.Left or Key.PageUp: Precedent(); e.Handled = true; break;
        }
    }

    private static void Suivant() { if (_index >= _etapes.Count - 1) Terminer(); else Aller(_index + 1); }
    private static void Precedent() { if (_index > 0) Aller(_index - 1); }

    private static async void Aller(int index)
    {
        _index = index;
        int jeton = ++_jeton;
        var etape = _etapes[index];
        var shell = FenetrePrincipale.Instance;
        try
        {
            if (shell != null && etape.Page != null && shell.PageCourante?.GetType().Name != etape.TypePage)
                shell.Aller(etape.Page);

            _cible = null;
            Afficher(etape, null); // bulle immédiate (centrée) pendant le chargement de la page
            if (etape.Cible != null)
            {
                // La page se charge de façon asynchrone : on attend que le repère apparaisse (2,5 s au plus).
                for (int i = 0; i < 25 && _cible == null; i++)
                {
                    await Task.Delay(100);
                    if (jeton != _jeton) return;
                    _cible = Trouver((DependencyObject?)FenetrePrincipale.Instance ?? Application.Current.MainWindow, etape.Cible);
                }
                if (_cible == null) Journal.Info("Visite guidée : repère introuvable « " + etape.Cible + " ».");
                if (_cible != null)
                {
                    _cible.BringIntoView();
                    await Couche!.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.Background);
                    if (jeton != _jeton) return;
                }
            }
            Afficher(etape, _cible);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            Journal.Erreur("Visite guidée", ex);
            Terminer();
        }
    }

    private static void Redessiner(object? sender, SizeChangedEventArgs e)
    {
        if (!Active || _index >= _etapes.Count) return;
        try { Afficher(_etapes[_index], _cible); }
        catch (Exception ex) when (ex is not OutOfMemoryException) { Journal.Erreur("Visite guidée (redimensionnement)", ex); Terminer(); }
    }

    /// <summary>Cherche un élément visible portant ce repère dans l'arbre visuel.</summary>
    public static FrameworkElement? Trouver(DependencyObject? racine, string cle)
    {
        if (racine == null) return null;
        if (racine is FrameworkElement fe && LireCle(fe) == cle && fe.IsVisible && fe.ActualWidth > 0) return fe;
        int n = VisualTreeHelper.GetChildrenCount(racine);
        for (int i = 0; i < n; i++)
        {
            var r = Trouver(VisualTreeHelper.GetChild(racine, i), cle);
            if (r != null) return r;
        }
        return null;
    }

    private static void Afficher(EtapeVisite etape, FrameworkElement? cible)
    {
        if (Couche == null) return;
        double w = Couche.ActualWidth, h = Couche.ActualHeight;
        if (w <= 0 || h <= 0) return;

        Rect? zone = null;
        if (cible != null && cible.IsVisible)
        {
            try
            {
                // La couche est une sœur de la page (pas un ancêtre) : TransformToVisual passe par l'ancêtre commun.
                var r = cible.TransformToVisual(Couche).TransformBounds(new Rect(0, 0, cible.ActualWidth, cible.ActualHeight));
                r.Inflate(6, 6);
                r.Intersect(new Rect(0, 0, w, h));
                if (!r.IsEmpty && r.Width > 4 && r.Height > 4) zone = r;
            }
            catch (InvalidOperationException) { /* élément détaché pendant la navigation */ }
        }

        // La bulle est construite avant d'effacer la couche : une erreur laisse l'étape précédente intacte.
        var bulle = Bulle(etape);
        Couche.Children.Clear();
        // Fond transparent : bloque les clics sur l'application pendant la visite.
        Couche.Background = Brushes.Transparent;

        Geometry voile = new RectangleGeometry(new Rect(0, 0, w, h));
        if (zone is Rect z)
            voile = new CombinedGeometry(GeometryCombineMode.Exclude, voile, new RectangleGeometry(z, 10, 10));
        var masque = new Formes.Path { Data = voile, IsHitTestVisible = false };
        masque.SetResourceReference(Formes.Shape.FillProperty, "Voile");
        Couche.Children.Add(masque);

        if (zone is Rect zz)
        {
            var cadre = new Border
            {
                Width = zz.Width, Height = zz.Height, CornerRadius = new CornerRadius(10), BorderThickness = new Thickness(2),
                HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(zz.Left, zz.Top, 0, 0), IsHitTestVisible = false
            };
            cadre.SetResourceReference(Border.BorderBrushProperty, "Accent");
            Couche.Children.Add(cadre);
        }

        bulle.Measure(new Size(420, double.PositiveInfinity));
        var taille = bulle.DesiredSize;
        var pos = Placer(zone, taille, w, h);
        bulle.HorizontalAlignment = HorizontalAlignment.Left;
        bulle.VerticalAlignment = VerticalAlignment.Top;
        bulle.Margin = new Thickness(pos.X, pos.Y, 0, 0);
        Couche.Children.Add(bulle);
        Anim.Apparition(bulle);
        Couche.Dispatcher.BeginInvoke(() => Keyboard.Focus(bulle.Tag as IInputElement ?? Couche), DispatcherPriority.Input);
    }

    /// <summary>Place la bulle à droite, en dessous, au-dessus ou à gauche de la zone, toujours dans la fenêtre.</summary>
    public static Point Placer(Rect? zone, Size bulle, double largeur, double hauteur, double marge = 16)
    {
        double bw = bulle.Width, bh = bulle.Height;
        double X(double x) => Math.Clamp(x, marge, Math.Max(marge, largeur - bw - marge));
        double Y(double y) => Math.Clamp(y, marge, Math.Max(marge, hauteur - bh - marge));
        if (zone is not Rect z) return new Point(X((largeur - bw) / 2), Y((hauteur - bh) / 2));
        if (z.Right + marge + bw <= largeur - marge) return new Point(z.Right + marge, Y(z.Top));
        if (z.Bottom + marge + bh <= hauteur - marge) return new Point(X(z.Left), z.Bottom + marge);
        if (z.Top - marge - bh >= marge) return new Point(X(z.Left), z.Top - marge - bh);
        if (z.Left - marge - bw >= marge) return new Point(z.Left - marge - bw, Y(z.Top));
        return new Point(X(largeur - bw - marge), Y(hauteur - bh - marge));
    }

    private static Border Bulle(EtapeVisite etape)
    {
        int n = _etapes.Count;
        bool derniere = _index == n - 1;
        var progression = new ProgressBar { Minimum = 0, Maximum = n, Value = _index + 1, Height = 4, Margin = new Thickness(0, 0, 0, 14) };
        progression.SetResourceReference(Control.ForegroundProperty, "Accent");
        progression.SetResourceReference(Control.BackgroundProperty, "Surface2");
        progression.BorderThickness = new Thickness(0);

        var texte = U.T(L.T(etape.Texte), Theme.TailleMd, null, "Texte2");
        texte.TextWrapping = TextWrapping.Wrap;
        texte.LineHeight = 20;

        var entete = U.T(L.F("{0} · étape {1} sur {2}", L.T(etape.Chapitre), _index + 1, n).ToUpperInvariant(), 10.5, FontWeights.SemiBold, "Accent");
        var titre = U.Titre(L.T(etape.Titre), Theme.TailleXl);
        titre.TextWrapping = TextWrapping.Wrap;

        var suivant = U.Bouton(derniere ? L.T("Terminer") : L.T("Suivant"), Suivant, "BoutonPrimaire");
        suivant.IsDefault = true;
        var precedent = U.Bouton(L.T("Précédent"), Precedent);
        precedent.IsEnabled = _index > 0;
        var passer = U.Bouton(L.T("Quitter la visite"), Terminer, "BoutonFantome");
        var pied = U.Grille("Auto,*,Auto,Auto", 0, passer, new Border(), precedent.Marge(0, 0, 8, 0), suivant);
        pied.Margin = new Thickness(0, 18, 0, 0);

        var pile = U.Pile(0, progression, entete.Marge(0, 0, 0, 6), titre.Marge(0, 0, 0, 10), texte);
        if (!string.IsNullOrEmpty(etape.Raccourci))
            pile.Children.Add(U.Ligne(8, U.Icone(Ic.Clavier, 14, "Texte2"), U.Pastille(etape.Raccourci, "Info")).Marge(0, 12, 0, 0));
        pile.Children.Add(pied);
        pile.Children.Add(U.T(L.T("Astuce : flèches ← → pour naviguer, Échap pour quitter, F1 pour l'aide."), Theme.TailleXs, null, "Texte2").Marge(0, 12, 0, 0));

        var carte = U.Carte(pile, 22);
        carte.Width = 400;
        carte.Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 32, ShadowDepth = 6, Opacity = 0.5 };
        carte.Tag = suivant;
        AutomationProperties.SetName(carte, L.T(etape.Titre));
        AutomationProperties.SetHelpText(carte, L.T(etape.Texte));
        AutomationProperties.SetLiveSetting(carte, AutomationLiveSetting.Assertive);
        return carte;
    }
}
