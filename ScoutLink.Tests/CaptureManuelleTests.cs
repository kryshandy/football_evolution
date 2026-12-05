using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;
using Xunit.Abstractions;

namespace ScoutLink.Tests;

/// <summary>
/// Test manuel : ignoré par défaut (il ouvre une fenêtre et dépend du bureau Windows et du pack OCR).
/// Pour l'exécuter : <c>set SCOUTLINK_TESTS_MANUELS=1</c> puis
/// <c>dotnet test --filter Categorie=Manuel</c>.
/// </summary>
public sealed class FactManuelAttribute : FactAttribute
{
    public FactManuelAttribute()
    {
        if (Environment.GetEnvironmentVariable("SCOUTLINK_TESTS_MANUELS") != "1")
            Skip = "Test manuel : définir SCOUTLINK_TESTS_MANUELS=1 pour l'exécuter.";
    }
}

/// <summary>Captures réelles sur ce PC : Windows.Graphics.Capture, PrintWindow, écran, puis OCR de bout en bout.</summary>
[Trait("Categorie", "Manuel")]
public class CaptureManuelleTests
{
    private readonly ITestOutputHelper _sortie;
    public CaptureManuelleTests(ITestOutputHelper sortie) { _sortie = sortie; }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr FindWindow(string? classe, string? titre);

    /// <summary>Ouvre une vraie fenêtre (WinForms) affichant un écran de stats sombre, sur un thread STA dédié.</summary>
    private sealed class FenetreDeTest : IDisposable
    {
        private readonly Thread _thread;
        private readonly ManualResetEventSlim _prete = new();
        private System.Windows.Forms.Form? _form;
        public IntPtr Hwnd { get; private set; }

        public FenetreDeTest(Bitmap contenu)
        {
            _thread = new Thread(() =>
            {
                _form = new System.Windows.Forms.Form
                {
                    Text = "ScoutLink — test de capture", FormBorderStyle = System.Windows.Forms.FormBorderStyle.None,
                    StartPosition = System.Windows.Forms.FormStartPosition.Manual, Location = new Point(40, 40),
                    ClientSize = contenu.Size, TopMost = true, ShowInTaskbar = false
                };
                var image = new System.Windows.Forms.PictureBox { Dock = System.Windows.Forms.DockStyle.Fill, Image = contenu };
                _form.Controls.Add(image);
                _form.Shown += (_, _) => { Hwnd = _form.Handle; _prete.Set(); };
                System.Windows.Forms.Application.Run(_form);
            });
            _thread.SetApartmentState(ApartmentState.STA);
            _thread.IsBackground = true;
            _thread.Start();
            if (!_prete.Wait(10_000)) throw new TimeoutException("La fenêtre de test ne s'est pas affichée.");
            Thread.Sleep(400); // laisse le compositeur dessiner la fenêtre
        }

        public void Dispose()
        {
            try { _form?.Invoke(() => _form.Close()); } catch (InvalidOperationException) { }
            _thread.Join(5000);
            _prete.Dispose();
        }
    }

    [FactManuel]
    public void WindowsGraphicsCaptureCaptureUneVraieFenetre()
    {
        Assert.True(CaptureGraphique.Disponible, "Windows.Graphics.Capture indisponible sur ce PC.");
        using var contenu = LectureStatsTests.EcranSombre(960, 540);
        using var fenetre = new FenetreDeTest(contenu);

        var chrono = Stopwatch.StartNew();
        using var image = CaptureGraphique.Capturer(fenetre.Hwnd);
        _sortie.WriteLine($"WGC : {image.Width}×{image.Height} en {chrono.ElapsedMilliseconds} ms");

        Assert.False(CaptureFenetre.EstUniforme(image));
        Assert.InRange(image.Width, 900, 1500);   // tolérance DPI
        Assert.InRange(image.Height, 500, 900);
        var fond = image.GetPixel(5, 5);           // fond sombre (18, 22, 30) de l'écran dessiné
        Assert.InRange(fond.R + fond.G + fond.B, 40, 110);

        // Même fenêtre par la chaîne automatique : WGC doit être choisi en premier.
        var (auto, methode) = CaptureFenetre.Capturer(fenetre.Hwnd, MethodeCapture.Automatique);
        using (auto) _sortie.WriteLine($"Automatique → {methode} ({auto.Width}×{auto.Height})");
        Assert.Equal(MethodeCapture.WindowsGraphicsCapture, methode);

        var (pw, m2) = CaptureFenetre.Capturer(fenetre.Hwnd, MethodeCapture.PrintWindow);
        using (pw) _sortie.WriteLine($"PrintWindow → {m2} ({pw.Width}×{pw.Height})");
    }

    [FactManuel]
    public void WindowsGraphicsCaptureCaptureLaBarreDesTaches()
    {
        IntPtr barre = FindWindow("Shell_TrayWnd", null);
        Assert.NotEqual(IntPtr.Zero, barre);
        using var image = CaptureGraphique.Capturer(barre);
        _sortie.WriteLine($"Barre des tâches (Explorateur) : {image.Width}×{image.Height}");
        Assert.True(image.Width > 100 && image.Height > 10);
    }

