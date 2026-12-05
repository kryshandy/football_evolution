using System.Globalization;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Data.Sqlite;
using ScoutLink.Ui;

/// <summary>Cote Elo d'un club selon ClubElo (clubelo.com).</summary>
public sealed record EloClub(string Nom, string Pays, double Elo, int Rang, string Slug = "");

/// <summary>Contexte d'une apparition récente : match, club du joueur, compétition (pour retrouver l'adversaire).</summary>
public readonly record struct ContexteMatch(string Match, long Club, string Competition);

/// <summary>
/// Force des clubs (Elo) issue de ClubElo, utilisée pour affiner le niveau de jeu dans l'indice de forme.
/// Sources, en HTTPS uniquement :
/// 1) l'API CSV par date (https://api.clubelo.com/AAAA-MM-JJ) — au moment de l'écriture, ce serveur coupe
///    la négociation TLS (il n'est réellement servi qu'en HTTP, que ScoutLink refuse d'utiliser) ;
/// 2) à défaut, la page publique https://clubelo.com/Ranking, dont le tableau complet est lu.
/// Le résultat est mis en cache (sources\clubelo.csv, au format de l'API). Toute erreur est non bloquante :
/// sans Elo, l'indice de forme est strictement identique à celui calculé sans ClubElo.
/// </summary>
public static class ClubElo
{
    public const string UrlApi = "https://api.clubelo.com/";
    public const string UrlClassement = "https://clubelo.com/Ranking";
    public const string FichierCache = "clubelo.csv";

    /// <summary>Bornes du coefficient « force de l'adversaire ».</summary>
    public const double CoefMin = 0.85, CoefMax = 1.20;

    /// <summary>Écart d'Elo qui fait varier le coefficient de 1 (800 points ⇒ ×2, borné).</summary>
    public const double EchelleElo = 800;

    /// <summary>Nombre minimal d'apparitions avec adversaire connu pour utiliser la moyenne propre à une compétition.</summary>
    private const int EchantillonMin = 30;

    // ------------------------------------------------------------------ téléchargement / cache

    /// <summary>
    /// Télécharge le classement Elo du jour et l'écrit dans le cache. Retourne le nombre de clubs lus
    /// (0 en cas d'échec : le cache précédent est alors conservé).
    /// </summary>
    public static async Task<int> TelechargerAsync(string dossier, CancellationToken ct)
    {
        List<EloClub> clubs = new();
        string date = DateTime.UtcNow.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        try
        {
            clubs = LireCsv(new StringReader(await Obtenir(UrlApi + date, ct).ConfigureAwait(false)));
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or IOException or InvalidDataException)
        {
            Journal.Info("ClubElo : API indisponible en HTTPS (" + ex.Message + "), lecture de la page de classement.");
        }
        if (clubs.Count < 100)
        {
            try
            {
                clubs = AnalyserPageClassement(await Obtenir(UrlClassement, ct).ConfigureAwait(false));
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or IOException)
            {
                Journal.Erreur("ClubElo : téléchargement impossible", ex);
                return 0;
            }
        }
        if (clubs.Count < 100)
        {
            Journal.Erreur($"ClubElo : réponse inattendue ({clubs.Count} clubs lus), cache conservé.");
            return 0;
        }
        Directory.CreateDirectory(dossier);
        Emplacements.EcrireAtomique(Path.Combine(dossier, FichierCache), EcrireCsv(clubs));
        return clubs.Count;
    }

