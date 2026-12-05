using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace ScoutLink.Ui;

/// <summary>Glyphes Segoe Fluent Icons utilisés dans l'application.</summary>
public static class Ic
{
    public const string Accueil = "", Monde = "", Liste = "", Personne = "", Groupe = "",
        Comparer = "", Manette = "", Reglages = "", Recherche = "", Ajouter = "",
        Telecharger = "", Dossier = "", Etoile = "", EtoilePleine = "", Supprimer = "",
        Retour = "", Actualiser = "", Camera = "", Image = "", Micro = "", Info = "",
        Alerte = "", Lien = "", Exporter = "", Importer = "", Fermer = "", Valider = "",
        Hausse = "", Baisse = "", Lune = "", Soleil = "", Clavier = "", Graphique = "",
        Trophee = "", Web = "", Zone = "", Notes = "";
}

/// <summary>Fabrique de contrôles : toute l'interface est construite en C#.</summary>
public static class U
{
    public static T Couleur<T>(this T e, string cle) where T : FrameworkElement
    {
        if (e is TextBlock tb) tb.SetResourceReference(TextBlock.ForegroundProperty, cle);
        else if (e is Control c) c.SetResourceReference(Control.ForegroundProperty, cle);
        return e;
    }

    public static T Fond<T>(this T e, string cle) where T : FrameworkElement
    {
        switch (e)
        {
            case Border b: b.SetResourceReference(Border.BackgroundProperty, cle); break;
            case Panel p: p.SetResourceReference(Panel.BackgroundProperty, cle); break;
            case Control c: c.SetResourceReference(Control.BackgroundProperty, cle); break;
        }
        return e;
    }

    public static T Marge<T>(this T e, double g, double h, double d, double b) where T : FrameworkElement { e.Margin = new Thickness(g, h, d, b); return e; }
    public static T Marge<T>(this T e, double v) where T : FrameworkElement { e.Margin = new Thickness(v); return e; }
    public static T Bulle<T>(this T e, string texte) where T : FrameworkElement { e.ToolTip = texte; return e; }
    public static T Col<T>(this T e, int c, int span = 1) where T : UIElement { Grid.SetColumn(e, c); if (span > 1) Grid.SetColumnSpan(e, span); return e; }
    public static T Lig<T>(this T e, int l, int span = 1) where T : UIElement { Grid.SetRow(e, l); if (span > 1) Grid.SetRowSpan(e, span); return e; }
    public static T Gauche<T>(this T e) where T : FrameworkElement { e.HorizontalAlignment = HorizontalAlignment.Left; return e; }
    public static T Droite<T>(this T e) where T : FrameworkElement { e.HorizontalAlignment = HorizontalAlignment.Right; return e; }
    public static T Centre<T>(this T e) where T : FrameworkElement { e.HorizontalAlignment = HorizontalAlignment.Center; e.VerticalAlignment = VerticalAlignment.Center; return e; }
    public static T Largeur<T>(this T e, double l) where T : FrameworkElement { e.Width = l; return e; }
    public static T Nom<T>(this T e, string nomAccessible) where T : FrameworkElement { AutomationPropertiesHelper(e, nomAccessible); return e; }

    private static void AutomationPropertiesHelper(DependencyObject e, string nom) =>
        System.Windows.Automation.AutomationProperties.SetName(e, nom);

    public static TextBlock T(string texte, double taille = Theme.TailleMd, FontWeight? poids = null, string couleur = "Texte")
    {
        var t = new TextBlock { Text = texte, FontSize = taille, FontWeight = poids ?? FontWeights.Normal, TextWrapping = TextWrapping.Wrap, TextTrimming = TextTrimming.CharacterEllipsis };
        return t.Couleur(couleur);
    }

    public static TextBlock Titre(string texte, double taille = Theme.Taille2Xl) =>
        new TextBlock { Text = texte, FontSize = taille, FontWeight = FontWeights.SemiBold, FontFamily = Theme.PoliceTitre, TextTrimming = TextTrimming.CharacterEllipsis }.Couleur("Texte");

    public static TextBlock Sous(string texte) => T(texte, Theme.TailleSm, null, "Texte2");

