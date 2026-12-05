using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using ScoutLink.Ui;

/// <summary>TheSportsDB API : recherche de jeunes footballeurs.</summary>
public class SourceTheSportsDb : ISourceDonneesWeb
{
    public string Nom => "TheSportsDB";
    public string CleCache => "web:thesportsdb:young";
    public bool Active => Config.SourceTheSportsDbActive;

    public async Task<SourceResult> MettreAJourAsync(IDepot depot, CancellationToken ct = default)
    {
        string[] requetes = [ "young football", "academy football", "U21 football" ];
        var erreurs = new List<string>();
        int ajoutes = 0, misesAJour = 0, lus = 0;

        try
        {
            foreach (string q in requetes)
            {
                ct.ThrowIfCancellationRequested();
                string url = $"https://www.thesportsdb.com/api/v1/json/{Config.CleTheSportsDb}/searchplayers.php?p={Uri.EscapeDataString(q)}";
                string json;
                if (!CacheApi.Essayer("tsdb:" + q, out string? cache) || string.IsNullOrEmpty(cache))
                {
                    json = await ConnexionWeb.GetStringAsync("tsdb:" + q, url, ct);
                    CacheApi.Ecrire("tsdb:" + q, json);
                }
                else
                {
                    json = cache!;
                }

                using var doc = JsonDocument.Parse(json);
                if (!doc.RootElement.TryGetProperty("player", out var players) || players.ValueKind != JsonValueKind.Array) continue;

                foreach (var p in players.EnumerateArray())
                {
                    ct.ThrowIfCancellationRequested();
                    string sport = Txt(p, "strSport");
                    if (!string.Equals(sport, "Soccer", StringComparison.OrdinalIgnoreCase)) continue;
                    string nom = Txt(p, "strPlayer");
                    if (string.IsNullOrWhiteSpace(nom)) continue;
                    lus++;

                    string idExterne = Txt(p, "idPlayer");

                    int age = CalculerAge(Txt(p, "dateBorn"));
                    string photo = Txt(p, "strCutout");
                    if (photo == "") photo = Txt(p, "strThumb");
                    string club = Txt(p, "strTeam");

                    var joueur = new Joueur
                    {
                        Nom = nom,
                        Pays = Txt(p, "strNationality"),
                        Age = age,
                        Poste = Poste(Txt(p, "strPosition")),
                        Club = string.IsNullOrWhiteSpace(club) ? "Sans club" : club,
                        Reel = true,
                        Suivi = false,
                        IdExterne = idExterne,
                        Photo = photo,
                        Commentaires = new List<Commentaire>
                        {
                            new() { Date = DateStr(), Texte = "Importé depuis TheSportsDB (recherche: " + q + ")" }
                        }
                    };

                    if (depot.Fusionner(joueur, Nom) == null)
                    {
                        depot.Ajouter(joueur);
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

            return new SourceResult { Source = Nom, Ok = true, Lus = lus, Ajoutes = ajoutes, MisesAJour = misesAJour, Erreurs = erreurs, DateImport = DateTime.Now };
        }
        catch (Exception ex)
        {
            erreurs.Add(MessageErreur(ex));
            Journal.Erreur("Maj TheSportsDB", ex);
            return new SourceResult { Source = Nom, Ok = false, Lus = lus, Ajoutes = ajoutes, MisesAJour = misesAJour, Erreurs = erreurs, Erreur = erreurs.LastOrDefault(), DateImport = DateTime.Now };
        }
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
        if (p.Contains("goal")) return "Gardien";
        if (p.Contains("back") || p.Contains("defen")) return "Défenseur";
        if (p.Contains("mid")) return "Milieu";
        if (p.Contains("forward") || p.Contains("striker") || p.Contains("wing") || p.Contains("attack")) return "Attaquant";
        return "Inconnu";
    }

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
        TaskCanceledException => L.T("Délai dépassé lors de la connexion à TheSportsDB."),
        HttpRequestException => L.T("Connexion impossible à TheSportsDB."),
        JsonException => L.T("Réponse TheSportsDB invalide."),
        _ => L.F("Erreur TheSportsDB: {0}", ex.Message)
    };
}