using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

/// <summary>Wikidata via SPARQL endpoint JSON : jeunes footballeurs avec date de naissance, pays, club.</summary>
public class SourceWikidata : ISourceDonneesWeb
{
    public string Nom => "Wikidata (SPARQL)";
    public string CleCache => "web:wikidata:young-footballers";
    public bool Active => Config.SourceWikidataActive;

    public async Task<SourceResult> MettreAJourAsync(IDepot depot, CancellationToken ct = default)
    {
        const string endpoint = "https://query.wikidata.org/sparql";
        const string sparql = @"
SELECT ?joueur ?joueurLabel ?dateNaissance ?paysLabel ?clubLabel ?photo WHERE {
  ?joueur wdt:P106 wd:Q937857;
          wdt:P27 ?pays;
          wdt:P569 ?dateNaissance.
  OPTIONAL { ?joueur wdt:P54 ?club. }
  OPTIONAL { ?joueur wdt:P18 ?photo. }
  SERVICE wikibase:label { bd:serviceParam wikibase:language ""fr,en"". }
}
ORDER BY ?dateNaissance
LIMIT 30";

        var erreurs = new List<string>();
        int ajoutes = 0, misesAJour = 0, lus = 0;

        try
        {
            string url = endpoint + "?query=" + Uri.EscapeDataString(sparql) + "&format=json";
            string json;
            if (!CacheApi.Essayer(CleCache, out string? cache) || string.IsNullOrEmpty(cache))
            {
                json = await ConnexionWeb.GetStringAsync(CleCache, url, ct);
                CacheApi.Ecrire(CleCache, json);
            }
            else
            {
                json = cache!;
            }

            using var doc = JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty("results", out var res) ||
                !res.TryGetProperty("bindings", out var bindings)) return ErreurResultat("Aucune donnée Wikidata.", 0, 0, erreurs);

            foreach (var b in bindings.EnumerateArray())
            {
                ct.ThrowIfCancellationRequested();
                string nom = GetLabel(b, "joueurLabel");
                if (string.IsNullOrWhiteSpace(nom)) continue;
                lus++;

                string dateNaissance = GetLabel(b, "dateNaissance");
                string pays = GetLabel(b, "paysLabel");
                string club = GetLabel(b, "clubLabel");
                string photo = GetLabel(b, "photo");

                int age = 0;
                if (DateTime.TryParse(dateNaissance, CultureInfo.InvariantCulture, DateTimeStyles.None, out var naissance))
                    age = Math.Clamp(DateTime.Today.Year - naissance.Year, 10, 45);

                string entite = GetEntityId(GetLabel(b, "joueur"));
                string idExterne = string.IsNullOrWhiteSpace(entite) ? "" : "wikidata:" + entite;

                var joueurImporte = new Joueur
                {
                    Nom = nom,
                    Pays = pays,
                    Age = age,
                    Poste = "Inconnu",
                    Club = string.IsNullOrWhiteSpace(club) ? "Sans club" : club,
                    Reel = true,
                    Suivi = false,
                    IdExterne = idExterne,
                    Photo = photo,
                    Commentaires = new List<Commentaire>
                    {
                        new() { Date = DateStr(), Texte = "Importé depuis Wikidata (SPARQL)" }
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
            }

            return new SourceResult { Source = Nom, Ok = true, Lus = lus, Ajoutes = ajoutes, MisesAJour = misesAJour, Erreurs = erreurs, Url = endpoint, DateImport = DateTime.Now };
        }
        catch (Exception ex)
        {
            erreurs.Add(MessageErreur(ex));
            Journal.Erreur("Maj Wikidata", ex);
            return new SourceResult { Source = Nom, Ok = false, Lus = lus, Ajoutes = ajoutes, MisesAJour = misesAJour, Erreurs = erreurs, Url = endpoint, Erreur = erreurs.LastOrDefault(), DateImport = DateTime.Now };
        }
    }

    private static string GetLabel(JsonElement binding, string nomVar)
    {
        if (binding.TryGetProperty(nomVar, out var v) && v.TryGetProperty("value", out var val))
            return val.GetString() ?? "";
        return "";
    }

    private static string GetEntityId(string uri)
    {
        if (string.IsNullOrEmpty(uri)) return "";
        var idx = uri.LastIndexOf('/');
        return idx >= 0 ? uri[(idx + 1)..] : uri;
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

    private static string DateStr() => DateTime.Now.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);

    private static SourceResult ErreurResultat(string msg, int lus, int ajoutes, List<string> erreurs)
    {
        erreurs.Add(msg);
        return new SourceResult
        {
            Source = "Wikidata (SPARQL)", Ok = false, Lus = lus, Ajoutes = ajoutes,
            Erreurs = erreurs, Erreur = msg, DateImport = DateTime.Now
        };
    }

    private static string MessageErreur(Exception ex) => ex switch
    {
        TaskCanceledException => "Délai dépassé lors de la connexion à Wikidata.",
        HttpRequestException => "Connexion impossible à Wikidata.",
        JsonException => "Réponse Wikidata invalide.",
        _ => "Erreur Wikidata: " + ex.Message
    };
}