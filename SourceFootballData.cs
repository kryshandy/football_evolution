using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using ScoutLink.Ui;

/// <summary>Football-Data.org API : compétitions et joueurs (nécessite une clé gratuite).</summary>
public class SourceFootballData : ISourceDonneesWeb
{
    public string Nom => "Football-Data.org";
    public string CleCache => "web:footballdata:" + Config.FootballDataCompetition + ":" + Config.FootballDataSaison.ToString(CultureInfo.InvariantCulture);
    public bool Active => Config.SourceFootballDataActive && !string.IsNullOrWhiteSpace(Config.CleFootballData);

    public async Task<SourceResult> MettreAJourAsync(IDepot depot, CancellationToken ct = default)
    {
        var erreurs = new List<string>();
        int ajoutes = 0, misesAJour = 0, lus = 0;

        try
        {
            if (!Active)
                return new SourceResult { Source = Nom, Ok = false, Lus = 0, Ajoutes = 0, MisesAJour = 0, Erreurs = erreurs, Erreur = L.T("Clé API Football-Data.org non configurée."), DateImport = DateTime.Now };

            const string baseUrl = "https://api.football-data.org/v4";
            string url = $"{baseUrl}/competitions/{Uri.EscapeDataString(Config.FootballDataCompetition)}/matches?season={Config.FootballDataSaison}";
            string json;
            if (!CacheApi.Essayer(CleCache, out string? cache) || string.IsNullOrEmpty(cache))
            {
                json = await GetWithKey(url, ct);
                CacheApi.Ecrire(CleCache, json);
            }
            else
            {
                json = cache!;
            }

            using var doc = JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty("matches", out var matches)) return new SourceResult { Source = Nom, Ok = false, Lus = 0, Ajoutes = 0, Erreurs = erreurs, Erreur = L.T("Aucun match retourné."), DateImport = DateTime.Now };

            var joueursVus = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var equipesVues = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var m in matches.EnumerateArray())
            {
                ct.ThrowIfCancellationRequested();
                foreach (string equipeKey in new[] { "homeTeam", "awayTeam" })
                {
                    if (!m.TryGetProperty(equipeKey, out var equipe)) continue;
                    string nomEquipe = Txt(equipe, "name");
                    string idEquipe = Id(equipe, "id");
                    if (string.IsNullOrWhiteSpace(idEquipe) || !equipesVues.Add(idEquipe)) continue;
                    string urlJoueurs = $"{baseUrl}/teams/{idEquipe}";
                    try
                    {
                        string jjson;
                        if (!CacheApi.Essayer("fd:team:" + idEquipe, out string? jcache) || string.IsNullOrEmpty(jcache))
                        {
                            jjson = await GetWithKey(urlJoueurs, ct);
                            CacheApi.Ecrire("fd:team:" + idEquipe, jjson);
                        }
                        else
                        {
                            jjson = jcache!;
                        }
                        using var jdoc = JsonDocument.Parse(jjson);
                        if (!jdoc.RootElement.TryGetProperty("squad", out var squad)) continue;
                        foreach (var joueur in squad.EnumerateArray())
                        {
                            string nom = Txt(joueur, "name");
                            if (string.IsNullOrWhiteSpace(nom) || !joueursVus.Add(nom)) continue;
                            lus++;
                            string position = Txt(joueur, "position");
                            string idJoueur = Txt(joueur, "id");
                            string idExterne = string.IsNullOrWhiteSpace(idJoueur) ? "" : "fd:" + idJoueur;
                            var joueurImporte = new Joueur
                            {
                                Nom = nom,
                                Pays = Txt(joueur, "nationality"),
                                Age = CalculerAge(Txt(joueur, "dateOfBirth")),
                                Poste = Poste(position),
                                Club = nomEquipe,
                                Reel = true,
                                Suivi = false,
                                IdExterne = idExterne,
                                Photo = Txt(joueur, "photo"),
                                Commentaires = new List<Commentaire> { new() { Date = DateStr(), Texte = "Importé depuis Football-Data.org (" + nomEquipe + ")" } }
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
                    }
                    catch (Exception ex)
                    {
                        erreurs.Add("Équipe " + nomEquipe + ": " + ex.Message);
                    }
                }
            }

            return new SourceResult { Source = Nom, Ok = true, Lus = lus, Ajoutes = ajoutes, MisesAJour = misesAJour, Erreurs = erreurs, DateImport = DateTime.Now };
        }
        catch (Exception ex)
        {
            erreurs.Add(MessageErreur(ex));
            Journal.Erreur("Maj Football-Data.org", ex);
            return new SourceResult { Source = Nom, Ok = false, Lus = lus, Ajoutes = ajoutes, MisesAJour = misesAJour, Erreurs = erreurs, Erreur = erreurs.LastOrDefault(), DateImport = DateTime.Now };
        }
    }

    private static async Task<string> GetWithKey(string url, CancellationToken ct)
    {
        using var req = new System.Net.Http.HttpRequestMessage(System.Net.Http.HttpMethod.Get, url);
        req.Headers.Add("X-Auth-Token", Config.CleFootballData);
        using var resp = await ConnexionWeb.Http.SendAsync(req, ct);
        if (!resp.IsSuccessStatusCode)
            throw new HttpRequestException($"HTTP {(int)resp.StatusCode}");
        return await resp.Content.ReadAsStringAsync(ct);
    }

    private static int CalculerAge(string date)
    {
        if (DateTime.TryParse(date, CultureInfo.InvariantCulture, DateTimeStyles.None, out var naissance))
        {
            int age = DateTime.Today.Year - naissance.Year;
            if (naissance.Date > DateTime.Today.AddYears(-age)) age--;
            return Math.Clamp(age, 10, 45);
        }
        return 0;
    }

    private static string Poste(string p)
    {
        p = Normaliser(p);
        if (p.Contains("goalkeeper")) return "Gardien";
        if (p.Contains("defender")) return "Défenseur";
        if (p.Contains("midfielder")) return "Milieu";
        if (p.Contains("forward") || p.Contains("attacker")) return "Attaquant";
        return "Inconnu";
    }

    /// <summary>Identifiant numérique (Football-Data renvoie des nombres, pas des chaînes).</summary>
    public static string Id(JsonElement e, string nom) =>
        e.TryGetProperty(nom, out var v) ? v.ValueKind switch
        {
            JsonValueKind.Number when v.TryGetInt64(out long n) => n.ToString(CultureInfo.InvariantCulture),
            JsonValueKind.String => v.GetString() ?? "",
            _ => ""
        } : "";

    private static string Txt(JsonElement e, string nom) => e.TryGetProperty(nom, out var v) && v.ValueKind == JsonValueKind.String ? (v.GetString() ?? "") : "";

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

    private static string MessageErreur(Exception ex) => ex switch
    {
        TaskCanceledException => L.T("Délai dépassé lors de la connexion à Football-Data.org."),
        HttpRequestException => L.T("Connexion impossible à Football-Data.org (vérifiez la clé API)."),
        JsonException => L.T("Réponse Football-Data.org invalide."),
        _ => L.F("Erreur Football-Data.org: {0}", ex.Message)
    };
}