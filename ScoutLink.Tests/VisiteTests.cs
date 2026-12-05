using System.Text.RegularExpressions;
using System.Windows;
using ScoutLink.Ui;

namespace ScoutLink.Tests;

public class VisiteTests
{
    private static string RacineSources()
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d != null && !File.Exists(Path.Combine(d.FullName, "ScoutLink.csproj"))) d = d.Parent;
        return d?.FullName ?? throw new DirectoryNotFoundException("ScoutLink.csproj introuvable");
    }

    /// <summary>Tous les repères posés dans le code : .Repere("x") et ceux du menu (« nav. » + clé d'entrée).</summary>
    private static HashSet<string> ReperesDuCode()
    {
        var reperes = new HashSet<string>(StringComparer.Ordinal) { "nav" };
        foreach (var f in Directory.EnumerateFiles(Path.Combine(RacineSources(), "Ui"), "*.cs", SearchOption.AllDirectories))
        {
            string s = File.ReadAllText(f);
            foreach (Match m in Regex.Matches(s, @"\.Repere\(""([^""]+)""\)")) reperes.Add(m.Groups[1].Value);
            foreach (Match m in Regex.Matches(s, @"\bEntree(?:Bas)?\(""([a-z]+)""")) reperes.Add("nav." + m.Groups[1].Value);
        }
        return reperes;
    }

    [Fact]
    public void ChaqueEtapeVisePointUnRepereExistant()
    {
        var reperes = ReperesDuCode();
        var etapes = VisiteEtapes.Liste();
        Assert.True(etapes.Count >= 25, "La visite doit couvrir toutes les fonctionnalités phares.");
        var manquants = etapes.Where(e => e.Cible != null && !reperes.Contains(e.Cible)).Select(e => e.Titre + " → " + e.Cible).ToList();
        Assert.True(manquants.Count == 0, "Repères introuvables : " + string.Join(", ", manquants));
    }

    [Fact]
    public void ChaqueEtapeAUnTexteEtUnTypeDePageCoherent()
    {
        foreach (var e in VisiteEtapes.Liste())
        {
            Assert.False(string.IsNullOrWhiteSpace(e.Titre));
            Assert.True(e.Texte.Length >= 40, "Texte trop court : " + e.Titre);
            Assert.Equal(e.Page == null, e.TypePage == null);
        }
    }

    [Fact]
    public void LaVisiteCouvreTousLesChapitres()
    {
        var chapitres = VisiteEtapes.Liste().Select(e => e.Chapitre).Distinct().ToList();
        Assert.Equal(7, chapitres.Count);
    }

    [Theory]
    [InlineData(800, 600)]
    [InlineData(1000, 640)]
    [InlineData(1920, 1080)]
    public void LaBulleResteToujoursDansLaFenetre(double l, double h)
    {
        var taille = new Size(400, 260);
        var zones = new Rect?[]
        {
            null, new Rect(0, 0, 236, h), new Rect(l - 50, h - 50, 40, 40), new Rect(10, 10, l - 20, h - 20),
            new Rect(300, 100, 200, 80), new Rect(l - 300, 20, 280, 40)
        };
        foreach (var z in zones)
        {
            var p = Visite.Placer(z, taille, l, h);
            Assert.InRange(p.X, 0, l - taille.Width);
            Assert.InRange(p.Y, 0, h - taille.Height);
        }
    }

    [Fact]
    public void LaBulleNeCachePasLaZoneQuandIlYALaPlace()
    {
        var zone = new Rect(260, 200, 300, 120);
        var p = Visite.Placer(zone, new Size(400, 260), 1600, 900);
        Assert.False(new Rect(p, new Size(400, 260)).IntersectsWith(zone));
    }

    [Fact]
    public void LaTraductionRetombeSurLeFrancaisEtNeRenvoieJamaisVide()
    {
        L.Initialiser("en");
        try
        {
            Assert.Equal("Texte sans traduction connue xyz", L.T("Texte sans traduction connue xyz"));
            Assert.Equal("", L.T(""));
            Assert.Contains("3", L.F("{0} · étape {1} sur {2}", "A", 3, 9), StringComparison.Ordinal);
        }
        finally { L.Initialiser("fr"); }
        Assert.Equal("Tableau de bord", L.T("Tableau de bord"));
    }

    [Fact]
    public void LesTraductionsAnglaisesSontValides()
    {
        var en = L.Charger("en");
        foreach (var (fr, t) in en)
        {
            Assert.False(string.IsNullOrWhiteSpace(t), "Traduction vide : " + fr);
            // Les espaces réservés {0}, {1}… doivent être conservés à l'identique.
            var a = Regex.Matches(fr, @"\{\d+[^}]*\}").Select(m => m.Value).OrderBy(x => x, StringComparer.Ordinal);
            var b = Regex.Matches(t, @"\{\d+[^}]*\}").Select(m => m.Value).OrderBy(x => x, StringComparer.Ordinal);
            Assert.True(a.SequenceEqual(b), "Espaces réservés différents : " + fr);
        }
    }
}
