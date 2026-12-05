using Microsoft.Data.Sqlite;

namespace ScoutLink.Tests;

/// <summary>ClubElo (correspondance des noms, coefficient d'adversaire), pages Clubs/Compétitions et pépites.</summary>
public class ClubsPepitesTests
{
    private static readonly DateOnly Ref = new(2026, 6, 1);

    // ------------------------------------------------------------------ ClubElo : lecture et correspondance

    private static readonly List<EloClub> Elos = new()
    {
        new("Bayern München", "GER", 2028, 3, "Bayern"), new("Köln", "GER", 1683, 0, "Koeln"), new("Gladbach", "GER", 1668, 0, "Gladbach"),
        new("Leverkusen", "GER", 1877, 0, "Leverkusen"), new("St Pauli", "GER", 1601, 0, "StPauli"),
        new("Man City", "ENG", 1999, 4, "ManCity"), new("Man United", "ENG", 1832, 0, "ManUnited"), new("Arsenal", "ENG", 2037, 2, "Arsenal"),
        new("Real Madrid", "ESP", 1998, 5, "realmadrid"), new("Atlético", "ESP", 1917, 0, "atletico"), new("Betis", "ESP", 1825, 0, "Betis"),
        new("Real Sociedad", "ESP", 1765, 0, "Sociedad"), new("Barcelona", "ESP", 2041, 1, "Barcelona"), new("Espanyol", "ESP", 1697, 0, "Espanyol"),
        new("Espanyol Barcelon", "ESP", 1358, 0, "espanyol-barcelona-b"), new("Villarreal B", "ESP", 1500, 0, "VillarrealB"),
        new("Paris SG", "FRA", 1991, 6, "ParisSG"), new("Paris FC", "FRA", 1715, 0, "ParisFC"), new("Saint-Etienne", "FRA", 1624, 0, "SaintEtienne"),
        new("Milan", "ITA", 1837, 0, "Milan"), new("Internazionale", "ITA", 1955, 7, "Inter"), new("Roma", "ITA", 1871, 0, "Roma")
    };

    [Fact]
    public void CorrespondanceDesNomsCasDifficiles()
    {
        var tm = new (long, string, string)[]
        {
            (1, "Bayern Munich", "GER"), (2, "1.FC Köln", "GER"), (3, "Borussia Mönchengladbach", "GER"), (4, "Bayer 04 Leverkusen", "GER"),
            (5, "FC St. Pauli", "GER"), (6, "Manchester City", "ENG"), (7, "Manchester United", "ENG"), (8, "Arsenal FC", "ENG"),
            (9, "Real Madrid", "ESP"), (10, "Atlético de Madrid", "ESP"), (11, "Real Betis Balompié", "ESP"), (12, "Real Sociedad", "ESP"),
            (13, "FC Barcelona", "ESP"), (14, "RCD Espanyol Barcelona", "ESP"), (15, "Villarreal CF", "ESP"),
            (16, "Paris Saint-Germain", "FRA"), (17, "Paris FC", "FRA"), (18, "AS Saint-Étienne", "FRA"),
            (19, "AC Milan", "ITA"), (20, "Inter Milan", "ITA"), (21, "Associazione Sportiva Roma", "ITA"),
            (22, "Arsenal Tula", "RUS") // même mot, autre pays : jamais associé à Arsenal (Angleterre)
        };
        var c = ClubElo.Correspondre(tm, Elos);
        string Nom(long id) => c.TryGetValue(id, out var e) ? e.Nom : "";
        Assert.Equal("Bayern München", Nom(1));
        Assert.Equal("Köln", Nom(2));
        Assert.Equal("Gladbach", Nom(3));
        Assert.Equal("Leverkusen", Nom(4));
        Assert.Equal("St Pauli", Nom(5));
        Assert.Equal("Man City", Nom(6));
        Assert.Equal("Man United", Nom(7));
        Assert.Equal("Arsenal", Nom(8));
        Assert.Equal("Real Madrid", Nom(9));
        Assert.Equal("Atlético", Nom(10));
        Assert.Equal("Betis", Nom(11));
        Assert.Equal("Real Sociedad", Nom(12));
        Assert.Equal("Barcelona", Nom(13));
        Assert.Equal("Espanyol", Nom(14)); // pas la réserve au nom tronqué
        Assert.Equal("", Nom(15));          // seule « Villarreal B » existe : une réserve n'est jamais retenue
        Assert.Equal("Paris SG", Nom(16));
        Assert.Equal("Paris FC", Nom(17));
        Assert.Equal("Saint-Etienne", Nom(18));
        Assert.Equal("Milan", Nom(19));
        Assert.Equal("Internazionale", Nom(20));
        Assert.Equal("Roma", Nom(21));
        Assert.Equal("", Nom(22));
        // Un club ClubElo n'est attribué qu'une fois.
        Assert.Equal(c.Count, c.Values.Distinct().Count());
    }

