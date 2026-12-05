using System.Drawing;
using System.Drawing.Text;

namespace ScoutLink.Tests;

/// <summary>Prétraitement OCR, corrections des confusions, cohérence des stats, choix de variante et détection d'image noire.</summary>
public class LectureStatsTests
{
    // ------------------------------------------------------------------ outils

    /// <summary>Faux écran OCR : libellé au centre, valeurs à gauche et à droite.</summary>
    internal static ResultatOcr Ecran(params (string Label, string Gauche, string Droite)[] stats)
    {
        var lignes = new List<LigneOcr>();
        for (int i = 0; i < stats.Length; i++)
        {
            var s = stats[i];
            float y = 100 + i * 60;
            var mots = new List<MotOcr> { new(s.Label, 400, y, 200, 22), new(s.Gauche, 140, y, 60, 22), new(s.Droite, 820, y, 60, 22) };
            lignes.Add(new LigneOcr(s.Label + " " + s.Gauche + " " + s.Droite, mots, 140, y, 740, 22));
        }
        return new ResultatOcr(string.Join("\n", lignes.Select(l => l.Texte)), lignes, 1000, 1000);
    }

    private static readonly (string, string, string)[] MatchCoherent =
    {
        ("Possession", "45", "55"),
        ("Tirs", "8", "12"),
        ("Tirs cadres", "3", "6"),
        ("Passes", "420", "540"),
        ("Passes réussies", "340", "475"),
        ("Duels gagnés", "40", "60"),
        ("Tacles", "12", "15"),
        ("Fautes", "11", "8"),
        ("Corners", "3", "5"),
        ("Buts", "1", "2"),
        ("Buts attendus (xG)", "0.9", "1.8")
    };

    /// <summary>Écran de stats sombre (texte clair sur fond sombre, comme dans les jeux), dessiné en mémoire.</summary>
    internal static Bitmap EcranSombre(int largeur = 1920, int hauteur = 1080, params (string Label, string Gauche, string Droite)[] stats)
    {
        if (stats.Length == 0) stats = new[] { ("Possession", "45%", "55%"), ("Tirs", "8", "12"), ("Tirs cadrés", "3", "6"), ("Passes", "420", "540"), ("Précision des passes", "81%", "88%"), ("Tacles", "12", "15"), ("Fautes", "11", "8"), ("Corners", "3", "5") };
        var b = new Bitmap(largeur, hauteur);
        using var g = Graphics.FromImage(b);
        g.Clear(Color.FromArgb(18, 22, 30));
        g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
        using var police = new Font("Segoe UI", hauteur / 40f, FontStyle.Bold, GraphicsUnit.Pixel);
        using var texte = new SolidBrush(Color.FromArgb(235, 238, 245));
        using var panneau = new SolidBrush(Color.FromArgb(30, 36, 48));
        var centre = new StringFormat { Alignment = StringAlignment.Center };
        float pas = hauteur / 14f, y0 = hauteur / 8f;
        for (int i = 0; i < stats.Length; i++)
        {
            float y = y0 + i * pas;
            g.FillRectangle(panneau, largeur * 0.1f, y - pas * 0.15f, largeur * 0.8f, pas * 0.8f);
            g.DrawString(stats[i].Gauche, police, texte, largeur * 0.2f, y, centre);
            g.DrawString(stats[i].Label, police, texte, largeur * 0.5f, y, centre);
            g.DrawString(stats[i].Droite, police, texte, largeur * 0.8f, y, centre);
        }
        return b;
    }

    // ------------------------------------------------------------------ prétraitement

    [Fact]
    public void OtsuSepareDeuxPopulations()
    {
        var img = new ImageGrise(100, 100);
        var hasard = new Random(42);
        for (int i = 0; i < img.Pixels.Length; i++)
            img.Pixels[i] = (byte)Math.Clamp((i % 100 < 30 ? 200 : 40) + hasard.Next(-15, 16), 0, 255);

        int seuil = PretraitementImage.SeuilOtsu(img);
        Assert.InRange(seuil, 56, 184);

        PretraitementImage.Binariser(img, seuil);
        Assert.All(img.Pixels, p => Assert.True(p is 0 or 255));
        Assert.Equal(3000, img.Pixels.Count(p => p == 255));
    }

