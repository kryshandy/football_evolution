using System.Drawing;
using System.Drawing.Imaging;
using System.Net;
using System.Net.Http;
using System.Text.Json;

namespace ScoutLink.Tests;

/// <summary>Compagnon mobile : jeton, validation des octets, arrêt automatique, limitation de débit et requêtes HTTP réelles sur 127.0.0.1.</summary>
public class CompagnonTests
{
    private static byte[] PngEnMemoire()
    {
        using var bmp = new Bitmap(40, 30);
        using var g = Graphics.FromImage(bmp);
        g.Clear(Color.White);
        using var ms = new MemoryStream();
        bmp.Save(ms, ImageFormat.Png);
        return ms.ToArray();
    }

    private static Task<ResultatPhoto> Faux(byte[] octets, TypeImageCompagnon type, CancellationToken ct) =>
        Task.FromResult(new ResultatPhoto(true, "ok", 82, false, "Style équilibré", new[] { new StatPhoto("Possession", "55") }));

    private static ServeurCompagnon Serveur(Func<DateTimeOffset>? horloge = null, TimeSpan? inactivite = null)
    {
        var s = new ServeurCompagnon(IPAddress.Loopback, 0, Faux, inactivite, horloge);
        s.Demarrer();
        return s;
    }

    private static HttpClient Client() => new() { Timeout = TimeSpan.FromSeconds(20) };

    private static ByteArrayContent Corps(byte[] o, string type = "image/png")
    {
        var c = new ByteArrayContent(o);
        c.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue(type);
        return c;
    }

    // ---------------------------------------------------------------- jeton

    [Fact]
    public void Jeton_AssezLongEtUnique()
    {
        var a = JetonCompagnon.Generer();
        var b = JetonCompagnon.Generer();
        Assert.NotEqual(a, b);
        Assert.True(a.Length >= 22, "au moins 128 bits encodés");
        Assert.Matches("^[A-Za-z0-9_-]+$", a);
    }

    [Fact]
    public void Jeton_Validation()
    {
        var j = JetonCompagnon.Generer();
        Assert.True(JetonCompagnon.Valider(j, j));
        Assert.False(JetonCompagnon.Valider(j, null));
        Assert.False(JetonCompagnon.Valider(j, ""));
        Assert.False(JetonCompagnon.Valider(j, j + "x"));
        Assert.False(JetonCompagnon.Valider(j, j[..^1] + (j[^1] == 'A' ? 'B' : 'A')));
        Assert.False(JetonCompagnon.Valider("", ""));
        Assert.False(JetonCompagnon.Valider(null, null));
    }

    [Fact]
    public void Jeton_RenouveleAChaqueDemarrage()
    {
        using var s = Serveur();
        var premier = s.Jeton;
        s.Arreter();
        Assert.Equal("", s.Jeton);
        s.Demarrer();
        Assert.NotEqual(premier, s.Jeton);
        Assert.NotEmpty(s.Jeton);
    }

    // ---------------------------------------------------------------- signature des octets

    [Fact]
    public void Signature_ReconnaitPngJpegHeicEtRejetteLeReste()
    {
        Assert.Equal(TypeImageCompagnon.Png, ValidationImageCompagnon.Detecter(PngEnMemoire()));
        Assert.Equal(TypeImageCompagnon.Jpeg, ValidationImageCompagnon.Detecter(new byte[] { 0xFF, 0xD8, 0xFF, 0xE0, 0, 0 }));
        var heic = new byte[16];
        System.Text.Encoding.ASCII.GetBytes("ftypheic").CopyTo(heic, 4);
        Assert.Equal(TypeImageCompagnon.Heic, ValidationImageCompagnon.Detecter(heic));
        Assert.Equal(TypeImageCompagnon.Inconnu, ValidationImageCompagnon.Detecter("MZ\u0090\0\u0003"u8.ToArray())); // exécutable
        Assert.Equal(TypeImageCompagnon.Inconnu, ValidationImageCompagnon.Detecter("<html></html>"u8.ToArray()));
        Assert.Equal(TypeImageCompagnon.Inconnu, ValidationImageCompagnon.Detecter(Array.Empty<byte>()));
    }

    // ---------------------------------------------------------------- arrêt automatique / débit

