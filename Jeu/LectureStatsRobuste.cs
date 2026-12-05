using System.Diagnostics;
using System.Drawing;

/// <summary>
/// Lecture robuste d'un écran de statistiques : l'OCR est tenté sur plusieurs variantes de l'image
/// (brute, contraste normalisé + agrandissement, binarisation d'Otsu, polarité inverse) et l'analyse
/// la plus complète et la plus cohérente est retenue. La capture brute est lue en premier : si elle
/// suffit déjà, aucune variante n'est calculée (chemin rapide).
/// </summary>
public static class LectureStatsRobuste
{
    /// <summary>Confiance au-delà de laquelle la lecture brute est jugée suffisante.</summary>
    public const int ConfianceSuffisante = 85;

    /// <summary>Fonction OCR injectable (tests) : lit une image grise et renvoie le résultat brut.</summary>
    public delegate Task<ResultatOcr> LecteurGris(ImageGrise image, CancellationToken ct);

    /// <summary>Lit l'image avec le moteur OCR Windows et renvoie la meilleure analyse.</summary>
    public static Task<AnalyseStyleJeuOcr> LireAsync(Bitmap image, string? cote, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(image);
        return LireAsync(PretraitementImage.VersGris(image), cote, (g, c) => OcrEcran.LireAsync(g, c), OcrEcran.DimensionMax,
            c => OcrEcran.LireAsync(image, c), ct);
    }

    /// <summary>Cœur de la stratégie multi-variantes (le lecteur OCR est injectable pour les tests).</summary>
    public static async Task<AnalyseStyleJeuOcr> LireAsync(ImageGrise gris, string? cote, LecteurGris lecteur, int dimensionMax,
        Func<CancellationToken, Task<ResultatOcr>>? brute = null, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(gris);
        ArgumentNullException.ThrowIfNull(lecteur);
        var chrono = Stopwatch.StartNew();

        // 1. Capture brute (couleur si disponible).
        var ocrBrut = brute != null ? await brute(ct).ConfigureAwait(false) : await lecteur(gris, ct).ConfigureAwait(false);
        var meilleure = ParseurStatsFifa.Analyser(ocrBrut, cote) with { Variante = Nom(VariantePretraitement.Brute) };
        if (Suffisante(meilleure)) return Journaliser(meilleure, chrono);

        // 2. Variantes prétraitées, lues en parallèle.
        var variantes = new[] { VariantePretraitement.Contraste, VariantePretraitement.Binaire };
        var analyses = await Task.WhenAll(variantes.Select(v => LireVarianteAsync(gris, v, cote, lecteur, dimensionMax, ct))).ConfigureAwait(false);
        meilleure = Meilleure(analyses.Prepend(meilleure));
        if (Suffisante(meilleure)) return Journaliser(meilleure, chrono);

        // 3. Dernier recours : polarité inverse (écrans mixtes, panneaux clairs sur fond sombre).
        var inverse = await LireVarianteAsync(gris, VariantePretraitement.ContrasteInverse, cote, lecteur, dimensionMax, ct).ConfigureAwait(false);
        return Journaliser(Meilleure(new[] { meilleure, inverse }), chrono);
    }

    private static async Task<AnalyseStyleJeuOcr> LireVarianteAsync(ImageGrise gris, VariantePretraitement variante, string? cote,
        LecteurGris lecteur, int dimensionMax, CancellationToken ct)
    {
        var (image, facteur) = await Task.Run(() => PretraitementImage.Preparer(gris, variante, dimensionMax), ct).ConfigureAwait(false);
        var ocr = await lecteur(image, ct).ConfigureAwait(false);
        // Coordonnées ramenées à l'échelle de la capture : les tolérances du parseur restent valables.
        return ParseurStatsFifa.Analyser(MettreAEchelle(ocr, image.Largeur > 0 ? (double)gris.Largeur / image.Largeur : 1 / facteur), cote)
            with { Variante = Nom(variante) };
    }

    /// <summary>Vrai si l'analyse est exploitable sans autre essai.</summary>
    public static bool Suffisante(AnalyseStyleJeuOcr a) => a.Ok && a.Confiance >= ConfianceSuffisante && a.Incoherences.Count == 0;

    /// <summary>Score de choix entre variantes : exploitable d'abord, puis confiance, puis nombre de statistiques lues.</summary>
    public static double Score(AnalyseStyleJeuOcr a)
    {
        ArgumentNullException.ThrowIfNull(a);
        return (a.Ok ? 1000 : 0) + a.Confiance * 5 + a.Valeurs.Count * 3 - a.Incoherences.Count * 10;
    }

    public static AnalyseStyleJeuOcr Meilleure(IEnumerable<AnalyseStyleJeuOcr> analyses) =>
        analyses.OrderByDescending(Score).First();

    /// <summary>Multiplie toutes les coordonnées d'un résultat OCR par <paramref name="echelle"/>.</summary>
    public static ResultatOcr MettreAEchelle(ResultatOcr ocr, double echelle)
    {
        ArgumentNullException.ThrowIfNull(ocr);
        if (Math.Abs(echelle - 1) < 1e-6) return ocr;
        float e = (float)echelle;
        var lignes = ocr.Lignes.Select(l => new LigneOcr(l.Texte,
            l.Mots.Select(m => new MotOcr(m.Texte, m.X * e, m.Y * e, m.Largeur * e, m.Hauteur * e)).ToList(),
            l.X * e, l.Y * e, l.Largeur * e, l.Hauteur * e)).ToList();
        return new ResultatOcr(ocr.Texte, lignes, (int)Math.Round(ocr.Largeur * echelle), (int)Math.Round(ocr.Hauteur * echelle));
    }

    public static string Nom(VariantePretraitement v) => v switch
    {
        VariantePretraitement.Brute => "brute",
        VariantePretraitement.Contraste => "contraste",
        VariantePretraitement.Binaire => "binaire (Otsu)",
        _ => "contraste inversé"
    };

    private static AnalyseStyleJeuOcr Journaliser(AnalyseStyleJeuOcr a, Stopwatch chrono)
    {
        Journal.Info($"Lecture des stats : variante {a.Variante}, confiance {a.Confiance} %, {a.Valeurs.Count} stats, {a.Incoherences.Count} incohérence(s), {chrono.ElapsedMilliseconds} ms.");
        return a;
    }
}