    [Fact]
    public void OtsuHistogrammeBimodalParfaitPrendLeMilieu()
    {
        var h = new int[256];
        h[50] = 500; h[200] = 500;
        Assert.InRange(PretraitementImage.SeuilOtsu(h), 50, 199);
        Assert.Equal(128, PretraitementImage.SeuilOtsu(new int[256])); // image vide : valeur neutre
    }

    [Fact]
    public void ThemeSombreEstInverseAutomatiquement()
    {
        // Texte clair (220) sur fond sombre (25).
        var img = new ImageGrise(200, 100);
        Array.Fill(img.Pixels, (byte)25);
        for (int y = 40; y < 60; y++) for (int x = 20; x < 180; x++) img[x, y] = 220;
        Assert.True(PretraitementImage.EstFondSombre(img));

        var (contraste, facteur) = PretraitementImage.Preparer(img, VariantePretraitement.Contraste, 10000);
        Assert.False(PretraitementImage.EstFondSombre(contraste));
        Assert.Equal(3, facteur); // petite image : agrandissement plafonné à ×3
        Assert.Equal(600, contraste.Largeur);
        Assert.True(contraste[300, 150] < 60, "le texte doit devenir foncé");
        Assert.True(contraste[10, 10] > 200, "le fond doit devenir clair");

        // La variante « inverse » garde la polarité d'origine (texte clair).
        var (inverse, _) = PretraitementImage.Preparer(img, VariantePretraitement.ContrasteInverse, 10000);
        Assert.True(PretraitementImage.EstFondSombre(inverse));
    }

    [Fact]
    public void TexteMinoritaireSurvitALaNormalisation()
    {
        // Fond (18), panneaux (37) et texte clair (237) sur 0,5 % des pixels seulement, comme un écran de jeu.
        var img = new ImageGrise(400, 400);
        for (int y = 0; y < 400; y++)
            for (int x = 0; x < 400; x++)
                img[x, y] = (byte)(y % 40 < 20 ? 37 : 18);
        for (int x = 100; x < 200; x++) for (int y = 5; y < 13; y++) img[x, y] = 237; // 800 px = 0,5 %
        var (c, f) = PretraitementImage.Preparer(img, VariantePretraitement.Contraste, 10000);
        int tx = (int)(150 * f), ty = (int)(9 * f), px = (int)(300 * f);
        Assert.True(c[px, ty] - c[tx, ty] > 150, "le texte doit rester bien distinct du panneau");

        var (b, _) = PretraitementImage.Preparer(img, VariantePretraitement.Binaire, 10000);
        Assert.Equal(0, (int)b[tx, ty]);
        Assert.Equal(255, (int)b[px, ty]);
    }

    [Fact]
    public void ThemeClairNEstPasInverse()
    {
        var img = new ImageGrise(200, 100);
        Array.Fill(img.Pixels, (byte)235);
        for (int y = 40; y < 60; y++) for (int x = 20; x < 180; x++) img[x, y] = 30;
        Assert.False(PretraitementImage.EstFondSombre(img));
        var (bin, _) = PretraitementImage.Preparer(img, VariantePretraitement.Binaire, 10000);
        Assert.All(bin.Pixels, p => Assert.True(p is 0 or 255));
        Assert.Equal(255, (int)bin[5, 5]);
        Assert.Equal(0, (int)bin[bin.Largeur / 2, bin.Hauteur / 2]);
    }

    [Fact]
    public void BinaireSurEcranSombreDonneTexteNoirSurBlanc()
    {
        using var ecran = EcranSombre(960, 540);
        var (bin, facteur) = PretraitementImage.Preparer(ecran, VariantePretraitement.Binaire, 10000);
        Assert.Equal(3, facteur);
        int blancs = bin.Pixels.Count(p => p == 255);
        Assert.True(blancs > bin.Pixels.Length * 0.6, "le fond doit être blanc après inversion");
        Assert.True(blancs < bin.Pixels.Length, "le texte doit rester visible");
    }

    [Theory]
    [InlineData(1920, 1080, 10000, 2.0)]
    [InlineData(3840, 2160, 10000, 1.0)]
    [InlineData(640, 360, 10000, 3.0)]
    [InlineData(4000, 1000, 10000, 2.16)]
    [InlineData(4000, 1000, 6000, 1.5)]
    public void FacteurAgrandissementRespecteLesLimites(int l, int h, int max, double attendu)
    {
        double f = PretraitementImage.FacteurAgrandissement(l, h, max);
        Assert.Equal(attendu, f, 2);
        Assert.True(l * f <= max + 0.5 && h * f <= max + 0.5);
    }