    [Fact]
    public void ArretAutomatique_ApresInactivite_HorlogeInjectee()
    {
        var maintenant = new DateTimeOffset(2026, 1, 1, 12, 0, 0, TimeSpan.Zero);
        using var s = Serveur(() => maintenant, TimeSpan.FromMinutes(15));
        string? raison = null;
        s.Arrete += r => raison = r;

        maintenant = maintenant.AddMinutes(14);
        Assert.False(s.VerifierInactivite());
        Assert.True(s.EnMarche);
        Assert.Equal(TimeSpan.FromMinutes(1), s.TempsRestant);

        maintenant = maintenant.AddMinutes(2);
        Assert.True(s.VerifierInactivite());
        Assert.False(s.EnMarche);
        Assert.Equal("inactivité", raison);
        Assert.Equal(TimeSpan.Zero, s.TempsRestant);
    }

    [Fact]
    public async Task Activite_RepousseLArretAutomatique()
    {
        var maintenant = new DateTimeOffset(2026, 1, 1, 12, 0, 0, TimeSpan.Zero);
        using var s = Serveur(() => maintenant, TimeSpan.FromMinutes(15));
        maintenant = maintenant.AddMinutes(10);
        using var http = Client();
        var rep = await http.GetAsync(s.Url);
        Assert.Equal(HttpStatusCode.OK, rep.StatusCode);
        maintenant = maintenant.AddMinutes(10);
        Assert.False(s.VerifierInactivite()); // 10 min depuis la dernière requête
        maintenant = maintenant.AddMinutes(6);
        Assert.True(s.VerifierInactivite());
    }

    [Fact]
    public void LimiteurDebit_FenetreGlissante()
    {
        var t = DateTimeOffset.UnixEpoch;
        var l = new LimiteurDebit(3, TimeSpan.FromMinutes(1), () => t);
        Assert.True(l.Autoriser("a")); Assert.True(l.Autoriser("a")); Assert.True(l.Autoriser("a"));
        Assert.False(l.Autoriser("a"));
        Assert.True(l.Autoriser("b"));
        t = t.AddSeconds(61);
        Assert.True(l.Autoriser("a"));
    }

    [Fact]
    public void ReseauPrive_RefuseLesAdressesPubliques()
    {
        Assert.True(ServeurCompagnon.EstReseauPrive(IPAddress.Parse("192.168.1.20")));
        Assert.True(ServeurCompagnon.EstReseauPrive(IPAddress.Parse("10.0.0.5")));
        Assert.True(ServeurCompagnon.EstReseauPrive(IPAddress.Parse("172.20.1.1")));
        Assert.False(ServeurCompagnon.EstReseauPrive(IPAddress.Parse("172.32.1.1")));
        Assert.False(ServeurCompagnon.EstReseauPrive(IPAddress.Parse("8.8.8.8")));
        Assert.Throws<ArgumentException>(() => CompagnonMobile.Demarrer(IPAddress.Parse("8.8.8.8")));
        Assert.Throws<ArgumentException>(() => CompagnonMobile.Demarrer(IPAddress.Any));
    }

    // ---------------------------------------------------------------- HTTP de bout en bout

    [Fact]
    public async Task Http_PageMobile_EnTetesDeSecurite()
    {
        using var s = Serveur();
        using var http = Client();
        var rep = await http.GetAsync(s.Url);
        Assert.Equal(HttpStatusCode.OK, rep.StatusCode);
        var html = await rep.Content.ReadAsStringAsync();
        Assert.Contains("capture=\"environment\"", html);
        Assert.DoesNotContain("http://", html.Replace("http://www.w3.org", "")); // aucune ressource externe
        Assert.DoesNotContain("https://", html);
        string csp = rep.Headers.GetValues("Content-Security-Policy").Single();
        Assert.StartsWith("default-src 'none'", csp);
        Assert.Contains("script-src 'nonce-", csp);
        string nonce = csp.Split("script-src 'nonce-")[1].Split('\'')[0];
        Assert.Contains($"nonce=\"{nonce}\"", html);
        Assert.Equal("nosniff", rep.Headers.GetValues("X-Content-Type-Options").Single());
        Assert.Equal("no-referrer", rep.Headers.GetValues("Referrer-Policy").Single());
        Assert.Contains("no-store", rep.Headers.GetValues("Cache-Control").Single());
    }

    [Theory]
    [InlineData("")]
    [InlineData("faux-jeton/")]
    [InlineData("faux-jeton/upload")]
    public async Task Http_JetonAbsentOuFaux_404(string chemin)
    {
        using var s = Serveur();
        using var http = Client();
        var racine = new Uri(new Uri(s.Url), "/");
        Assert.Equal(HttpStatusCode.NotFound, (await http.GetAsync(new Uri(racine, chemin))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await http.PostAsync(new Uri(racine, chemin + "upload"), Corps(PngEnMemoire()))).StatusCode);
    }

