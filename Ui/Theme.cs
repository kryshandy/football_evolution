using System.Windows;
using System.Windows.Media;

namespace ScoutLink.Ui;

/// <summary>
/// Palettes de couleurs (jetons de design) définies en C#. Les styles du thème y font référence
/// par DynamicResource : changer de palette met à jour toute l'interface à chaud.
/// Contrastes vérifiés : texte secondaire ≥ 4.5:1 sur Surface, bordures fortes ≥ 3:1.
/// </summary>
public static class Theme
{
    public sealed record Palette(
        string Nom, string Fond, string Fond2, string Surface, string Surface2, string Survol, string Bordure, string BordureForte,
        string Texte, string Texte2, string Accent, string AccentTexte, string Danger, string Attention, string Info,
        string Serie1, string Serie2, string Serie3);

    public static readonly Palette Stade = new("stade",
        "#0B1117", "#0F161D", "#151D26", "#1B2530", "#223040", "#263241", "#4A5B6E",
        "#E9EFF5", "#A3B3C3", "#22C55E", "#04140C", "#F87171", "#FBBF24", "#60A5FA",
        "#22C55E", "#60A5FA", "#F59E0B");

    public static readonly Palette Clair = new("clair",
        "#F3F5F8", "#FFFFFF", "#FFFFFF", "#F1F4F7", "#E8EDF2", "#DCE3EA", "#8695A5",
        "#0F1A24", "#4A5867", "#15803D", "#FFFFFF", "#B91C1C", "#B45309", "#1D4ED8",
        "#15803D", "#1D4ED8", "#B45309");

    public static Palette Actuelle { get; private set; } = Stade;
    public static event Action? Change;

    public static Color C(string hex) => (Color)ColorConverter.ConvertFromString(hex);

    private static SolidColorBrush Pinceau(string hex, byte? alpha = null)
    {
        var c = C(hex);
        if (alpha is byte a) c.A = a;
        var b = new SolidColorBrush(c);
        b.Freeze();
        return b;
    }

    public static void Appliquer(Palette p, ResourceDictionary r)
    {
        Actuelle = p;
        r["Fond"] = Pinceau(p.Fond);
        r["Fond2"] = Pinceau(p.Fond2);
        r["Surface"] = Pinceau(p.Surface);
        r["Surface2"] = Pinceau(p.Surface2);
        r["Survol"] = Pinceau(p.Survol);
        r["Bordure"] = Pinceau(p.Bordure);
        r["BordureForte"] = Pinceau(p.BordureForte);
        r["Texte"] = Pinceau(p.Texte);
        r["Texte2"] = Pinceau(p.Texte2);
        r["Accent"] = Pinceau(p.Accent);
        r["AccentTexte"] = Pinceau(p.AccentTexte);
        r["AccentDoux"] = Pinceau(p.Accent, 0x26);
        r["Danger"] = Pinceau(p.Danger);
        r["DangerDoux"] = Pinceau(p.Danger, 0x26);
        r["Attention"] = Pinceau(p.Attention);
        r["AttentionDoux"] = Pinceau(p.Attention, 0x26);
        r["Info"] = Pinceau(p.Info);
        r["InfoDoux"] = Pinceau(p.Info, 0x26);
        r["Serie1"] = Pinceau(p.Serie1);
        r["Serie2"] = Pinceau(p.Serie2);
        r["Serie3"] = Pinceau(p.Serie3);
        r["Voile"] = Pinceau("#000000", 0x8C);
        Change?.Invoke();
    }

    /// <summary>Pinceau courant (pour les graphiques dessinés en OnRender).</summary>
    public static Brush B(string cle) => Application.Current?.TryFindResource(cle) as Brush ?? Brushes.Magenta;

    /// <summary>Couleur associée à un indice 0-100 (forme, score).</summary>
    public static string CleNiveau(int v) => v >= 70 ? "Accent" : v >= 45 ? "Info" : v >= 30 ? "Attention" : "Danger";

    public static readonly FontFamily Police = new("Segoe UI Variable Text, Segoe UI");
    public static readonly FontFamily PoliceTitre = new("Segoe UI Variable Display, Segoe UI Semibold, Segoe UI");
    public static readonly FontFamily Icones = new("Segoe Fluent Icons, Segoe MDL2 Assets");

    // Échelle typographique (ratio ≈ 1.2) et espacements (base 4).
    public const double TailleXs = 11.5, TailleSm = 12.5, TailleMd = 14, TailleLg = 16, TailleXl = 20, Taille2Xl = 26, Taille3Xl = 34;
}
