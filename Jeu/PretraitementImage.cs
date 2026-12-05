using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

/// <summary>Image en niveaux de gris (un octet par pixel, ligne après ligne, sans remplissage).</summary>
public sealed class ImageGrise
{
    public int Largeur { get; }
    public int Hauteur { get; }
    public byte[] Pixels { get; }

    public ImageGrise(int largeur, int hauteur, byte[]? pixels = null)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(largeur, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(hauteur, 1);
        Largeur = largeur;
        Hauteur = hauteur;
        Pixels = pixels ?? new byte[largeur * hauteur];
        if (Pixels.Length != largeur * hauteur) throw new ArgumentException("Taille du tampon incohérente.", nameof(pixels));
    }

    public byte this[int x, int y]
    {
        get => Pixels[y * Largeur + x];
        set => Pixels[y * Largeur + x] = value;
    }
}

/// <summary>Variantes d'image proposées au moteur OCR.</summary>
public enum VariantePretraitement
{
    /// <summary>Capture d'origine, sans retouche.</summary>
    Brute,
    /// <summary>Gris, contraste étiré, texte foncé sur fond clair, agrandie.</summary>
    Contraste,
    /// <summary>Comme Contraste, puis seuillage d'Otsu et débruitage.</summary>
    Binaire,
    /// <summary>Contraste avec la polarité opposée à celle choisie automatiquement (écrans mixtes).</summary>
    ContrasteInverse
}

/// <summary>
/// Prétraitement des captures de jeu avant l'OCR Windows : niveaux de gris, normalisation du contraste,
/// inversion des thèmes sombres (texte clair sur fond sombre), agrandissement et seuillage d'Otsu.
/// Code 100 % managé sur des tableaux d'octets (rapide, testable, aucune dépendance native).
/// </summary>
public static class PretraitementImage
{
    /// <summary>Hauteur visée après agrandissement : le texte des écrans de stats y fait ~40 px, idéal pour l'OCR.</summary>
    public const int HauteurCible = 2160;
    public const double FacteurMax = 3.0;

    // ------------------------------------------------------------------ conversions