    [Fact]
    public void RedimensionnementEtNormalisation()
    {
        var img = new ImageGrise(10, 10);
        for (int i = 0; i < 100; i++) img.Pixels[i] = (byte)(100 + i % 50); // contraste faible : 100–149
        PretraitementImage.NormaliserContraste(img);
        Assert.True(img.Pixels.Min() <= 5 && img.Pixels.Max() >= 250);

        var grande = PretraitementImage.Redimensionner(img, 2);
        Assert.Equal(20, grande.Largeur);
        Assert.Equal(20, grande.Hauteur);
    }

    [Fact]
    public void PixelsIsolesSontSupprimes()
    {
        var img = new ImageGrise(9, 9);
        Array.Fill(img.Pixels, (byte)255);
        img[4, 4] = 0;                       // pixel isolé
        for (int x = 1; x < 8; x++) img[x, 7] = 0; // trait horizontal (à conserver)
        PretraitementImage.SupprimerPixelsIsoles(img);
        Assert.Equal(255, (int)img[4, 4]);
        Assert.Equal(0, (int)img[4, 7]);
    }

    [Fact]
    public void ConversionGrisEtRetour()
    {
        using var b = new Bitmap(4, 2);
        b.SetPixel(0, 0, Color.White);
        b.SetPixel(1, 0, Color.Black);
        b.SetPixel(2, 0, Color.FromArgb(255, 0, 0));
        var g = PretraitementImage.VersGris(b);
        Assert.Equal(255, (int)g[0, 0]);
        Assert.Equal(0, (int)g[1, 0]);
        Assert.InRange(g[2, 0], 70, 85); // rouge pur ≈ 30 % de luminance
        using var retour = PretraitementImage.VersBitmap(g);
        Assert.Equal(255, (int)retour.GetPixel(0, 0).R);
    }

    // ------------------------------------------------------------------ corrections OCR

    [Theory]
    [InlineData("O", 0)]
    [InlineData("5O", 50)]
    [InlineData("4S", 45)]
    [InlineData("l2", 12)]
    [InlineData("B0%", 80)]
    [InlineData("lO", 10)]
    [InlineData("55°/o", 55)]
    [InlineData("1·8", 1.8)]
    public void ConfusionsOcrSontCorrigeesDansLesNombres(string mot, double attendu)
    {
        Assert.True(CoherenceStats.EssayerLireNombre(mot, out double v, out bool corrige));
        Assert.Equal(attendu, v, 3);
        Assert.True(corrige);
    }

    [Theory]
    [InlineData("45", 45)]
    [InlineData("0,9", 0.9)]
    [InlineData("1.8", 1.8)]
    [InlineData("55%", 55)]
    [InlineData("(12)", 12)]
    public void NombresCorrectsNeSontPasMarquesCorriges(string mot, double attendu)
    {
        Assert.True(CoherenceStats.EssayerLireNombre(mot, out double v, out bool corrige));
        Assert.Equal(attendu, v, 3);
        Assert.False(corrige);
    }

    [Theory]
    [InlineData("Tirs")]
    [InlineData("Possession")]
    [InlineData("xG")]
    [InlineData("SOBO")]      // trop long sans chiffre : pas une zone numérique
    [InlineData("12km")]
    [InlineData("%")]
    [InlineData("")]
    public void LibellesNeSontJamaisTransformesEnNombres(string mot)
    {
        Assert.False(CoherenceStats.EssayerLireNombre(mot, out _, out _));
    }

    [Fact]
    public void ParseurCorrigeLesConfusionsEtLesSignale()
    {
        var analyse = ParseurStatsFifa.Analyser(Ecran(("Possession", "4S", "5S"), ("Tirs", "l2", "8"), ("Passes", "4O0", "5l0")), "gauche");
        Assert.Equal(45, analyse.Stats["possession"]);
        Assert.Equal(12, analyse.Stats["tirs"]);
        Assert.Equal(400, analyse.Stats["passes"]);
        Assert.Equal(510, analyse.Valeurs["passes"].Droite);
        Assert.Contains(analyse.Corrections, c => c.Contains("4S", StringComparison.Ordinal));
        Assert.Empty(analyse.Incoherences);
    }

    // ------------------------------------------------------------------ cohérence et confiance