    [FactManuel]
    public async Task LectureCompleteDUneFenetreCapturee()
    {
        Assert.True(OcrEcran.Disponible, "Aucun moteur OCR Windows installé.");
        using var contenu = LectureStatsTests.EcranSombre(1280, 720);
        using var fenetre = new FenetreDeTest(contenu);
        var (image, methode) = CaptureFenetre.Capturer(fenetre.Hwnd, MethodeCapture.Automatique);
        using (image)
        {
            var chrono = Stopwatch.StartNew();
            var analyse = await LectureStatsRobuste.LireAsync(image, "droite");
            _sortie.WriteLine($"{methode} + OCR : variante {analyse.Variante}, confiance {analyse.Confiance} %, {chrono.ElapsedMilliseconds} ms");
            _sortie.WriteLine("Stats : " + string.Join(", ", analyse.Stats.Select(kv => kv.Key + "=" + kv.Value)));
            foreach (var i in analyse.Incoherences) _sortie.WriteLine("Incohérence : " + i);
            Assert.True(analyse.Ok);
            Assert.Equal(55, analyse.Stats["possession"]);
            Assert.Equal(12, analyse.Stats["tirs"]);
        }
    }

    [FactManuel]
    public async Task LectureRobusteDUnEcran1080pEstRapide()
    {
        Assert.True(OcrEcran.Disponible, "Aucun moteur OCR Windows installé.");
        using var ecran = LectureStatsTests.EcranSombre(1920, 1080);
        // Préchauffage (JIT, moteur OCR, pool de threads) : on mesure ensuite le régime normal.
        await LectureStatsRobuste.LireAsync(ecran, "gauche");
        var gris = PretraitementImage.VersGris(ecran);
        foreach (var v in Enum.GetValues<VariantePretraitement>()) PretraitementImage.Preparer(gris, v, OcrEcran.DimensionMax);

        var chrono = Stopwatch.StartNew();
        gris = PretraitementImage.VersGris(ecran);
        _sortie.WriteLine($"Gris 1080p : {chrono.ElapsedMilliseconds} ms");
        foreach (var v in new[] { VariantePretraitement.Contraste, VariantePretraitement.Binaire })
        {
            chrono.Restart();
            var (img, f) = PretraitementImage.Preparer(gris, v, OcrEcran.DimensionMax);
            long prep = chrono.ElapsedMilliseconds;
            chrono.Restart();
            var ocr = await OcrEcran.LireAsync(img);
            _sortie.WriteLine($"{v} → {img.Largeur}×{img.Hauteur} (×{f:0.##}) : prétraitement {prep} ms, OCR {chrono.ElapsedMilliseconds} ms, {ocr.Lignes.Count} lignes");
        }

        chrono.Restart();
        var analyse = await LectureStatsRobuste.LireAsync(ecran, "gauche");
        long ms = chrono.ElapsedMilliseconds;
        _sortie.WriteLine($"Lecture robuste (chemin normal) : {ms} ms, variante {analyse.Variante}, confiance {analyse.Confiance} %");
        Assert.Equal(45, analyse.Stats["possession"]);

        // Pire cas : la lecture brute ne donne rien, toutes les variantes sont essayées.
        chrono.Restart();
        var pire = await LectureStatsRobuste.LireAsync(gris, "gauche", (g, ct) => OcrEcran.LireAsync(g, ct), OcrEcran.DimensionMax,
            _ => Task.FromResult(new ResultatOcr("", Array.Empty<LigneOcr>(), 1920, 1080)));
        long pireMs = chrono.ElapsedMilliseconds;
        _sortie.WriteLine($"Lecture robuste (pire cas, variantes) : {pireMs} ms, variante {pire.Variante}, confiance {pire.Confiance} %");
        _sortie.WriteLine("Stats : " + string.Join(", ", pire.Stats.Select(kv => kv.Key + "=" + kv.Value)));
        Assert.True(ms < 1500, $"Lecture trop lente : {ms} ms");
        Assert.True(pireMs < 1500, $"Lecture (variantes) trop lente : {pireMs} ms");
    }

    [FactManuel]
    public async Task DiagnosticVariantes()
    {
        using var ecran = LectureStatsTests.EcranSombre(1920, 1080);
        var gris = PretraitementImage.VersGris(ecran);
        string dossier = Environment.GetEnvironmentVariable("SCOUTLINK_DIAG") ?? Path.GetTempPath();
        foreach (var v in Enum.GetValues<VariantePretraitement>())
        {
            var (img, _) = PretraitementImage.Preparer(gris, v, OcrEcran.DimensionMax);
            using var b = PretraitementImage.VersBitmap(img);
            b.Save(Path.Combine(dossier, v + ".png"));
            var o1 = await OcrEcran.LireAsync(img);
            var o2 = await OcrEcran.LireAsync(b);
            _sortie.WriteLine($"{v}: gris {o1.Lignes.Count} lignes, bitmap {o2.Lignes.Count} lignes");
        }
    }
}