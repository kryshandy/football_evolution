using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using ScoutLink.Ui;

public class ApiException : Exception
{
    public ApiException(string message) : base(message) { }
}

/// <summary>Recherche de vrais joueurs : TheSportsDB sans clé, API-Football avec clé.</summary>
public static class ApiSources
{
    public static string Normaliser(string texte)
    {
        string decomposer = texte.Normalize(NormalizationForm.FormD);
        var resultat = new StringBuilder();
        foreach (char c in decomposer)
            if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark) resultat.Append(c);
        return resultat.ToString().ToLowerInvariant();
    }

    internal static string Poste(string p)
    {
        p = Normaliser(p);
        if (p.Contains("goal")) return "Gardien";
        if (p.Contains("back") || p.Contains("defen")) return "Défenseur";
        if (p.Contains("mid")) return "Milieu";
        if (p.Contains("forward") || p.Contains("striker") || p.Contains("wing") || p.Contains("attack")) return "Attaquant";
        return "Inconnu";
    }
}

public static class TheSportsDb
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(10) };

    private static string Txt(JsonElement e, string nom) =>
        e.TryGetProperty(nom, out var v) && v.ValueKind == JsonValueKind.String ? (v.GetString() ?? "") : "";

    public static async Task<List<Joueur>> RechercherAsync(string nom)
    {
        string url = $"https://www.thesportsdb.com/api/v1/json/{Config.CleTheSportsDb}/searchplayers.php?p={Uri.EscapeDataString(nom)}";
        string json;
        if (!CacheApi.Essayer("tsdb:" + ApiSources.Normaliser(nom), out json))
        {
            json = await Http.GetStringAsync(url);
            CacheApi.Ecrire("tsdb:" + ApiSources.Normaliser(nom), json);
        }

        var resultat = new List<Joueur>();
        using var doc = JsonDocument.Parse(json);
        if (!doc.RootElement.TryGetProperty("player", out var tableau) || tableau.ValueKind != JsonValueKind.Array)
            return resultat;

        foreach (var p in tableau.EnumerateArray())
        {
            string sport = Txt(p, "strSport");
            if (sport != "" && !string.Equals(sport, "Soccer", StringComparison.OrdinalIgnoreCase)) continue;

            int age = 0;
            if (DateTime.TryParse(Txt(p, "dateBorn"), CultureInfo.InvariantCulture, DateTimeStyles.None, out var naissance))
            {
                age = DateTime.Today.Year - naissance.Year;
                if (naissance.Date > DateTime.Today.AddYears(-age)) age--;
            }

            string photo = Txt(p, "strCutout");
            if (photo == "") photo = Txt(p, "strThumb");
            string club = Txt(p, "strTeam");
            resultat.Add(new Joueur
            {
                Nom = Txt(p, "strPlayer"), Pays = Txt(p, "strNationality"), Age = age,
                Poste = ApiSources.Poste(Txt(p, "strPosition")), Club = club == "" ? "Sans club" : club,
                Reel = true, IdExterne = Txt(p, "idPlayer"), Photo = photo
            });
        }
        return resultat;
    }
}

public static class ApiFootball
{
    private static readonly HttpClient Http = new()
    {
        Timeout = TimeSpan.FromSeconds(20),
        BaseAddress = new Uri("https://v3.football.api-sports.io/")
    };

