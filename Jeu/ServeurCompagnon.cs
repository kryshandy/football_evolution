using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ScoutLink.Ui;

/// <summary>Type d'image accepté par le compagnon mobile (détecté par la signature des octets).</summary>
public enum TypeImageCompagnon { Inconnu, Jpeg, Png, Heic }

/// <summary>Statistique reconnue, renvoyée au téléphone.</summary>
public sealed record StatPhoto(string Nom, string Valeur);

/// <summary>Résultat d'analyse d'une photo reçue (sérialisé en JSON pour la page mobile).</summary>
public sealed record ResultatPhoto(bool Ok, string Message, int Confiance, bool Enregistree, string? Resume, IReadOnlyList<StatPhoto> Stats)
{
    public static ResultatPhoto Erreur(string message) => new(false, message, 0, false, null, Array.Empty<StatPhoto>());
}

/// <summary>Jeton d'accès aléatoire (cryptographique) et comparaison en temps constant.</summary>
public static class JetonCompagnon
{
    /// <summary>24 octets aléatoires (192 bits), encodés en base64url (32 caractères sûrs pour une URL).</summary>
    public static string Generer() => Base64Url(RandomNumberGenerator.GetBytes(24));

    public static bool Valider(string? attendu, string? fourni)
    {
        if (string.IsNullOrEmpty(attendu) || string.IsNullOrEmpty(fourni)) return false;
        return CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(attendu), Encoding.UTF8.GetBytes(fourni));
    }

    private static string Base64Url(byte[] o) => Convert.ToBase64String(o).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}

/// <summary>Validation d'un fichier reçu : la signature des octets fait foi, jamais l'extension ni le Content-Type.</summary>
public static class ValidationImageCompagnon
{
    public static TypeImageCompagnon Detecter(ReadOnlySpan<byte> o)
    {
        if (o.Length >= 3 && o[0] == 0xFF && o[1] == 0xD8 && o[2] == 0xFF) return TypeImageCompagnon.Jpeg;
        if (o.Length >= 8 && o[0] == 0x89 && o[1] == 0x50 && o[2] == 0x4E && o[3] == 0x47 && o[4] == 0x0D && o[5] == 0x0A && o[6] == 0x1A && o[7] == 0x0A)
            return TypeImageCompagnon.Png;
        if (o.Length >= 12 && o[4] == (byte)'f' && o[5] == (byte)'t' && o[6] == (byte)'y' && o[7] == (byte)'p')
        {
            string marque = Encoding.ASCII.GetString(o.Slice(8, 4));
            if (marque is "heic" or "heix" or "hevc" or "hevx" or "mif1" or "msf1") return TypeImageCompagnon.Heic;
        }
        return TypeImageCompagnon.Inconnu;
    }
}

/// <summary>Limiteur de débit à fenêtre glissante par clé (adresse IP), horloge injectable.</summary>
public sealed class LimiteurDebit
{
    private readonly int _max;
    private readonly TimeSpan _fenetre;
    private readonly Func<DateTimeOffset> _horloge;
    private readonly Dictionary<string, Queue<DateTimeOffset>> _historique = new();
    private readonly object _verrou = new();

    public LimiteurDebit(int max, TimeSpan fenetre, Func<DateTimeOffset> horloge) { _max = max; _fenetre = fenetre; _horloge = horloge; }

    public bool Autoriser(string cle)
    {
        var now = _horloge();
        lock (_verrou)
        {
            if (_historique.Count > 500) _historique.Clear(); // borne mémoire (réseau local : très improbable)
            if (!_historique.TryGetValue(cle, out var q)) _historique[cle] = q = new Queue<DateTimeOffset>();
            while (q.Count > 0 && now - q.Peek() >= _fenetre) q.Dequeue();
            if (q.Count >= _max) return false;
            q.Enqueue(now);
            return true;
        }
    }
}

/// <summary>
/// Petit serveur HTTP/1.1 minimal sur <see cref="TcpListener"/> pour le compagnon mobile.
/// Pas de droits administrateur (contrairement à HttpListener hors localhost), aucune dépendance.
/// Borné : en-têtes ≤ 8 Ko, corps ≤ <see cref="TailleMax"/>, délais de lecture, connexions simultanées limitées,
/// pairs limités aux adresses privées, Connection: close, pas de chunked/keep-alive/WebSocket.
/// </summary>
public sealed class ServeurCompagnon : IDisposable
{
    public const int TailleMax = 15 * 1024 * 1024;
    private const int MaxEntetes = 8192;
    private const int MaxConnexions = 8;

