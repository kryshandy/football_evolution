using System.Text.Json;

namespace ScoutLink.Tests;

/// <summary>Tests des connecteurs web : identité, fusion non destructive et agrégation.</summary>
public class WebTests
{
    private static string DepotTemporaire(out Depot depot)
    {
        string dossier = Path.Combine(Path.GetTempPath(), "scoutlink-web-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dossier);
        string chemin = Path.Combine(dossier, "joueurs.json");
        File.WriteAllText(chemin, "{\"schemaVersion\":2,\"joueurs\":[]}");
        depot = new Depot(chemin);
        return dossier;
    }

    private sealed class FausseSource : ISourceDonneesWeb
    {
        private readonly Func<SourceResult> _resultat;
        public FausseSource(string nom, bool active, Func<SourceResult> resultat)
        {
            Nom = nom;
            Active = active;
            _resultat = resultat;
        }

        public string Nom { get; }
        public string CleCache => "test:" + Nom;
        public bool Active { get; }
        public Task<SourceResult> MettreAJourAsync(IDepot depot, CancellationToken ct = default) =>
            Task.FromResult(_resultat());
    }

    [Fact]
    public void MemeNomIgnoreAccentsCasseEtPonctuation()
    {
        Assert.True(IdentiteJoueur.MemeNom("Kylian Mbappé", "kylian mbappe"));
        Assert.True(IdentiteJoueur.MemeNom("Saint-Étienne", "saint etienne"));
        Assert.False(IdentiteJoueur.MemeNom("Mbappé", "Haaland"));
        Assert.False(IdentiteJoueur.MemeNom("", ""));
    }

    [Fact]
    public void FusionRemplitLesChampsSansToucherAuxNotesManuelles()
    {
        var cible = new Joueur
        {
            Nom = "Kylian Mbappé",
            Pays = "",
            Age = 0,
            Poste = "Inconnu",
            Club = "Sans club",
            Vitesse = 88,
            Technique = 91,
            Passes = 82,
            Placement = 86,
            Suivi = true,
            Commentaires = new List<Commentaire> { new() { Date = "2026-01-01", Texte = "Observation du scout" } },
            Carriere = new List<Saison> { new() { Periode = "2025-26", Note = 90 } }
        };
        var source = new Joueur
        {
            Nom = "Kylian Mbappé",
            Pays = "France",
            Age = 27,
            Poste = "Attaquant",
            Club = "Real Madrid",
            Photo = "https://exemple/photo.png",
            IdExterne = "tsdb:123",
            Reel = true,
            Vitesse = 10,
            Technique = 10,
            Passes = 10,
            Placement = 10
        };

        bool modifie = IdentiteJoueur.Fusionner(cible, source);

        Assert.True(modifie);
        Assert.Equal("France", cible.Pays);
        Assert.Equal(27, cible.Age);
        Assert.Equal("Attaquant", cible.Poste);
        Assert.Equal("Real Madrid", cible.Club);
        Assert.Equal("https://exemple/photo.png", cible.Photo);
        Assert.True(cible.Reel);

        // Les notes, le suivi, les saisons et les commentaires du scout sont intacts.
        Assert.Equal(88, cible.Vitesse);
        Assert.Equal(91, cible.Technique);
        Assert.Equal(82, cible.Passes);
        Assert.Equal(86, cible.Placement);
        Assert.True(cible.Suivi);
        Assert.Single(cible.Carriere);
        Assert.Single(cible.Commentaires);
        Assert.Equal("Observation du scout", cible.Commentaires[0].Texte);
    }

    [Fact]
    public void FusionNeRemplacePasUnClubDejaSaisi()
    {
        var cible = new Joueur { Nom = "Test", Club = "Mon club", Pays = "Cameroun" };
        var source = new Joueur { Nom = "Test", Club = "Autre club", Pays = "France" };

        IdentiteJoueur.Fusionner(cible, source);

        Assert.Equal("Mon club", cible.Club);
        Assert.Equal("Cameroun", cible.Pays);
    }

    [Fact]
    public void DepotFusionnerConserveLesNotesEtTraceLaProvenance()
    {
        string dossier = DepotTemporaire(out var depot);
        try
        {
            var ajoute = depot.Ajouter(new Joueur
            {
                Nom = "Kylian Mbappé",
                Pays = "France",
                Vitesse = 90,
                Technique = 92,
                Passes = 80,
                Placement = 85,
                Suivi = true
            });

            var resultat = depot.Fusionner(new Joueur
            {
                Nom = "kylian mbappe",
                Club = "Real Madrid",
                IdExterne = "tsdb:1",
                Reel = true
            }, "TheSportsDB");

            Assert.NotNull(resultat);
            Assert.Equal(ajoute.Id, resultat!.Id);
            Assert.Equal("Real Madrid", resultat.Club);
            Assert.Equal("tsdb:1", resultat.IdExterne);
            Assert.True(resultat.Reel);
            Assert.True(resultat.Suivi);
            Assert.Equal(90, resultat.Vitesse);
            Assert.Equal(92, resultat.Technique);
            Assert.Contains(resultat.Commentaires, c => c.Texte.Contains("TheSportsDB"));
        }
        finally { Directory.Delete(dossier, true); }
    }

    [Fact]
    public async Task AgregationWebAdditionneEtIgnoreLesSourcesInactives()
    {
        string dossier = DepotTemporaire(out var depot);
        try
        {
            var sources = new ISourceDonneesWeb[]
            {
                new FausseSource("A", true, () => new SourceResult { Source = "A", Ok = true, Lus = 10, Ajoutes = 3, MisesAJour = 2 }),
                new FausseSource("B", false, () => new SourceResult { Source = "B", Ok = true, Lus = 99, Ajoutes = 99 }),
                new FausseSource("C", true, () => new SourceResult { Source = "C", Ok = true, Lus = 4, Ajoutes = 1 })
            };

            var resultat = await SourcesWeb.MettreAJourAsync(depot, "tout", sources);
            using var doc = JsonDocument.Parse(JsonSerializer.Serialize(resultat));
            var r = doc.RootElement;

            Assert.True(r.GetProperty("ok").GetBoolean());
            Assert.Equal(14, r.GetProperty("lus").GetInt32());
            Assert.Equal(4, r.GetProperty("ajouts").GetInt32());
            Assert.Equal(2, r.GetProperty("misesAJour").GetInt32());
            Assert.Equal(2, r.GetProperty("sources").GetArrayLength());
        }
        finally { Directory.Delete(dossier, true); }
    }

    [Fact]
    public async Task FiltreParNomNeLanceQueLaSourceDemandee()
    {
        string dossier = DepotTemporaire(out var depot);
        try
        {
            int appelsA = 0, appelsC = 0;
            var sources = new ISourceDonneesWeb[]
            {
                new FausseSource("A", true, () => { appelsA++; return new SourceResult { Source = "A", Ok = true, Lus = 1 }; }),
                new FausseSource("C", true, () => { appelsC++; return new SourceResult { Source = "C", Ok = true, Lus = 1 }; })
            };

            var resultat = await SourcesWeb.MettreAJourAsync(depot, "A", sources);
            using var doc = JsonDocument.Parse(JsonSerializer.Serialize(resultat));
            var r = doc.RootElement;

            Assert.True(r.GetProperty("ok").GetBoolean());
            Assert.Equal(1, r.GetProperty("sources").GetArrayLength());
            Assert.Equal("A", r.GetProperty("sources")[0].GetProperty("Source").GetString());
            Assert.Equal(1, appelsA);
            Assert.Equal(0, appelsC);
        }
        finally { Directory.Delete(dossier, true); }
    }

    [Fact]
    public async Task SourceQuiEchoueNEmpechePasLesAutres()
    {
        string dossier = DepotTemporaire(out var depot);
        try
        {
            var sources = new ISourceDonneesWeb[]
            {
                new FausseSource("KO", true, () => throw new InvalidOperationException("panne")),
                new FausseSource("OK", true, () => new SourceResult { Source = "OK", Ok = true, Lus = 2, Ajoutes = 2 })
            };

            var resultat = await SourcesWeb.MettreAJourAsync(depot, "tout", sources);
            using var doc = JsonDocument.Parse(JsonSerializer.Serialize(resultat));
            var r = doc.RootElement;

            Assert.False(r.GetProperty("ok").GetBoolean());
            Assert.Equal(2, r.GetProperty("ajouts").GetInt32());
            Assert.Equal(2, r.GetProperty("sources").GetArrayLength());
            Assert.Contains(r.GetProperty("sources").EnumerateArray(),
                s => s.GetProperty("Source").GetString() == "KO" && !s.GetProperty("Ok").GetBoolean());
        }
        finally { Directory.Delete(dossier, true); }
    }

    [Fact]
    public async Task SourceInconnueEstSignaleeSansErreurInterne()
    {
        string dossier = DepotTemporaire(out var depot);
        try
        {
            var resultat = await SourcesWeb.MettreAJourAsync(depot, "source-qui-nexiste-pas",
                new ISourceDonneesWeb[] { new FausseSource("A", true, () => new SourceResult { Source = "A", Ok = true }) });
            using var doc = JsonDocument.Parse(JsonSerializer.Serialize(resultat));
            var r = doc.RootElement;

            Assert.False(r.GetProperty("ok").GetBoolean());
            Assert.False(string.IsNullOrWhiteSpace(r.GetProperty("erreur").GetString()));
            Assert.Equal(0, r.GetProperty("sources").GetArrayLength());
        }
        finally { Directory.Delete(dossier, true); }
    }
}
