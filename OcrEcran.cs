using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using Windows.Globalization;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;
using System.Runtime.InteropServices.WindowsRuntime;
using ScoutLink.Ui;

/// <summary>Mot reconnu par OCR, avec sa position approximative dans l'image.</summary>
public sealed record MotOcr(string Texte, float X, float Y, float Largeur, float Hauteur)
{
    public float CentreX => X + Largeur / 2;
    public float CentreY => Y + Hauteur / 2;
}

/// <summary>Ligne OCR reconstituée.</summary>
public sealed record LigneOcr(
    string Texte,
    IReadOnlyList<MotOcr> Mots,
    float X,
    float Y,
    float Largeur,
    float Hauteur)
{
    public float CentreY => Y + Hauteur / 2;
}

/// <summary>Résultat OCR brut, indépendant de Windows pour rester testable.</summary>
public sealed record ResultatOcr(string Texte, IReadOnlyList<LigneOcr> Lignes, int Largeur, int Hauteur);

/// <summary>
/// Capture d'écran et OCR local via le moteur Windows.Media.Ocr.
/// Le moteur et ses langues sont fournis par Windows (données pré-entraînées) :
/// ScoutLink n'entraîne aucun modèle et ne crée aucun jeu de données synthétique.
/// </summary>
public static class OcrEcran
{
    public static bool Disponible
    {
        get
        {
            try { return OcrEngine.AvailableRecognizerLanguages.Count > 0; }
            catch { return false; }
        }
    }

    public static IReadOnlyList<string> Langues
    {
        get
        {
            try
            {
                return OcrEngine.AvailableRecognizerLanguages
                    .Select(l => l.LanguageTag)
                    .OrderBy(x => x, StringComparer.OrdinalIgnoreCase)
                    .ToList();
            }
            catch { return Array.Empty<string>(); }
        }
    }

    /// <summary>Capture l'écran principal (ou une zone) puis lit le texte.</summary>
    public static async Task<ResultatOcr> CapturerEtLireAsync(Rectangle? zone = null, CancellationToken ct = default)
    {
        using var image = Capturer(zone);
        return await LireAsync(image, ct).ConfigureAwait(false);
    }