    private readonly IPAddress _ip;
    private readonly int _portDemande;
    private readonly Func<DateTimeOffset> _horloge;
    private readonly TimeSpan _inactivite;
    private readonly Func<byte[], TypeImageCompagnon, CancellationToken, Task<ResultatPhoto>> _traiter;
    private readonly SemaphoreSlim _connexions = new(MaxConnexions);
    private readonly SemaphoreSlim _analyse = new(1); // l'OCR est lourd : une photo à la fois
    private readonly LimiteurDebit _limiteGlobal;
    private readonly LimiteurDebit _limiteUpload;
    private readonly object _verrou = new();
    private TcpListener? _ecouteur;
    private CancellationTokenSource? _cts;
    private Timer? _minuteur;
    private DateTimeOffset _derniereActivite;
    private int _photos;
    private int _arrete = 1;
    private volatile string _jeton = "";

    public ServeurCompagnon(IPAddress ip, int port, Func<byte[], TypeImageCompagnon, CancellationToken, Task<ResultatPhoto>> traiter,
        TimeSpan? inactivite = null, Func<DateTimeOffset>? horloge = null)
    {
        _ip = ip; _portDemande = port; _traiter = traiter;
        _inactivite = inactivite ?? TimeSpan.FromMinutes(15);
        _horloge = horloge ?? (() => DateTimeOffset.UtcNow);
        _limiteGlobal = new LimiteurDebit(120, TimeSpan.FromMinutes(1), _horloge);
        _limiteUpload = new LimiteurDebit(12, TimeSpan.FromMinutes(1), _horloge);
    }

    public string Jeton => _jeton;
    public int Port { get; private set; }
    public bool EnMarche => Volatile.Read(ref _arrete) == 0;
    public int PhotosRecues => Volatile.Read(ref _photos);
    public string Url => $"http://{_ip}:{Port}/{_jeton}/";
    public TimeSpan TempsRestant => EnMarche ? Max(TimeSpan.Zero, _inactivite - (_horloge() - _derniereActivite)) : TimeSpan.Zero;

    /// <summary>Levé à l'arrêt (raison : « manuel », « inactivité » ou « fermeture »).</summary>
    public event Action<string>? Arrete;
    /// <summary>Levé à chaque photo reçue et à chaque changement d'état utile à l'affichage.</summary>
    public event Action? Changement;

    private static TimeSpan Max(TimeSpan a, TimeSpan b) => a > b ? a : b;

    /// <summary>Démarre l'écoute. Un nouveau jeton est généré à chaque démarrage.</summary>
    public void Demarrer()
    {
        lock (_verrou)
        {
            if (EnMarche) return;
            _ecouteur = new TcpListener(_ip, _portDemande);
            _ecouteur.Start(16);
            _jeton = JetonCompagnon.Generer();
            _photos = 0;
            Port = ((IPEndPoint)_ecouteur.LocalEndpoint).Port;
            _derniereActivite = _horloge();
            _cts = new CancellationTokenSource();
            Volatile.Write(ref _arrete, 0);
            var ct = _cts.Token;
            var ecouteur = _ecouteur;
            _ = Task.Run(() => BoucleAsync(ecouteur, ct));
            _minuteur = new Timer(_ => VerifierInactivite(), null, TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(5));
        }
    }

    /// <summary>Arrête le serveur si le délai d'inactivité est dépassé (appelé par un minuteur ; public pour les tests).</summary>
    public bool VerifierInactivite()
    {
        if (!EnMarche) return false;
        if (_horloge() - _derniereActivite < _inactivite) return false;
        Arreter("inactivité");
        return true;
    }

    public void Arreter(string raison = "manuel")
    {
        lock (_verrou)
        {
            if (Interlocked.Exchange(ref _arrete, 1) == 1) return;
            _minuteur?.Dispose(); _minuteur = null;
            try { _cts?.Cancel(); } catch (ObjectDisposedException) { /* déjà arrêté */ }
            try { _ecouteur?.Stop(); } catch (SocketException) { /* déjà fermé */ }
            _ecouteur = null;
            _jeton = ""; // le lien devient immédiatement invalide
        }
        Arrete?.Invoke(raison);
        Changement?.Invoke();
    }

    public void Dispose() => Arreter("fermeture");

