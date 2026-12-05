using ScoutLink.Ui;
﻿using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using Windows.Graphics.Capture;
using Windows.Graphics.DirectX;
using Windows.Graphics.DirectX.Direct3D11;
using Windows.Graphics.Imaging;

/// <summary>
/// Capture d'une fenêtre par l'API officielle Windows.Graphics.Capture (Windows 10 1903+), utilisable par une
/// application non empaquetée : <c>IGraphicsCaptureItemInterop.CreateForWindow</c>, device Direct3D 11 créé par
/// <c>D3D11CreateDevice</c>, pool de trames « free-threaded », puis copie de la première trame vers un bitmap.
/// C'est la méthode fiable pour les jeux accélérés GPU, là où PrintWindow renvoie souvent une image noire.
/// Aucun hook, aucune injection, aucun accès à la mémoire du jeu : c'est le compositeur (DWM) qui fournit l'image.
/// Sur Windows 11, la bordure jaune de capture est désactivée quand le système l'autorise.
/// </summary>
public static class CaptureGraphique
{
    private static readonly Guid IidCaptureItemInterop = new("3628E81B-3CAC-4C60-B7F4-23CE0E0C3356");
    private static readonly Guid IidCaptureItem = new("79C3F95B-31F7-4EC2-A464-632EF5D30760");
    private static readonly Guid IidSession2 = new("2C39AE40-7D2E-5044-804E-8B6799D4CF9E"); // IsCursorCaptureEnabled (2004+)
    private static readonly Guid IidSession3 = new("F2CDD966-22AE-5EA1-9596-3A289344C3BE"); // IsBorderRequired (Windows 11)
    private static readonly Guid IidAccesStatics = new("743ED370-06EC-5040-A58A-901F0F757095"); // GraphicsCaptureAccess
    private static readonly Guid IidAsyncInfo = new("00000036-0000-0000-C000-000000000046");
    private static readonly Guid IidDxgiDevice = new("54EC77FA-1377-44E6-8C32-88FD5F44C84C");

    private const int D3D_DRIVER_TYPE_HARDWARE = 1, D3D_DRIVER_TYPE_WARP = 5;
    private const uint D3D11_CREATE_DEVICE_BGRA_SUPPORT = 0x20, D3D11_SDK_VERSION = 7;

    [DllImport("d3d11.dll", ExactSpelling = true)]
    private static extern int D3D11CreateDevice(IntPtr adaptateur, int typePilote, IntPtr logiciel, uint options, IntPtr niveaux,
        uint nbNiveaux, uint versionSdk, out IntPtr device, out int niveau, out IntPtr contexte);

    [DllImport("d3d11.dll", ExactSpelling = true)]
    private static extern int CreateDirect3D11DeviceFromDXGIDevice(IntPtr dxgiDevice, out IntPtr graphicsDevice);

    [DllImport("combase.dll", ExactSpelling = true)]
    private static extern int RoGetActivationFactory(IntPtr classeActivable, ref Guid iid, out IntPtr fabrique);

    [DllImport("combase.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
    private static extern int WindowsCreateString(string source, int longueur, out IntPtr hstring);

    [DllImport("combase.dll", ExactSpelling = true)]
    private static extern int WindowsDeleteString(IntPtr hstring);

    // Méthodes COM appelées par leur rang dans la table virtuelle (IUnknown = 3 entrées, IInspectable = 6).
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int FnCreerPourFenetre(IntPtr self, IntPtr hwnd, ref Guid iid, out IntPtr resultat);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int FnEcrireBooleen(IntPtr self, byte valeur);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int FnDemanderAcces(IntPtr self, int type, out IntPtr operation);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int FnLireEntier(IntPtr self, out int valeur);

    private static int _bordureAutorisee = -1; // -1 : inconnu, 0 : non, 1 : oui

    /// <summary>Vrai si l'API est utilisable sur ce système (Windows 10 1903 ou plus récent).</summary>
    public static bool Disponible
    {
        get
        {
            if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 18362)) return false;
            try { return GraphicsCaptureSession.IsSupported(); }
            catch (Exception ex) when (ex is COMException or TypeLoadException or InvalidCastException) { return false; }
        }
    }