    [Fact]
    public void MatchCoherentSansIncoherenceEtConfianceHaute()
    {
        var a = ParseurStatsFifa.Analyser(Ecran(MatchCoherent), "droite");
        Assert.True(a.Ok);
        Assert.Empty(a.Incoherences);
        Assert.True(a.Confiance >= 85, $"confiance {a.Confiance}");
        Assert.Equal(2, a.Valeurs["buts"].Droite);
    }

    [Fact]
    public void PossessionIncoherenteEstSignalee()
    {
        var stats = MatchCoherent.ToArray();
        stats[0] = ("Possession", "45", "65");
        var a = ParseurStatsFifa.Analyser(Ecran(stats), "droite");
        Assert.Contains(a.Incoherences, i => i.Contains("Possession incohérente", StringComparison.Ordinal));

        var reference = ParseurStatsFifa.Analyser(Ecran(MatchCoherent), "droite");
        Assert.True(a.Confiance <= reference.Confiance - IncoherenceStat.Majeure);
    }

    [Fact]
    public void PossessionManquanteEstDeduite()
    {
        var a = ParseurStatsFifa.AnalyserValeurs(new Dictionary<string, ValeursStat> { ["possession"] = new(38, null), ["tirs"] = new(5, 9), ["passes"] = new(300, 500) }, "droite");
        Assert.Equal(62, a.Stats["possession"]);
        Assert.Contains(a.Corrections, c => c.Contains("déduite", StringComparison.Ordinal));
        Assert.Empty(a.Incoherences);
    }

    [Fact]
    public void InclusionsImpossiblesSontSignalees()
    {
        var a = ParseurStatsFifa.AnalyserValeurs(new Dictionary<string, ValeursStat>
        {
            ["possession"] = new(50, 50),
            ["tirs"] = new(5, 9),
            ["tirsCadres"] = new(7, 4),         // 7 cadrés > 5 tirs à gauche
            ["passes"] = new(300, 500),
            ["passesReussies"] = new(350, 450), // 350 réussies > 300 passes à gauche
            ["buts"] = new(1, 6)                // 6 buts pour 4 tirs cadrés à droite (tolérance d'un but)
        }, "gauche");

        Assert.Contains(a.Incoherences, i => i.StartsWith("Tirs cadrés (7)", StringComparison.Ordinal));
        Assert.Contains(a.Incoherences, i => i.StartsWith("Passes réussies (350)", StringComparison.Ordinal));
        Assert.Contains(a.Incoherences, i => i.StartsWith("Buts (6)", StringComparison.Ordinal));
        Assert.Contains(a.Avertissements, x => x.Contains("incohérence", StringComparison.Ordinal));
    }

    [Fact]
    public void ValeursImprobablesSontEcarteesEtXgCorrige()
    {
        var a = ParseurStatsFifa.AnalyserValeurs(new Dictionary<string, ValeursStat>
        {
            ["possession"] = new(52, 48),
            ["precisionPasses"] = new(812, 85), // « 81.2 » sans séparateur : hors bornes
            ["tirs"] = new(10, 7),
            ["xg"] = new(18, 0.7)                // « 1,8 » lu « 18 »
        }, "gauche");

        Assert.False(a.Stats.ContainsKey("precisionPasses"));
        Assert.Contains(a.Incoherences, i => i.Contains("improbable", StringComparison.Ordinal));
        Assert.Equal(1.8, a.Stats["xg"], 3);
        Assert.Contains(a.Corrections, c => c.Contains("xG", StringComparison.Ordinal));
    }

    [Fact]
    public void ConfianceCombineCouvertureIncoherencesEtCorrections()
    {
        Assert.Equal(100, CoherenceStats.Confiance(7, Array.Empty<IncoherenceStat>(), 0, true));
        Assert.Equal(80, CoherenceStats.Confiance(7, new[] { new IncoherenceStat("x", "m", IncoherenceStat.Majeure) }, 0, true));
        Assert.Equal(90, CoherenceStats.Confiance(7, Array.Empty<IncoherenceStat>(), 20, true)); // corrections plafonnées à −10
        Assert.Equal(40, CoherenceStats.Confiance(7, Array.Empty<IncoherenceStat>(), 0, false)); // lecture inexploitable
        Assert.Equal(0, CoherenceStats.Confiance(1, new[] { new IncoherenceStat("x", "m", 20), new IncoherenceStat("y", "m", 20) }, 0, true));
    }

