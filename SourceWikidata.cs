using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using ScoutLink.Ui;

/// <summary>Wikidata via SPARQL endpoint JSON : jeunes footballeurs avec date de naissance, pays, club.</summary>
public class SourceWikidata : ISourceDonneesWeb
{
    public string Nom => "Wikidata (SPARQL)";
    public string CleCache => "web:wikidata:jeunes-tm-v2";
    public bool Active => Config.SourceWikidataActive;

    public async Task<SourceResult> MettreAJourAsync(IDepot depot, CancellationToken ct = default)
    {
        const string endpoint = "https://query.wikidata.org/sparql";
        const string sparql = @"
SELECT ?joueur (SAMPLE(?nom) AS ?joueurLabel) (MAX(?naissance) AS ?dateNaissance) (SAMPLE(?paysNom) AS ?paysLabel)
       (SAMPLE(?clubNom) AS ?clubLabel) (SAMPLE(?image) AS ?photo) (SAMPLE(?tm) AS ?transfermarkt) WHERE {
  ?joueur wdt:P106 wd:Q937857;
          wdt:P569 ?naissance.
  FILTER(?naissance >= ""2004-01-01T00:00:00Z""^^xsd:dateTime)
  ?joueur wdt:P2446 ?tm.
  OPTIONAL { ?joueur wdt:P27 ?pays. ?pays rdfs:label ?paysNom. FILTER(LANG(?paysNom) = ""fr"") }
  OPTIONAL { ?joueur p:P54 ?st. ?st ps:P54 ?club. FILTER NOT EXISTS { ?st pq:P582 ?fin. } ?club rdfs:label ?clubNom. FILTER(LANG(?clubNom) = ""fr"") }
  OPTIONAL { ?joueur wdt:P18 ?image. }
  OPTIONAL { ?joueur rdfs:label ?nom. FILTER(LANG(?nom) IN (""fr"", ""en"")) }
}
GROUP BY ?joueur
ORDER BY DESC(?dateNaissance)
LIMIT 60";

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
                !res.TryGetProperty("bindings", out var bindings)) return ErreurResultat(L.T("Aucune donnée Wikidata."), 0, 0, erreurs);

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
                if (DateTime.TryParse(dateNaissance, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal, out var naissance))
                {
                    var auj = DateTime.Today;
                    age = auj.Year - naissance.Year - (auj.DayOfYear < naissance.DayOfYear ? 1 : 0);
                    age = Math.Clamp(age, 0, 60);
                }

                // P2446 = identifiant Transfermarkt : même identité que l'Observatoire (préfixe tm:),
                // ce qui relie la fiche aux données réelles sans fusion hasardeuse par le nom.
                string tm = GetLabel(b, "transfermarkt");
                string entite = GetEntityId(GetLabel(b, "joueur"));
                string idExterne = tm.Length > 0 && tm.All(char.IsDigit) ? ServiceMonde.PrefixeId + tm
                    : string.IsNullOrWhiteSpace(entite) ? "" : "wikidata:" + entite;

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
        TaskCanceledException => L.T("Délai dépassé lors de la connexion à Wikidata."),
        HttpRequestException => L.T("Connexion impossible à Wikidata."),
        JsonException => L.T("Réponse Wikidata invalide."),
        _ => L.F("Erreur Wikidata: {0}", ex.Message)
    };
}