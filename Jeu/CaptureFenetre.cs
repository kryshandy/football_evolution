using ScoutLink.Ui;
﻿using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

/// <summary>Méthode de capture de la fenêtre du jeu.</summary>
public enum MethodeCapture
{
    /// <summary>Windows.Graphics.Capture, puis PrintWindow, puis copie d'écran (la première image non noire gagne).</summary>
    Automatique,
    /// <summary>Windows.Graphics.Capture uniquement (jeux plein écran / accélérés GPU).</summary>
    WindowsGraphicsCapture,
    /// <summary>PrintWindow(PW_RENDERFULLCONTENT) uniquement.</summary>
    PrintWindow,
    /// <summary>Copie de la zone d'écran occupée par la fenêtre (elle doit être visible).</summary>
    Ecran
}

/// <summary>
/// Capture de la fenêtre au premier plan (le jeu, quand le raccourci global est pressé).
/// Ordre automatique : Windows.Graphics.Capture → PrintWindow(PW_RENDERFULLCONTENT) → copie de l'écran recadrée
/// sur la fenêtre ; une image noire ou uniforme fait passer à la méthode suivante.
/// Uniquement des API officielles de capture : rien n'est injecté dans le jeu ; si la fenêtre est protégée
/// contre la capture, l'image sera noire et ScoutLink le signale au lieu de chercher à contourner la protection.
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

    /// <summary>Codes de configuration (Config.JeuMethodeCapture) ↔ méthodes.</summary>
    public static readonly IReadOnlyList<(string Code, MethodeCapture Methode, string Libelle)> Methodes = new[]
    {
        ("auto", MethodeCapture.Automatique, L.T("Automatique (recommandé)")),
        ("wgc", MethodeCapture.WindowsGraphicsCapture, L.T("Windows.Graphics.Capture (jeux GPU, plein écran)")),
        ("printwindow", MethodeCapture.PrintWindow, L.T("PrintWindow (fenêtres classiques)")),
        ("ecran", MethodeCapture.Ecran, L.T("Écran (fenêtre visible)"))
    };

    public static MethodeCapture DepuisCode(string? code) =>
        Methodes.FirstOrDefault(m => string.Equals(m.Code, code?.Trim(), StringComparison.OrdinalIgnoreCase)).Methode;

    public static string Code(MethodeCapture m) => Methodes.First(x => x.Methode == m).Code;

    public static string Libelle(MethodeCapture m) => Methodes.First(x => x.Methode == m).Libelle;

    /// <summary>Méthode choisie dans les réglages.</summary>
    public static MethodeCapture MethodeConfiguree => DepuisCode(Config.JeuMethodeCapture);

    /// <summary>Dernière méthode ayant produit une image (diagnostic affiché dans l'interface).</summary>
    public static MethodeCapture? DerniereMethode { get; private set; }

    public static (IntPtr Hwnd, int Pid) PremierPlan()
    {
        IntPtr h = GetForegroundWindow();
        if (h == IntPtr.Zero) return (IntPtr.Zero, 0);
        return GetWindowThreadProcessId(h, out uint pid) == 0 ? (h, 0) : (h, (int)pid);
    }

    /// <summary>Fenêtre principale d'un processus (0 s'il est terminé ou n'a pas de fenêtre).</summary>
    public static IntPtr FenetreDuProcessus(int pid)
    {
        try { using var p = System.Diagnostics.Process.GetProcessById(pid); return p.MainWindowHandle; }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException) { return IntPtr.Zero; }
    }

    private static Rectangle Limites(IntPtr hwnd)
    {
        if (DwmGetWindowAttribute(hwnd, DWMWA_EXTENDED_FRAME_BOUNDS, out var r, Marshal.SizeOf<RECT>()) != 0)
            GetWindowRect(hwnd, out r);
        return Rectangle.FromLTRB(r.Gauche, r.Haut, r.Droite, r.Bas);
    }

    /// <summary>Capture la fenêtre donnée avec la méthode configurée. Lève une exception claire si elle est minimisée ou noire.</summary>
    public static Bitmap Capturer(IntPtr hwnd) => Capturer(hwnd, MethodeConfiguree).Image;

    /// <summary>Capture la fenêtre avec la méthode demandée ; renvoie aussi la méthode réellement utilisée.</summary>
    public static (Bitmap Image, MethodeCapture Methode) Capturer(IntPtr hwnd, MethodeCapture methode)
    {
        if (hwnd == IntPtr.Zero) throw new InvalidOperationException(L.T("Aucune fenêtre au premier plan."));
        if (IsIconic(hwnd)) throw new InvalidOperationException(L.T("La fenêtre du jeu est réduite : affichez l'écran de statistiques puis réessayez."));
        var zone = Limites(hwnd);
        if (zone.Width < 40 || zone.Height < 40) throw new InvalidOperationException(L.T("Fenêtre trop petite pour être lue."));

        var ordre = methode == MethodeCapture.Automatique
            ? OrdreAutomatique(CaptureGraphique.Disponible)
            : new[] { methode };
        var echecs = new List<string>();
        foreach (var m in ordre)
        {
            Bitmap? image = null;
            try
            {
                image = m switch
                {
                    MethodeCapture.WindowsGraphicsCapture => CaptureGraphique.Capturer(hwnd),
                    MethodeCapture.PrintWindow => ParPrintWindow(hwnd, zone),
                    _ => ParEcran(zone)
                };
                if (!EstUniforme(image))
                {
                    DerniereMethode = m;
                    return (image, m);
                }
                echecs.Add(L.F("{0} : image noire ou uniforme", Libelle(m)));
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                echecs.Add(Libelle(m) + " : " + ex.Message);
            }
            image?.Dispose();
        }
        Journal.Info("Capture de fenêtre impossible — " + string.Join(" ; ", echecs));
        throw new InvalidOperationException(methode == MethodeCapture.Automatique
            ? L.T("Capture noire : passez le jeu en mode « fenêtré sans bordure » (le plein écran exclusif ou une protection anti-capture empêche la lecture).")
            : L.F("La méthode « {0} » n'a pas fourni d'image exploitable : choisissez « Automatique » dans les réglages du mode jeu.", Libelle(methode)));
    }

    /// <summary>Ordre d'essai du mode automatique : Windows.Graphics.Capture si disponible, puis PrintWindow, puis l'écran.</summary>
    public static MethodeCapture[] OrdreAutomatique(bool wgcDisponible) => wgcDisponible
        ? new[] { MethodeCapture.WindowsGraphicsCapture, MethodeCapture.PrintWindow, MethodeCapture.Ecran }
        : new[] { MethodeCapture.PrintWindow, MethodeCapture.Ecran };

    private static Bitmap ParPrintWindow(IntPtr hwnd, Rectangle zone)
    {
        var image = new Bitmap(zone.Width, zone.Height, PixelFormat.Format32bppArgb);
        bool ok;
        using (var g = Graphics.FromImage(image))
        {
            IntPtr hdc = g.GetHdc();
            try { ok = PrintWindow(hwnd, hdc, PW_RENDERFULLCONTENT); }
            finally { g.ReleaseHdc(hdc); }
        }
        if (!ok) { image.Dispose(); throw new InvalidOperationException(L.T("PrintWindow a échoué.")); }
        return image;
    }

    /// <summary>La fenêtre est au premier plan : on copie la zone d'écran qu'elle occupe.</summary>
    private static Bitmap ParEcran(Rectangle zone)
    {
        var image = new Bitmap(zone.Width, zone.Height, PixelFormat.Format32bppArgb);
        try
        {
            using var g = Graphics.FromImage(image);
            g.CopyFromScreen(zone.Location, Point.Empty, zone.Size, CopyPixelOperation.SourceCopy);
            return image;
        }
        catch { image.Dispose(); throw; }
    }

    /// <summary>Échantillonne ~1 000 pixels : vrai si quasiment tous sont noirs.</summary>
    public static bool EstPresqueNoire(Bitmap b)
    {
        ArgumentNullException.ThrowIfNull(b);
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

    /// <summary>
    /// Image inexploitable : presque noire, ou d'une seule couleur (fenêtre non rendue, surface vide).
    /// Échantillonne ~4 000 pixels ; uniforme si 99,5 % d'entre eux restent à moins de 10 niveaux de la couleur dominante.
    /// </summary>
    public static bool EstUniforme(Bitmap b)
    {
        ArgumentNullException.ThrowIfNull(b);
        if (EstPresqueNoire(b)) return true;
        int pasX = Math.Max(1, b.Width / 64), pasY = Math.Max(1, b.Height / 64);
        var echantillons = new List<int>(4200);
        for (int y = pasY / 2; y < b.Height; y += pasY)
            for (int x = pasX / 2; x < b.Width; x += pasX)
            {
                var c = b.GetPixel(x, y);
                echantillons.Add((c.R * 77 + c.G * 150 + c.B * 29) >> 8);
            }
        if (echantillons.Count == 0) return true;
        int dominante = echantillons.GroupBy(v => v / 8).OrderByDescending(g => g.Count()).First().Key * 8 + 4;
        int proches = echantillons.Count(v => Math.Abs(v - dominante) <= 10);
        return proches >= echantillons.Count * 0.995;
    }

    /// <summary>Décode une image envoyée par l'interface (photo de TV, capture console…).</summary>
    public static Bitmap DepuisBase64(string base64, int octetsMax = 15_000_000)
    {
        string donnees = base64;
        int virgule = donnees.IndexOf(',');
        if (donnees.StartsWith("data:", StringComparison.OrdinalIgnoreCase) && virgule > 0) donnees = donnees[(virgule + 1)..];
        if (donnees.Length > octetsMax / 3 * 4 + 4) throw new InvalidDataException(L.T("Image trop volumineuse (15 Mo maximum)."));
        byte[] octets = Convert.FromBase64String(donnees);
        using var ms = new MemoryStream(octets);
        using var img = Image.FromStream(ms, useEmbeddedColorManagement: false, validateImageData: true);
        if (img.Width < 40 || img.Height < 40) throw new InvalidDataException(L.T("Image trop petite."));
        if ((long)img.Width * img.Height > 60_000_000) throw new InvalidDataException(L.T("Image trop grande."));
        return new Bitmap(img);
    }
}
