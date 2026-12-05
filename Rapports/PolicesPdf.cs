using PdfSharp.Fonts;
using ScoutLink.Ui;

namespace ScoutLink.Rapports;

/// <summary>
/// Résolveur de polices pour PDFsharp : lit Segoe UI (ou Arial à défaut) dans le dossier des polices de Windows.
/// Aucun fichier de police n'est embarqué dans le dépôt ; les polices utilisées sont incorporées au PDF
/// (sous-ensemble des glyphes), ce qui garantit l'affichage des accents français partout.
/// </summary>
public sealed class PolicesPdf : IFontResolver
{
    public const string Famille = "ScoutLinkSans";
    private static readonly object Verrou = new();
    private static bool _installe;

    /// <summary>Installe le résolveur (une seule fois par processus).</summary>
    public static void Installer()
    {
        lock (Verrou)
        {
            if (_installe) return;
            GlobalFontSettings.FontResolver = new PolicesPdf();
            _installe = true;
        }
    }

    private static readonly string Dossier = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Fonts");

    // (normal, gras, italique, gras italique) pour chaque famille candidate, par ordre de préférence.
    private static readonly string[][] Candidates =
    {
        new[] { "segoeui.ttf", "segoeuib.ttf", "segoeuii.ttf", "segoeuiz.ttf" },
        new[] { "arial.ttf", "arialbd.ttf", "ariali.ttf", "arialbi.ttf" },
        new[] { "calibri.ttf", "calibrib.ttf", "calibrii.ttf", "calibriz.ttf" },
        new[] { "tahoma.ttf", "tahomabd.ttf", "tahoma.ttf", "tahomabd.ttf" }
    };

    private static string? Fichier(int variante)
    {
        foreach (var c in Candidates)
        {
            string chemin = Path.Combine(Dossier, c[variante]);
            if (File.Exists(chemin)) return chemin;
        }
        // Variante absente : on retombe sur la police normale de la première famille disponible.
        foreach (var c in Candidates)
        {
            string chemin = Path.Combine(Dossier, c[0]);
            if (File.Exists(chemin)) return chemin;
        }
        return null;
    }

    public FontResolverInfo? ResolveTypeface(string familyName, bool bold, bool italic)
    {
        int variante = (bold ? 1 : 0) + (italic ? 2 : 0);
        return new FontResolverInfo(Famille + "#" + variante);
    }

    public byte[]? GetFont(string faceName)
    {
        int variante = int.Parse(faceName[(faceName.IndexOf('#', StringComparison.Ordinal) + 1)..], System.Globalization.CultureInfo.InvariantCulture);
        string? chemin = Fichier(variante);
        if (chemin == null)
            throw new FileNotFoundException(L.F("Aucune police compatible (Segoe UI, Arial, Calibri, Tahoma) dans le dossier des polices de Windows : {0}", Dossier));
        return File.ReadAllBytes(chemin);
    }
}
