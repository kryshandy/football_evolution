using System.Drawing;
using System.Text.Json;

namespace ScoutLink.Tests;

/// <summary>Observatoire mondial : lecture CSV, indice de forme, import SQLite, classement, suivi.</summary>
public class ObservatoireTests
{
    private static readonly DateOnly Ref = new(2026, 6, 1);

    // ------------------------------------------------------------------ LecteurCsv

    [Fact]
    public void LecteurCsvGereGuillemetsVirgulesEtSautsDeLigne()
    {
        using var csv = new LecteurCsv(new StringReader("id,name,note\n1,\"Dupont, Jean\",\"il a dit \"\"bravo\"\"\nsur deux lignes\"\n2,Martin,\n"));
        Assert.True(csv.Suivant());
        Assert.Equal(1, csv.Entier("id"));
        Assert.Equal("Dupont, Jean", csv.Texte("name"));
        Assert.Equal("il a dit \"bravo\"\nsur deux lignes", csv.Texte("note"));
        Assert.True(csv.Suivant());
        Assert.Equal("Martin", csv.Texte("name"));
        Assert.Null(csv.Entier("note"));
        Assert.Equal(7, csv.EntierOu("note", 7));
        Assert.False(csv.Suivant());
    }

    [Fact]
    public void LecteurCsvSignaleUneColonneManquante()
    {
        using var csv = new LecteurCsv(new StringReader("a,b\n1,2\n"));
        Assert.ThrowsAny<Exception>(() => csv.Exiger("test.csv", "a", "c"));
        Assert.Equal("", csv.Texte("inexistante"));
    }

    // ------------------------------------------------------------------ IndiceForme

    private static List<Apparition> Matchs(int n, int minutes, int buts, int passes, int espacementJours = 7) =>
        Enumerable.Range(0, n).Select(i => new Apparition(Ref.AddDays(-i * espacementJours), minutes, buts, passes, 0, 0)).ToList();

    [Fact]
    public void TitulaireDecisifAUneMeilleureFormeQueRemplacant()
    {
        var titulaire = IndiceForme.Calculer(Matchs(30, 90, 1, 0), Array.Empty<Valorisation>(), FamillePoste.Attaquant, Ref);
        var remplacant = IndiceForme.Calculer(Matchs(30, 15, 0, 0), Array.Empty<Valorisation>(), FamillePoste.Attaquant, Ref);
        Assert.True(titulaire.Indice > remplacant.Indice + 25, $"{titulaire.Indice} vs {remplacant.Indice}");
        Assert.InRange(titulaire.Indice, 0, 100);
        Assert.Equal(100, titulaire.Discipline);
    }

    [Fact]
    public void SansMinutesLaFormeEstPlafonnee()
    {
        var valos = new[] { new Valorisation(Ref.AddDays(-400), 1_000_000), new Valorisation(Ref.AddDays(-10), 50_000_000) };
        var c = IndiceForme.Calculer(Array.Empty<Apparition>(), valos, FamillePoste.Attaquant, Ref);
        Assert.True(c.Indice <= 25);
        Assert.Equal(100, c.DynamiqueValeur); // ×50 en un an : borné à 100
    }

    [Fact]
    public void LaRecenceCompte()
    {
        // Même volume, mais joué il y a 10 mois plutôt que ces dernières semaines.
        var anciens = Enumerable.Range(0, 10).Select(i => new Apparition(Ref.AddDays(-300 - i * 7), 90, 1, 0, 0, 0)).ToList();
        var recents = Enumerable.Range(0, 10).Select(i => new Apparition(Ref.AddDays(-i * 7), 90, 1, 0, 0, 0)).ToList();
        Assert.True(IndiceForme.Calculer(recents, Array.Empty<Valorisation>(), FamillePoste.Milieu, Ref).Indice >
                    IndiceForme.Calculer(anciens, Array.Empty<Valorisation>(), FamillePoste.Milieu, Ref).Indice);
    }

    [Fact]
    public void LesMatchsPosterieursALaReferenceSontIgnores()
    {
        var futur = new List<Apparition> { new(Ref.AddDays(30), 90, 5, 5, 0, 0) };
        Assert.Equal(0, IndiceForme.Calculer(futur, Array.Empty<Valorisation>(), FamillePoste.Attaquant, Ref).MatchsRecents);
    }