    private async Task BoucleAsync(TcpListener ecouteur, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            TcpClient client;
            try { client = await ecouteur.AcceptTcpClientAsync(ct).ConfigureAwait(false); }
            catch (Exception ex) when (ex is OperationCanceledException or ObjectDisposedException or SocketException) { return; }
            if (!_connexions.Wait(0, CancellationToken.None)) { client.Dispose(); continue; }
            _ = Task.Run(async () =>
            {
                try { await ClientAsync(client, ct).ConfigureAwait(false); }
                catch (Exception ex) when (ex is IOException or SocketException or OperationCanceledException or ObjectDisposedException) { /* pair déconnecté ou arrêt */ }
                catch (Exception ex) { Journal.Erreur("Compagnon mobile : requête", ex); }
                finally { client.Dispose(); _connexions.Release(); }
            }, CancellationToken.None);
        }
    }

    /// <summary>Seules les adresses du réseau local (privées, lien local, boucle) sont servies.</summary>
    public static bool EstReseauPrive(IPAddress ip)
    {
        if (ip.IsIPv4MappedToIPv6) ip = ip.MapToIPv4();
        if (IPAddress.IsLoopback(ip)) return true;
        if (ip.AddressFamily != AddressFamily.InterNetwork) return false;
        var b = ip.GetAddressBytes();
        return b[0] == 10 || (b[0] == 172 && b[1] is >= 16 and <= 31) || (b[0] == 192 && b[1] == 168) || (b[0] == 169 && b[1] == 254);
    }

    private static readonly byte[] CorpsIntrouvable = Encoding.UTF8.GetBytes(L.T("Introuvable."));

    private async Task ClientAsync(TcpClient client, CancellationToken arret)
    {
        var pair = (client.Client.RemoteEndPoint as IPEndPoint)?.Address;
        if (pair == null || !EstReseauPrive(pair)) return;
        var flux = client.GetStream();
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(arret);
        cts.CancelAfter(TimeSpan.FromSeconds(10));

        // --- en-têtes
        var tampon = new byte[MaxEntetes];
        int n = 0, fin = -1;
        while (fin < 0)
        {
            if (n == tampon.Length) { await Texte(flux, 431, L.T("En-têtes trop volumineux."), cts.Token); return; }
            int r = await flux.ReadAsync(tampon.AsMemory(n), cts.Token).ConfigureAwait(false);
            if (r == 0) return;
            int debut = Math.Max(0, n - 3);
            n += r;
            fin = tampon.AsSpan(debut, n - debut).IndexOf("\r\n\r\n"u8);
            if (fin >= 0) fin += debut;
        }
        var lignes = Encoding.Latin1.GetString(tampon, 0, fin).Split("\r\n");
        var requete = lignes[0].Split(' ');
        if (requete.Length != 3 || !requete[2].StartsWith("HTTP/1.", StringComparison.Ordinal))
        { await Texte(flux, 400, L.T("Requête invalide."), cts.Token); return; }
        string methode = requete[0], cible = requete[1];
        long longueur = -1;
        bool chunked = false;
        foreach (var l in lignes.Skip(1))
        {
            int deux = l.IndexOf(':');
            if (deux <= 0) continue;
            string nom = l[..deux].Trim(), val = l[(deux + 1)..].Trim();
            if (nom.Equals("Content-Length", StringComparison.OrdinalIgnoreCase)) { if (!long.TryParse(val, out longueur) || longueur < 0) longueur = -2; }
            else if (nom.Equals("Transfer-Encoding", StringComparison.OrdinalIgnoreCase)) chunked = true;
        }

        // --- routage : tout ce qui n'est pas /{jeton}/ ou /{jeton}/upload donne le même 404 (aucune fuite d'information)
        string chemin = cible.Split('?', 2)[0];
        var seg = chemin.TrimStart('/').Split('/', 3);
        string jeton = _jeton;
        if (!_limiteGlobal.Autoriser(pair.ToString()))
        { await Texte(flux, 429, L.T("Trop de requêtes."), cts.Token); return; }
        string action = seg.Length > 1 ? seg[1] : "";
        if (!JetonCompagnon.Valider(jeton, seg[0]) || seg.Length > 2 || action is not ("" or "upload"))
        { await ReponseAsync(flux, 404, "text/plain; charset=utf-8", CorpsIntrouvable, cts.Token); return; }
        Activite();

        if (action == "")
        {
            if (methode != "GET") { await Texte(flux, 405, L.T("Méthode non autorisée."), cts.Token); return; }
            string nonce = Convert.ToBase64String(RandomNumberGenerator.GetBytes(16));
            var page = Encoding.UTF8.GetBytes(PageMobile.Html(nonce, "/" + jeton + "/upload", TailleMax / (1024 * 1024)));
            await ReponseAsync(flux, 200, "text/html; charset=utf-8", page, cts.Token, nonce);
            return;
        }

        // --- upload
        if (methode != "POST") { await Texte(flux, 405, L.T("Méthode non autorisée."), cts.Token); return; }
        if (!_limiteUpload.Autoriser(pair.ToString()))
        { await Json(flux, 429, ResultatPhoto.Erreur(L.T("Trop de photos envoyées en peu de temps. Patientez une minute.")), cts.Token); return; }
        if (chunked || longueur == -1) { await Json(flux, 411, ResultatPhoto.Erreur(L.T("Envoi invalide (taille manquante).")), cts.Token); return; }
        if (longueur < 0 || longueur > TailleMax)
        { await Json(flux, 413, ResultatPhoto.Erreur($"Photo trop volumineuse ({TailleMax / (1024 * 1024)} Mo maximum)."), cts.Token); return; }

        cts.CancelAfter(TimeSpan.FromSeconds(90));
        var corps = new byte[longueur];
        int deja = Math.Min(n - (fin + 4), corps.Length);
        if (deja > 0) Buffer.BlockCopy(tampon, fin + 4, corps, 0, deja);
        while (deja < corps.Length)
        {
            int r = await flux.ReadAsync(corps.AsMemory(deja), cts.Token).ConfigureAwait(false);
            if (r == 0) return;
            deja += r;
        }
        Activite();

        var type = ValidationImageCompagnon.Detecter(corps);
        if (type == TypeImageCompagnon.Heic)
        { await Json(flux, 415, ResultatPhoto.Erreur(L.T("Format HEIC non pris en charge. Réglez l'appareil photo sur « Le plus compatible » (JPEG) et réessayez.")), cts.Token); return; }
        if (type == TypeImageCompagnon.Inconnu)
        { await Json(flux, 415, ResultatPhoto.Erreur(L.T("Ce fichier n'est pas une photo JPEG ou PNG.")), cts.Token); return; }

        Interlocked.Increment(ref _photos);
        Changement?.Invoke();
        ResultatPhoto res;
        try
        {
            await _analyse.WaitAsync(arret).ConfigureAwait(false);
            try { res = await _traiter(corps, type, arret).ConfigureAwait(false); }
            finally { _analyse.Release(); }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Journal.Erreur("Compagnon mobile : analyse", ex);
            res = ResultatPhoto.Erreur(L.T("L'analyse de la photo a échoué sur le PC."));
        }
        Activite();
        Changement?.Invoke();
        // L'analyse peut dépasser le délai de lecture : on répond avec un délai d'écriture neuf.
        using var ctsRep = CancellationTokenSource.CreateLinkedTokenSource(arret);
        ctsRep.CancelAfter(TimeSpan.FromSeconds(15));
        await Json(flux, 200, res, ctsRep.Token);
    }

    private void Activite() { _derniereActivite = _horloge(); }

    private static readonly JsonSerializerOptions OptionsJson = new(JsonSerializerDefaults.Web);

    private static Task Json(NetworkStream flux, int statut, ResultatPhoto r, CancellationToken ct) =>
        ReponseAsync(flux, statut, "application/json; charset=utf-8", JsonSerializer.SerializeToUtf8Bytes(r, OptionsJson), ct);

    private static Task Texte(NetworkStream flux, int statut, string texte, CancellationToken ct) =>
        ReponseAsync(flux, statut, "text/plain; charset=utf-8", Encoding.UTF8.GetBytes(texte), ct);

    private static async Task ReponseAsync(NetworkStream flux, int statut, string type, byte[] corps, CancellationToken ct, string? nonce = null)
    {
        string raison = statut switch
        {
            200 => "OK", 400 => "Bad Request", 404 => "Not Found", 405 => "Method Not Allowed", 411 => "Length Required",
            413 => "Payload Too Large", 415 => "Unsupported Media Type", 429 => "Too Many Requests", 431 => "Request Header Fields Too Large", _ => "Error"
        };
        string csp = nonce == null
            ? "default-src 'none'; frame-ancestors 'none'; base-uri 'none'; form-action 'none'"
            : $"default-src 'none'; script-src 'nonce-{nonce}'; style-src 'nonce-{nonce}'; img-src blob:; connect-src 'self'; frame-ancestors 'none'; base-uri 'none'; form-action 'none'";
        var entete = new StringBuilder()
            .Append("HTTP/1.1 ").Append(statut).Append(' ').Append(raison).Append("\r\n")
            .Append("Content-Type: ").Append(type).Append("\r\n")
            .Append("Content-Length: ").Append(corps.Length).Append("\r\n")
            .Append("Content-Security-Policy: ").Append(csp).Append("\r\n")
            .Append("X-Content-Type-Options: nosniff\r\n")
            .Append("Referrer-Policy: no-referrer\r\n")
            .Append("Cache-Control: no-store\r\n")
            .Append("X-Frame-Options: DENY\r\n")
            .Append("Connection: close\r\n\r\n");
        await flux.WriteAsync(Encoding.ASCII.GetBytes(entete.ToString()), ct).ConfigureAwait(false);
        await flux.WriteAsync(corps, ct).ConfigureAwait(false);
        await flux.FlushAsync(ct).ConfigureAwait(false);
    }
}