    [Fact]
    public void NormalisationDesNomsDeClubs()
    {
        Assert.Equal("koln", ClubElo.Normaliser("Köln"));
        Assert.Equal("fussballclub heidenheim 1846", ClubElo.Normaliser("Fußballclub Heidenheim 1846"));
        Assert.Equal("bodo glimt", ClubElo.Normaliser("Bodø/Glimt"));
        Assert.Equal(new[] { "heidenheim" }, ClubElo.Jetons("1. Fußballclub Heidenheim 1846"));
        Assert.Equal(new[] { "saint", "pauli" }, ClubElo.Jetons("FC St. Pauli"));
        Assert.Equal(new[] { "manchester", "united" }, ClubElo.Jetons("Man Utd"));
        Assert.Equal("Man City", ClubElo.SlugLisible("ManCity"));
        Assert.Equal("", ClubElo.SlugLisible("lsapi-237"));
        Assert.Equal("ENG", ClubElo.CodePays("GB1", ""));
        Assert.Equal("TUR", ClubElo.CodePays("XX", "Türkiye"));
        Assert.Equal("", ClubElo.CodePays("XX", "Atlantide"));
    }

    [Fact]
    public void LectureCsvApiEtPageDeClassement()
    {
        var csv = ClubElo.LireCsv(new StringReader("Rank,Club,Country,Level,Elo,From,To\n2,Arsenal,ENG,1,2037.5,2026-12-01,2026-12-05\nNone,Barcelona,ESP,1,2041.2,2026-12-01,2026-12-05\n,Vide,ENG,1,abc,,\n"));
        Assert.Equal(2, csv.Count);
        Assert.Equal("Barcelona", csv[0].Nom); // rang recalculé par Elo décroissant
        Assert.Equal(1, csv[0].Rang);
        Assert.Equal(2037.5, csv[1].Elo);

        string html = "<script>const eloData = [['<td class=\"l\"><a href=\"/ESP\"><img alt=\"ESP\"  style=\"x\"></a> <small> 1 </small><a href=\"/Barcelona\">Barcelona<span class=\"min481\"></span></a></td>', '2041', '-0.16', '2.47'], " +
                      "['<td class=\"l\"><a href=\"/GER\"><img alt=\"GER\"></a> <a href=\"/Bayern\">Bayern M&uuml;nchen<span class=\"min481\"></span></a></td>', '2028', '+0.06', '2.16']];</script>";
        var page = ClubElo.AnalyserPageClassement(html);
        Assert.Equal(2, page.Count);
        Assert.Equal(new EloClub("Bayern München", "GER", 2028, 2, "Bayern"), page[1]);

        // Aller-retour par le cache.
        var relu = ClubElo.LireCsv(new StringReader(ClubElo.EcrireCsv(page)));
        Assert.Equal(page, relu);
        Assert.Empty(ClubElo.AnalyserPageClassement("<html>maintenance</html>"));
    }

    // ------------------------------------------------------------------ coefficient d'adversaire

    [Theory]
    [InlineData(3000, 1500, 1.20)]
    [InlineData(1000, 1700, 0.85)]
    [InlineData(1700, 1700, 1.0)]
    [InlineData(1780, 1700, 1.1)]
    [InlineData(0, 1700, 1.0)]
    [InlineData(1700, 0, 1.0)]
    public void CoefficientAdversaireBorneEtNeutre(double eloAdv, double eloMoyen, double attendu) =>
        Assert.Equal(attendu, ClubElo.CoefAdversaire(eloAdv, eloMoyen), 6);