    [Fact]
    public void DynamiqueValeurStableVautCinquante()
    {
        var (score, pct) = IndiceForme.DynamiqueValeur(new[] { new Valorisation(Ref.AddDays(-400), 10_000_000), new Valorisation(Ref, 10_000_000) }, Ref);
        Assert.Equal(50, score);
        Assert.Equal(0, pct);
        Assert.Equal((50.0, 0.0), IndiceForme.DynamiqueValeur(Array.Empty<Valorisation>(), Ref));
    }

    [Theory]
    [InlineData("2024-08-15", "2024-25")]
    [InlineData("2025-05-30", "2024-25")]
    [InlineData("2025-07-01", "2025-26")]
    public void SaisonEuropeenne(string date, string attendu) =>
        Assert.Equal(attendu, IndiceForme.Saison(DateOnly.Parse(date, System.Globalization.CultureInfo.InvariantCulture)));

    [Fact]
    public void PostesEtNotesDeSaison()
    {
        Assert.Equal(FamillePoste.Gardien, IndiceForme.Famille("Goalkeeper"));
        Assert.Equal(FamillePoste.Attaquant, IndiceForme.Famille("Attack"));
        Assert.Equal(0, IndiceForme.NoteSaison(0, 0, 0, 0, FamillePoste.Milieu));
        int titulaire = IndiceForme.NoteSaison(34, 3000, 20, 10, FamillePoste.Attaquant);
        int rare = IndiceForme.NoteSaison(5, 120, 0, 0, FamillePoste.Attaquant);
        Assert.InRange(titulaire, 90, 99);
        Assert.True(titulaire > rare);
    }

    [Fact]
    public void CoefficientsDeCompetition()
    {
        Assert.Equal(1.1, ImportMonde.CoefCompetition("international_cup", false, "CL"));
        Assert.Equal(1.0, ImportMonde.CoefCompetition("domestic_league", true, "GB1"));
        Assert.True(ImportMonde.CoefCompetition("domestic_league", false, "XX9") < 1.0);
    }

    // ------------------------------------------------------------------ Import complet + base

