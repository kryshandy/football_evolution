using System.Globalization;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using AngleSharp.Dom;
using AngleSharp.Html.Parser;
using ScoutLink.Ui;

/// <summary>Scraping de Wikipedia (Golden Boy) via AngleSharp, sélecteurs CSS défensifs.</summary>
public class SourceWikipedia : ISourceDonneesWeb
{
    public string Nom => "Wikipedia (Golden Boy)";
    public string CleCache => "web:wiki:goldenboy";
    public bool Active => Config.SourceWikipediaActive;

    private static readonly HtmlParser Parser = new();

    public async Task<SourceResult> MettreAJourAsync(IDepot depot, CancellationToken ct = default)
    {
        const string url = "https://en.wikipedia.org/wiki/Golden_Boy_(award)";
        var erreurs = new List<string>();
        int ajoutes = 0, misesAJour = 0, lus = 0;

        try
        {
            string html;
            if (!CacheApi.Essayer(CleCache, out string? cache) || string.IsNullOrEmpty(cache))
            {
                html = await ConnexionWeb.GetStringAsync(CleCache, url, ct);
                CacheApi.Ecrire(CleCache, html);
            }
            else
            {
                html = cache!;
            }

            var doc = Parser.ParseDocument(html);
            var tables = doc.QuerySelectorAll("table.wikitable");

            foreach (var table in tables)
            {
                var premiereLigne = table.QuerySelector("tr");
                var entetes = premiereLigne?.QuerySelectorAll("th, td")
                    .Select(x => Normaliser(x.TextContent)).ToList() ?? new List<string>();
                if (!entetes.Any(e => e.Contains("winner") || e.Contains("player"))) continue;

                int iAnnee = Index(entetes, "year");
                int iJoueur = Index(entetes, "winner", "player");
                int iClub = Index(entetes, "club", "team");

                foreach (var tr in table.QuerySelectorAll("tr").Skip(1))
                {
                    ct.ThrowIfCancellationRequested();
                    var cellules = tr.QuerySelectorAll("th, td");
                    if (cellules.Length == 0) continue;
                    string joueur = Texte(cellules, iJoueur);
                    if (string.IsNullOrWhiteSpace(joueur)) continue;
                    string annee = Texte(cellules, iAnnee);
                    string club = Texte(cellules, iClub);
                    lus++;

                    var joueurImporte = new Joueur
                    {
                        Nom = joueur,
                        Pays = "",
                        Age = 0, // âge inconnu : jamais inventé
                        Poste = "Inconnu",
                        Club = string.IsNullOrWhiteSpace(club) ? "Sans club" : club,
                        Reel = true,
                        Suivi = false,
                        IdExterne = "wiki:goldenboy:" + Slug(joueur),
                        Commentaires = new List<Commentaire>
                        {
                            new() { Date = DateStr(), Texte = "Importé depuis Wikipedia (Golden Boy) " + annee }
                        }
                    };

                    if (depot.Fusionner(joueurImporte, Nom) == null)
                    {
                        depot.Ajouter(joueurImporte);
                        ajoutes++;
                    }
                    else
                    {
                        misesAJour++;
                    }
                    if (ajoutes + misesAJour >= 20) break;
                }
                if (ajoutes + misesAJour >= 20) break;
            }

            return new SourceResult
            {
                Source = Nom, Ok = true, Lus = lus, Ajoutes = ajoutes, MisesAJour = misesAJour,
                Erreurs = erreurs, Url = url, DateImport = DateTime.Now
            };
        }
        catch (Exception ex)
        {
            erreurs.Add(MessageErreur(ex));
            Journal.Erreur("Maj Wikipedia", ex);
            return new SourceResult
            {
                Source = Nom, Ok = false, Lus = lus, Ajoutes = ajoutes, MisesAJour = misesAJour,
                Erreurs = erreurs, Url = url, Erreur = erreurs.LastOrDefault(),
                DateImport = DateTime.Now
            };
        }
    }

    private static string DateStr() => DateTime.Now.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);

    private static int Index(List<string> entetes, params string[] candidats)
    {
        for (int i = 0; i < entetes.Count; i++)
            foreach (string c in candidats)
                if (entetes[i].Contains(c)) return i;
        return -1;
    }

    private static string Texte(IHtmlCollection<IElement> cellules, int index)
    {
        if (index < 0 || index >= cellules.Length) return "";
        string texte = cellules[index].TextContent;
        texte = WebUtility.HtmlDecode(texte ?? "");
        texte = texte.Replace("\n", " ").Replace("\r", " ");
        texte = Regex.Replace(texte, @"\[[^\]]*\]", "");
        texte = Regex.Replace(texte, @"\s+", " ").Trim();
        return texte;
    }

    private static string Normaliser(string texte)
    {
        var d = (texte ?? "").Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(d.Length);
        foreach (char c in d)
            if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark)
                sb.Append(char.ToLowerInvariant(c));
        return Regex.Replace(sb.ToString(), @"[^a-z0-9\s]", " ").Trim();
    }

    private static string Slug(string texte) => Regex.Replace(Normaliser(texte), @"\s+", "-");

    private static string MessageErreur(Exception ex) => ex switch
    {
        TaskCanceledException => L.T("Délai dépassé lors de la connexion à Wikipedia."),
        HttpRequestException => L.T("Connexion impossible à Wikipedia."),
        _ => L.F("Erreur Wikipedia: {0}", ex.Message)
    };
}