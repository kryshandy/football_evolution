using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

/// <summary>
/// Capture de la fenêtre au premier plan (le jeu, quand le raccourci global est pressé).
/// Ordre : PrintWindow(PW_RENDERFULLCONTENT) → copie de l'écran recadrée sur la fenêtre.
/// Rien n'est injecté dans le jeu ; si la fenêtre est protégée contre la capture, l'image sera noire
/// et ScoutLink le signale au lieu de chercher à contourner la protection.
/// </summary>
public static class CaptureFenetre
{
    [StructLayout(LayoutKind.Sequential)]
    private struct RECT { public int Gauche, Haut, Droite, Bas; }

    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint pid);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr hWnd, out RECT r);
    [DllImport("user32.dll")] private static extern bool PrintWindow(IntPtr hWnd, IntPtr hdc, uint flags);
    [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr hWnd);
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(IntPtr hwnd, int attr, out RECT r, int taille);
    private const int DWMWA_EXTENDED_FRAME_BOUNDS = 9;
    private const uint PW_RENDERFULLCONTENT = 0x2;

    public static (IntPtr Hwnd, int Pid) PremierPlan()
    {
        IntPtr h = GetForegroundWindow();
        if (h == IntPtr.Zero) return (IntPtr.Zero, 0);
        return GetWindowThreadProcessId(h, out uint pid) == 0 ? (h, 0) : (h, (int)pid);
    }

    private static Rectangle Limites(IntPtr hwnd)
    {
        if (DwmGetWindowAttribute(hwnd, DWMWA_EXTENDED_FRAME_BOUNDS, out var r, Marshal.SizeOf<RECT>()) != 0)
            GetWindowRect(hwnd, out r);
        return Rectangle.FromLTRB(r.Gauche, r.Haut, r.Droite, r.Bas);
    }

    /// <summary>Capture la fenêtre donnée. Lève une exception claire si elle est minimisée ou noire.</summary>
    public static Bitmap Capturer(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero) throw new InvalidOperationException("Aucune fenêtre au premier plan.");
        if (IsIconic(hwnd)) throw new InvalidOperationException("La fenêtre du jeu est réduite : affichez l'écran de statistiques puis réessayez.");
        var zone = Limites(hwnd);
        if (zone.Width < 40 || zone.Height < 40) throw new InvalidOperationException("Fenêtre trop petite pour être lue.");

        var image = new Bitmap(zone.Width, zone.Height, PixelFormat.Format32bppArgb);
        try { return CapturerDans(hwnd, image, zone); }
        catch { image.Dispose(); throw; }
    }

    private static Bitmap CapturerDans(IntPtr hwnd, Bitmap image, Rectangle zone)
    {
        bool ok;
        using (var g = Graphics.FromImage(image))
        {
            IntPtr hdc = g.GetHdc();
            try { ok = PrintWindow(hwnd, hdc, PW_RENDERFULLCONTENT); }
            finally { g.ReleaseHdc(hdc); }
        }
        if (ok && !EstPresqueNoire(image)) return image;

        // Repli : la fenêtre est au premier plan, on copie la zone d'écran qu'elle occupe.
        using (var g = Graphics.FromImage(image))
            g.CopyFromScreen(zone.Location, Point.Empty, zone.Size, CopyPixelOperation.SourceCopy);
        if (EstPresqueNoire(image))
        {
            image.Dispose();
            throw new InvalidOperationException("Capture noire : passez le jeu en mode « fenêtré sans bordure » (le plein écran exclusif ou une protection anti-capture empêche la lecture).");
        }
        return image;
    }

    /// <summary>Échantillonne ~1 000 pixels : vrai si quasiment tous sont noirs.</summary>
    public static bool EstPresqueNoire(Bitmap b)
    {
        int pasX = Math.Max(1, b.Width / 32), pasY = Math.Max(1, b.Height / 32), total = 0, sombres = 0;
        for (int y = pasY / 2; y < b.Height; y += pasY)
            for (int x = pasX / 2; x < b.Width; x += pasX)
            {
                var c = b.GetPixel(x, y);
                total++;
                if (c.R + c.G + c.B < 24) sombres++;
            }
        return total > 0 && sombres > total * 0.98;
    }

    /// <summary>Décode une image envoyée par l'interface (photo de TV, capture console…).</summary>
    public static Bitmap DepuisBase64(string base64, int octetsMax = 15_000_000)
    {
        string donnees = base64;
        int virgule = donnees.IndexOf(',');
        if (donnees.StartsWith("data:", StringComparison.OrdinalIgnoreCase) && virgule > 0) donnees = donnees[(virgule + 1)..];
        if (donnees.Length > octetsMax / 3 * 4 + 4) throw new InvalidDataException("Image trop volumineuse (15 Mo maximum).");
        byte[] octets = Convert.FromBase64String(donnees);
        using var ms = new MemoryStream(octets);
        using var img = Image.FromStream(ms, useEmbeddedColorManagement: false, validateImageData: true);
        if (img.Width < 40 || img.Height < 40) throw new InvalidDataException("Image trop petite.");
        if ((long)img.Width * img.Height > 60_000_000) throw new InvalidDataException("Image trop grande.");
        return new Bitmap(img);
    }
}