    private static List<Apparition> Matchs(double coefAdv) =>
        Enumerable.Range(0, 20).Select(i => new Apparition(Ref.AddDays(-i * 7), 90, i % 4 == 0 ? 1 : 0, 0, 0, 0, 1.0, coefAdv)).ToList();

    [Fact]
    public void SansEloLIndiceEstIdentique()
    {
        var sans = Enumerable.Range(0, 20).Select(i => new Apparition(Ref.AddDays(-i * 7), 90, i % 4 == 0 ? 1 : 0, 0, 0, 0, 1.0)).ToList();
        var a = IndiceForme.Calculer(sans, Array.Empty<Valorisation>(), FamillePoste.Attaquant, Ref);
        var b = IndiceForme.Calculer(Matchs(1.0), Array.Empty<Valorisation>(), FamillePoste.Attaquant, Ref);
        Assert.Equal(a, b);
        Assert.DoesNotContain("Elo", a.Explication, StringComparison.Ordinal);

        var forts = IndiceForme.Calculer(Matchs(1.2), Array.Empty<Valorisation>(), FamillePoste.Attaquant, Ref);
        var faibles = IndiceForme.Calculer(Matchs(0.85), Array.Empty<Valorisation>(), FamillePoste.Attaquant, Ref);
        Assert.True(forts.Production > a.Production && a.Production > faibles.Production);
        Assert.Contains("adversaires (Elo) ×1,20", forts.Explication, StringComparison.Ordinal);
        // Valeur hors bornes : ramenée à 1,20.
        Assert.Equal(forts.Production, IndiceForme.Calculer(Matchs(5), Array.Empty<Valorisation>(), FamillePoste.Attaquant, Ref).Production);
    }

    [Fact]
    public void AdversaireRetrouveParLaFeuilleDeMatch()
    {
        var apps = new Dictionary<long, List<Apparition>>
        {
            [1] = new() { new(Ref, 90, 1, 0, 0, 0), new(Ref.AddDays(-7), 90, 0, 0, 0, 0) },
            [2] = new() { new(Ref, 90, 0, 0, 0, 0) }
        };
        var ctx = new Dictionary<long, List<ContexteMatch>>
        {
            [1] = new() { new("m1", 10, "GB1"), new("m2", 10, "GB1") }, // m2 : adversaire absent des données
            [2] = new() { new("m1", 20, "GB1") }
        };
        int n = ClubElo.AppliquerAdversaires(apps, ctx, new Dictionary<long, double> { [10] = 1900, [20] = 1700 });
        Assert.Equal(2, n);
        // Moyenne des adversaires (1700 et 1900) = 1800 : le joueur 1 affronte un club plus faible.
        Assert.Equal(ClubElo.CoefAdversaire(1700, 1800), apps[1][0].CoefAdversaire, 6);
        Assert.Equal(1.0, apps[1][1].CoefAdversaire);
        Assert.Equal(ClubElo.CoefAdversaire(1900, 1800), apps[2][0].CoefAdversaire, 6);
        Assert.Equal(0, ClubElo.AppliquerAdversaires(apps, ctx, new Dictionary<long, double>()));
    }

    // ------------------------------------------------------------------ import : avec / sans ClubElo

    private static List<string> LignesForme(string db)
    {
        using var c = BaseMonde.Ouvrir(db, true);
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT joueur_id, indice, percentile, temps_jeu, production, dyn_valeur, discipline, explication FROM forme ORDER BY joueur_id";
        using var r = cmd.ExecuteReader();
        var l = new List<string>();
        while (r.Read()) l.Add(string.Join("|", Enumerable.Range(0, r.FieldCount).Select(i => r.GetValue(i).ToString())));
        return l;
    }

    private static string Construire(string dossier, string nom, bool clubElo)
    {
        string db = Path.Combine(dossier, nom);
        ImportMonde.Construire(dossier, db, "test", null, CancellationToken.None, clubElo);
        return db;
    }

