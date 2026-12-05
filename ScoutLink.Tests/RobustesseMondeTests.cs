namespace ScoutLink.Tests;

/// <summary>Robustesse de l'Observatoire : fichiers corrompus, alertes supprimées, CSV hors limites, téléchargement borné.</summary>
public class RobustesseMondeTests
{
    private static string Dossier() =>
        Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "sl-robuste-" + Guid.NewGuid().ToString("N"))).FullName;

    private static AlerteMonde A(string id) => new() { Id = id, RegleId = "r", Message = "Alerte " + id };

    [Fact]
    public void ReglesCorrompuesRestaureesDepuisBak()
    {
        string d = Dossier();
        ServiceAlertes.ConfigurerStockage(d);
        string chemin = Path.Combine(d, "alertes-regles.json");
        var utilisateur = new List<RegleAlerte> { new() { Type = TypeRegleAlerte.Transfert, Cible = CibleAlerte.Suivis } };
        ServiceAlertes.EnregistrerRegles(utilisateur);
        File.Copy(chemin, chemin + ".bak", true);
        File.WriteAllText(chemin, "{ pas du json");

        var lues = ServiceAlertes.Regles();

        Assert.Single(lues);
        Assert.Equal(TypeRegleAlerte.Transfert, lues[0].Type);
        Assert.DoesNotContain("pas du json", File.ReadAllText(chemin));
        Assert.Empty(Directory.GetFiles(d, "*.corrompu-*"));
    }

    [Fact]
    public void ReglesEtBakCorrompusMisesDeCoteSansEcraserLeBak()
    {
        string d = Dossier();
        ServiceAlertes.ConfigurerStockage(d);
        string chemin = Path.Combine(d, "alertes-regles.json");
        File.WriteAllText(chemin, "corrompu principal");
        File.WriteAllText(chemin + ".bak", "corrompu secours");

        var lues = ServiceAlertes.Regles();

        Assert.Equal(ServiceAlertes.ReglesParDefaut().Count, lues.Count);
        var quarantaine = Assert.Single(Directory.GetFiles(d, "alertes-regles.json.corrompu-*"));
        Assert.Equal("corrompu principal", File.ReadAllText(quarantaine));
        Assert.Equal("corrompu secours", File.ReadAllText(chemin + ".bak"));
    }

    [Fact]
    public void AlertesCorrompuesRestaureesDepuisBak()
    {
        string d = Dossier();
        ServiceAlertes.ConfigurerStockage(d);
        string chemin = Path.Combine(d, "alertes.json");
        ServiceAlertes.AjouterAlertes(new[] { A("a1") });
        ServiceAlertes.AjouterAlertes(new[] { A("a2") }); // crée un .bak contenant a1
        File.WriteAllText(chemin, "]]]");

        var l = ServiceAlertes.Alertes();

        Assert.Equal("a1", Assert.Single(l).Id);
    }

    [Fact]
    public void AlerteSupprimeeNEstPasRessuscitee()
    {
        ServiceAlertes.ConfigurerStockage(Dossier());
        ServiceAlertes.AjouterAlertes(new[] { A("x1"), A("x2") });
        ServiceAlertes.MarquerLue("x1");
        Assert.Equal(1, ServiceAlertes.SupprimerLues());

        var reajoutees = ServiceAlertes.AjouterAlertes(new[] { A("x1"), A("x2"), A("x3") });

        Assert.Equal("x3", Assert.Single(reajoutees).Id);
        Assert.DoesNotContain(ServiceAlertes.Alertes(), a => a.Id == "x1");
    }

    [Fact]
    public void CsvChampTropLongOuTropDeChampsIgnores()
    {
        string trop = new('z', LecteurCsv.TailleMaxChamp + 10);
        string manyFields = string.Join(",", Enumerable.Range(0, LecteurCsv.NbMaxChamps + 5));
        string csv = $"id,nom\n1,ok\n2,\"{trop}\"\n{manyFields}\n3,fin\n";
        using var l = new LecteurCsv(new StringReader(csv));

        var ids = new List<string>();
        while (l.Suivant()) ids.Add(l.Texte("id"));

        Assert.Equal(new[] { "1", "3" }, ids);
        Assert.Equal(2, l.EnregistrementsIgnores);
    }

    [Fact]
    public async Task FichierPartielSupprimeQuandLeFluxEstTropGros()
    {
        string d = Dossier();
        string cible = Path.Combine(d, "x.csv.gz");
        await Assert.ThrowsAsync<InvalidDataException>(() =>
            ImportMonde.EcrireBorneAsync(new MemoryStream(new byte[300_000]), cible, null, 100_000, CancellationToken.None));
        Assert.False(File.Exists(cible + ".part"));
        Assert.False(File.Exists(cible));
    }

    [Fact]
    public async Task TailleAnnonceeTropGrandeRefuseeSansFichier()
    {
        string cible = Path.Combine(Dossier(), "y.csv.gz");
        await Assert.ThrowsAsync<InvalidDataException>(() =>
            ImportMonde.EcrireBorneAsync(new MemoryStream(new byte[10]), cible, 5_000_000, 1_000_000, CancellationToken.None));
        Assert.False(File.Exists(cible + ".part"));
    }

    private sealed class FluxQuiEchoue : Stream
    {
        private int _n;
        public override int Read(byte[] b, int o, int c) => throw new NotSupportedException();
        public override ValueTask<int> ReadAsync(Memory<byte> m, CancellationToken ct = default)
        {
            if (_n++ == 0) { m.Span[0] = 1; return new ValueTask<int>(1); }
            throw new IOException("coupure réseau");
        }
        public override bool CanRead => true; public override bool CanSeek => false; public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override long Seek(long o, SeekOrigin so) => throw new NotSupportedException();
        public override void SetLength(long v) => throw new NotSupportedException();
        public override void Write(byte[] b, int o, int c) => throw new NotSupportedException();
    }

    [Fact]
    public async Task FichierPartielSupprimeApresCoupureReseau()
    {
        string cible = Path.Combine(Dossier(), "z.csv.gz");
        await Assert.ThrowsAsync<IOException>(() =>
            ImportMonde.EcrireBorneAsync(new FluxQuiEchoue(), cible, null, 1_000_000, CancellationToken.None));
        Assert.False(File.Exists(cible + ".part"));
    }

    [Fact]
    public async Task TelechargementCompletRenommeLePart()
    {
        string cible = Path.Combine(Dossier(), "ok.csv.gz");
        await ImportMonde.EcrireBorneAsync(new MemoryStream(new byte[1000]), cible, 1000, 1_000_000, CancellationToken.None);
        Assert.Equal(1000, new FileInfo(cible).Length);
        Assert.False(File.Exists(cible + ".part"));
    }
}