    [Fact]
    public void CorrectionManuelleRecalculeSansAvertissementOcr()
    {
        var ocr = ParseurStatsFifa.Analyser(Ecran(MatchCoherent), "droite");
        var valeurs = ocr.Valeurs.ToDictionary(kv => kv.Key, kv => kv.Value);
        valeurs["possession"] = new ValeursStat(30, 70);
        var corrigee = ParseurStatsFifa.AnalyserValeurs(valeurs, "droite");
        Assert.Equal(70, corrigee.Indicateurs.Possession);
        Assert.DoesNotContain(corrigee.Avertissements, a => a.Contains("Aucun texte", StringComparison.Ordinal));
    }

    // ------------------------------------------------------------------ stratégie multi-variantes

    [Fact]
    public async Task VarianteLaPlusCompleteEstRetenue()
    {
        var vide = new ResultatOcr("", Array.Empty<LigneOcr>(), 1000, 1000);
        var bon = Ecran(MatchCoherent);
        int appels = 0;
        var gris = new ImageGrise(500, 500);
        // L'OCR « brut » ne lit rien ; les variantes prétraitées (agrandies) lisent l'écran complet.
        var a = await LectureStatsRobuste.LireAsync(gris, "droite", (img, _) =>
        {
            Interlocked.Increment(ref appels);
            return Task.FromResult(img.Largeur == 500 ? vide : LectureStatsRobuste.MettreAEchelle(bon, img.Largeur / 1000.0));
        }, 10000);

        Assert.True(a.Ok);
        Assert.NotEqual("brute", a.Variante);
        Assert.Equal(55, a.Stats["possession"]);
        Assert.Equal(3, appels); // brute + contraste + binaire, pas besoin de l'inverse
    }

    [Fact]
    public async Task LectureBruteSuffisanteEvitLesVariantes()
    {
        int appels = 0;
        var a = await LectureStatsRobuste.LireAsync(new ImageGrise(1000, 1000), "droite", (_, _) =>
        {
            Interlocked.Increment(ref appels);
            return Task.FromResult(Ecran(MatchCoherent));
        }, 10000);
        Assert.Equal("brute", a.Variante);
        Assert.Equal(1, appels);
    }

    [Fact]
    public void MiseAEchelleDesCoordonneesOcr()
    {
        var o = LectureStatsRobuste.MettreAEchelle(Ecran(("Tirs", "1", "2")), 0.5);
        Assert.Equal(500, o.Largeur);
        Assert.Equal(70, o.Lignes[0].Mots[1].X);
    }

    // ------------------------------------------------------------------ capture

    [Fact]
    public void ImageNoireOuUniformeEstDetectee()
    {
        using var noire = new Bitmap(320, 200);
        using (var g = Graphics.FromImage(noire)) g.Clear(Color.Black);
        Assert.True(CaptureFenetre.EstUniforme(noire));

        using var grise = new Bitmap(320, 200);
        using (var g = Graphics.FromImage(grise)) g.Clear(Color.FromArgb(128, 128, 128));
        Assert.True(CaptureFenetre.EstUniforme(grise));
        Assert.False(CaptureFenetre.EstPresqueNoire(grise));

        using var ecran = EcranSombre(640, 360);
        Assert.False(CaptureFenetre.EstUniforme(ecran));
        Assert.False(CaptureFenetre.EstPresqueNoire(ecran));
    }

    [Fact]
    public void OrdreAutomatiqueEtCodesDeMethode()
    {
        Assert.Equal(new[] { MethodeCapture.WindowsGraphicsCapture, MethodeCapture.PrintWindow, MethodeCapture.Ecran }, CaptureFenetre.OrdreAutomatique(true));
        Assert.Equal(new[] { MethodeCapture.PrintWindow, MethodeCapture.Ecran }, CaptureFenetre.OrdreAutomatique(false));
        Assert.Equal(MethodeCapture.WindowsGraphicsCapture, CaptureFenetre.DepuisCode("WGC"));
        Assert.Equal(MethodeCapture.Automatique, CaptureFenetre.DepuisCode("inconnue"));
        Assert.Equal(MethodeCapture.Automatique, CaptureFenetre.DepuisCode(null));
        foreach (var (code, m, _) in CaptureFenetre.Methodes) Assert.Equal(code, CaptureFenetre.Code(m));
    }

    [Fact]
    public void FenetreInvalideEstRefusee()
    {
        Assert.Throws<InvalidOperationException>(() => CaptureFenetre.Capturer(IntPtr.Zero, MethodeCapture.Automatique));
    }
}