    private static async Task<JsonDocument> Get(string chemin)
    {
        string cleCache = "apif:" + chemin;
        if (CacheApi.Essayer(cleCache, out string json)) return JsonDocument.Parse(json);

        Exception? dernier = null;
        for (int tentative = 0; tentative < 3; tentative++)
        {
            try
            {
                using var requete = new HttpRequestMessage(HttpMethod.Get, chemin);
                requete.Headers.Add("x-apisports-key", Secrets.Cle);
                using var reponse = await Http.SendAsync(requete);
                string contenu = await reponse.Content.ReadAsStringAsync();
                if (!reponse.IsSuccessStatusCode)
                {
                    string detail = MessageHttp((int)reponse.StatusCode, contenu);
                    throw new ApiException(detail);
                }
                CacheApi.NoterRequete();
                // API-Football répond souvent HTTP 200 avec un champ « errors » (quota, clé, paramètre) :
                // ces réponses ne doivent jamais être mises en cache, sinon l'erreur persisterait 24 h.
                using (var validation = JsonDocument.Parse(contenu))
                {
                    string? erreurApi = PremiereErreur(validation.RootElement);
                    if (erreurApi != null)
                    {
                        string m = MessageHttp(200, erreurApi);
                        throw new ApiException(m == L.F("Erreur API-Football (HTTP {0}).", 200) ? L.F("API-Football : {0}", erreurApi) : m);
                    }
                }
                CacheApi.Ecrire(cleCache, contenu);
                return JsonDocument.Parse(contenu);
            }
            catch (ApiException) { throw; }
            catch (Exception ex) when (ex is HttpRequestException || ex is TaskCanceledException || ex is JsonException)
            {
                dernier = ex;
                if (tentative < 2) await Task.Delay(300 * (tentative + 1));
            }
        }
        if (dernier is TaskCanceledException)
            throw new ApiException(L.T("L'API-Football met trop de temps à répondre. Vérifiez votre connexion et réessayez."));
        if (dernier is HttpRequestException)
            throw new ApiException(L.T("Connexion impossible à l'API-Football. Vérifiez votre accès internet."));
        throw new ApiException(L.T("Réponse API-Football invalide ou inattendue."));
    }

    private static string MessageHttp(int code, string contenu)
    {
        string bas = contenu.ToLowerInvariant();
        if (code == 429 || bas.Contains("rate limit") || bas.Contains("quota"))
            return L.T("Quota API-Football dépassé. Réessayez plus tard ou demain.");
        if (code == 401 || code == 403 || bas.Contains("token") || bas.Contains("api key"))
            return L.T("Clé API-Football invalide ou non autorisée. Vérifiez la clé dans Joueurs réels.");
        if (code >= 500)
            return L.T("Le service API-Football est momentanément indisponible. Réessayez plus tard.");
        return L.F("Erreur API-Football (HTTP {0}).", code);
    }

    private static string Texte(JsonElement e) => e.ValueKind == JsonValueKind.String ? (e.GetString() ?? "") : e.ToString();

    private static string? PremiereErreur(JsonElement racine)
    {
        if (!racine.TryGetProperty("errors", out var erreurs)) return null;
        if (erreurs.ValueKind == JsonValueKind.Object)
        {
            foreach (var p in erreurs.EnumerateObject()) return Texte(p.Value);
        }
        else if (erreurs.ValueKind == JsonValueKind.Array)
        {
            foreach (var e in erreurs.EnumerateArray()) return Texte(e);
        }
        return null;
    }

    private static string Txt(JsonElement e, string nom) =>
        e.TryGetProperty(nom, out var v) && v.ValueKind == JsonValueKind.String ? (v.GetString() ?? "") : "";

    private static int Entier(JsonElement e, params string[] chemin)
    {
        var courant = e;
        foreach (var c in chemin)
        {
            if (courant.ValueKind != JsonValueKind.Object || !courant.TryGetProperty(c, out var suivant)) return 0;
            courant = suivant;
        }
        return courant.ValueKind == JsonValueKind.Number && courant.TryGetInt32(out int n) ? n : 0;
    }

    private static double Decimale(JsonElement e, params string[] chemin)
    {
        var courant = e;
        foreach (var c in chemin)
        {
            if (courant.ValueKind != JsonValueKind.Object || !courant.TryGetProperty(c, out var suivant)) return 0;
            courant = suivant;
        }
        if (courant.ValueKind == JsonValueKind.Number) return courant.GetDouble();
        if (courant.ValueKind == JsonValueKind.String &&
            double.TryParse(courant.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out double d)) return d;
        return 0;
    }

    private static string Poste(string p) => ApiSources.Normaliser(p) switch
    {
        "goalkeeper" => "Gardien",
        "defender" => "Défenseur",
        "midfielder" => "Milieu",
        "attacker" => "Attaquant",
        _ => "Inconnu"
    };