    /// <summary>Petit titre de section en capitales.</summary>
    public static TextBlock Section(string texte) =>
        new TextBlock { Text = texte.ToUpper(CultureInfo.CurrentCulture), FontSize = Theme.TailleXs, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 10) }.Couleur("Texte2");

    public static TextBlock Nombre(string texte, double taille = Theme.Taille3Xl, string couleur = "Texte") =>
        new TextBlock { Text = texte, FontSize = taille, FontWeight = FontWeights.SemiBold, FontFamily = Theme.PoliceTitre }.Couleur(couleur);

    public static TextBlock Icone(string glyphe, double taille = 16, string couleur = "Texte") =>
        new TextBlock { Text = glyphe, FontFamily = Theme.Icones, FontSize = taille, VerticalAlignment = VerticalAlignment.Center }.Couleur(couleur);

    public static Border Carte(UIElement contenu, double padding = 20)
    {
        var b = new Border { CornerRadius = new CornerRadius(14), BorderThickness = new Thickness(1), Padding = new Thickness(padding), Child = contenu };
        b.SetResourceReference(Border.BackgroundProperty, "Surface");
        b.SetResourceReference(Border.BorderBrushProperty, "Bordure");
        return b;
    }

    public static StackPanel Pile(double espace, params UIElement?[] enfants)
    {
        var p = new StackPanel();
        bool premier = true;
        foreach (var e in enfants)
        {
            if (e == null) continue;
            if (!premier && e is FrameworkElement fe && fe.Margin == default) fe.Margin = new Thickness(0, espace, 0, 0);
            p.Children.Add(e);
            premier = false;
        }
        return p;
    }

    public static StackPanel Ligne(double espace, params UIElement?[] enfants)
    {
        var p = new StackPanel { Orientation = Orientation.Horizontal };
        bool premier = true;
        foreach (var e in enfants)
        {
            if (e == null) continue;
            if (e is FrameworkElement fe) { fe.VerticalAlignment = VerticalAlignment.Center; if (!premier && fe.Margin == default) fe.Margin = new Thickness(espace, 0, 0, 0); }
            p.Children.Add(e);
            premier = false;
        }
        return p;
    }

    public static WrapPanel Flux(double espace, params UIElement?[] enfants)
    {
        var p = new WrapPanel();
        foreach (var e in enfants)
        {
            if (e == null) continue;
            if (e is FrameworkElement fe && fe.Margin == default) fe.Margin = new Thickness(0, 0, espace, espace);
            p.Children.Add(e);
        }
        return p;
    }

    /// <summary>Grille : colonnes au format "*,2*,Auto,240".</summary>
    public static Grid Grille(string colonnes, double espace = 0, params UIElement[] enfants)
    {
        var g = new Grid();
        string[] defs = colonnes.Split(',');
        for (int i = 0; i < defs.Length; i++)
        {
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = Longueur(defs[i]) });
            if (espace > 0 && i < defs.Length - 1) g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(espace) });
        }
        for (int i = 0; i < enfants.Length; i++)
        {
            Grid.SetColumn(enfants[i], espace > 0 ? i * 2 : i);
            g.Children.Add(enfants[i]);
        }
        return g;
    }

    public static GridLength Longueur(string s)
    {
        s = s.Trim();
        if (s == "Auto") return GridLength.Auto;
        if (s.EndsWith('*')) return new GridLength(s.Length == 1 ? 1 : double.Parse(s[..^1], CultureInfo.InvariantCulture), GridUnitType.Star);
        return new GridLength(double.Parse(s, CultureInfo.InvariantCulture));
    }

    public static Button Bouton(string texte, Action? clic = null, string style = "", string? icone = null)
    {
        var b = new Button();
        if (style.Length > 0) b.SetResourceReference(FrameworkElement.StyleProperty, style);
        b.Content = icone == null ? texte : Ligne(8, Icone(icone, 14, style == "BoutonPrimaire" ? "AccentTexte" : style == "BoutonDanger" ? "Danger" : "Texte"), new TextBlock { Text = texte });
        if (icone != null && b.Content is StackPanel sp && sp.Children[0] is TextBlock ic)
            ic.SetBinding(TextBlock.ForegroundProperty, new System.Windows.Data.Binding("Foreground") { Source = b });
        if (clic != null) b.Click += (_, _) => clic();
        System.Windows.Automation.AutomationProperties.SetName(b, texte);
        return b;
    }

    /// <summary>Bouton avec gestion d'état occupé pour les actions asynchrones (anti double-clic).</summary>
    public static Button BoutonAsync(string texte, Func<Task> action, string style = "", string? icone = null)
    {
        var b = Bouton(texte, null, style, icone);
        b.Click += async (_, _) =>
        {
            if (!b.IsEnabled) return;
            b.IsEnabled = false;
            try { await action(); }
            catch (Exception ex) { Notif.Erreur(ex.Message); Journal.Erreur("Action « " + texte + " »", ex); }
            finally { b.IsEnabled = true; }
        };
        return b;
    }

    public static Button BoutonIcone(string glyphe, string infobulle, Action clic, string couleur = "Texte2")
    {
        var b = new Button { Content = Icone(glyphe, 15, couleur), Padding = new Thickness(8), ToolTip = infobulle };
        b.SetResourceReference(FrameworkElement.StyleProperty, "BoutonFantome");
        b.Click += (_, _) => clic();
        System.Windows.Automation.AutomationProperties.SetName(b, infobulle);
        return b;
    }

    public static TextBox Champ(string indice = "", string valeur = "", double largeur = double.NaN)
    {
        var t = new TextBox { Tag = indice, Text = valeur, Width = largeur };
        System.Windows.Automation.AutomationProperties.SetName(t, indice);
        return t;
    }

    public static TextBox ChampNombre(int valeur, int min, int max, double largeur = 90)
    {
        var t = Champ("", valeur.ToString(CultureInfo.InvariantCulture), largeur);
        t.PreviewTextInput += (_, e) => e.Handled = !e.Text.All(char.IsDigit);
        t.LostFocus += (_, _) => t.Text = Math.Clamp(Entier(t.Text, min), min, max).ToString(CultureInfo.InvariantCulture);
        return t;
    }

    public static int Entier(string? s, int defaut = 0) =>
        int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out int n) ? n : defaut;

    /// <summary>Libellé au-dessus d'un contrôle.</summary>
    public static StackPanel Etiquette(string libelle, FrameworkElement controle)
    {
        System.Windows.Automation.AutomationProperties.SetName(controle, libelle);
        return new StackPanel { Children = { new TextBlock { Text = libelle, FontSize = Theme.TailleSm, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 5) }.Couleur("Texte2"), controle } };
    }

    public sealed record Choix(string Valeur, string Libelle) { public override string ToString() => Libelle; }

    public static ComboBox Liste(IEnumerable<Choix> options, string? selection = null, Action<string>? change = null, double largeur = 180)
    {
        var c = new ComboBox { Width = largeur };
        foreach (var o in options) c.Items.Add(o);
        c.SelectedItem = c.Items.Cast<Choix>().FirstOrDefault(o => o.Valeur == selection) ?? (c.Items.Count > 0 ? c.Items[0] : null);
        if (change != null) c.SelectionChanged += (_, _) => { if (c.SelectedItem is Choix o) change(o.Valeur); };
        return c;
    }

    public static string Valeur(this ComboBox c) => (c.SelectedItem as Choix)?.Valeur ?? "";

    public static CheckBox Interrupteur(string texte, bool valeur, Action<bool>? change = null)
    {
        var c = new CheckBox { Content = texte, IsChecked = valeur };
        if (change != null) { c.Checked += (_, _) => change(true); c.Unchecked += (_, _) => change(false); }
        return c;
    }

    /// <summary>Pastille colorée (badge) : la couleur ne porte jamais seule l'information.</summary>
    public static Border Pastille(string texte, string cle = "Accent", string? icone = null)
    {
        var b = new Border { CornerRadius = new CornerRadius(999), Padding = new Thickness(9, 3, 10, 3), VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Left };
        b.SetResourceReference(Border.BackgroundProperty, cle + "Doux");
        var t = new TextBlock { Text = texte, FontSize = Theme.TailleSm, FontWeight = FontWeights.SemiBold }.Couleur(cle);
        b.Child = icone == null ? t : Ligne(5, Icone(icone, 11, cle), t);
        return b;
    }

    public static Border Separateur(double marge = 14)
    {
        var b = new Border { Height = 1, Margin = new Thickness(0, marge, 0, marge) };
        b.SetResourceReference(Border.BackgroundProperty, "Bordure");
        return b;
    }

    /// <summary>Avatar rond : initiales + photo https chargée en arrière-plan.</summary>
    public static Grid Avatar(string nom, string? photo, double taille)
    {
        var g = new Grid { Width = taille, Height = taille };
        var fond = new Border { CornerRadius = new CornerRadius(taille / 2), BorderThickness = new Thickness(2) };
        fond.SetResourceReference(Border.BackgroundProperty, "Surface2");
        fond.SetResourceReference(Border.BorderBrushProperty, "Bordure");
        g.Children.Add(fond);
        string ini = string.Concat(nom.Split(' ', StringSplitOptions.RemoveEmptyEntries).Take(2).Select(m => char.ToUpper(m[0], CultureInfo.CurrentCulture)));
        g.Children.Add(new TextBlock { Text = ini, FontSize = taille * 0.36, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }.Couleur("Accent"));
        if (!string.IsNullOrWhiteSpace(photo) && Uri.TryCreate(photo, UriKind.Absolute, out var u) && u.Scheme == Uri.UriSchemeHttps)
        {
            try
            {
                var img = new BitmapImage();
                img.BeginInit();
                img.UriSource = u;
                img.DecodePixelWidth = (int)(taille * 2);
                img.CacheOption = BitmapCacheOption.OnLoad;
                img.EndInit();
                var ellipse = new System.Windows.Shapes.Ellipse
                {
                    Fill = new ImageBrush(img) { Stretch = Stretch.UniformToFill, AlignmentY = AlignmentY.Top },
                    Margin = new Thickness(2)
                };
                img.DownloadFailed += (_, _) => ellipse.Visibility = Visibility.Collapsed;
                g.Children.Add(ellipse);
            }
            catch (Exception ex) when (ex is NotSupportedException or IOException) { /* initiales conservées */ }
        }
        return g;
    }

    public static ScrollViewer Defilant(UIElement contenu) =>
        new() { Content = contenu, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false };

    /// <summary>État vide explicite avec action.</summary>
    public static Border Vide(string glyphe, string titre, string message, params UIElement[] actions) =>
        Carte(Pile(10,
            Icone(glyphe, 36, "Texte2").Centre(),
            Titre(titre, Theme.TailleXl).Centre(),
            T(message, Theme.TailleMd, null, "Texte2").Centre(),
            actions.Length > 0 ? Ligne(10, actions).Centre() : null), 36);

    public static RadioButton Segment(string texte, string groupe, bool coche, Action choisi)
    {
        var r = new RadioButton { Content = texte, GroupName = groupe, IsChecked = coche };
        r.SetResourceReference(FrameworkElement.StyleProperty, "Segment");
        r.Checked += (_, _) => choisi();
        return r;
    }

    public static Border Segments(params RadioButton[] boutons)
    {
        var b = new Border { CornerRadius = new CornerRadius(9), Padding = new Thickness(3), HorizontalAlignment = HorizontalAlignment.Left, Child = Ligne(2, boutons) };
        b.SetResourceReference(Border.BackgroundProperty, "Surface2");
        return b;
    }

    public static void Lien(TextBlock t, Action action)
    {
        t.Cursor = Cursors.Hand;
        t.MouseLeftButtonUp += (_, _) => action();
        t.MouseEnter += (_, _) => t.TextDecorations = TextDecorations.Underline;
        t.MouseLeave += (_, _) => t.TextDecorations = null;
    }

    public static string Euros(long v) => v switch
    {
        <= 0 => "—",
        >= 1_000_000 => (v / 1_000_000.0).ToString(v >= 10_000_000 ? "0" : "0.#", CultureInfo.GetCultureInfo("fr-FR")) + " M€",
        >= 1_000 => (v / 1_000.0).ToString("0", CultureInfo.GetCultureInfo("fr-FR")) + " k€",
        _ => v.ToString(CultureInfo.GetCultureInfo("fr-FR")) + " €"
    };

    public static string Signe(double v) => (v > 0 ? "+" : "") + v.ToString("0", CultureInfo.GetCultureInfo("fr-FR")) + " %";

    public static void OuvrirUrl(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var u) || u.Scheme != Uri.UriSchemeHttps) return;
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(u.AbsoluteUri) { UseShellExecute = true }); }
        catch (Exception ex) { Journal.Erreur("Ouverture d'URL", ex); }
    }
}