    /// <summary>Convertit un bitmap en niveaux de gris (luminance Rec. 601, entiers).</summary>
    public static ImageGrise VersGris(Bitmap source)
    {
        ArgumentNullException.ThrowIfNull(source);
        int l = source.Width, h = source.Height;
        var gris = new ImageGrise(l, h);
        var donnees = source.LockBits(new Rectangle(0, 0, l, h), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        try
        {
            int pas = donnees.Stride;
            byte[] ligne = new byte[Math.Abs(pas)];
            for (int y = 0; y < h; y++)
            {
                Marshal.Copy(donnees.Scan0 + y * pas, ligne, 0, ligne.Length);
                int o = y * l;
                for (int x = 0, i = 0; x < l; x++, i += 4)
                    gris.Pixels[o + x] = (byte)((ligne[i] * 29 + ligne[i + 1] * 150 + ligne[i + 2] * 77) >> 8); // B, G, R
            }
        }
        finally { source.UnlockBits(donnees); }
        return gris;
    }

    /// <summary>Pixels BGRA (opaques) d'une image grise, pour le moteur OCR ou un bitmap.</summary>
    public static byte[] VersBgra(ImageGrise image)
    {
        ArgumentNullException.ThrowIfNull(image);
        var px = image.Pixels;
        byte[] bgra = new byte[px.Length * 4];
        for (int i = 0, j = 0; i < px.Length; i++, j += 4)
        {
            byte v = px[i];
            bgra[j] = v; bgra[j + 1] = v; bgra[j + 2] = v; bgra[j + 3] = 255;
        }
        return bgra;
    }

    /// <summary>Bitmap 32 bits à partir d'une image grise (diagnostic, aperçu).</summary>
    public static Bitmap VersBitmap(ImageGrise image)
    {
        ArgumentNullException.ThrowIfNull(image);
        var b = new Bitmap(image.Largeur, image.Hauteur, PixelFormat.Format32bppArgb);
        var donnees = b.LockBits(new Rectangle(0, 0, b.Width, b.Height), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
        try
        {
            byte[] bgra = VersBgra(image);
            int octetsLigne = image.Largeur * 4;
            for (int y = 0; y < image.Hauteur; y++)
                Marshal.Copy(bgra, y * octetsLigne, donnees.Scan0 + y * donnees.Stride, octetsLigne);
        }
        finally { b.UnlockBits(donnees); }
        return b;
    }

    // ------------------------------------------------------------------ statistiques

    public static int[] Histogramme(ImageGrise image)
    {
        ArgumentNullException.ThrowIfNull(image);
        var h = new int[256];
        foreach (byte v in image.Pixels) h[v]++;
        return h;
    }

    /// <summary>Seuil d'Otsu : maximise la variance inter-classes de l'histogramme.</summary>
    public static int SeuilOtsu(int[] histogramme)
    {
        ArgumentNullException.ThrowIfNull(histogramme);
        if (histogramme.Length != 256) throw new ArgumentException("Histogramme de 256 cases attendu.", nameof(histogramme));
        long total = 0;
        double sommeTotale = 0;
        for (int i = 0; i < 256; i++) { total += histogramme[i]; sommeTotale += (double)i * histogramme[i]; }
        if (total == 0) return 128;

        double sommeFond = 0, meilleure = -1;
        long poidsFond = 0;
        int premier = -1, dernier = -1;
        for (int t = 0; t < 256; t++)
        {
            poidsFond += histogramme[t];
            if (poidsFond == 0) continue;
            long poidsAvant = total - poidsFond;
            if (poidsAvant == 0) break;
            sommeFond += (double)t * histogramme[t];
            double moyFond = sommeFond / poidsFond;
            double moyAvant = (sommeTotale - sommeFond) / poidsAvant;
            double variance = (double)poidsFond * poidsAvant * (moyFond - moyAvant) * (moyFond - moyAvant);
            if (variance > meilleure + 1e-6) { meilleure = variance; premier = t; dernier = t; }
            else if (Math.Abs(variance - meilleure) <= 1e-6) dernier = t;
        }
        // Plateau (histogramme bimodal parfait) : on prend le milieu du plateau.
        return premier < 0 ? 128 : (premier + dernier) / 2;
    }

    public static int SeuilOtsu(ImageGrise image) => SeuilOtsu(Histogramme(image));

    /// <summary>Valeur au centile donné (0–1) de l'histogramme.</summary>
    public static int Centile(int[] histogramme, double centile)
    {
        ArgumentNullException.ThrowIfNull(histogramme);
        long total = histogramme.Sum(x => (long)x);
        if (total == 0) return 0;
        long cible = (long)Math.Ceiling(Math.Clamp(centile, 0, 1) * total);
        long cumul = 0;
        for (int i = 0; i < 256; i++)
        {
            cumul += histogramme[i];
            if (cumul >= Math.Max(1, cible)) return i;
        }
        return 255;
    }

    /// <summary>
    /// Vrai si le fond est sombre (texte clair) : la majorité des pixels — le fond — est sous la médiane de luminance 128.
    /// </summary>
    public static bool EstFondSombre(ImageGrise image) => Centile(Histogramme(image), 0.5) < 128;

    // ------------------------------------------------------------------ opérations

    public static void Inverser(ImageGrise image)
    {
        ArgumentNullException.ThrowIfNull(image);
        var px = image.Pixels;
        for (int i = 0; i < px.Length; i++) px[i] = (byte)(255 - px[i]);
    }

    /// <summary>
    /// Étire l'histogramme entre les centiles <paramref name="coupure"/> et 1 − coupure. La coupure reste très faible :
    /// le texte n'occupe souvent que 1 % de l'écran et ne doit surtout pas être écrêté avec le fond.
    /// </summary>
    public static void NormaliserContraste(ImageGrise image, double coupure = 0.0005)
    {
        ArgumentNullException.ThrowIfNull(image);
        var histo = Histogramme(image);
        int bas = Centile(histo, coupure), haut = Centile(histo, 1 - coupure);
        if (haut - bas < 8) return; // image quasi uniforme : rien à étirer
        var table = new byte[256];
        double echelle = 255.0 / (haut - bas);
        for (int i = 0; i < 256; i++) table[i] = (byte)Math.Clamp((int)Math.Round((i - bas) * echelle), 0, 255);
        var px = image.Pixels;
        for (int i = 0; i < px.Length; i++) px[i] = table[px[i]];
    }

    public static void Binariser(ImageGrise image, int seuil)
    {
        ArgumentNullException.ThrowIfNull(image);
        var px = image.Pixels;
        for (int i = 0; i < px.Length; i++) px[i] = px[i] > seuil ? (byte)255 : (byte)0;
    }

    /// <summary>Débruitage léger d'une image binaire : supprime les pixels isolés (≤ 1 voisin de même couleur sur 8).</summary>
    public static int SupprimerPixelsIsoles(ImageGrise image)
    {
        ArgumentNullException.ThrowIfNull(image);
        int l = image.Largeur, h = image.Hauteur, modifies = 0;
        if (l < 3 || h < 3) return 0;
        var src = (byte[])image.Pixels.Clone();
        var dst = image.Pixels;
        Parallel.For(1, h - 1, () => 0, (y, _, local) =>
        {
            int o = y * l;
            for (int x = 1; x < l - 1; x++)
            {
                int i = o + x;
                byte v = src[i];
                int memes = 0;
                if (src[i - l - 1] == v) memes++;
                if (src[i - l] == v) memes++;
                if (src[i - l + 1] == v) memes++;
                if (src[i - 1] == v) memes++;
                if (src[i + 1] == v) memes++;
                if (src[i + l - 1] == v) memes++;
                if (src[i + l] == v) memes++;
                if (src[i + l + 1] == v) memes++;
                if (memes <= 1) { dst[i] = (byte)(255 - v); local++; }
            }
            return local;
        }, n => Interlocked.Add(ref modifies, n));
        return modifies;
    }

    /// <summary>Facteur d'agrandissement : vise <see cref="HauteurCible"/> sans dépasser ×3 ni la dimension maximale de l'OCR.</summary>
    public static double FacteurAgrandissement(int largeur, int hauteur, int dimensionMax)
    {
        if (largeur <= 0 || hauteur <= 0) return 1;
        double f = Math.Clamp((double)HauteurCible / hauteur, 1, FacteurMax);
        if (dimensionMax > 0) f = Math.Min(f, (double)dimensionMax / Math.Max(largeur, hauteur));
        return Math.Max(f, 0.01);
    }

    /// <summary>Redimensionnement bilinéaire (arithmétique entière, lignes en parallèle).</summary>
    public static ImageGrise Redimensionner(ImageGrise source, double facteur)
    {
        ArgumentNullException.ThrowIfNull(source);
        int l2 = Math.Max(1, (int)Math.Round(source.Largeur * facteur));
        int h2 = Math.Max(1, (int)Math.Round(source.Hauteur * facteur));
        if (l2 == source.Largeur && h2 == source.Hauteur) return new ImageGrise(l2, h2, (byte[])source.Pixels.Clone());

        var dst = new ImageGrise(l2, h2);
        int l = source.Largeur, h = source.Hauteur;
        var src = source.Pixels;
        var d = dst.Pixels;
        // Coordonnées source en virgule fixe 16.16, centres de pixels alignés.
        var x0 = new int[l2];
        var fx = new int[l2];
        double rx = (double)l / l2, ry = (double)h / h2;
        for (int x = 0; x < l2; x++)
        {
            double sx = Math.Clamp((x + 0.5) * rx - 0.5, 0, l - 1);
            x0[x] = Math.Min((int)sx, l - 1);
            fx[x] = (int)((sx - x0[x]) * 256);
        }
        Parallel.For(0, h2, y =>
        {
            double sy = Math.Clamp((y + 0.5) * ry - 0.5, 0, h - 1);
            int y0 = Math.Min((int)sy, h - 1), y1 = Math.Min(y0 + 1, h - 1);
            int fy = (int)((sy - y0) * 256);
            int o0 = y0 * l, o1 = y1 * l, od = y * l2;
            for (int x = 0; x < l2; x++)
            {
                int a = x0[x], b = Math.Min(a + 1, l - 1), f = fx[x];
                int haut = src[o0 + a] * (256 - f) + src[o0 + b] * f;
                int bas = src[o1 + a] * (256 - f) + src[o1 + b] * f;
                d[od + x] = (byte)((haut * (256 - fy) + bas * fy + 32768) >> 16);
            }
        });
        return dst;
    }

    // ------------------------------------------------------------------ chaîne complète

    /// <summary>
    /// Prépare une variante pour l'OCR. Renvoie l'image et le facteur d'agrandissement appliqué
    /// (pour ramener les coordonnées OCR à l'échelle de la capture d'origine).
    /// </summary>
    public static (ImageGrise Image, double Facteur) Preparer(Bitmap source, VariantePretraitement variante, int dimensionMax)
    {
        ArgumentNullException.ThrowIfNull(source);
        var gris = VersGris(source);
        return Preparer(gris, variante, dimensionMax);
    }

    public static (ImageGrise Image, double Facteur) Preparer(ImageGrise gris, VariantePretraitement variante, int dimensionMax)
    {
        ArgumentNullException.ThrowIfNull(gris);
        var travail = new ImageGrise(gris.Largeur, gris.Hauteur, (byte[])gris.Pixels.Clone());
        if (variante == VariantePretraitement.Brute) return (travail, 1);

        NormaliserContraste(travail);
        bool sombre = EstFondSombre(travail);
        // On veut du texte foncé sur fond clair (ce que l'OCR lit le mieux).
        if (sombre ^ (variante == VariantePretraitement.ContrasteInverse)) Inverser(travail);

        double facteur = FacteurAgrandissement(travail.Largeur, travail.Hauteur, dimensionMax);
        var agrandie = Math.Abs(facteur - 1) < 0.01 ? travail : Redimensionner(travail, facteur);

        if (variante == VariantePretraitement.Binaire)
        {
            Binariser(agrandie, SeuilOtsu(agrandie));
            // Après seuillage, le fond doit rester majoritairement blanc.
            if (EstFondSombre(agrandie)) Inverser(agrandie);
            SupprimerPixelsIsoles(agrandie);
        }
        return (agrandie, facteur);
    }
}