    [Fact]
    public async Task Http_UploadPng_RenvoieLeResume()
    {
        using var s = Serveur();
        using var http = Client();
        var rep = await http.PostAsync(s.Url + "upload", Corps(PngEnMemoire()));
        Assert.Equal(HttpStatusCode.OK, rep.StatusCode);
        Assert.Equal("application/json", rep.Content.Headers.ContentType?.MediaType);
        Assert.Equal("nosniff", rep.Headers.GetValues("X-Content-Type-Options").Single());
        using var doc = JsonDocument.Parse(await rep.Content.ReadAsStringAsync());
        Assert.True(doc.RootElement.GetProperty("ok").GetBoolean());
        Assert.Equal(82, doc.RootElement.GetProperty("confiance").GetInt32());
        Assert.Equal("Possession", doc.RootElement.GetProperty("stats")[0].GetProperty("nom").GetString());
        Assert.Equal(1, s.PhotosRecues);
    }

    [Fact]
    public async Task Http_UploadNonImage_415_SansAppelerLeTraitement()
    {
        int appels = 0;
        var s = new ServeurCompagnon(IPAddress.Loopback, 0, (_, _, _) => { appels++; return Task.FromResult(ResultatPhoto.Erreur("x")); });
        s.Demarrer();
        using var _ = s;
        using var http = Client();
        // Content-Type mensonger : seule la signature des octets compte.
        var rep = await http.PostAsync(s.Url + "upload", Corps("MZ exécutable déguisé"u8.ToArray(), "image/png"));
        Assert.Equal(HttpStatusCode.UnsupportedMediaType, rep.StatusCode);
        using var doc = JsonDocument.Parse(await rep.Content.ReadAsStringAsync());
        Assert.False(doc.RootElement.GetProperty("ok").GetBoolean());
        Assert.Contains("JPEG ou PNG", doc.RootElement.GetProperty("message").GetString());
        Assert.Equal(0, appels);
        Assert.Equal(0, s.PhotosRecues);
    }

    [Fact]
    public async Task Http_UploadTropGros_413()
    {
        using var s = Serveur();
        using var http = Client();
        var gros = new byte[ServeurCompagnon.TailleMax + 1];
        PngEnMemoire().CopyTo(gros, 0);
        HttpResponseMessage? rep = null;
        try { rep = await http.PostAsync(s.Url + "upload", Corps(gros)); }
        catch (HttpRequestException) { /* le serveur peut fermer la connexion avant la fin de l'envoi : refus tout aussi valable */ }
        if (rep != null) Assert.Equal(HttpStatusCode.RequestEntityTooLarge, rep.StatusCode);
        Assert.Equal(0, s.PhotosRecues);
    }

    [Fact]
    public async Task Http_ArretManuel_FermeLePort()
    {
        var s = Serveur();
        var url = s.Url;
        s.Arreter();
        using var http = Client();
        await Assert.ThrowsAsync<HttpRequestException>(() => http.GetAsync(url));
    }

    [Fact]
    public void Resume_ErreurSiAucuneStat()
    {
        var c = new CaptureJeu(1, "2026-01-01 10:00:00", "FC", "mobile", null, 0, false, null, "boum");
        var r = CompagnonMobile.Resumer(c);
        Assert.False(r.Ok);
        Assert.Equal("boum", r.Message);
    }

    [Fact]
    public void CodeQr_ContientLaZoneDeSilence()
    {
        using var gen = new QRCoder.QRCodeGenerator();
        using var d = gen.CreateQrCode("http://192.168.1.20:50000/abcdefghijklmnopqrstuvwxyz012345/", QRCoder.QRCodeGenerator.ECCLevel.M);
        var m = d.ModuleMatrix;
        for (int i = 0; i < 4; i++)
            for (int x = 0; x < m.Count; x++) { Assert.False(m[i][x]); Assert.False(m[x][i]); Assert.False(m[m.Count - 1 - i][x]); }
    }

    // ---------------------------------------------------------------- durcissement (audit)

    private static byte[] EnteteFauxPng(uint l, uint h)
    {
        var o = new List<byte> { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 13, (byte)'I', (byte)'H', (byte)'D', (byte)'R' };
        foreach (var v in new[] { l, h }) o.AddRange(new[] { (byte)(v >> 24), (byte)(v >> 16), (byte)(v >> 8), (byte)v });
        o.AddRange(new byte[16]);
        return o.ToArray();
    }