    /// <summary>Crée un mini jeu de données au format transfermarkt-datasets (CSV non compressés).</summary>
    internal static string Fixture()
    {
        string d = Path.Combine(Path.GetTempPath(), "sl-fixture-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(d);
        File.WriteAllText(Path.Combine(d, "competitions.csv"),
            "competition_id,name,type,country_name\nGB1,premier-league,domestic_league,England\nCL,uefa-champions-league,international_cup,\n");
        File.WriteAllText(Path.Combine(d, "clubs.csv"), "club_id,name,domestic_competition_id\n10,Arsenal FC,GB1\n20,Chelsea FC,GB1\n");
        File.WriteAllText(Path.Combine(d, "players.csv"),
            "player_id,name,last_season,current_club_id,current_club_name,country_of_citizenship,date_of_birth,position,sub_position,foot,height_in_cm,market_value_in_eur,highest_market_value_in_eur,image_url,url,current_club_domestic_competition_id,international_caps,international_goals\n" +
            "1,Buteur Régulier,2025,10,Arsenal FC,France,2004-03-01 00:00:00,Attack,Centre-Forward,right,182,80000000,80000000,https://img.example/1.jpg,https://www.transfermarkt.com/x/1,GB1,12,5\n" +
            "2,Remplaçant Rare,2025,20,Chelsea FC,Spain,1995-01-01 00:00:00,Midfield,Central Midfield,left,175,5000000,20000000,http://non-https/2.jpg,,GB1,0,0\n" +
            "3,Retraité Ancien,2015,20,Chelsea FC,Italy,1980-01-01 00:00:00,Defender,Centre-Back,right,190,0,10000000,,,GB1,0,0\n");
        File.WriteAllText(Path.Combine(d, "player_valuations.csv"),
            "player_id,date,market_value_in_eur\n1,2025-05-01,40000000\n1,2026-05-01,80000000\n2,2025-05-01,8000000\n2,2026-05-01,5000000\n");
        var a = new System.Text.StringBuilder("appearance_id,game_id,player_id,player_club_id,date,competition_id,yellow_cards,red_cards,goals,assists,minutes_played\n");
        for (int i = 0; i < 30; i++)
        {
            string date = new DateOnly(2026, 5, 31).AddDays(-i * 7).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
            a.Append($"a{i},g{i},1,10,{date},{(i % 5 == 0 ? "CL" : "GB1")},0,0,1,{i % 2},90\n");
            if (i % 6 == 0) a.Append($"b{i},g{i},2,20,{date},GB1,1,0,0,0,12\n");
        }
        File.WriteAllText(Path.Combine(d, "appearances.csv"), a.ToString());
        return d;
    }

    internal static BaseMonde ConstruireFixture()
    {
        string d = Fixture();
        string db = Path.Combine(d, "monde.db");
        var etapes = new List<string>();
        var stats = ImportMonde.Construire(d, db, "test", new Progress<ProgressionImport>(p => etapes.Add(p.Etape)), CancellationToken.None);
        Assert.Equal(3, stats.Joueurs);
        Assert.Equal(new DateOnly(2026, 5, 31), stats.DateReference);
        Assert.False(File.Exists(db + ".construction"));
        return new BaseMonde(db);
    }

    [Fact]
    public void ImportConstruitUneBaseInterrogeable()
    {
        var b = ConstruireFixture();
        var meta = b.Meta();
        Assert.Equal("2026-05-31", meta["date_reference"]);
        Assert.Equal("3", meta["joueurs"]);

        var (lignes, total) = b.Classement(new FiltreMonde(Tri: "forme"));
        Assert.Equal(2, total); // le retraité (dernière saison 2015) est exclu
        Assert.Equal("Buteur Régulier", lignes[0].Nom);
        Assert.True(lignes[0].Indice > lignes[1].Indice);
        Assert.True(lignes[0].VariationValeurPct > 90);
        Assert.Equal("https://img.example/1.jpg", lignes[0].Photo);
        Assert.Equal("", lignes[1].Photo); // les photos non https sont refusées
    }

    [Fact]
    public void ClassementFiltreEtPagine()
    {
        var b = ConstruireFixture();
        Assert.Single(b.Classement(new FiltreMonde(Pays: "Spain")).Lignes);
        Assert.Single(b.Classement(new FiltreMonde(AgeMax: 23)).Lignes);
        Assert.Single(b.Classement(new FiltreMonde(Q: "buteur")).Lignes);
        Assert.Single(b.Classement(new FiltreMonde(MinutesMin: 300)).Lignes);
        var p2 = b.Classement(new FiltreMonde(Taille: 1, Page: 2, Tri: "valeur"));
        Assert.Equal(2, p2.Total);
        Assert.Equal("Remplaçant Rare", Assert.Single(p2.Lignes).Nom);
        // Injection SQL : traitée comme un simple texte.
        Assert.Empty(b.Classement(new FiltreMonde(Q: "' OR 1=1 --")).Lignes);
        Assert.Equal(2, b.Classement(new FiltreMonde(Tri: "inconnu; DROP TABLE joueurs")).Total);
    }

    [Fact]
    public void FicheEtTableauDeBord()
    {
        var b = ConstruireFixture();
        var f = b.Fiche(1)!;
        Assert.Equal(12, f.Selections);
        Assert.Equal(80_000_000, f.ValeurMaxEur);
        Assert.Equal(2, f.Valorisations.Count);
        Assert.NotEmpty(f.Saisons);
        Assert.Equal(30, f.Saisons.Sum(s => s.Buts));
        Assert.NotEmpty(f.Apparitions);
        Assert.Null(b.Fiche(999));
        Assert.NotNull(b.Tableau());
    }

    [Fact]
    public void BaseAbsenteNeLevePasDErreur()
    {
        var b = new BaseMonde(Path.Combine(Path.GetTempPath(), "absente-" + Guid.NewGuid().ToString("N") + ".db"));
        Assert.False(b.Existe);
        Assert.Empty(b.Classement(new FiltreMonde()).Lignes);
        Assert.Null(b.Fiche(1));
        Assert.Empty(b.Meta());
    }

    [Fact]
    public void ImportSansFichierRequisEchoueProprement()
    {
        string d = Path.Combine(Path.GetTempPath(), "vide-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(d);
        Assert.Throws<FileNotFoundException>(() => ImportMonde.Construire(d, Path.Combine(d, "x.db"), "t", null, CancellationToken.None));
    }

    // ------------------------------------------------------------------ Suivi d'un joueur réel

    [Fact]
    public void SuivreCreeLaFicheEtSynchroniseLaCarriere()
    {
        var avant = ServiceMonde.Base;
        try
        {
            ServiceMonde.DefinirBase(ConstruireFixture());
            var depot = new Depot(Path.Combine(Path.GetTempPath(), "suivi-" + Guid.NewGuid().ToString("N") + ".json"));
            var j = ServiceMonde.Suivre(1, depot)!;
            Assert.True(j.Suivi && j.Reel);
            Assert.Equal("tm:1", j.IdExterne);
            Assert.Equal("Arsenal FC", j.Club);
            Assert.InRange(j.Forme, 1, 100);
            Assert.Equal(80_000_000, j.ValeurEur);
            Assert.NotEmpty(j.Carriere);
            Assert.All(j.Carriere, s => Assert.InRange(s.Note, 1, 99));

            // Deuxième suivi : pas de doublon.
            Assert.Equal(j.Id, ServiceMonde.Suivre(1, depot)!.Id);
            Assert.Single(depot.Tous(), x => x.IdExterne == "tm:1");
            Assert.Equal(1, ServiceMonde.SynchroniserSuivis(depot));
            Assert.Null(ServiceMonde.Suivre(424242, depot));
        }
        finally { ServiceMonde.DefinirBase(avant); }
    }

    [Fact]
    public void SynchroniserNoteUneVariationDeFormeImportante()
    {
        var depot = new Depot(Path.Combine(Path.GetTempPath(), "synchro-" + Guid.NewGuid().ToString("N") + ".json"));
        var j = depot.Ajouter(new Joueur { Nom = "Test Réel", Pays = "France", Reel = true, Suivi = true, Forme = 40 });
        var s = new SynchroReelle("Nouveau Club", 22, "Attaquant", "Espagne", "", 85, 1_000_000,
            new List<Saison> { new() { Periode = "2025-26", Matchs = 30, Buts = 12, Note = 80 } });
        var r = depot.Synchroniser(j.Id, s)!;
        Assert.Equal("Nouveau Club", r.Club);
        Assert.Equal("France", r.Pays); // un pays renseigné n'est pas écrasé
        Assert.Equal(85, r.Forme);
        Assert.Contains(r.Commentaires, c => c.Texte.Contains("40 → 85", StringComparison.Ordinal));
        Assert.Contains(depot.Alertes(), a => a.JoueurId == j.Id && a.Type == "forme-haute");
        Assert.Null(depot.Synchroniser(9999, s));
    }
}

/// <summary>Mode jeu : détection des processus et contrôles des images capturées.</summary>
public class JeuTests
{
    [Fact]
    public void SurveillanceDetecteDemarrageEtArret()
    {
        var processus = new Dictionary<string, List<(int, bool)>>(StringComparer.OrdinalIgnoreCase);
        using var s = new SurveillanceJeux(() => new[] { "FC26", "eFootball" },
            nom => processus.TryGetValue(nom, out var l) ? l : new List<(int, bool)>(), demarrer: false);
        var evenements = new List<string>();
        s.JeuDemarre += j => evenements.Add("+" + j.Nom);
        s.JeuArrete += j => evenements.Add("-" + j.Nom);

        s.Verifier();
        Assert.Null(s.Actuel);

        processus["FC26"] = new() { (42, false) }; // démarré mais sans fenêtre (anti-triche)
        s.Verifier();
        Assert.Null(s.Actuel);

        processus["FC26"] = new() { (42, true) };
        s.Verifier();
        Assert.Equal("EA SPORTS FC 26", s.Actuel!.Nom);
        Assert.Equal(42, s.Actuel.Pid);
        s.Verifier(); // pas de double notification

        processus.Clear();
        s.Verifier();
        Assert.Null(s.Actuel);
        Assert.Equal(new[] { "+EA SPORTS FC 26", "-EA SPORTS FC 26" }, evenements);
    }

    [Fact]
    public void ImageNoireEstDetectee()
    {
        using var noire = new Bitmap(200, 120);
        using (var g = Graphics.FromImage(noire)) g.Clear(Color.Black);
        Assert.True(CaptureFenetre.EstPresqueNoire(noire));

        using var stats = new Bitmap(200, 120);
        using (var g = Graphics.FromImage(stats)) { g.Clear(Color.Black); g.FillRectangle(Brushes.White, 20, 20, 160, 80); }
        Assert.False(CaptureFenetre.EstPresqueNoire(stats));
    }

    [Fact]
    public void ImageBase64EstValidee()
    {
        using var b = new Bitmap(64, 64);
        using var ms = new MemoryStream();
        b.Save(ms, System.Drawing.Imaging.ImageFormat.Png);
        string b64 = Convert.ToBase64String(ms.ToArray());
        using (var lue = CaptureFenetre.DepuisBase64("data:image/png;base64," + b64)) Assert.Equal(64, lue.Width);

        using var petite = new Bitmap(10, 10);
        using var ms2 = new MemoryStream();
        petite.Save(ms2, System.Drawing.Imaging.ImageFormat.Png);
        Assert.Throws<InvalidDataException>(() => CaptureFenetre.DepuisBase64(Convert.ToBase64String(ms2.ToArray())));
        Assert.Throws<InvalidDataException>(() => CaptureFenetre.DepuisBase64(new string('A', 200), octetsMax: 100));
        Assert.ThrowsAny<Exception>(() => CaptureFenetre.DepuisBase64(Convert.ToBase64String(new byte[] { 1, 2, 3, 4, 5, 6 })));
    }
}

/// <summary>Corrections issues de la revue qualité.</summary>
public class QualiteTests
{
    private static Depot NouveauDepot() => new(Path.Combine(Path.GetTempPath(), "q-" + Guid.NewGuid().ToString("N") + ".json"));

    [Fact]
    public void LesIdentifiantsNeSontJamaisReutilises()
    {
        var d = NouveauDepot();
        var a = d.Ajouter(new Joueur { Nom = "A" });
        var b = d.Ajouter(new Joueur { Nom = "B" });
        Assert.True(d.Supprimer(b.Id));
        var c = d.Ajouter(new Joueur { Nom = "C" });
        Assert.True(c.Id > b.Id, $"{c.Id} devrait dépasser {b.Id}");
        Assert.NotEqual(a.Id, c.Id);
    }

    [Fact]
    public void RemplacerConserveLesIdentifiantsEtRejetteLesEntreesVides()
    {
        var d = NouveauDepot();
        d.Ajouter(new Joueur { Nom = "Existant" });
        d.Remplacer(new List<Joueur> { new() { Id = 7, Nom = "Sept", Vitesse = 500 }, new() { Id = 7, Nom = "Doublon" }, new() { Nom = "Sans id" } });
        var tous = d.Tous();
        Assert.Equal(3, tous.Count);
        Assert.Contains(tous, j => j.Id == 7 && j.Nom == "Sept" && j.Vitesse == 100);
        Assert.Equal(3, tous.Select(j => j.Id).Distinct().Count());

        Assert.Throws<ArgumentException>(() => d.Remplacer(new List<Joueur> { new() { Nom = "Ok" }, null! }));
        Assert.Equal(3, d.Tous().Count); // rien n'a été effacé
    }

    [Fact]
    public void DeuxHomonymesIdentifiesNeSontPasFusionnes()
    {
        var d = NouveauDepot();
        d.Ajouter(new Joueur { Nom = "Jean Martin", Reel = true, IdExterne = "tm:1" });
        Assert.Null(d.Fusionner(new Joueur { Nom = "Jean Martin", Reel = true, IdExterne = "tm:2", Club = "Autre" }));
        Assert.NotNull(d.Fusionner(new Joueur { Nom = "Jean Martin", Reel = true, Club = "Sans identifiant" }));
    }

    [Theory]
    [InlineData("=1+1", "'=1+1")]
    [InlineData("+33 6", "'+33 6")]
    [InlineData("@SUM(A1)", "'@SUM(A1)")]
    [InlineData("Paris; France", "\"Paris; France\"")]
    [InlineData("Normal", "Normal")]
    public void CsvProtegeContreLesFormules(string entree, string attendu) =>
        Assert.Equal(attendu, ScoutLink.Ui.Pages.PageJoueurs.CelluleCsv(entree));

    [Fact]
    public void SauvegardeInvalideEstRefusee()
    {
        Assert.Null(ScoutLink.Ui.Pages.PageJoueurs.LireSauvegarde("{pas du json", out _));
        Assert.Null(ScoutLink.Ui.Pages.PageJoueurs.LireSauvegarde("[null]", out _));
        Assert.Null(ScoutLink.Ui.Pages.PageJoueurs.LireSauvegarde("[{\"nom\":\"\"}]", out _));
        var ok = ScoutLink.Ui.Pages.PageJoueurs.LireSauvegarde("{\"joueurs\":[{\"nom\":\"A\",\"vitesse\":-4,\"carriere\":[null]}]}", out string e);
        Assert.Equal("", e);
        Assert.Equal(0, Assert.Single(ok!).Vitesse);
        Assert.Empty(ok![0].Carriere);
    }

    [Fact]
    public void FootballDataLitLesIdentifiantsNumeriques()
    {
        using var doc = JsonDocument.Parse("{\"id\":57,\"code\":\"x\"}");
        Assert.Equal("57", SourceFootballData.Id(doc.RootElement, "id"));
        Assert.Equal("x", SourceFootballData.Id(doc.RootElement, "code"));
        Assert.Equal("", SourceFootballData.Id(doc.RootElement, "absent"));
    }

    [Fact]
    public void ImportDeSessionsInvalideNeTouchePasAuxDonnees()
    {
        StyleJeuService.ConfigurerStockage(Path.Combine(Path.GetTempPath(), "style-" + Guid.NewGuid().ToString("N") + ".json"));
        StyleJeuService.Ajouter(new NouvelleEvaluation("Joueur", "EA FC", "PC", 1, 50, 50, 50, 50, 50, 50, 50, null, null), 0, "Joueur");
        Assert.False(StyleJeuService.ImporterJson("[null]"));
        Assert.False(StyleJeuService.ImporterJson("pas du json"));
        Assert.Single(StyleJeuService.Toutes());
        Assert.True(StyleJeuService.ImporterJson("[{\"NomJoueur\":\"\",\"Indicateurs\":{\"Construction\":400}}]"));
        var s = Assert.Single(StyleJeuService.Toutes());
        Assert.Equal(100, s.Indicateurs.Construction);
        Assert.Equal("Mes matchs", s.NomJoueur);
    }

    [Fact]
    public void ValeurProtegeeFaitLAllerRetour()
    {
        string p = Secrets.Proteger("ma-cle-football-data");
        Assert.StartsWith("PROTECTED:", p, StringComparison.Ordinal);
        Assert.DoesNotContain("ma-cle", p, StringComparison.Ordinal);
        Assert.Equal("ma-cle-football-data", Secrets.Deproteger(p));
        Assert.Equal("ancienne-en-clair", Secrets.Deproteger("ancienne-en-clair"));
        Assert.Equal("defaut", Secrets.Deproteger("PROTECTED:%%%pas-du-base64", "defaut"));
        Assert.Equal("", Secrets.Proteger(""));
    }

    [Theory]
    [InlineData("2025-26", true)]
    [InlineData("2025", true)]
    [InlineData("saison 1", false)]
    [InlineData("2025-2026", false)]
    public void FormatDeSaisonValide(string periode, bool valide) =>
        Assert.Equal(valide, Serveur.Valider(new NouvelleSaison(periode, "Club", 1, 0, 0, 50), out _));

    [Fact]
    public void ArrondiAuDemiSuperieur()
    {
        // Pente exacte de +2,5 : l'arrondi bancaire donnerait 2.
        var j = new Joueur { Nom = "Arrondi" };
        j.Carriere.Add(new Saison { Periode = "2023-24", Note = 70 });
        j.Carriere.Add(new Saison { Periode = "2024-25", Note = 72 });
        j.Carriere.Add(new Saison { Periode = "2025-26", Note = 75 });
        Assert.Equal(3, j.Delta);
    }
}
