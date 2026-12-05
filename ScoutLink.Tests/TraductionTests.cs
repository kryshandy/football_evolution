using System.Text;
using System.Text.RegularExpressions;
using ScoutLink.Ui;
using ScoutLink.Ui.Pages;

namespace ScoutLink.Tests;

/// <summary>
/// Complétude de la traduction anglaise : chaque texte passé à L.T / L.F dans le code (et chaque texte de la visite
/// guidée et de l'aide) doit avoir une entrée dans Ui/Traductions/en.json.
/// </summary>
public class TraductionTests
{
    private static string RacineSources()
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d != null && !File.Exists(Path.Combine(d.FullName, "ScoutLink.csproj"))) d = d.Parent;
        return d?.FullName ?? throw new DirectoryNotFoundException("ScoutLink.csproj introuvable");
    }

    /// <summary>Tous les fichiers .cs de l'application : Ui/, Jeu/, Monde/, Rapports/ et ceux de la racine.</summary>
    private static IEnumerable<string> FichiersSources()
    {
        string racine = RacineSources();
        foreach (var dossier in new[] { "Ui", "Jeu", "Monde", "Rapports" })
        {
            string chemin = Path.Combine(racine, dossier);
            if (!Directory.Exists(chemin)) continue;
            foreach (var f in Directory.EnumerateFiles(chemin, "*.cs", SearchOption.AllDirectories))
                if (!EstGenere(f)) yield return f;
        }
        foreach (var f in Directory.EnumerateFiles(racine, "*.cs", SearchOption.TopDirectoryOnly))
            if (!EstGenere(f)) yield return f;
    }

    private static bool EstGenere(string f) =>
        f.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar) ||
        f.Contains(Path.DirectorySeparatorChar + "bin" + Path.DirectorySeparatorChar);

    /// <summary>Convertit le contenu d'une chaîne C# ordinaire (entre guillemets) en texte réel.</summary>
    private static string Deséchapper(string s)
    {
        if (!s.Contains('\\')) return s;
        var sb = new StringBuilder(s.Length);
        for (int i = 0; i < s.Length; i++)
        {
            char c = s[i];
            if (c != '\\' || i + 1 >= s.Length) { sb.Append(c); continue; }
            char n = s[++i];
            switch (n)
            {
                case '"': sb.Append('"'); break;
                case '\\': sb.Append('\\'); break;
                case '\'': sb.Append('\''); break;
                case 'n': sb.Append('\n'); break;
                case 'r': sb.Append('\r'); break;
                case 't': sb.Append('\t'); break;
                case '0': sb.Append('\0'); break;
                case 'u' when i + 4 < s.Length + 0 && int.TryParse(s.AsSpan(i + 1, 4), System.Globalization.NumberStyles.HexNumber, null, out int cp):
                    sb.Append((char)cp); i += 4; break;
                default: sb.Append('\\').Append(n); break;
            }
        }
        return sb.ToString();
    }

    private static readonly Regex AppelTraduction = new(@"\bL\.[TF]\(\s*""((?:[^""\\\r\n]|\\.)*)""", RegexOptions.Compiled);
    private static readonly Regex LitteralOrdinaire = new(@"(?<!\$)""((?:[^""\\\r\n]|\\.)*)""", RegexOptions.Compiled);
    private static readonly Regex MessageValidation = new(@"ErrorMessage\s*=\s*""((?:[^""\\\r\n]|\\.)*)""", RegexOptions.Compiled);

    /// <summary>Textes passés à L.T(« … ») / L.F(« … », …) dans le code, avec le fichier d'origine.</summary>
    private static Dictionary<string, string> TextesDuCode()
    {
        string racine = RacineSources();
        var textes = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var f in FichiersSources())
        {
            string s = File.ReadAllText(f);
            string court = Path.GetRelativePath(racine, f);
            foreach (Match m in AppelTraduction.Matches(s)) textes.TryAdd(Deséchapper(m.Groups[1].Value), court);
            // Messages de validation (attributs, donc constantes) : traduits à l'affichage par Serveur.Valider.
            foreach (Match m in MessageValidation.Matches(s)) textes.TryAdd(Deséchapper(m.Groups[1].Value), court);
        }
        return textes;
    }

    /// <summary>Textes de la visite guidée et de l'aide, traduits à l'affichage depuis leurs données.</summary>
    private static Dictionary<string, string> TextesDeDonnees()
    {
        var textes = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var e in VisiteEtapes.Liste())
        {
            textes.TryAdd(e.Chapitre, "VisiteEtapes (chapitre)");
            textes.TryAdd(e.Titre, "VisiteEtapes (titre)");
            textes.TryAdd(e.Texte, "VisiteEtapes (texte)");
        }
        foreach (var (touches, action) in PageAide.Raccourcis)
        {
            textes.TryAdd(touches, "PageAide.Raccourcis");
            textes.TryAdd(action, "PageAide.Raccourcis");
        }
        foreach (var (question, reponse) in PageAide.Faq)
        {
            textes.TryAdd(question, "PageAide.Faq");
            textes.TryAdd(reponse, "PageAide.Faq");
        }
        return textes;
    }

    private static string Court(string s) => (s.Length > 70 ? s[..70] + "…" : s).Replace("\n", "\\n");

    [Fact]
    public void TousLesTextesTraduitsDuCodeOntUneEntreeAnglaise()
    {
        var en = L.Charger("en");
        var attendus = TextesDuCode();
        foreach (var (k, v) in TextesDeDonnees()) attendus.TryAdd(k, v);
        Assert.True(attendus.Count > 500, "Le scan du code n'a trouvé que " + attendus.Count + " textes : racine des sources incorrecte ?");

        var manquants = attendus.Where(a => !en.ContainsKey(a.Key)).Select(a => a.Value + " : « " + Court(a.Key) + " »").OrderBy(x => x, StringComparer.Ordinal).ToList();
        Assert.True(manquants.Count == 0,
            manquants.Count + " texte(s) sans traduction dans Ui/Traductions/en.json :\n" + string.Join("\n", manquants));
    }

    [Fact]
    public void LesEntreesAnglaisesInutiliseesRestentRares()
    {
        var en = L.Charger("en");
        var connus = new HashSet<string>(StringComparer.Ordinal);
        foreach (var f in FichiersSources())
        {
            string s = File.ReadAllText(f);
            foreach (Match m in LitteralOrdinaire.Matches(s)) connus.Add(Deséchapper(m.Groups[1].Value));
        }
        foreach (var k in TextesDeDonnees().Keys) connus.Add(k);

        var orphelines = en.Keys.Where(k => !connus.Contains(k)).OrderBy(k => k, StringComparer.Ordinal).ToList();
        // Simple avertissement : on tolère jusqu'à 2 % d'entrées dont le texte n'apparaît plus tel quel dans le code.
        double tolere = Math.Max(2, en.Count * 0.02);
        Assert.True(orphelines.Count <= tolere,
            orphelines.Count + " entrée(s) de en.json sans texte correspondant dans le code (max " + (int)tolere + ") :\n" +
            string.Join("\n", orphelines.Select(Court)));
    }
}