    private static byte[] EnteteFauxJpeg(int l, int h, byte marqueur = 0xC0)
    {
        var o = new List<byte> { 0xFF, 0xD8, 0xFF, 0xE0, 0, 16 };
        o.AddRange(new byte[14]);
        o.AddRange(new byte[] { 0xFF, marqueur, 0, 17, 8, (byte)(h >> 8), (byte)h, (byte)(l >> 8), (byte)l, 3 });
        o.AddRange(new byte[9]);
        return o.ToArray();
    }

    [Fact]
    public void SousReseau_MemeSousReseauOk_AutreRefuse_BoucleOk()
    {
        var local = IPAddress.Parse("192.168.1.20");
        var masque = IPAddress.Parse("255.255.255.0");
        Assert.True(ServeurCompagnon.MemeSousReseau(IPAddress.Parse("192.168.1.77"), local, masque));
        Assert.False(ServeurCompagnon.MemeSousReseau(IPAddress.Parse("192.168.2.77"), local, masque));
        Assert.False(ServeurCompagnon.MemeSousReseau(IPAddress.Parse("10.0.0.5"), local, masque));
        Assert.False(ServeurCompagnon.MemeSousReseau(IPAddress.Parse("8.8.8.8"), local, masque));
        Assert.True(ServeurCompagnon.MemeSousReseau(IPAddress.Loopback, local, masque));
        Assert.True(ServeurCompagnon.MemeSousReseau(IPAddress.Loopback.MapToIPv6(), local, masque));
        Assert.True(ServeurCompagnon.MemeSousReseau(IPAddress.Parse("192.168.1.9").MapToIPv6(), local, masque));
        Assert.False(ServeurCompagnon.MemeSousReseau(IPAddress.Parse("192.168.1.9"), local, null)); // sans masque : boucle uniquement
        Assert.True(ServeurCompagnon.MemeSousReseau(IPAddress.Parse("10.1.200.3"), IPAddress.Parse("10.1.0.4"), IPAddress.Parse("255.255.0.0")));
    }

    [Theory]
    [InlineData(131, "Teredo")]
    [InlineData(6, "Hyper-V Virtual Ethernet Adapter")]
    [InlineData(6, "TAP-Windows Adapter V9")]
    [InlineData(6, "Tailscale Tunnel")]
    [InlineData(6, "VMware Virtual Ethernet Adapter")]
    [InlineData(23, "Connexion")]
    public void Interfaces_VpnEtVirtuellesExclues(int type, string description)
    {
        Assert.True(CompagnonMobile.EstInterfaceExclue((System.Net.NetworkInformation.NetworkInterfaceType)type, description));
    }

    [Fact]
    public void Interfaces_WifiEtEthernetConserves()
    {
        Assert.False(CompagnonMobile.EstInterfaceExclue(System.Net.NetworkInformation.NetworkInterfaceType.Wireless80211, "Intel(R) Wi-Fi 6 AX201 160MHz"));
        Assert.False(CompagnonMobile.EstInterfaceExclue(System.Net.NetworkInformation.NetworkInterfaceType.Ethernet, "Realtek PCIe GbE Family Controller"));
    }

    [Fact]
    public void Dimensions_PngEtJpeg_Lues()
    {
        Assert.True(DimensionsImageCompagnon.TryLire(EnteteFauxPng(1920, 1080), out int l, out int h));
        Assert.Equal((1920, 1080), (l, h));
        Assert.True(DimensionsImageCompagnon.TryLire(EnteteFauxJpeg(4032, 3024), out l, out h));
        Assert.Equal((4032, 3024), (l, h));
        Assert.True(DimensionsImageCompagnon.TryLire(EnteteFauxJpeg(800, 600, 0xC2), out l, out h)); // progressif
        Assert.Equal((800, 600), (l, h));
        Assert.True(DimensionsImageCompagnon.TryLire(PngEnMemoire(), out l, out h));
        Assert.Equal((40, 30), (l, h));
    }

