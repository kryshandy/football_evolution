using System.Drawing;
using System.Globalization;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using ScoutLink.Ui;

/// <summary>Interface réseau locale proposée pour le compagnon mobile.</summary>
public sealed record InterfaceReseau(string Nom, IPAddress Adresse, IPAddress? Masque = null, bool Passerelle = false)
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
    private static readonly string[] MotsExclus = { "Virtual", "VPN", "Hyper-V", "VMware", "VirtualBox", "WireGuard", "Tailscale", "ZeroTier", "vEthernet" };
    private static readonly object _verrou = new();
    private static ServeurCompagnon? _serveur;

    /// <summary>Côté de l'équipe de l'utilisateur sur l'écran (« gauche » / « droite »), fourni par la page Mode jeu.</summary>
    public static Func<string> Cote { get; set; } = () => "gauche";

    /// <summary>Levé à chaque changement d'état (démarrage, arrêt, photo reçue) — éventuellement hors thread UI.</summary>
    public static event Action? Changement;

    public static ServeurCompagnon? Serveur { get { lock (_verrou) return _serveur; } }
    public static bool EnMarche => Serveur is { EnMarche: true };

    /// <summary>Vrai pour les cartes à écarter : VPN, virtuelles, tunnels, PPP, boucle locale (type, nom ou description).</summary>
    public static bool EstInterfaceExclue(NetworkInterfaceType type, string description)
    {
        if (type is NetworkInterfaceType.Tunnel or NetworkInterfaceType.Loopback or NetworkInterfaceType.Ppp) return true;
        if (MotsExclus.Any(m => description.Contains(m, StringComparison.OrdinalIgnoreCase))) return true;
        return description.Contains("TAP", StringComparison.Ordinal); // « TAP-Windows Adapter » ; sensible à la casse pour éviter les faux positifs
    }

    /// <summary>Interfaces IPv4 actives sur un réseau privé (Wi-Fi, Ethernet), hors VPN/virtuelles/tunnels ; celles avec passerelle d'abord.</summary>
    public static IReadOnlyList<InterfaceReseau> Interfaces()
    {
        var liste = new List<InterfaceReseau>();
        try
        {
            foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (ni.OperationalStatus != OperationalStatus.Up || EstInterfaceExclue(ni.NetworkInterfaceType, ni.Description + " " + ni.Name)) continue;
                var props = ni.GetIPProperties();
                bool passerelle = props.GatewayAddresses.Any(g => g.Address.AddressFamily == AddressFamily.InterNetwork && !g.Address.Equals(IPAddress.Any));
                foreach (var ua in props.UnicastAddresses)
                    if (ua.Address.AddressFamily == AddressFamily.InterNetwork && ServeurCompagnon.EstReseauPrive(ua.Address) && !IPAddress.IsLoopback(ua.Address))
                        liste.Add(new InterfaceReseau(ni.Name, ua.Address, ua.IPv4Mask, passerelle));
            }
        }
        catch (Exception ex) when (ex is NetworkInformationException or InvalidOperationException) { Journal.Erreur("Compagnon mobile : interfaces réseau", ex); }
        return liste.OrderByDescending(i => i.Passerelle).ToList(); // tri stable : la passerelle prime
    }

    public static ServeurCompagnon Demarrer(IPAddress adresse) =>
        Demarrer(Interfaces().FirstOrDefault(i => i.Adresse.Equals(adresse)) ?? new InterfaceReseau("", adresse));

    public static ServeurCompagnon Demarrer(InterfaceReseau interfaceReseau)
    {
        var adresse = interfaceReseau.Adresse;
        if (!ServeurCompagnon.EstReseauPrive(adresse) || adresse.AddressFamily != AddressFamily.InterNetwork)
            throw new ArgumentException(L.T("Seule une adresse IPv4 de réseau local privé est autorisée."), nameof(interfaceReseau));
        lock (_verrou)
        {
            _serveur?.Dispose();
            var s = new ServeurCompagnon(adresse, 0, TraiterPhotoAsync, Inactivite, null, interfaceReseau.Masque);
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
            ct.ThrowIfCancellationRequested();
            if (!DimensionsImageCompagnon.TryLire(octets, out int larg, out int haut)) return ResultatPhoto.Erreur("Image illisible (en-tête invalide).");
            if (!DimensionsImageCompagnon.Acceptable(larg, haut)) return ResultatPhoto.Erreur("Image trop grande en nombre de pixels.");
            using var flux = new MemoryStream(octets, false);
            using var brut = new Bitmap(flux);
            if (!DimensionsImageCompagnon.Acceptable(brut.Width, brut.Height)) return ResultatPhoto.Erreur(L.T("Image trop grande en nombre de pixels."));
            image = new Bitmap(brut); // copie détachée du flux
        }
        catch (Exception ex) when (ex is ArgumentException or System.Runtime.InteropServices.ExternalException or OutOfMemoryException)
        {
            return ResultatPhoto.Erreur(L.T("Cette photo n'a pas pu être lue (fichier corrompu ?)."));
        }
        if (ct.IsCancellationRequested) { image.Dispose(); ct.ThrowIfCancellationRequested(); }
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