    private static async Task<string> Obtenir(string url, CancellationToken ct)
    {
        if (!url.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException(L.T("HTTPS obligatoire."));
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(TimeSpan.FromSeconds(60));
        return await ConnexionWeb.Http.GetStringAsync(url, cts.Token).ConfigureAwait(false);
    }

    /// <summary>Lit le cache (ou un CSV de l'API déposé à la main dans le dossier des sources).</summary>
    public static List<EloClub> Charger(string dossier)
    {
        string f = Path.Combine(dossier, FichierCache);
        if (!File.Exists(f)) return new();
        try
        {
            using var r = new StreamReader(f, Encoding.UTF8);
            return LireCsv(r);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException)
        {
            Journal.Erreur("ClubElo : cache illisible", ex);
            return new();
        }
    }

    /// <summary>CSV de l'API : Rank,Club,Country,Level,Elo,From,To (colonne Slug facultative).</summary>
    public static List<EloClub> LireCsv(TextReader texte)
    {
        using var csv = new LecteurCsv(texte);
        csv.Exiger("ClubElo", "Club", "Country", "Elo");
        var l = new List<EloClub>();
        while (csv.Suivant())
        {
            string nom = csv.Texte("Club").Trim();
            if (nom.Length == 0) continue;
            if (!double.TryParse(csv.Texte("Elo"), NumberStyles.Float, CultureInfo.InvariantCulture, out double elo) || elo <= 0) continue;
            l.Add(new EloClub(nom, csv.Texte("Country").Trim().ToUpperInvariant(), elo, csv.EntierOu("Rank"), csv.Texte("Slug").Trim()));
        }
        return Classer(l);
    }

    /// <summary>Rang global recalculé par Elo décroissant (l'API met « None » pour certains clubs).</summary>
    private static List<EloClub> Classer(List<EloClub> l) =>
        l.OrderByDescending(c => c.Elo).Select((c, i) => c with { Rang = i + 1 }).ToList();

    public static string EcrireCsv(IEnumerable<EloClub> clubs)
    {
        var sb = new StringBuilder("Rank,Club,Country,Level,Elo,From,To,Slug\n");
        foreach (var c in clubs)
            sb.Append(c.Rang.ToString(CultureInfo.InvariantCulture)).Append(',').Append(Cellule(c.Nom)).Append(',').Append(c.Pays)
              .Append(",,").Append(c.Elo.ToString("0.##", CultureInfo.InvariantCulture)).Append(",,,").Append(Cellule(c.Slug)).Append('\n');
        return sb.ToString();
    }

    private static readonly System.Buffers.SearchValues<char> Speciaux = System.Buffers.SearchValues.Create(",\"\n\r");

    private static string Cellule(string s) => s.AsSpan().IndexOfAny(Speciaux) >= 0 ? "\"" + s.Replace("\"", "\"\"") + "\"" : s;

    private static readonly Regex LigneClassement = new(
        @"\['<td[^\]]*?alt=""(?<pays>[A-Z]{3})""[^\]]*?<a href=""/(?<slug>[^""]+)"">(?<nom>[^<]*)<span[^\]]*?</td>',\s*'(?<elo>\d+(?:\.\d+)?)'",
        RegexOptions.CultureInvariant | RegexOptions.Compiled, TimeSpan.FromSeconds(10));

    /// <summary>Extrait le tableau complet (pays, nom, Elo) de la page https://clubelo.com/Ranking.</summary>
    public static List<EloClub> AnalyserPageClassement(string html)
    {
        var l = new List<EloClub>();
        int debut = html.IndexOf("eloData", StringComparison.Ordinal);
        if (debut < 0) return l;
        foreach (Match m in LigneClassement.Matches(html, debut))
        {
            string nom = WebUtility.HtmlDecode(m.Groups["nom"].Value).Replace("\\'", "'").Trim();
            if (nom.Length == 0 || !double.TryParse(m.Groups["elo"].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out double elo)) continue;
            l.Add(new EloClub(nom, m.Groups["pays"].Value, elo, 0, WebUtility.HtmlDecode(m.Groups["slug"].Value)));
        }
        return Classer(l);
    }

    // ------------------------------------------------------------------ correspondance des noms

    /// <summary>Code pays ClubElo d'une compétition Transfermarkt (identifiant, sinon nom du pays).</summary>
    public static string CodePays(string? competitionId, string? paysTm)
    {
        string id = (competitionId ?? "").ToUpperInvariant();
        string? parId = id switch
        {
            "GB1" or "GB2" or "GB3" => "ENG", "ES1" or "ES2" => "ESP", "IT1" or "IT2" => "ITA", "L1" or "L2" => "GER",
            "FR1" or "FR2" => "FRA", "PO1" => "POR", "NL1" => "NED", "BE1" => "BEL", "TR1" => "TUR", "SC1" => "SCO",
            "GR1" => "GRE", "RU1" => "RUS", "UKR1" => "UKR", "DK1" => "DEN", "A1" => "AUT", "C1" => "SUI", "KR1" => "CRO",
            "PL1" => "POL", "RO1" => "ROU", "SE1" => "SWE", "NO1" => "NOR", "TS1" => "CZE", "SER1" => "SRB", "ARG1" => "ARG",
            "BRA1" => "BRA", "MEX1" => "MEX", "MLS1" => "USA", "COL1" => "COL", "JAP1" => "JPN", "RSK1" => "KOR",
            "SA1" => "KSA", "AUS1" => "AUS",
            _ => null
        };
        if (parId != null) return parId;
        return Normaliser(paysTm) switch
        {
            "england" => "ENG", "spain" => "ESP", "italy" => "ITA", "germany" => "GER", "france" => "FRA", "portugal" => "POR",
            "netherlands" => "NED", "belgium" => "BEL", "turkey" or "turkiye" => "TUR", "scotland" => "SCO", "greece" => "GRE",
            "russia" => "RUS", "ukraine" => "UKR", "denmark" => "DEN", "austria" => "AUT", "switzerland" => "SUI",
            "croatia" => "CRO", "poland" => "POL", "romania" => "ROU", "sweden" => "SWE", "norway" => "NOR",
            "czech republic" or "czechia" => "CZE", "serbia" => "SRB", "argentina" => "ARG", "brazil" => "BRA",
            "mexico" => "MEX", "united states" => "USA", "colombia" => "COL", "japan" => "JPN", "korea south" => "KOR",
            "saudi arabia" => "KSA", "australia" => "AUS", "wales" => "WAL", "cyprus" => "CYP", "israel" => "ISR",
            "hungary" => "HUN", "bulgaria" => "BUL", "slovakia" => "SVK", "slovenia" => "SVN", "finland" => "FIN",
            "ireland" => "IRL", "northern ireland" => "NIR", "kazakhstan" => "KAZ", "azerbaijan" => "AZE", "chile" => "CHI",
            "uruguay" => "URU", "ecuador" => "ECU", "paraguay" => "PAR", "peru" => "PER", "egypt" => "EGY", "qatar" => "QAT",
            _ => ""
        };
    }

    private static readonly HashSet<string> MotsVides = new(StringComparer.Ordinal)
    {
        "fc", "cf", "afc", "sc", "ac", "as", "ss", "us", "ssc", "cfc", "bc", "acf", "sv", "vfl", "vfb", "tsg", "fsv", "rc", "rcd",
        "cd", "ud", "ca", "sd", "aj", "ogc", "hsc", "losc", "sco", "bsc", "fk", "nk", "sk", "hnk", "gnk", "if", "ik", "bk", "ff",
        "kv", "krc", "rsc", "cp", "sad", "pfc", "club", "clube", "de", "del", "da", "do", "la", "le", "les", "the", "calcio",
        "football", "futbol", "fussball", "fussballclub", "balompie", "spa", "s", "p", "a", "e", "associazione", "sportiva",
        "societa", "sportivo", "esporte", "clubul", "spor", "kulubu", "jk", "uc"
    };

    /// <summary>Abréviations courantes de ClubElo et équivalences de traduction.</summary>
    private static readonly Dictionary<string, string[]> Expansions = new(StringComparer.Ordinal)
    {
        ["man"] = new[] { "manchester" }, ["utd"] = new[] { "united" }, ["st"] = new[] { "saint" }, ["sg"] = new[] { "saint", "germain" },
        ["inter"] = new[] { "internazionale" }, ["wolves"] = new[] { "wolverhampton" }, ["spurs"] = new[] { "tottenham" },
        ["rennais"] = new[] { "rennes" }, ["munich"] = new[] { "munchen" }, ["munchner"] = new[] { "munchen" },
        ["psg"] = new[] { "paris", "saint", "germain" }, ["mgladbach"] = new[] { "gladbach" }, ["koeln"] = new[] { "koln" },
        ["nuernberg"] = new[] { "nurnberg" }, ["muenchen"] = new[] { "munchen" }, ["fuerth"] = new[] { "furth" },
        ["olympiakos"] = new[] { "olympiacos" }, ["brestois"] = new[] { "brest" }, ["nuremberg"] = new[] { "nurnberg" },
        ["vienna"] = new[] { "wien" }, ["moscow"] = new[] { "moskva" }, ["lisbon"] = new[] { "lisboa" },
        ["prague"] = new[] { "praha" }, ["zuerich"] = new[] { "zurich" }, ["goeteborg"] = new[] { "goteborg" }
    };

    /// <summary>Mots qui désignent une équipe réserve ou de jeunes : jamais confondue avec l'équipe première.</summary>
    private static readonly HashSet<string> Reserves = new(StringComparer.Ordinal)
        { "b", "c", "ii", "iii", "jong", "u19", "u21", "u23", "youth", "reserves", "castilla", "women", "fem", "feminin", "primavera", "sub" };

    /// <summary>Minuscules, sans accents ni ponctuation ; lettres spéciales (ß, ø, æ, ı…) translittérées.</summary>
    public static string Normaliser(string? nom)
    {
        if (string.IsNullOrWhiteSpace(nom)) return "";
        var pre = new StringBuilder(nom.Length + 4);
        foreach (char c in nom)
        {
            switch (c)
            {
                case 'ß': pre.Append("ss"); break;
                case 'ø': case 'Ø': pre.Append('o'); break;
                case 'æ': case 'Æ': pre.Append("ae"); break;
                case 'ł': case 'Ł': pre.Append('l'); break;
                case 'đ': case 'Đ': pre.Append('d'); break;
                case 'ı': pre.Append('i'); break;
                case '&': pre.Append(' '); break;
                default: pre.Append(c); break;
            }
        }
        return IdentiteJoueur.Normaliser(pre.ToString());
    }

    /// <summary>Jetons significatifs d'un nom de club (mots vides retirés, abréviations développées, années ôtées).</summary>
    public static List<string> Jetons(string? nom)
    {
        var l = new List<string>();
        foreach (string m in Normaliser(nom).Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            if (MotsVides.Contains(m) || m.All(char.IsDigit)) continue;
            if (Expansions.TryGetValue(m, out var ex)) { foreach (var e in ex) if (!l.Contains(e)) l.Add(e); }
            else if (!l.Contains(m)) l.Add(m);
        }
        return l;
    }

    /// <summary>"ManCity" → "Man City" ; "athletic-club" → "athletic club" ; identifiants techniques ignorés.</summary>
    public static string SlugLisible(string? slug)
    {
        if (string.IsNullOrWhiteSpace(slug) || slug.StartsWith("lsapi", StringComparison.OrdinalIgnoreCase)) return "";
        var sb = new StringBuilder();
        for (int i = 0; i < slug.Length; i++)
        {
            char c = slug[i];
            if (c is '-' or '_') { sb.Append(' '); continue; }
            if (i > 0 && char.IsUpper(c) && char.IsLower(slug[i - 1])) sb.Append(' ');
            sb.Append(c);
        }
        return sb.ToString();
    }

    private static double Similitude(string a, string b)
    {
        if (a == b) return 1;
        if (Math.Min(a.Length, b.Length) >= 5 && (a.StartsWith(b, StringComparison.Ordinal) || b.StartsWith(a, StringComparison.Ordinal))) return 0.8;
        if ((b.Length >= 6 && a.EndsWith(b, StringComparison.Ordinal)) || (a.Length >= 6 && b.EndsWith(a, StringComparison.Ordinal))) return 0.8;
        return 0;
    }

    /// <summary>
    /// Score de correspondance 0-1 entre deux listes de jetons. Exige qu'un des deux noms soit entièrement
    /// couvert par l'autre (« Leverkusen » ⊂ « Bayer 04 Leverkusen ») et qu'aucune réserve ne soit confondue.
    /// </summary>
    public static double Score(IReadOnlyList<string> tm, IReadOnlyList<string> elo)
    {
        if (tm.Count == 0 || elo.Count == 0) return 0;
        if (tm.Any(Reserves.Contains) != elo.Any(Reserves.Contains)) return 0;
        double somme = 0;
        int couvertsElo = 0;
        var utilises = new HashSet<int>();
        foreach (string e in elo)
        {
            double meilleur = 0; int idx = -1;
            for (int i = 0; i < tm.Count; i++)
            {
                if (utilises.Contains(i)) continue;
                double s = Similitude(tm[i], e);
                if (s > meilleur) { meilleur = s; idx = i; }
            }
            if (idx < 0) continue;
            utilises.Add(idx);
            somme += meilleur;
            couvertsElo++;
        }
        bool eloCouvert = couvertsElo == elo.Count;
        bool tmCouvert = utilises.Count == tm.Count;
        if (!eloCouvert && !tmCouvert) return 0;
        return somme / (tm.Count + elo.Count - utilises.Count);
    }

    /// <summary>Alias pour les cas que les règles générales ne peuvent pas résoudre (nom TM normalisé → nom ClubElo normalisé).</summary>
    private static readonly Dictionary<string, string> Alias = new(StringComparer.Ordinal)
    {
        ["borussia monchengladbach"] = "gladbach",
        ["athletic bilbao"] = "athletic club",
        ["wolverhampton wanderers"] = "wolves",
        ["stade rennais fc"] = "rennes",
        ["paris saint germain"] = "paris sg",
        ["inter milan"] = "internazionale",
        ["fc internazionale milano"] = "internazionale",
        ["deportivo de la coruna"] = "depor",
        ["rc deportivo de la coruna"] = "depor",
        ["sport lisboa e benfica"] = "benfica",
        ["sporting clube de portugal"] = "sporting",
        ["sporting cp"] = "sporting",
        ["west bromwich albion"] = "west brom",
        ["queens park rangers"] = "qpr",
        ["1 fc kaiserslautern"] = "lautern",
        ["olympiacos piraeus"] = "olympiakos",
        ["az alkmaar"] = "az",
        ["psv eindhoven"] = "psv",
        ["heart of midlothian fc"] = "hearts",
        ["heart of midlothian"] = "hearts",
        ["sint truidense vv"] = "st truiden",
        ["fc red bull salzburg"] = "rb salzburg",
        ["red bull salzburg"] = "rb salzburg",
        ["fc copenhagen"] = "fc kobenhavn",
        ["red star belgrade"] = "crvena zvezda",
        ["fcsb"] = "steaua",
        ["rfk akhmat grozny"] = "terek grozny",
        ["urawa red diamonds"] = "urawa reds",
        ["red bull new york"] = "new york rb",
        ["los angeles football club"] = "lafc",
        ["allmanna idrottsklubben"] = "aik",
        ["goteborgs atlet och idrottssallskap"] = "goteborg",
        ["valerengens idrettsforening"] = "valerenga",
        ["fk dinamo moskva"] = "dynamo moskva",
        ["akron togliatti"] = "akron tolyatti",
        ["pfk krylya sovetov samara"] = "kryliya sovetov"
    };

    /// <summary>
    /// Associe chaque club Transfermarkt à au plus un club ClubElo du même pays (et réciproquement) :
    /// alias, puis meilleures similitudes attribuées de façon gloutonne, les plus sûres d'abord.
    /// </summary>
    public static Dictionary<long, EloClub> Correspondre(IEnumerable<(long Id, string Nom, string Pays)> clubsTm, IReadOnlyList<EloClub> elos)
    {
        var parPays = elos.GroupBy(e => e.Pays == "WAL" ? "ENG" : e.Pays).ToDictionary(g => g.Key, g => g.ToList());
        var jetonsElo = elos.ToDictionary(e => e, e =>
        {
            var nomJ = Jetons(e.Nom);
            var slugJ = Jetons(SlugLisible(e.Slug));
            // Nom d'affichage tronqué (« Espanyol Barcelon ») : la réserve n'apparaît que dans l'identifiant.
            foreach (var m in slugJ.Where(Reserves.Contains)) if (!nomJ.Contains(m)) nomJ.Add(m);
            return (Nom: nomJ, Slug: slugJ);
        });
        var normElo = new Dictionary<(string, string), EloClub>();
        foreach (var e in elos)
        {
            string pe = e.Pays == "WAL" ? "ENG" : e.Pays;
            normElo.TryAdd((pe, Normaliser(e.Nom)), e);
            string slug = Normaliser(SlugLisible(e.Slug));
            if (slug.Length > 0) normElo.TryAdd((pe, slug), e);
        }

        var resultat = new Dictionary<long, EloClub>();
        var prisElo = new HashSet<EloClub>();
        var candidats = new List<(double Score, long Id, EloClub Elo)>();
        foreach (var (id, nom, pays) in clubsTm)
        {
            string p = pays == "WAL" ? "ENG" : pays;
            if (p.Length == 0 || !parPays.TryGetValue(p, out var liste)) continue;
            string n = Normaliser(nom);
            if ((Alias.TryGetValue(n, out var alias) || Alias.TryGetValue(string.Join(' ', Jetons(nom)), out alias))
                && normElo.TryGetValue((p, alias), out var parAlias))
            {
                candidats.Add((2.0, id, parAlias)); // priorité absolue
                continue;
            }
            var jt = Jetons(nom);
            foreach (var e in liste)
            {
                var (je, js) = jetonsElo[e];
                double s = Math.Max(Score(jt, je), js.Count > 0 ? Score(jt, js) : 0);
                if (s >= 0.25) candidats.Add((s, id, e));
            }
        }
        foreach (var (_, id, e) in candidats.OrderByDescending(c => c.Score).ThenBy(c => c.Id))
        {
            if (resultat.ContainsKey(id) || prisElo.Contains(e)) continue;
            resultat[id] = e;
            prisElo.Add(e);
        }
        return resultat;
    }

    // ------------------------------------------------------------------ coefficient de niveau

    /// <summary>
    /// Coefficient « force de l'adversaire » : 1 pour un adversaire d'Elo égal à la moyenne des adversaires
    /// rencontrés dans la même compétition, +0,125 par 100 points au-dessus, borné à [0,85 ; 1,20].
    /// Il complète (sans le remplacer) le coefficient de compétition.
    /// </summary>
    public static double CoefAdversaire(double eloAdversaire, double eloMoyen)
    {
        if (eloAdversaire <= 0 || eloMoyen <= 0 || double.IsNaN(eloAdversaire) || double.IsNaN(eloMoyen)) return 1.0;
        return Math.Clamp(1 + (eloAdversaire - eloMoyen) / EchelleElo, CoefMin, CoefMax);
    }

    /// <summary>
    /// Retrouve l'adversaire de chaque apparition (l'autre club présent sur la même feuille de match)
    /// et applique le coefficient. Retourne le nombre d'apparitions ajustées.
    /// </summary>
    public static int AppliquerAdversaires(Dictionary<long, List<Apparition>> apparitions,
        Dictionary<long, List<ContexteMatch>> contextes, IReadOnlyDictionary<long, double> eloParClub)
    {
        if (eloParClub.Count == 0) return 0;
        // Clubs présents sur chaque feuille de match.
        var clubsParMatch = new Dictionary<string, (long A, long B, bool Plus)>(StringComparer.Ordinal);
        foreach (var l in contextes.Values)
            foreach (var c in l)
            {
                if (c.Match.Length == 0 || c.Club <= 0) continue;
                if (!clubsParMatch.TryGetValue(c.Match, out var m)) clubsParMatch[c.Match] = (c.Club, 0, false);
                else if (m.A != c.Club && m.B == 0) clubsParMatch[c.Match] = (m.A, c.Club, false);
                else if (m.A != c.Club && m.B != c.Club) clubsParMatch[c.Match] = (m.A, m.B, true);
            }

        double EloAdversaire(ContexteMatch c)
        {
            if (!clubsParMatch.TryGetValue(c.Match, out var m) || m.Plus || m.B == 0) return 0;
            long adv = m.A == c.Club ? m.B : m.B == c.Club ? m.A : 0;
            return adv > 0 && eloParClub.TryGetValue(adv, out double e) ? e : 0;
        }

        // Elo moyen des adversaires, par compétition (référence neutre du coefficient).
        var sommes = new Dictionary<string, (double Somme, int N)>(StringComparer.OrdinalIgnoreCase);
        double total = 0; int n = 0;
        foreach (var l in contextes.Values)
            foreach (var c in l)
            {
                double e = EloAdversaire(c);
                if (e <= 0) continue;
                var s = sommes.GetValueOrDefault(c.Competition);
                sommes[c.Competition] = (s.Somme + e, s.N + 1);
                total += e; n++;
            }
        if (n == 0) return 0;
        double moyenneGlobale = total / n;

        int ajustees = 0;
        foreach (var (joueur, ctx) in contextes)
        {
            if (!apparitions.TryGetValue(joueur, out var apps)) continue;
            for (int i = 0; i < ctx.Count && i < apps.Count; i++)
            {
                double e = EloAdversaire(ctx[i]);
                if (e <= 0) continue;
                var s = sommes.GetValueOrDefault(ctx[i].Competition);
                double moyenne = s.N >= EchantillonMin ? s.Somme / s.N : moyenneGlobale;
                apps[i] = apps[i] with { CoefAdversaire = CoefAdversaire(e, moyenne) };
                ajustees++;
            }
        }
        return ajustees;
    }

    // ------------------------------------------------------------------ import dans monde.db

    public const string SchemaTable = @"CREATE TABLE IF NOT EXISTS elo_clubs(club_id INTEGER PRIMARY KEY, nom_elo TEXT, pays TEXT,
  elo REAL, rang INTEGER, rang_pays INTEGER);";

