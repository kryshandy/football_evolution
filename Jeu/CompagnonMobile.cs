using System.Drawing;
using System.Globalization;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using ScoutLink.Ui;

/// <summary>Interface réseau locale proposée pour le compagnon mobile.</summary>
public sealed record InterfaceReseau(string Nom, IPAddress Adresse)
{
    public override string ToString() => $"{Nom} ({Adresse})";
}

/// <summary>
/// Compagnon mobile : le téléphone photographie l'écran de stats et l'envoie au PC sur le réseau local.
/// Désactivé par défaut ; démarre sur action explicite ; s'arrête après inactivité et à la fermeture.
/// Écoute uniquement sur l'adresse IPv4 privée choisie (aucune exposition publique, aucune règle de pare-feu créée).
/// Les photos suivent le même chemin que l'import d'image : <see cref="ServiceJeu.TraiterAsync"/>.
/// </summary>
public static class CompagnonMobile
{
    public static readonly TimeSpan Inactivite = TimeSpan.FromMinutes(15);
    private const long PixelsMax = 40_000_000;
    private static readonly object _verrou = new();
    private static ServeurCompagnon? _serveur;

    /// <summary>Côté de l'équipe de l'utilisateur sur l'écran (« gauche » / « droite »), fourni par la page Mode jeu.</summary>
    public static Func<string> Cote { get; set; } = () => "gauche";

    /// <summary>Levé à chaque changement d'état (démarrage, arrêt, photo reçue) — éventuellement hors thread UI.</summary>
    public static event Action? Changement;

    public static ServeurCompagnon? Serveur { get { lock (_verrou) return _serveur; } }
    public static bool EnMarche => Serveur is { EnMarche: true };

    /// <summary>Interfaces IPv4 actives sur un réseau privé (Wi-Fi, Ethernet), hors boucle locale.</summary>
    public static IReadOnlyList<InterfaceReseau> Interfaces()
    {
        var liste = new List<InterfaceReseau>();
        try
        {
            foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (ni.OperationalStatus != OperationalStatus.Up || ni.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel) continue;
                foreach (var ua in ni.GetIPProperties().UnicastAddresses)
                    if (ua.Address.AddressFamily == AddressFamily.InterNetwork && ServeurCompagnon.EstReseauPrive(ua.Address) && !IPAddress.IsLoopback(ua.Address))
                        liste.Add(new InterfaceReseau(ni.Name, ua.Address));
            }
        }
        catch (Exception ex) when (ex is NetworkInformationException or InvalidOperationException) { Journal.Erreur("Compagnon mobile : interfaces réseau", ex); }
        return liste;
    }

    public static ServeurCompagnon Demarrer(IPAddress adresse)
    {
        if (!ServeurCompagnon.EstReseauPrive(adresse) || adresse.AddressFamily != AddressFamily.InterNetwork)
            throw new ArgumentException(L.T("Seule une adresse IPv4 de réseau local privé est autorisée."), nameof(adresse));
        lock (_verrou)
        {
            _serveur?.Dispose();
            var s = new ServeurCompagnon(adresse, 0, TraiterPhotoAsync, Inactivite);
            s.Changement += () => Changement?.Invoke();
            s.Demarrer();
            _serveur = s;
            Journal.Info("Compagnon mobile démarré sur le réseau local.");
            return s;
        }
    }

    public static void Arreter()
    {
        ServeurCompagnon? s;
        lock (_verrou) { s = _serveur; _serveur = null; }
        if (s == null) return;
        s.Dispose();
        Journal.Info("Compagnon mobile arrêté.");
        Changement?.Invoke();
    }

    /// <summary>Photo reçue : décodage borné, puis exactement le chemin de l'import d'image du Mode jeu.</summary>
    internal static async Task<ResultatPhoto> TraiterPhotoAsync(byte[] octets, TypeImageCompagnon type, CancellationToken ct)
    {
        if (!OcrEcran.Disponible) return ResultatPhoto.Erreur(L.T("La lecture OCR n'est pas disponible sur le PC (module de langue Windows manquant)."));
        Bitmap image;
        try
        {
            using var flux = new MemoryStream(octets, false);
            using var brut = new Bitmap(flux);
            if ((long)brut.Width * brut.Height > PixelsMax) return ResultatPhoto.Erreur(L.T("Image trop grande en nombre de pixels."));
            image = new Bitmap(brut); // copie détachée du flux
        }
        catch (Exception ex) when (ex is ArgumentException or System.Runtime.InteropServices.ExternalException or OutOfMemoryException)
        {
            return ResultatPhoto.Erreur(L.T("Cette photo n'a pas pu être lue (fichier corrompu ?)."));
        }
        ServiceJeu.Notifier?.Invoke(L.T("Photo reçue du téléphone"), L.T("Lecture des statistiques en cours…"));
        using (image)
        {
            var c = await ServiceJeu.TraiterAsync(image, ServiceJeu.Surveillance?.Actuel?.Nom ?? "EA FC", "mobile", Cote()).ConfigureAwait(false);
            return Resumer(c);
        }
    }

    /// <summary>Résumé lisible sur le téléphone à partir de la capture produite par ServiceJeu.</summary>
    public static ResultatPhoto Resumer(CaptureJeu c)
    {
        if (c.Erreur != null || c.Analyse == null) return ResultatPhoto.Erreur(c.Erreur ?? L.T("Lecture impossible."));
        var a = c.Analyse;
        var fr = L.Culture;
        var stats = a.Stats.Take(14).Select(kv => new StatPhoto(kv.Key, kv.Value.ToString("0.#", fr))).ToList();
        if (!a.Ok || stats.Count == 0)
            return ResultatPhoto.Erreur(L.T("Aucune statistique reconnue. Rapprochez-vous de l'écran, évitez les reflets et cadrez tout le tableau."));
        return new ResultatPhoto(true, L.T("Statistiques reconnues."), a.Confiance, c.Enregistree, StyleJeuEvaluator.Resume(a.Indicateurs), stats);
    }
}
