using System.Linq;

namespace ScoutLink.Tests;

/// <summary>Tests du parseur d'écran de statistiques FIFA/EA FC (entrée OCR simulée).</summary>
public class OcrTests
{
    /// <summary>Construit un faux écran : libellé au centre, valeur à gauche et à droite.</summary>
    private static ResultatOcr Ecran(params (string Label, string Gauche, string Droite)[] stats)
    {
        var lignes = new List<LigneOcr>();
        for (int i = 0; i < stats.Length; i++)
        {
            var s = stats[i];
            float y = 100 + i * 60;
            var mots = new List<MotOcr>
            {
                new(s.Label, 400, y, 200, 22),
                new(s.Gauche, 140, y, 60, 22),
                new(s.Droite, 820, y, 60, 22)
            };
            string texte = s.Label + " " + s.Gauche + " " + s.Droite;
            lignes.Add(new LigneOcr(texte, mots, 140, y, 740, 22));
        }
        return new ResultatOcr(string.Join("\n", lignes.Select(l => l.Texte)), lignes, 1000, 1000);
    }

    private static readonly (string, string, string)[] MatchComplet =
    {
        ("Possession", "45", "55"),
        ("Tirs", "8", "12"),
        ("Tirs cadres", "3", "6"),
        ("Passes", "420", "540"),
        ("Précision des passes", "81", "88"),
        ("Duels gagnés", "40", "60"),
        ("Tacles", "12", "15"),
        ("Fautes", "11", "8"),
        ("Buts", "1", "2"),
        ("Buts attendus (xG)", "0.9", "1.8")
    };

    [Fact]
    public void EcranDeStatsCompletEstAnalyseCoteDroit()
    {
        var analyse = ParseurStatsFifa.Analyser(Ecran(MatchComplet), "droite");

        Assert.True(analyse.Ok);
        Assert.Equal("droite", analyse.Cote);
        Assert.Equal(55, analyse.Indicateurs.Possession);
        Assert.Equal(60, analyse.Indicateurs.Pression);

        // Construction = précision des passes pondérée par le volume de passes.
        Assert.InRange(analyse.Indicateurs.Construction, 75, 90);
        // Finition = précision des tirs + xG + buts.
        Assert.InRange(analyse.Indicateurs.Finition, 55, 70);
        Assert.InRange(analyse.Indicateurs.Transition, 45, 65);

        Assert.Equal(55, analyse.Stats["possession"]);
        Assert.Equal(12, analyse.Stats["tirs"]);
        Assert.Equal(540, analyse.Stats["passes"]);
        Assert.True(analyse.Confiance >= 70);
        Assert.Equal("droite", analyse.Cote);
        Assert.DoesNotContain(analyse.Avertissements, a => a.Contains("Aucun texte"));
    }

    [Fact]
    public void CoteGaucheLitLesValeursDeGauche()
    {
        var analyse = ParseurStatsFifa.Analyser(Ecran(MatchComplet), "gauche");

        Assert.True(analyse.Ok);
        Assert.Equal("gauche", analyse.Cote);
        Assert.Equal(45, analyse.Indicateurs.Possession);
        Assert.Equal(45, analyse.Stats["possession"]);
        Assert.Equal(8, analyse.Stats["tirs"]);
        Assert.Equal(420, analyse.Stats["passes"]);
    }

    [Fact]
    public void EcranVideEstSignaleSansPlantage()
    {
        var vide = new ResultatOcr("", Array.Empty<LigneOcr>(), 1000, 1000);
        var analyse = ParseurStatsFifa.Analyser(vide);

        Assert.False(analyse.Ok);
        Assert.Empty(analyse.Stats);
        Assert.Contains(analyse.Avertissements, a => a.Contains("Aucun texte"));
        Assert.Contains(analyse.Avertissements, a => a.Contains("Aucune statistique"));
    }

    [Fact]
    public void EcranSansStatistiqueConnueEstRefuse()
    {
        var ecran = Ecran(("Menu principal", "1", "2"), ("Jouer", "3", "4"));
        var analyse = ParseurStatsFifa.Analyser(ecran);

        Assert.False(analyse.Ok);
        Assert.Contains(analyse.Avertissements, a => a.Contains("Aucune statistique"));
    }

    [Theory]
    [InlineData("Possession de balle", "possession")]
    [InlineData("Possession", "possession")]
    [InlineData("Pass Accuracy", "precisionPasses")]
    [InlineData("Précision des passes", "precisionPasses")]
    [InlineData("Shots on target", "tirsCadres")]
    [InlineData("Tirs cadres", "tirsCadres")]
    [InlineData("Expected Goals (xG)", "xg")]
    [InlineData("Fouls", "fautes")]
    [InlineData("Corners", "corners")]
    [InlineData("Saves", "arrets")]
    public void LibellesFrancaisEtAnglaisSontReconnus(string libelle, string attendu)
    {
        Assert.Equal(attendu, ParseurStatsFifa.CleDeLigne(libelle));
    }

    [Theory]
    [InlineData("Menu principal")]
    [InlineData("n'importe quoi")]
    [InlineData("")]
    public void LibelleInconnuRetourneNull(string libelle)
    {
        Assert.Null(ParseurStatsFifa.CleDeLigne(libelle));
    }

    [Fact]
    public void LibelleLePlusSpecifiqueEstPrioritaire()
    {
        // « tirs cadres » ne doit pas être réduit à « tirs ».
        Assert.Equal("tirsCadres", ParseurStatsFifa.CleDeLigne("Tirs cadres"));
        Assert.Equal("tirs", ParseurStatsFifa.CleDeLigne("Tirs"));
        Assert.Equal("precisionPasses", ParseurStatsFifa.CleDeLigne("Précision des passes"));
        Assert.Equal("passes", ParseurStatsFifa.CleDeLigne("Passes"));
    }

    [Fact]
    public void MoteurOcrSignaleSaDisponibiliteSansException()
    {
        // Sur une machine sans pack OCR, la liste est vide mais l'appel ne doit pas planter.
        var langues = OcrEcran.Langues;
        Assert.NotNull(langues);
        Assert.Equal(langues.Count > 0, OcrEcran.Disponible);
    }
}