    /// <summary>
    /// Lit le cache ClubElo du dossier, l'associe aux clubs déjà importés et remplit la table elo_clubs.
    /// Retourne l'Elo par identifiant de club Transfermarkt (vide si ClubElo est absent).
    /// </summary>
    public static Dictionary<long, double> ImporterDansBase(SqliteConnection c, string dossier)
    {
        var elos = Charger(dossier);
        var resultat = new Dictionary<long, double>();
        using (var cmd = c.CreateCommand()) { cmd.CommandText = SchemaTable; cmd.ExecuteNonQuery(); }
        if (elos.Count == 0) return resultat;

        var clubs = new List<(long, string, string)>();
        var grands = new HashSet<long>();
        using (var cmd = c.CreateCommand())
        {
            cmd.CommandText = "SELECT cl.id, IFNULL(cl.nom,''), IFNULL(cl.competition_id,''), IFNULL(co.pays,'') FROM clubs cl LEFT JOIN competitions co ON co.id=cl.competition_id";
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                string comp = r.GetString(2);
                clubs.Add((r.GetInt64(0), r.GetString(1), CodePays(comp, r.GetString(3))));
                if (comp is "GB1" or "ES1" or "IT1" or "L1" or "FR1") grands.Add(r.GetInt64(0));
            }
        }
        var corr = Correspondre(clubs, elos);
        var rangPays = elos.GroupBy(e => e.Pays)
            .SelectMany(g => g.OrderByDescending(e => e.Elo).Select((e, i) => (e, i + 1)))
            .ToDictionary(x => x.e, x => x.Item2);