    /// <summary>Capture la fenêtre <paramref name="hwnd"/>. Lève une exception si l'API échoue ou n'envoie aucune trame.</summary>
    public static Bitmap Capturer(IntPtr hwnd, int delaiMaxMs = 2000)
    {
        if (hwnd == IntPtr.Zero) throw new ArgumentException(L.T("Fenêtre invalide."), nameof(hwnd));
        if (!Disponible || !OperatingSystem.IsWindowsVersionAtLeast(10, 0, 18362))
            throw new PlatformNotSupportedException(L.T("Windows.Graphics.Capture n'est pas disponible sur ce système."));

        IDirect3DDevice? device = null;
        GraphicsCaptureItem? item = null;
        Direct3D11CaptureFramePool? pool = null;
        GraphicsCaptureSession? session = null;
        try
        {
            device = CreerDevice();
            item = CreerItem(hwnd);
            var taille = item.Size;
            if (taille.Width < 1 || taille.Height < 1) throw new InvalidOperationException(L.T("Fenêtre sans surface capturable."));

            pool = Direct3D11CaptureFramePool.CreateFreeThreaded(device, DirectXPixelFormat.B8G8R8A8UIntNormalized, 1, taille);
            session = pool.CreateCaptureSession(item);
            Configurer(session);
            session.StartCapture();

            var limite = Environment.TickCount64 + delaiMaxMs;
            while (true)
            {
                using var trame = pool.TryGetNextFrame();
                if (trame != null)
                {
                    var contenu = trame.ContentSize;
                    return CopierTrame(trame.Surface, Math.Min(contenu.Width, taille.Width), Math.Min(contenu.Height, taille.Height));
                }
                if (Environment.TickCount64 > limite) throw new TimeoutException(L.T("Aucune image reçue de Windows.Graphics.Capture."));
                Thread.Sleep(10);
            }
        }
        finally
        {
            session?.Dispose();
            pool?.Dispose();
            device?.Dispose();
        }
    }

    // ------------------------------------------------------------------ création des objets

    private static IDirect3DDevice CreerDevice()
    {
        IntPtr d3d = IntPtr.Zero, contexte = IntPtr.Zero, dxgi = IntPtr.Zero, inspectable = IntPtr.Zero;
        try
        {
            int hr = D3D11CreateDevice(IntPtr.Zero, D3D_DRIVER_TYPE_HARDWARE, IntPtr.Zero, D3D11_CREATE_DEVICE_BGRA_SUPPORT, IntPtr.Zero, 0, D3D11_SDK_VERSION, out d3d, out _, out contexte);
            if (hr < 0) // pas de GPU compatible (bureau à distance, VM) : rendu logiciel WARP
                hr = D3D11CreateDevice(IntPtr.Zero, D3D_DRIVER_TYPE_WARP, IntPtr.Zero, D3D11_CREATE_DEVICE_BGRA_SUPPORT, IntPtr.Zero, 0, D3D11_SDK_VERSION, out d3d, out _, out contexte);
            Marshal.ThrowExceptionForHR(hr);
            Guid iid = IidDxgiDevice;
            Marshal.ThrowExceptionForHR(Marshal.QueryInterface(d3d, in iid, out dxgi));
            Marshal.ThrowExceptionForHR(CreateDirect3D11DeviceFromDXGIDevice(dxgi, out inspectable));
            return WinRT.MarshalInterface<IDirect3DDevice>.FromAbi(inspectable);
        }
        finally
        {
            Liberer(inspectable); Liberer(dxgi); Liberer(contexte); Liberer(d3d);
        }
    }

    private static GraphicsCaptureItem CreerItem(IntPtr hwnd)
    {
        IntPtr fabrique = IntPtr.Zero, brut = IntPtr.Zero;
        try
        {
            fabrique = Fabrique("Windows.Graphics.Capture.GraphicsCaptureItem", IidCaptureItemInterop);
            Guid iid = IidCaptureItem;
            Marshal.ThrowExceptionForHR(Methode<FnCreerPourFenetre>(fabrique, 3)(fabrique, hwnd, ref iid, out brut));
            return GraphicsCaptureItem.FromAbi(brut);
        }
        finally { Liberer(brut); Liberer(fabrique); }
    }

    /// <summary>Curseur masqué et bordure jaune désactivée lorsque le système le permet (sinon : bordure acceptée).</summary>
    private static void Configurer(GraphicsCaptureSession session)
    {
        IntPtr natif = ((WinRT.IWinRTObject)session).NativeObject.ThisPtr;
        EcrireBooleen(natif, IidSession2, false); // IsCursorCaptureEnabled = false
        if (BordureDesactivable()) EcrireBooleen(natif, IidSession3, false); // IsBorderRequired = false
    }