    [Fact]
    public void ImportSansClubEloLaisseLIndiceInchange()
    {
        string d = ObservatoireTests.Fixture();
        string sansFichier = Construire(d, "sans.db", true);
        File.WriteAllText(Path.Combine(d, ClubElo.FichierCache), "Rank,Club,Country,Level,Elo,From,To\n1,Arsenal,ENG,1,2000,,\n2,Chelsea,ENG,1,1600,,\n");
        string desactive = Construire(d, "desactive.db", false);
        string avec = Construire(d, "avec.db", true);

        Assert.Equal(LignesForme(sansFichier), LignesForme(desactive));
        Assert.NotEqual(LignesForme(sansFichier), LignesForme(avec));
        Assert.Contains(LignesForme(avec), l => l.Contains("adversaires (Elo)", StringComparison.Ordinal));
        Assert.False(new BaseMonde(desactive).Meta().ContainsKey("clubelo_date"));
        Assert.Equal("2", new BaseMonde(avec).Meta()["clubelo_clubs"]);

        // Un fichier ClubElo sans aucun club correspondant est neutre lui aussi.
        File.WriteAllText(Path.Combine(d, ClubElo.FichierCache), "Rank,Club,Country,Level,Elo,From,To\n1,Barcelona,ESP,1,2000,,\n");
        Assert.Equal(LignesForme(sansFichier), LignesForme(Construire(d, "neutre.db", true)));

        // Un cache illisible n'empêche pas l'import.
        File.WriteAllText(Path.Combine(d, ClubElo.FichierCache), "pas,un,csv,elo\n");
        Assert.Equal(LignesForme(sansFichier), LignesForme(Construire(d, "illisible.db", true)));
    }

    // ------------------------------------------------------------------ requêtes clubs / compétitions

    private static BaseMonde BaseAvecElo()
    {
        string d = ObservatoireTests.Fixture();
        File.WriteAllText(Path.Combine(d, ClubElo.FichierCache), "Rank,Club,Country,Level,Elo,From,To\n1,Arsenal,ENG,1,2000,,\n2,Chelsea,ENG,1,1600,,\n3,Barcelona,ESP,1,1990,,\n");
        return new BaseMonde(Construire(d, "monde.db", true));
    }

    [Fact]
    public void RequetesClubsEtCompetitions()
    {
        var b = BaseAvecElo();
        var comps = b.Competitions();
        var gb = Assert.Single(comps);
        Assert.Equal("GB1", gb.Id);
        Assert.Equal(2, gb.Clubs);
        Assert.Equal(2, gb.Joueurs); // le retraité est exclu de l'effectif actuel
        Assert.Equal(85_000_000, gb.ValeurTotale);
        Assert.Equal(1800, gb.EloMoyen);

        var clubs = b.Clubs("GB1");
        Assert.Equal(2, clubs.Count);
        var arsenal = clubs.Single(c => c.Id == 10);
        Assert.Equal("Arsenal FC", arsenal.Nom);
        Assert.Equal(2000, arsenal.Elo);
        Assert.Equal(1, arsenal.RangElo);
        Assert.Equal(1, arsenal.RangEloPays);
        Assert.Equal(80_000_000, arsenal.ValeurTotale);
        Assert.InRange(arsenal.AgeMoyen, 22, 22.3);
        Assert.True(arsenal.FormeMoyenne > clubs.Single(c => c.Id == 20).FormeMoyenne);

        var fiche = b.Club(10)!;
        Assert.Equal("Buteur Régulier", Assert.Single(fiche.Effectif).Nom);
        Assert.Equal(("Attaquant", 1), Assert.Single(fiche.Postes));
        Assert.Null(b.Club(999));
        Assert.Equal((10L, "GB1"), b.ClubEtCompetition(1));
        Assert.Equal((0L, ""), b.ClubEtCompetition(999));
        Assert.Single(b.RechercherClubs("arsénal"));
        Assert.Equal(2, b.RechercherClubs("").Count);
        Assert.Equal("Buteur Régulier", Assert.Single(b.MeilleursJoueurs("GB1")).Nom);
    }