    public static async Task<List<Joueur>> RechercherAsync(string nom)
    {
        string terme = ApiSources.Normaliser(nom).Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries).Last();
        using var doc = await Get($"players/profiles?search={Uri.EscapeDataString(terme)}");
        var erreur = PremiereErreur(doc.RootElement);
        if (erreur != null) throw new ApiException(erreur);

        var liste = new List<Joueur>();
        if (!doc.RootElement.TryGetProperty("response", out var rep) || rep.ValueKind != JsonValueKind.Array) return liste;

        foreach (var item in rep.EnumerateArray())
        {
            if (!item.TryGetProperty("player", out var p)) continue;
            string prenom = Txt(p, "firstname"), famille = Txt(p, "lastname"), court = Txt(p, "name");
            string affiche = court.Contains('.') && prenom != ""
                ? prenom.Split(' ')[0] + " " + court.Split(' ').Last()
                : (court != "" ? court : $"{prenom} {famille}".Trim());
            long id = p.TryGetProperty("id", out var idEl) && idEl.ValueKind == JsonValueKind.Number ? idEl.GetInt64() : 0;
            if (id == 0) continue;

            liste.Add(new Joueur
            {
                Nom = affiche, Pays = Txt(p, "nationality"), Age = Entier(p, "age"),
                Poste = Poste(Txt(p, "position")), Club = "Sans club",
                Reel = true, IdApi = id.ToString(CultureInfo.InvariantCulture), Photo = Txt(p, "photo")
            });
        }
        return liste;
    }

    public static async Task<(List<Saison> saisons, string? avertissement)> SaisonsAsync(string idApi)
    {
        var annees = new List<int>();
        using (var docAnnees = await Get($"players/seasons?player={idApi}"))
        {
            var erreur = PremiereErreur(docAnnees.RootElement);
            if (erreur != null) throw new ApiException(erreur);
            if (docAnnees.RootElement.TryGetProperty("response", out var rep) && rep.ValueKind == JsonValueKind.Array)
                foreach (var a in rep.EnumerateArray())
                    if (a.ValueKind == JsonValueKind.Number && a.TryGetInt32(out int an)) annees.Add(an);
        }
        annees = annees.OrderByDescending(a => a).Take(8).ToList();

        var saisons = new List<Saison>();
        string? avertissement = null;
        foreach (int an in annees)
        {
            using var doc = await Get($"players?id={idApi}&season={an}");
            var erreur = PremiereErreur(doc.RootElement);
            if (erreur != null) { avertissement ??= erreur; continue; }
            if (!doc.RootElement.TryGetProperty("response", out var rep) || rep.ValueKind != JsonValueKind.Array) continue;

            int matchs = 0, buts = 0, passes = 0, maxMatchs = -1;
            double sommeNote = 0, minutesNotees = 0;
            string club = "";
            foreach (var item in rep.EnumerateArray())
            {
                if (!item.TryGetProperty("statistics", out var stats) || stats.ValueKind != JsonValueKind.Array) continue;
                foreach (var s in stats.EnumerateArray())
                {
                    int apparitions = Entier(s, "games", "appearences");
                    int minutes = Entier(s, "games", "minutes");
                    double note = Decimale(s, "games", "rating");
                    matchs += apparitions;
                    buts += Entier(s, "goals", "total");
                    passes += Entier(s, "goals", "assists");
                    if (note > 0 && minutes > 0) { sommeNote += note * minutes; minutesNotees += minutes; }
                    if (apparitions > maxMatchs)
                    {
                        maxMatchs = apparitions;
                        club = s.TryGetProperty("team", out var equipe) ? Txt(equipe, "name") : "";
                    }
                }
            }
            if (matchs == 0) continue;

            int noteFinale = minutesNotees > 0
                ? Math.Clamp((int)Math.Round(sommeNote / minutesNotees * 10, MidpointRounding.AwayFromZero), 40, 99)
                : Math.Min(99, 50 + (int)Math.Round(60.0 * (buts + passes) / Math.Max(matchs, 1), MidpointRounding.AwayFromZero));

            saisons.Add(new Saison
            {
                Periode = $"{an}-{(an + 1) % 100:00}", Club = club, Matchs = matchs,
                Buts = buts, PassesDecisives = passes, Note = noteFinale
            });
        }
        return (saisons, avertissement);
    }
}
