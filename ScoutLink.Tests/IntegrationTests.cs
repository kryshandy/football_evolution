using System.Collections.Specialized;
using System.Text.Json;
using Xunit;

namespace ScoutLink.Tests;

/// <summary>Tests d'intégration du routeur, sans serveur HTTP ni interface.</summary>
public class IntegrationTests
{
    private static async Task<string> DepotVide()
    {
        string dossier = Path.Combine(Path.GetTempPath(), "scoutlink-it-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dossier);
        string chemin = Path.Combine(dossier, "joueurs.json");
        await File.WriteAllTextAsync(chemin, "{\"schemaVersion\":2,\"joueurs\":[]}");
        Serveur.DefinirDepot(new Depot(chemin));
        return dossier;
    }

    private static Task<(int code, string contenu, string type)> Get(string chemin)
    {
        int pos = chemin.IndexOf('?');
        var requete = new NameValueCollection();
        if (pos >= 0)
        {
            foreach (string paire in chemin[(pos + 1)..].Split('&', StringSplitOptions.RemoveEmptyEntries))
            {
                string[] morceaux = paire.Split('=', 2);
                requete.Add(Uri.UnescapeDataString(morceaux[0]), Uri.UnescapeDataString(morceaux.Length > 1 ? morceaux[1] : ""));
            }
            chemin = chemin[..pos];
        }
        return Serveur.Router("GET", chemin, requete, "");
    }

    private static Task<(int code, string contenu, string type)> Post(string chemin, string corps) =>
        Serveur.Router("POST", chemin, new NameValueCollection(), corps);

    [Fact]
    public async Task ListeDesJoueursEstVideAuDepart()
    {
        string dossier = await DepotVide();
        try
        {
            var r = await Get("/api/joueurs");
            Assert.Equal(200, r.code);
            Assert.Equal("[]", r.contenu.Replace("\r", "").Replace("\n", "").Replace(" ", ""));
        }
        finally { Directory.Delete(dossier, true); }
    }

    [Fact]
    public async Task AjoutPuisLectureParLeRouteur()
    {
        string dossier = await DepotVide();
        try
        {
            var ajout = await Post("/api/joueurs", "{\"nom\":\"Essai\",\"pays\":\"France\",\"age\":17,\"poste\":\"Milieu\",\"club\":\"Test FC\",\"taille\":0}");
            Assert.Equal(200, ajout.code);

            var lecture = await Get("/api/joueurs");
            using var doc = JsonDocument.Parse(lecture.contenu);
            Assert.Single(doc.RootElement.EnumerateArray());
            Assert.Equal("Essai", doc.RootElement[0].GetProperty("nom").GetString());
        }
        finally { Directory.Delete(dossier, true); }
    }

    [Fact]
    public async Task ValidationRejetteUnJoueurSansPays()
    {
        string dossier = await DepotVide();
        try
        {
            var r = await Post("/api/joueurs", "{\"nom\":\"Sans pays\",\"age\":17}");
            Assert.Equal(400, r.code);
            using var doc = JsonDocument.Parse(r.contenu);
            Assert.False(string.IsNullOrWhiteSpace(doc.RootElement.GetProperty("erreur").GetString()));
        }
        finally { Directory.Delete(dossier, true); }
    }

    [Fact]
    public async Task SuppressionPuisRestaurationFonctionne()
    {
        string dossier = await DepotVide();
        try
        {
            await Post("/api/joueurs", "{\"nom\":\"A\",\"pays\":\"France\",\"age\":16}");
            var sup = await Serveur.Router("DELETE", "/api/joueurs/1", new NameValueCollection(), "");
            Assert.Equal(200, sup.code);

            var rest = await Post("/api/joueurs/restaurer", "{\"id\":1,\"nom\":\"A\",\"pays\":\"France\",\"age\":16}");
            Assert.Equal(200, rest.code);

            var lecture = await Get("/api/joueurs");
            using var doc = JsonDocument.Parse(lecture.contenu);
            Assert.Single(doc.RootElement.EnumerateArray());
        }
        finally { Directory.Delete(dossier, true); }
    }

    [Fact]
    public async Task RouteInconnueRenvoie404()
    {
        var r = await Get("/api/inexistant");
        Assert.Equal(404, r.code);
    }

    [Fact]
    public async Task AproposEtMiseAJourRepondentSansReseau()
    {
        var a = await Get("/api/apropos");
        Assert.Equal(200, a.code);
        using (var doc = JsonDocument.Parse(a.contenu))
            Assert.Equal(Config.Version, doc.RootElement.GetProperty("version").GetString());

        var m = await Get("/api/miseajour");
        Assert.Equal(200, m.code);
        using (var doc = JsonDocument.Parse(m.contenu))
            Assert.False(doc.RootElement.GetProperty("disponible").GetBoolean());
    }

    [Fact]
    public async Task OcrStyleExposeLaDisponibiliteSansCapturer()
    {
        var r = await Get("/api/style-jeu/ocr");
        Assert.Equal(200, r.code);
        using var doc = JsonDocument.Parse(r.contenu);
        Assert.True(doc.RootElement.TryGetProperty("disponible", out var dispo));
        Assert.True(dispo.ValueKind is JsonValueKind.True or JsonValueKind.False);
        Assert.Equal(JsonValueKind.Array, doc.RootElement.GetProperty("langues").ValueKind);
        Assert.True(doc.RootElement.TryGetProperty("zone", out var zone));
        Assert.Equal(JsonValueKind.Number, zone.GetProperty("largeur").ValueKind);
        Assert.True(doc.RootElement.TryGetProperty("delaiSecondes", out _));
    }

    [Fact]
    public async Task StatutWebListeLesSources()
    {
        var r = await Get("/api/web/statut");
        Assert.Equal(200, r.code);
        using var doc = JsonDocument.Parse(r.contenu);
        Assert.Equal(JsonValueKind.Array, doc.RootElement.GetProperty("sources").ValueKind);
    }

    [Fact]
    public async Task EvaluationStylePeutEtreCreeeListeeEtSupprimee()
    {
        string dossier = await DepotVide();
        try
        {
            StyleJeuService.ConfigurerStockage(Path.Combine(dossier, "style-jeu.json"));
            var creation = await Post("/api/style-jeu",
                "{\"nomJoueur\":\"Testeur\",\"jeu\":\"EA FC\",\"plateforme\":\"PC\",\"matchs\":3," +
                "\"construction\":70,\"pression\":65,\"possession\":60,\"transition\":75," +
                "\"finition\":80,\"creativite\":72,\"discipline\":68," +
                "\"commentaire\":\"essai\",\"tags\":[\"pressing\"]}");
            Assert.Equal(200, creation.code);

            int id;
            using (var doc = JsonDocument.Parse(creation.contenu))
            {
                id = doc.RootElement.GetProperty("id").GetInt32();
                Assert.True(doc.RootElement.GetProperty("score").GetInt32() > 0);
            }

            var liste = await Get("/api/style-jeu");
            using (var doc = JsonDocument.Parse(liste.contenu))
            {
                Assert.Contains(doc.RootElement.EnumerateArray(),
                    e => e.GetProperty("id").GetInt32() == id &&
                         e.GetProperty("nomJoueur").GetString() == "Testeur");
            }

            var sup = await Serveur.Router("DELETE", "/api/style-jeu/" + id, new NameValueCollection(), "");
            Assert.Equal(200, sup.code);
        }
        finally { Directory.Delete(dossier, true); }
    }

    [Fact]
    public async Task EvaluationStyleInvalideEstRejetee()
    {
        string dossier = await DepotVide();
        try
        {
            var r = await Post("/api/style-jeu", "{\"jeu\":\"EA FC\",\"construction\":70}");
            Assert.Equal(400, r.code);
        }
        finally { Directory.Delete(dossier, true); }
    }

    [Fact]
    public void SessionsStyleSontPersisteesSurDisque()
    {
        string dossier = Path.Combine(Path.GetTempPath(), "scoutlink-style-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dossier);
        try
        {
            string chemin = Path.Combine(dossier, "style-jeu.json");
            StyleJeuService.ConfigurerStockage(chemin);
            var s = StyleJeuService.Ajouter(
                new NouvelleEvaluation("Persistant", "EA FC", "PC", 1, 80, 70, 60, 50, 40, 30, 20, "", Array.Empty<string>()),
                0, "Persistant");

            // Recharge depuis le fichier : la fiche doit survivre à un redémarrage.
            StyleJeuService.ConfigurerStockage(chemin);
            var relu = StyleJeuService.Trouver(s.Id);

            Assert.NotNull(relu);
            Assert.Equal("Persistant", relu!.NomJoueur);
            Assert.Equal(80, relu.Indicateurs.Construction);
        }
        finally { Directory.Delete(dossier, true); }
    }

    [Fact]
    public async Task FichesStyleExportablesEtImportables()
    {
        string dossier = await DepotVide();
        try
        {
            string chemin = Path.Combine(dossier, "style-jeu.json");
            StyleJeuService.ConfigurerStockage(chemin);
            var creation = await Post("/api/style-jeu",
                "{\"nomJoueur\":\"Export\",\"jeu\":\"EA FC\",\"plateforme\":\"PC\",\"matchs\":1," +
                "\"construction\":60,\"pression\":60,\"possession\":60,\"transition\":60," +
                "\"finition\":60,\"creativite\":60,\"discipline\":60,\"commentaire\":\"\",\"tags\":[]}");
            Assert.Equal(200, creation.code);

            var export = await Get("/api/style-jeu/exporter");
            Assert.Equal(200, export.code);
            string json;
            using (var doc = JsonDocument.Parse(export.contenu))
                json = doc.RootElement.GetProperty("json").GetString()!;
            Assert.Contains("Export", json);

            StyleJeuService.ConfigurerStockage(chemin);
            var import = await Post("/api/style-jeu/importer", JsonSerializer.Serialize(new { json }));
            Assert.Equal(200, import.code);
            Assert.Contains(StyleJeuService.Toutes(), s => s.NomJoueur == "Export");
        }
        finally { Directory.Delete(dossier, true); }
    }
    [Fact]
    public async Task ConfigParametresPersistesEtExposes()
    {
        var post = await Post("/api/config", JsonSerializer.Serialize(new { parametres = new { timeoutWebSecondes = 25, ocrDelaiSecondes = 4, sourceWikidataActive = false, ocrLangue = "en-US", footballDataCompetition = "CL" } }));
        Assert.Equal(200, post.code);
        using var doc = JsonDocument.Parse(post.contenu);
        var p = doc.RootElement.GetProperty("parametres");
        Assert.Equal(25, p.GetProperty("timeoutWebSecondes").GetInt32());
        Assert.Equal(4, p.GetProperty("ocrDelaiSecondes").GetInt32());
        Assert.False(p.GetProperty("sourceWikidataActive").GetBoolean());
        Assert.Equal("en-US", p.GetProperty("ocrLangue").GetString());
        var get = await Get("/api/config");
        using var doc2 = JsonDocument.Parse(get.contenu);
        Assert.Equal(25, doc2.RootElement.GetProperty("parametres").GetProperty("timeoutWebSecondes").GetInt32());
    }

    [Fact]
    public async Task StyleJeuLieAuJoueurEtSynthese()
    {
        string dossier = await DepotVide();
        try
        {
            StyleJeuService.ConfigurerStockage(Path.Combine(dossier, "style-jeu.json"));
            var joueur = await Post("/api/joueurs", JsonSerializer.Serialize(new { nom="Pedri Test", pays="Espagne", age=22, poste="Milieu", club="Barca" }));
            int jid; using (var dj = JsonDocument.Parse(joueur.contenu)) jid = dj.RootElement.GetProperty("id").GetInt32();
            var c1 = await Post("/api/style-jeu", JsonSerializer.Serialize(new { nomJoueur="Pedri Test", joueurId=jid, jeu="EA FC", plateforme="PC", matchs=2, construction=80, pression=70, possession=85, transition=75, finition=65, creativite=82, discipline=78, commentaire="", tags=new[]{"t1"} }));
            var c2 = await Post("/api/style-jeu", JsonSerializer.Serialize(new { nomJoueur="Pedri Test", joueurId=jid, jeu="EA FC", plateforme="PC", matchs=1, construction=85, pression=72, possession=88, transition=78, finition=70, creativite=84, discipline=80, commentaire="", tags=Array.Empty<string>() }));
            Assert.Equal(200, c1.code); Assert.Equal(200, c2.code);
            using (var dc1 = JsonDocument.Parse(c1.contenu)) { Assert.Equal(jid, dc1.RootElement.GetProperty("joueurId").GetInt32()); Assert.True(dc1.RootElement.TryGetProperty("profil", out _)); }
            var liste = await Get("/api/style-jeu?joueurId=" + jid);
            using (var dl = JsonDocument.Parse(liste.contenu)) Assert.Equal(2, dl.RootElement.GetArrayLength());
            var syn = await Get("/api/style-jeu/synthese?joueurId=" + jid);
            Assert.Equal(200, syn.code);
            using var ds = JsonDocument.Parse(syn.contenu);
            Assert.Equal(2, ds.RootElement.GetProperty("nb").GetInt32());
            Assert.Equal(3, ds.RootElement.GetProperty("matchs").GetInt32());
            Assert.True(ds.RootElement.TryGetProperty("tendances", out _));
            Assert.True(ds.RootElement.GetProperty("profil").TryGetProperty("plusProche", out _));
        }
        finally { Directory.Delete(dossier, true); }
    }

    [Fact]
    public async Task ProfilsStyleComparaisonExposes()
    {
        var r = await Get("/api/style-jeu/profils");
        Assert.Equal(200, r.code);
        using var doc = JsonDocument.Parse(r.contenu);
        Assert.Contains(doc.RootElement.EnumerateArray(), e => e.GetProperty("profil").GetString() == "tiki-taka");
    }

}