    private static bool EcrireBooleen(IntPtr objet, Guid iid, bool valeur)
    {
        if (Marshal.QueryInterface(objet, in iid, out IntPtr itf) < 0 || itf == IntPtr.Zero) return false; // interface absente (Windows plus ancien)
        try { return Methode<FnEcrireBooleen>(itf, 7)(itf, valeur ? (byte)1 : (byte)0) >= 0; }
        finally { Marshal.Release(itf); }
    }

    /// <summary>
    /// Windows 11 : <c>GraphicsCaptureAccess.RequestAccessAsync(Borderless)</c>, une seule fois par exécution.
    /// L'opération asynchrone est suivie par sondage d'IAsyncInfo (2 s au plus) pour rester synchrone.
    /// </summary>
    private static bool BordureDesactivable()
    {
        if (_bordureAutorisee >= 0) return _bordureAutorisee == 1;
        bool autorise = false;
        IntPtr statics = IntPtr.Zero, operation = IntPtr.Zero, info = IntPtr.Zero;
        try
        {
            if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 20348)) return false;
            statics = Fabrique("Windows.Graphics.Capture.GraphicsCaptureAccess", IidAccesStatics);
            if (Methode<FnDemanderAcces>(statics, 6)(statics, 0 /* Borderless */, out operation) < 0 || operation == IntPtr.Zero) return false;
            Guid iidInfo = IidAsyncInfo;
            Marshal.ThrowExceptionForHR(Marshal.QueryInterface(operation, in iidInfo, out info));
            var limite = Environment.TickCount64 + 2000;
            int etat = 0;
            while (Methode<FnLireEntier>(info, 7)(info, out etat) >= 0 && etat == 0 /* Started */ && Environment.TickCount64 < limite) Thread.Sleep(10);
            if (etat == 1 /* Completed */ && Methode<FnLireEntier>(operation, 8)(operation, out int statut) >= 0)
                autorise = statut == 4; // AppCapabilityAccessStatus.Allowed
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException or EntryPointNotFoundException)
        {
            autorise = false;
        }
        finally
        {
            Liberer(info); Liberer(operation); Liberer(statics);
            _bordureAutorisee = autorise ? 1 : 0;
        }
        return autorise;
    }

    // ------------------------------------------------------------------ copie de la trame

    private static Bitmap CopierTrame(IDirect3DSurface surface, int largeur, int hauteur)
    {
        using var logiciel = SoftwareBitmap.CreateCopyFromSurfaceAsync(surface, BitmapAlphaMode.Premultiplied).AsTask().GetAwaiter().GetResult();
        int l = Math.Min(largeur, logiciel.PixelWidth), h = Math.Min(hauteur, logiciel.PixelHeight);
        if (l < 1 || h < 1) throw new InvalidOperationException(L.T("Trame vide."));

        int debut, pas;
        using (var tampon = logiciel.LockBuffer(BitmapBufferAccessMode.Read))
        {
            var plan = tampon.GetPlaneDescription(0);
            debut = plan.StartIndex;
            pas = plan.Stride;
        }
        var octets = new Windows.Storage.Streams.Buffer((uint)(debut + pas * logiciel.PixelHeight));
        logiciel.CopyToBuffer(octets);
        byte[] pixels = octets.ToArray();

        var image = new Bitmap(l, h, PixelFormat.Format32bppArgb);
        var donnees = image.LockBits(new Rectangle(0, 0, l, h), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
        try
        {
            for (int y = 0; y < h; y++)
            {
                int ligne = debut + y * pas;
                for (int i = ligne + 3; i < ligne + l * 4; i += 4) pixels[i] = 255; // image opaque
                Marshal.Copy(pixels, ligne, donnees.Scan0 + y * donnees.Stride, l * 4);
            }
        }
        finally { image.UnlockBits(donnees); }
        return image;
    }

    // ------------------------------------------------------------------ utilitaires COM

    private static IntPtr Fabrique(string classe, Guid iid)
    {
        Marshal.ThrowExceptionForHR(WindowsCreateString(classe, classe.Length, out IntPtr hstring));
        try
        {
            Marshal.ThrowExceptionForHR(RoGetActivationFactory(hstring, ref iid, out IntPtr fabrique));
            return fabrique;
        }
        finally { _ = WindowsDeleteString(hstring); }
    }

    private static T Methode<T>(IntPtr objet, int rang) where T : Delegate =>
        Marshal.GetDelegateForFunctionPointer<T>(Marshal.ReadIntPtr(Marshal.ReadIntPtr(objet), rang * IntPtr.Size));

    private static void Liberer(IntPtr p)
    {
        if (p != IntPtr.Zero) Marshal.Release(p);
    }
}