        using var tx = c.BeginTransaction();
        using (var cmd = c.CreateCommand())
        {
            cmd.Transaction = tx;
            cmd.CommandText = "INSERT OR REPLACE INTO elo_clubs VALUES($id,$nom,$pays,$elo,$rang,$rp)";
            var pid = cmd.Parameters.Add("$id", SqliteType.Integer); var pnom = cmd.Parameters.Add("$nom", SqliteType.Text);
            var ppays = cmd.Parameters.Add("$pays", SqliteType.Text); var pelo = cmd.Parameters.Add("$elo", SqliteType.Real);
            var prang = cmd.Parameters.Add("$rang", SqliteType.Integer); var prp = cmd.Parameters.Add("$rp", SqliteType.Integer);
            foreach (var (id, e) in corr)
            {
                pid.Value = id; pnom.Value = e.Nom; ppays.Value = e.Pays; pelo.Value = e.Elo; prang.Value = e.Rang; prp.Value = rangPays[e];
                cmd.ExecuteNonQuery();
                resultat[id] = e.Elo;
            }
        }
        void Meta(string k, string v)
        {
            using var cmd = c.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = "INSERT OR REPLACE INTO meta(cle, valeur) VALUES($k,$v)";
            cmd.Parameters.AddWithValue("$k", k);
            cmd.Parameters.AddWithValue("$v", v);
            cmd.ExecuteNonQuery();
        }
        string f = Path.Combine(dossier, FichierCache);
        Meta("clubelo_date", File.GetLastWriteTime(f).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        Meta("clubelo_clubs", corr.Count.ToString(CultureInfo.InvariantCulture));
        int trouvesGrands = grands.Count(corr.ContainsKey);
        Meta("clubelo_taux_grands", grands.Count == 0 ? "" : Math.Round(100.0 * trouvesGrands / grands.Count).ToString(CultureInfo.InvariantCulture));
        tx.Commit();
        return resultat;
    }
}
