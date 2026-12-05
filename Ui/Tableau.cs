using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace ScoutLink.Ui;

/// <summary>Colonne de tableau : largeur ("*", "2*", "80"), alignement, clé de tri optionnelle.</summary>
public sealed record Colonne(string Titre, string Largeur, bool Droite = false, string? Tri = null);

/// <summary>
/// Tableau dense construit en C# : en-têtes cliquables (tri), lignes riches (avatars, pastilles,
/// mini-graphiques), survol, sélection et activation au clavier (Entrée) ou à la souris.
/// Conçu pour des pages de 25 à 100 lignes (la pagination est faite côté base de données).
/// </summary>
public sealed class Tableau : Border
{
    private readonly IReadOnlyList<Colonne> _colonnes;
    private readonly ListBox _liste = new();
    private readonly Grid _entete;
    private string? _triActif;
    private bool _triDescendant = true;

    public event Action<string, bool>? TriDemande;

    public Tableau(IReadOnlyList<Colonne> colonnes, string? triActif = null, double hauteurMax = double.PositiveInfinity)
    {
        _colonnes = colonnes;
        _triActif = triActif;
        _entete = Rangee(colonnes.Select(Entete).ToArray());
        _entete.Margin = new Thickness(10, 0, 10, 0);
        var trait = U.Separateur(0);
        _liste.MaxHeight = hauteurMax;
        ScrollViewer.SetHorizontalScrollBarVisibility(_liste, ScrollBarVisibility.Disabled);
        _liste.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        if (double.IsPositiveInfinity(hauteurMax)) ScrollViewer.SetVerticalScrollBarVisibility(_liste, ScrollBarVisibility.Disabled);
        _liste.PreviewMouseWheel += (_, e) =>
        {
            // Laisse la page défiler quand le tableau n'a pas sa propre barre de défilement.
            if (!double.IsPositiveInfinity(hauteurMax)) return;
            e.Handled = true;
            _liste.RaiseEvent(new MouseWheelEventArgs(e.MouseDevice, e.Timestamp, e.Delta) { RoutedEvent = UIElement.MouseWheelEvent, Source = _liste });
        };
        Child = U.Pile(0, _entete, trait, _liste);
    }

    private UIElement Entete(Colonne c, int i)
    {
        var t = U.T(c.Titre.ToUpperInvariant(), Theme.TailleXs, FontWeights.SemiBold, c.Tri != null && c.Tri == _triActif ? "Accent" : "Texte2");
        t.TextWrapping = TextWrapping.NoWrap;
        t.TextAlignment = c.Droite ? TextAlignment.Right : TextAlignment.Left;
        t.Padding = new Thickness(0, 8, 0, 8);
        if (c.Tri != null)
        {
            if (c.Tri == _triActif) t.Text += _triDescendant ? "  ▼" : "  ▲";
            t.Cursor = Cursors.Hand;
            t.ToolTip = L.F("Trier par {0}", c.Titre.ToLowerInvariant());
            t.MouseLeftButtonUp += (_, _) =>
            {
                _triDescendant = c.Tri == _triActif ? !_triDescendant : true;
                _triActif = c.Tri;
                TriDemande?.Invoke(c.Tri, _triDescendant);
            };
        }
        return t;
    }

    private Grid Rangee(UIElement[] cellules)
    {
        var g = new Grid();
        for (int i = 0; i < _colonnes.Count; i++)
        {
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = U.Longueur(_colonnes[i].Largeur) });
            if (i >= cellules.Length) continue;
            var c = cellules[i];
            Grid.SetColumn(c, i);
            if (c is FrameworkElement fe)
            {
                fe.VerticalAlignment = VerticalAlignment.Center;
                if (_colonnes[i].Droite) fe.HorizontalAlignment = HorizontalAlignment.Right;
                fe.Margin = new Thickness(fe.Margin.Left, fe.Margin.Top, fe.Margin.Right + 10, fe.Margin.Bottom);
            }
            g.Children.Add(c);
        }
        return g;
    }

    public void Vider() => _liste.Items.Clear();

    public void Ajouter(Action? activation, params UIElement[] cellules)
    {
        var item = new ListBoxItem { Content = Rangee(cellules), Cursor = activation != null ? Cursors.Hand : Cursors.Arrow, MinHeight = 44 };
        if (activation != null)
        {
            item.MouseLeftButtonUp += (_, e) => { if (e.OriginalSource is not System.Windows.Controls.Primitives.ButtonBase) activation(); };
            item.KeyDown += (_, e) => { if (e.Key == Key.Enter) activation(); };
        }
        _liste.Items.Add(item);
    }

    public int Nombre => _liste.Items.Count;

    /// <summary>Cellule texte simple, alignée.</summary>
    public static TextBlock Txt(string s, string couleur = "Texte", bool gras = false)
    {
        var t = U.T(s, Theme.TailleMd, gras ? FontWeights.SemiBold : FontWeights.Normal, couleur);
        t.TextWrapping = TextWrapping.NoWrap;
        return t;
    }

    /// <summary>Cellule à deux lignes (nom + détail).</summary>
    public static StackPanel DeuxLignes(string haut, string bas)
    {
        var a = Txt(haut, "Texte", true);
        var b = U.T(bas, Theme.TailleSm, null, "Texte2");
        b.TextWrapping = TextWrapping.NoWrap;
        return new StackPanel { Children = { a, b } };
    }
}