    [Fact]
    public void Dimensions_TropGrandesOuFormatInconnu_Refuses()
    {
        Assert.True(DimensionsImageCompagnon.TryLire(EnteteFauxPng(8000, 6000), out int l, out int h));
        Assert.False(DimensionsImageCompagnon.Acceptable(l, h)); // 48 Mpx
        Assert.False(DimensionsImageCompagnon.Acceptable(9000, 100)); // côté > 8192
        Assert.True(DimensionsImageCompagnon.Acceptable(6000, 4000)); // 24 Mpx pile
        Assert.False(DimensionsImageCompagnon.Acceptable(0, 10));
        Assert.False(DimensionsImageCompagnon.TryLire(new byte[] { 0x47, 0x49, 0x46, 0x38, 0x39, 0x61, 1, 0, 1, 0 }, out _, out _)); // GIF
        Assert.False(DimensionsImageCompagnon.TryLire(Array.Empty<byte>(), out _, out _));
        Assert.False(DimensionsImageCompagnon.TryLire(EnteteFauxPng(1, 1)[..20], out _, out _)); // tronqué
        Assert.False(DimensionsImageCompagnon.TryLire(new byte[] { 0xFF, 0xD8, 0xFF, 0xDA, 0, 2 }, out _, out _)); // pas de SOF
    }

    [Fact]
    public async Task DureeAbsolue_ArreteLeServeurMemeAvecActivite()
    {
        var maintenant = new DateTimeOffset(2026, 1, 1, 12, 0, 0, TimeSpan.Zero);
        using var s = Serveur(() => maintenant, TimeSpan.FromMinutes(15));
        string? raison = null;
        s.Arrete += r => raison = r;
        Assert.Equal(TimeSpan.FromMinutes(15), s.TempsRestant);

        for (int i = 0; i < 5; i++) // de l'activité toutes les 10 min ne repousse que l'inactivité
        {
            maintenant = maintenant.AddMinutes(10);
            using (var http = Client()) Assert.Equal(HttpStatusCode.OK, (await http.GetAsync(s.Url)).StatusCode);
            Assert.False(s.VerifierInactivite());
        }
        Assert.Equal(TimeSpan.FromMinutes(10), s.TempsRestant); // 50 min écoulées : borne absolue
        maintenant = maintenant.AddMinutes(10);
        Assert.True(s.VerifierInactivite());
        Assert.Equal("durée maximale", raison);
        Assert.False(s.EnMarche);
    }

    [Fact]
    public void LimiteurDebit_EvinceLesEntreesExpireesSansToutVider()
    {
        var t = DateTimeOffset.UnixEpoch;
        var l = new LimiteurDebit(5, TimeSpan.FromMinutes(1), () => t);
        for (int i = 0; i < 300; i++) l.Autoriser("vieux" + i);
        t = t.AddSeconds(30);
        for (int i = 0; i < 150; i++) l.Autoriser("recent" + i);
        t = t.AddSeconds(40); // les « vieux » ont expiré, les « recent » sont encore dans la fenêtre
        for (int i = 0; i < 100; i++) l.Autoriser("tardif" + i); // dépasse 500 clés : purge des seules entrées expirées
        Assert.Equal(250, l.Taille); // 150 + 100 : rien de valide n'est perdu (pas de Clear)
        for (int i = 0; i < 4; i++) Assert.True(l.Autoriser("recent1"));
        Assert.False(l.Autoriser("recent1")); // historique conservé
    }

    [Fact]
    public async Task Http_ImageTropGrande_413_SansAppelerLeTraitement()
    {
        int appels = 0;
        using var s = new ServeurCompagnon(IPAddress.Loopback, 0, (_, _, _) => { appels++; return Task.FromResult(ResultatPhoto.Erreur("x")); });
        s.Demarrer();
        using var http = Client();
        var rep = await http.PostAsync(s.Url + "upload", Corps(EnteteFauxPng(30000, 30000)));
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, rep.StatusCode);
        Assert.Equal(0, appels);
    }

    [Fact]
    public async Task Http_AnalyseDejaEnCours_429()
    {
        var bloque = new TaskCompletionSource<ResultatPhoto>();
        var demarre = new TaskCompletionSource();
        using var s = new ServeurCompagnon(IPAddress.Loopback, 0, async (_, _, _) => { demarre.TrySetResult(); return await bloque.Task; });
        s.Demarrer();
        using var http = Client();
        var premiere = http.PostAsync(s.Url + "upload", Corps(PngEnMemoire()));
        await demarre.Task.WaitAsync(TimeSpan.FromSeconds(10));
        var seconde = await http.PostAsync(s.Url + "upload", Corps(PngEnMemoire()));
        Assert.Equal((HttpStatusCode)429, seconde.StatusCode);
        bloque.SetResult(new ResultatPhoto(true, "ok", 80, false, null, Array.Empty<StatPhoto>()));
        Assert.Equal(HttpStatusCode.OK, (await premiere).StatusCode);
    }
}
