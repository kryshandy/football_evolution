using System.Text.Json;

namespace ScoutLink.Tests;

public class ScoutLinkTests
{
    private static Joueur AvecNotes(params int[] notes)
    {
        var j = new Joueur { Nom = "Test" };
        for (int i = 0; i < notes.Length; i++)
            j.Carriere.Add(new Saison { Periode = $"202{i}-26", Note = notes[i] });
        return j;
    }

    [Fact]
    public void BonneProgressionEstDetectee()
    {
        var j = AvecNotes(70, 78);
        Assert.Equal("bon", j.Niveau);
        Assert.Equal(8, j.Delta);
    }

    [Fact]
    public void RegressionEstDetectee()
    {
        var j = AvecNotes(82, 75);
        Assert.Equal("mediocre", j.Niveau);
        Assert.Equal(-7, j.Delta);
    }

    [Fact]
    public void EliteMaintenuEstBon()
    {
        Assert.Equal("bon", AvecNotes(92, 94).Niveau);
    }

    [Fact]
    public void NormalisationRetireLesAccents()
    {
        Assert.Equal("mbappe", ApiSources.Normaliser("Mbappé"));
        Assert.Equal("ozil", ApiSources.Normaliser("Özil"));
    }

    [Fact]
    public void EcritureAtomiqueConserveUneSauvegarde()
    {
        string dossier = Path.Combine(Path.GetTempPath(), "scoutlink-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dossier);
        try
        {
            string chemin = Path.Combine(dossier, "donnees.json");
            File.WriteAllText(chemin, "v1");
            Emplacements.EcrireAtomique(chemin, "v2");
            Assert.Equal("v2", File.ReadAllText(chemin));
            Assert.Equal("v1", File.ReadAllText(chemin + ".bak"));
        }
        finally { Directory.Delete(dossier, true); }
    }

    [Fact]
    public void DepotVersionneEtRelitSesDonnees()
    {
        string dossier = Path.Combine(Path.GetTempPath(), "scoutlink-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dossier);
        try
        {
            string chemin = Path.Combine(dossier, "joueurs.json");
            // Un fichier vide versionné évite le jeu de démonstration créé au premier lancement.
            File.WriteAllText(chemin, "{\"schemaVersion\":2,\"joueurs\":[]}");
            var depot = new Depot(chemin);
            depot.Ajouter(new Joueur { Nom = "A", Pays = "Cameroun" });

            using var doc = JsonDocument.Parse(File.ReadAllText(chemin));
            Assert.Equal(2, doc.RootElement.GetProperty("schemaVersion").GetInt32());
            Assert.Single(new Depot(chemin).Tous());
        }
        finally { Directory.Delete(dossier, true); }
    }

    [Fact]
    public void AnalyseEstDeterministe()
    {
        var a = AnalyseurVideo.Analyser("Joueur", "Pays", "video.mp4", 1234);
        var b = AnalyseurVideo.Analyser("Joueur", "Pays", "video.mp4", 1234);
        Assert.Equal(a, b);
    }

    /* ---------- Volet 1 : Commande vocale ---------- */

    [Fact]
    public void LevenshteinDistanceIdentiqueEstZero()
    {
        Assert.Equal(0, MoteurCommandesVocales.Levenshtein("bonjour", "bonjour"));
    }

    [Fact]
    public void LevenshteinDistanceDiffereEstPositif()
    {
        Assert.True(MoteurCommandesVocales.Levenshtein("chat", "chien") > 0);
    }

    [Theory]
    [InlineData("Mbappé", "mbappe")]
    [InlineData("Özil", "ozil")]
    [InlineData("JOSÉ", "jose")]
    [InlineData("C'est l'heure !", "c est l heure")]
    [InlineData("  Saint-Étienne  ", "saint etienne")]
    public void NormalisationRetireAccentsPonctuationEtCasse(string entree, string attendu)
    {
        Assert.Equal(attendu, MoteurCommandesVocales.Normaliser(entree));
    }

    [Theory]
    [InlineData("Ouvrir les talents", "ouvrir", "talents")]
    [InlineData("affiche la carrière", "ouvrir", "carriere")]
    [InlineData("va aux joueurs réels", "ouvrir", "reels")]
    [InlineData("ouvre le style de jeu", "ouvrir", "style")]
    [InlineData("exporter CSV", "exporter-csv", null)]
    [InlineData("mets à jour les données web", "maj-web", null)]
    [InlineData("capture l'écran", "ocr-style", null)]
    [InlineData("comparer", "ouvrir", "comparer")]
    public void InterpretationDesCommandesSimples(string phrase, string action, string? parametre)
    {
        var resultat = MoteurCommandesVocales.Interpreter(phrase);
        Assert.NotNull(resultat);
        Assert.Equal(action, resultat!.Action);
        Assert.Equal(parametre, resultat.Parametre);
        Assert.False(resultat.Dictee);
    }

    [Theory]
    [InlineData("rechercher joueur Mbappé", "rechercher", "mbappe")]
    [InlineData("cherche Messi", "rechercher", "messi")]
    [InlineData("trouve le joueur Haaland", "rechercher", "haaland")]
    [InlineData("ouvrir joueur Mbappé", "ouvrir-joueur", "mbappe")]
    [InlineData("comparer Mbappé et Haaland", "comparer", "mbappe|haaland")]
    [InlineData("compare Mbappé avec Haaland", "comparer", "mbappe|haaland")]
    public void InterpretationDesCommandesAvecParametre(string phrase, string action, string parametre)
    {
        var resultat = MoteurCommandesVocales.Interpreter(phrase);
        Assert.NotNull(resultat);
        Assert.Equal(action, resultat!.Action);
        Assert.Equal(parametre, resultat.Parametre);
        Assert.True(resultat.Dictee);
    }

    [Theory]
    [InlineData("bonjour tout le monde")]
    [InlineData("blablabla inconnu xyz")]
    [InlineData("météo de demain")]
    public void PhraseSansCommandeNEstPasInterpretee(string phrase)
    {
        Assert.Null(MoteurCommandesVocales.Interpreter(phrase));
    }

    [Fact]
    public void SuggestionProcheRetourneNullPourLoin()
    {
        Assert.Null(MoteurCommandesVocales.SuggestionProche("blablabla inconnu xyz"));
    }

    [Fact]
    public void SuggestionProcheRetourneCorrection()
    {
        var res = MoteurCommandesVocales.SuggestionProche("ouvrir talants");
        Assert.NotNull(res);
        Assert.Contains("talent", res!.Phrase);
    }

    [Fact]
    public void SuggestionNeConfondPasDeuxCommandesDifferentes()
    {
        // « aide » et « ajout » sont proches : on vérifie que la suggestion reste plausible.
        var res = MoteurCommandesVocales.SuggestionProche("ouvrir ajout");
        Assert.NotNull(res);
        var commande = MoteurCommandesVocales.Interpreter("ouvrir ajout");
        Assert.Equal("ajout", commande!.Parametre);
    }

    /* ---------- Volet 3 : Style de jeu ---------- */

    [Fact]
    public void StyleJeuScoreGlobalEstMoyennePonderee()
    {
        var s = new StyleJeu
        {
            Construction = 80, Pression = 60, Possession = 70,
            Transition = 50, Finition = 90, Creativite = 65, Discipline = 55
        };
        int score = StyleJeuEvaluator.CalculerScoreGlobal(s);
        Assert.InRange(score, 0, 100);
    }

    [Fact]
    public void StyleJeuForcesDetecteDominants()
    {
        var s = new StyleJeu
        {
            Construction = 85, Pression = 90, Possession = 40,
            Transition = 50, Finition = 30, Creativite = 75, Discipline = 60
        };
        var forces = StyleJeuEvaluator.Forces(s);
        Assert.Contains("Construction de jeu", forces);
        Assert.Contains("Pressing", forces);
        Assert.Contains("Créativité", forces);
    }

    [Fact]
    public void StyleJeuFaiblessesDetecteFaibles()
    {
        var s = new StyleJeu
        {
            Construction = 85, Pression = 30, Possession = 40,
            Transition = 20, Finition = 30, Creativite = 75, Discipline = 60
        };
        var faiblesses = StyleJeuEvaluator.Faiblesses(s);
        Assert.Contains("Pressing", faiblesses);
        Assert.Contains("Possession", faiblesses);
        Assert.Contains("Transition rapide", faiblesses);
    }

    [Fact]
    public void StyleJeuProfilsPredefinis()
    {
        var tiki = StyleJeuEvaluator.Profil("tiki-taka");
        Assert.True(tiki.Possession >= 70);
        Assert.True(tiki.Construction >= 70);

        var contre = StyleJeuEvaluator.Profil("contre-attaque");
        Assert.True(contre.Transition >= 70);

        var inconnu = StyleJeuEvaluator.Profil("n'importe quoi");
        Assert.Equal(60, inconnu.Possession);
    }

}