    /// <summary>Capture une zone de l'écran principal.</summary>
    public static Bitmap Capturer(Rectangle? zone = null)
    {
        Rectangle ecran = System.Windows.Forms.Screen.PrimaryScreen?.Bounds
            ?? new Rectangle(0, 0, 1920, 1080);
        Rectangle r = zone ?? ecran;

        // On reste dans les limites de l'écran pour éviter une exception GDI.
        r.Intersect(ecran);
        if (r.Width < 40 || r.Height < 40)
            throw new ArgumentException(L.T("La zone de capture est trop petite."));

        var image = new Bitmap(r.Width, r.Height, PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(image);
        g.CopyFromScreen(r.Location, Point.Empty, r.Size, CopyPixelOperation.SourceCopy);
        return image;
    }

    /// <summary>Capture l'écran principal dans une zone, avec délai optionnel.</summary>
    public static async Task<(ResultatOcr Ocr, string ImageBase64)> CapturerEtLireAvecImageAsync(
        Rectangle? zone = null, int delaiSecondes = 0, CancellationToken ct = default)
    {
        if (delaiSecondes > 0) await Task.Delay(TimeSpan.FromSeconds(delaiSecondes), ct).ConfigureAwait(false);
        using var image = Capturer(zone);
        string b64;
        using (var ms = new MemoryStream())
        {
            image.Save(ms, ImageFormat.Png);
            b64 = Convert.ToBase64String(ms.ToArray());
        }
        var ocr = await LireAsync(image, ct).ConfigureAwait(false);
        return (ocr, b64);
    }

    public static Rectangle? ZoneConfiguree()
    {
        if (Config.OcrZoneLargeur < 40 || Config.OcrZoneHauteur < 40) return null;
        return new Rectangle(Config.OcrZoneX, Config.OcrZoneY, Config.OcrZoneLargeur, Config.OcrZoneHauteur);
    }

    /// <summary>Lit une image bitmap avec le moteur OCR Windows.</summary>
    public static async Task<ResultatOcr> LireAsync(Bitmap image, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(image);

        var moteur = CreerMoteur();
        if (moteur == null)
            throw new InvalidOperationException(
                L.T("Aucun moteur OCR Windows n'est installé. Ajoutez une langue d'OCR dans les paramètres Windows (Langue et région)."));

        using var redimensionnee = LimiterTaille(image, (int)OcrEngine.MaxImageDimension);
        using var software = VersSoftwareBitmap(redimensionnee);
        return await ReconnaitreAsync(moteur, software, redimensionnee.Width, redimensionnee.Height, ct).ConfigureAwait(false);
    }

    /// <summary>Lit une image en niveaux de gris déjà prétraitée (voir <see cref="PretraitementImage"/>).</summary>
    public static async Task<ResultatOcr> LireAsync(ImageGrise image, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(image);
        var moteur = CreerMoteur() ?? throw new InvalidOperationException(
            L.T("Aucun moteur OCR Windows n'est installé. Ajoutez une langue d'OCR dans les paramètres Windows (Langue et région)."));
        int max = DimensionMax;
        if (max > 0 && (image.Largeur > max || image.Hauteur > max))
            image = PretraitementImage.Redimensionner(image, Math.Min((double)max / image.Largeur, (double)max / image.Hauteur));
        using var software = SoftwareBitmap.CreateCopyFromBuffer(
            PretraitementImage.VersBgra(image).AsBuffer(), BitmapPixelFormat.Bgra8, image.Largeur, image.Hauteur, BitmapAlphaMode.Premultiplied);
        return await ReconnaitreAsync(moteur, software, image.Largeur, image.Hauteur, ct).ConfigureAwait(false);
    }

    /// <summary>Dimension maximale acceptée par le moteur OCR (10 000 px en général).</summary>
    public static int DimensionMax
    {
        get
        {
            try { return (int)OcrEngine.MaxImageDimension; }
            catch { return 4096; }
        }
    }

    private static async Task<ResultatOcr> ReconnaitreAsync(OcrEngine moteur, SoftwareBitmap software, int largeur, int hauteur, CancellationToken ct)
    {
        var resultat = await moteur.RecognizeAsync(software).AsTask(ct).ConfigureAwait(false);

        var lignes = new List<LigneOcr>();
        foreach (var ligne in resultat.Lines)
        {
            var mots = ligne.Words
                .Select(w => new MotOcr(w.Text ?? "", (float)w.BoundingRect.X, (float)w.BoundingRect.Y, (float)w.BoundingRect.Width, (float)w.BoundingRect.Height))
                .ToList();
            if (mots.Count == 0) continue;

            float x = mots.Min(m => m.X);
            float y = mots.Min(m => m.Y);
            float droite = mots.Max(m => m.X + m.Largeur);
            float bas = mots.Max(m => m.Y + m.Hauteur);
            lignes.Add(new LigneOcr(ligne.Text ?? "", mots, x, y, droite - x, bas - y));
        }

        return new ResultatOcr(resultat.Text ?? "", lignes, largeur, hauteur);
    }

    private static OcrEngine? CreerMoteur()
    {
        var essais = new List<string> { Config.OcrLangue, "fr-FR", "en-US", "en-GB" };
        foreach (string nom in essais.Where(x => !string.IsNullOrWhiteSpace(x)).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            try
            {
                var langue = new Language(nom);
                if (!OcrEngine.IsLanguageSupported(langue)) continue;
                var moteur = OcrEngine.TryCreateFromLanguage(langue);
                if (moteur != null) return moteur;
            }
            catch { /* langue absente ou invalide */ }
        }

        try { return OcrEngine.TryCreateFromUserProfileLanguages(); }
        catch { return null; }
    }

    private static Bitmap LimiterTaille(Bitmap image, int maximum)
    {
        if (maximum <= 0 || (image.Width <= maximum && image.Height <= maximum)) return (Bitmap)image.Clone();

        double ratio = Math.Min((double)maximum / image.Width, (double)maximum / image.Height);
        int largeur = Math.Max(1, (int)Math.Round(image.Width * ratio));
        int hauteur = Math.Max(1, (int)Math.Round(image.Height * ratio));

        var reduite = new Bitmap(largeur, hauteur, PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(reduite);
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        g.DrawImage(image, 0, 0, largeur, hauteur);
        return reduite;
    }

    /// <summary>Copie directe des pixels BGRA (sans encodage PNG intermédiaire, bien plus rapide).</summary>
    private static SoftwareBitmap VersSoftwareBitmap(Bitmap image)
    {
        var donnees = image.LockBits(new Rectangle(0, 0, image.Width, image.Height), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        try
        {
            int octetsLigne = image.Width * 4;
            byte[] pixels = new byte[octetsLigne * image.Height];
            for (int y = 0; y < image.Height; y++)
                System.Runtime.InteropServices.Marshal.Copy(donnees.Scan0 + y * donnees.Stride, pixels, y * octetsLigne, octetsLigne);
            // Les captures sont opaques : on force l'alpha pour qu'aucun pixel ne soit lu comme transparent.
            for (int i = 3; i < pixels.Length; i += 4) pixels[i] = 255;
            return SoftwareBitmap.CreateCopyFromBuffer(pixels.AsBuffer(), BitmapPixelFormat.Bgra8, image.Width, image.Height, BitmapAlphaMode.Premultiplied);
        }
        finally { image.UnlockBits(donnees); }
    }
}