    [Fact]
    public void RequetesSansTableEloNiBase()
    {
        // Base d'un ancien import (sans table elo_clubs) : les pages restent utilisables.
        string d = ObservatoireTests.Fixture();
        var b = new BaseMonde(Construire(d, "ancien.db", false));
        using (var c = BaseMonde.Ouvrir(b.Chemin, false))
        using (var cmd = c.CreateCommand()) { cmd.CommandText = "DROP TABLE IF EXISTS elo_clubs"; cmd.ExecuteNonQuery(); }
        Assert.Null(Assert.Single(b.Competitions()).EloMoyen);
        Assert.All(b.Clubs(), c => Assert.Null(c.Elo));
        Assert.NotNull(b.Club(10));

        var absente = new BaseMonde(Path.Combine(Path.GetTempPath(), "absente-" + Guid.NewGuid().ToString("N") + ".db"));
        Assert.Empty(absente.Competitions());
        Assert.Empty(absente.Clubs());
        Assert.Null(absente.Club(1));
        Assert.Empty(absente.Pepites(new FiltrePepites()));
    }

    // ------------------------------------------------------------------ pépites

    [Fact]
    public void ScorePepiteMonotoneEtBorne()
    {
        // À forme égale : plus jeune ⇒ score ≥ ; moins cher ⇒ score ≥.
        foreach (int forme in new[] { 0, 30, 60, 90, 100 })
        {
            for (int age = 15; age < 30; age++)
                Assert.True(ScorePepite.Calculer(forme, age, 5_000_000, 500, 400).Score >= ScorePepite.Calculer(forme, age + 1, 5_000_000, 500, 400).Score);
            long[] valeurs = { 0, 100_000, 500_000, 1_000_000, 5_000_000, 20_000_000, 100_000_000, 300_000_000 };
            for (int i = 0; i < valeurs.Length - 1; i++)
                Assert.True(ScorePepite.Calculer(forme, 19, valeurs[i], 500, 400).Score >= ScorePepite.Calculer(forme, 19, valeurs[i + 1], 500, 400).Score);
        }
        // Plus de minutes récentes ⇒ score ≥ ; bornes 0-100.
        Assert.True(ScorePepite.Calculer(60, 19, 1_000_000, 900, 100).Score > ScorePepite.Calculer(60, 19, 1_000_000, 100, 900).Score);
        Assert.Equal(50, ScorePepite.Progression(0, 0));
        Assert.Equal(100, ScorePepite.Calculer(100, 16, 0, 1000, 0).Score);
        Assert.Equal(0, ScorePepite.Calculer(0, 30, 500_000_000, 0, 1000).Score);
        Assert.Equal(100, ScorePepite.Jeunesse(17));
        Assert.Equal(0, ScorePepite.Jeunesse(24));
        Assert.Equal(35, ScorePepite.FormeAttendue(1_000_000));
        Assert.Equal(43, ScorePepite.FormeAttendue(2_000_000));
        var d = ScorePepite.Calculer(70, 19, 2_000_000, 600, 300);
        Assert.Contains("= " + d.Score, d.Explication, StringComparison.Ordinal);
    }

    [Fact]
    public void PepitesFiltreesEtTriees()
    {
        var b = BaseAvecElo();
        Assert.Empty(b.Pepites(new FiltrePepites(AgeMax: 21, MinutesMin: 0))); // le joueur 1 a 22 ans
        var l = b.Pepites(new FiltrePepites(AgeMax: 23, MinutesMin: 0));
        var p = Assert.Single(l);
        Assert.Equal(1, p.Joueur.Id);
        Assert.Equal(22, p.Joueur.Age);
        Assert.InRange(p.Detail.Score, 0, 100);
        Assert.True(p.Detail.MinutesRecentes > 0);
        Assert.Empty(b.Pepites(new FiltrePepites(AgeMax: 23, MinutesMin: 0, ValeurMax: 1_000_000)));
        Assert.Empty(b.Pepites(new FiltrePepites(AgeMax: 23, MinutesMin: 0, Poste: "Goalkeeper")));
        Assert.Single(b.Pepites(new FiltrePepites(AgeMax: 23, MinutesMin: 0, Pays: "France", Competition: "GB1", Tri: "progression")));
        Assert.Empty(b.Pepites(new FiltrePepites(AgeMax: 23, Pays: "' OR 1=1 --")));
    }
}
