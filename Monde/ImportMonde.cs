using System.Globalization;
using System.Net;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using ScoutLink.Ui;

/// <summary>Progression d'un import, diffusée à l'interface.</summary>
public sealed record ProgressionImport(string Etape, int Pourcent, string Message);

/// <summary>
/// Import du jeu de données ouvert « transfermarkt-datasets » (dcaribou, GitHub/Kaggle) :
/// joueurs professionnels réels, apparitions match par match, valeurs marchandes, clubs, compétitions.
/// 1) téléchargement conditionnel (ETag / Last-Modified) des CSV compressés ;
/// 2) construction d'une base SQLite neuve dans un fichier temporaire ;
/// 3) calcul de l'indice de forme et des percentiles ;
/// 4) échange atomique avec la base en service.
/// </summary>
public static class ImportMonde
{
    private static readonly string[] ParamsSaisons = { "$j", "$s", "$a", "$b", "$c", "$d", "$e", "$f" };
    private static readonly string[] ParamsForme = { "$id", "$i", "$pc", "$t", "$pr", "$dv", "$di", "$m", "$mi", "$b", "$pa", "$vv", "$ex" };

    public static readonly string[] Fichiers =
        { "competitions.csv.gz", "clubs.csv.gz", "players.csv.gz", "player_valuations.csv.gz", "appearances.csv.gz" };

    /// <summary>Télécharge les fichiers manquants ou modifiés. Retourne true si au moins un a changé.</summary>
    public static async Task<bool> TelechargerAsync(string urlBase, string dossier, IProgress<ProgressionImport>? p, CancellationToken ct)
    {
        Directory.CreateDirectory(dossier);
        string metaChemin = Path.Combine(dossier, "telechargements.json");
        var meta = LireMeta(metaChemin);
        bool change = false;
        int i = 0;

        foreach (string nom in Fichiers)
        {
            ct.ThrowIfCancellationRequested();
            p?.Report(new ProgressionImport("telechargement", 2 + i * 8, L.F("Téléchargement de {0}…", nom)));
            string cible = Path.Combine(dossier, nom);
            using var req = new HttpRequestMessage(HttpMethod.Get, urlBase.TrimEnd('/') + "/" + nom);
            if (File.Exists(cible) && meta.TryGetValue(nom, out var m))
            {
                if (!string.IsNullOrEmpty(m.ETag) && EntityTagHeaderValueTry(m.ETag) is { } et) req.Headers.IfNoneMatch.Add(et);
                else if (m.Modifie is DateTimeOffset dm) req.Headers.IfModifiedSince = dm;
            }

            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(TimeSpan.FromMinutes(10));
            using var rep = await ConnexionWeb.Http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, cts.Token);
            if (rep.StatusCode == HttpStatusCode.NotModified) { i++; continue; }
            if (!rep.IsSuccessStatusCode)
                throw new HttpRequestException(L.F("{0} : le serveur a répondu {1} ({2}).", nom, (int)rep.StatusCode, rep.ReasonPhrase));

            await using (var src = await rep.Content.ReadAsStreamAsync(cts.Token))
                await EcrireBorneAsync(src, cible, rep.Content.Headers.ContentLength, TailleMaxTelechargement, cts.Token);
            meta[nom] = new MetaFichier(rep.Headers.ETag?.ToString(), rep.Content.Headers.LastModified);
            change = true;
            i++;
        }
        File.WriteAllText(metaChemin, JsonSerializer.Serialize(meta));
        return change;
    }

    /// <summary>Taille maximale acceptée pour un fichier téléchargé (octets).</summary>
    public const long TailleMaxTelechargement = 1_500_000_000L;

    /// <summary>
    /// Copie le flux vers « cible.part » puis le renomme en « cible » une fois terminé.
    /// Abandonne (InvalidDataException) si la taille annoncée ou lue dépasse <paramref name="max"/> ;
    /// le fichier .part est toujours supprimé quand le téléchargement n'a pas abouti.
    /// </summary>
    public static async Task EcrireBorneAsync(Stream src, string cible, long? tailleAnnoncee, long max, CancellationToken ct)
    {
        if (tailleAnnoncee is long annoncee && annoncee > max)
            throw new InvalidDataException($"{Path.GetFileName(cible)} : taille annoncée ({annoncee:N0} octets) supérieure à la limite autorisée ({max:N0}).");
        string tmp = cible + ".part";
        bool reussi = false;
        try
        {
            await using (var dst = File.Create(tmp))
            {
                var tampon = new byte[1 << 16];
                long total = 0;
                int n;
                while ((n = await src.ReadAsync(tampon.AsMemory(), ct).ConfigureAwait(false)) > 0)
                {
                    total += n;
                    if (total > max)
                        throw new InvalidDataException($"{Path.GetFileName(cible)} : téléchargement interrompu, taille supérieure à la limite autorisée ({max:N0} octets).");
                    await dst.WriteAsync(tampon.AsMemory(0, n), ct).ConfigureAwait(false);
                }
            }
            File.Move(tmp, cible, true);
            reussi = true;
        }
        finally
        {
            if (!reussi)
            {
                try { File.Delete(tmp); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Journal.Erreur("Suppression du fichier partiel impossible : " + tmp, ex); }
            }
        }
    }

    private static System.Net.Http.Headers.EntityTagHeaderValue? EntityTagHeaderValueTry(string s) =>
        System.Net.Http.Headers.EntityTagHeaderValue.TryParse(s, out var v) ? v : null;

    private sealed record MetaFichier(string? ETag, DateTimeOffset? Modifie);

    private static Dictionary<string, MetaFichier> LireMeta(string chemin)
    {
        try
        {
            return File.Exists(chemin)
                ? JsonSerializer.Deserialize<Dictionary<string, MetaFichier>>(File.ReadAllText(chemin)) ?? new()
                : new();
        }
        catch (JsonException) { return new(); }
    }

    /// <summary>Trouve un fichier .csv.gz ou .csv dans le dossier (export Kaggle décompressé accepté).</summary>
    public static string? Trouver(string dossier, string nomGz)
    {
        string gz = Path.Combine(dossier, nomGz);
        if (File.Exists(gz)) return gz;
        string csv = Path.Combine(dossier, nomGz[..^3]);
        return File.Exists(csv) ? csv : null;
    }

    /// <summary>Construit la base à partir d'un dossier de CSV puis remplace la base en service.</summary>
    /// <param name="clubElo">Utilise le cache ClubElo (clubelo.csv) du dossier s'il existe.</param>
    public static StatsImport Construire(string dossier, string cheminBase, string source, IProgress<ProgressionImport>? p, CancellationToken ct,
        bool clubElo = true)
    {
        foreach (string f in new[] { "players.csv.gz", "appearances.csv.gz" })
            if (Trouver(dossier, f) == null)
                throw new FileNotFoundException(L.F("Fichier requis introuvable dans {0} : {1} (ou {2}).", dossier, f, f[..^3]));

        string tmp = cheminBase + ".construction";
        if (File.Exists(tmp)) File.Delete(tmp);
        var stats = new StatsImport();

        using (var c = BaseMonde.Ouvrir(tmp, false))
        {
            Executer(c, "PRAGMA journal_mode=OFF; PRAGMA synchronous=OFF; PRAGMA temp_store=MEMORY;");
            Executer(c, BaseMonde.Schema);

            var coefs = ImporterCompetitions(c, dossier, p, ct);
            ImporterClubs(c, dossier, ct);
            // Étape facultative : sans ClubElo (absent, désactivé ou illisible), l'indice est inchangé.
            var elos = new Dictionary<long, double>();
            if (clubElo)
            {
                try { elos = ClubElo.ImporterDansBase(c, dossier); }
                catch (Exception ex) when (ex is SqliteException or IOException or InvalidDataException)
                { Journal.Erreur("ClubElo ignoré pendant l'import", ex); elos.Clear(); }
            }
            var postes = ImporterJoueurs(c, dossier, p, stats, ct);
            var valos = ImporterValorisations(c, dossier, p, stats, ct);
            var (apps, reference) = ImporterApparitions(c, dossier, coefs, p, stats, ct, elos);
            CalculerForme(c, postes, apps, valos, reference, p, ct);

            p?.Report(new ProgressionImport("index", 96, L.T("Création des index…")));
            Executer(c, BaseMonde.Index);
            using (var tx = c.BeginTransaction())
            {
                void M(string k, string v)
                {
                    using var cmd = c.CreateCommand();
                    cmd.Transaction = tx;
                    cmd.CommandText = "INSERT OR REPLACE INTO meta(cle, valeur) VALUES($k,$v)";
                    cmd.Parameters.AddWithValue("$k", k);
                    cmd.Parameters.AddWithValue("$v", v);
                    cmd.ExecuteNonQuery();
                }
                M("date_reference", reference.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
                M("date_import", DateTime.Now.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture));
                M("source", source);
                M("joueurs", stats.Joueurs.ToString(CultureInfo.InvariantCulture));
                M("apparitions", stats.Apparitions.ToString(CultureInfo.InvariantCulture));
                tx.Commit();
            }
            stats.DateReference = reference;
        }

        // Échange atomique : la base précédente est conservée en .bak.
        if (File.Exists(cheminBase)) File.Copy(cheminBase, cheminBase + ".bak", true);
        // Une lecture en cours (interface) peut tenir le fichier ouvert quelques millisecondes : on réessaie.
        for (int essai = 1; ; essai++)
        {
            try { File.Move(tmp, cheminBase, true); break; }
            catch (IOException) when (essai < 20) { Thread.Sleep(250); }
            catch (UnauthorizedAccessException) when (essai < 20) { Thread.Sleep(250); }
        }
        p?.Report(new ProgressionImport("construit", 99, L.F("{0:N0} joueurs importés.", stats.Joueurs)));
        return stats;
    }

    private static void Executer(SqliteConnection c, string sql)
    {
        using var cmd = c.CreateCommand();
        cmd.CommandText = sql;
        cmd.ExecuteNonQuery();
    }

    /// <summary>Coefficient de niveau : grands championnats et coupes européennes = 1.</summary>
    public static double CoefCompetition(string? type, bool majeure, string? id)
    {
        string i = (id ?? "").ToUpperInvariant();
        if (i is "CL" or "EL") return 1.1;
        if (i is "GB1" or "ES1" or "IT1" or "L1" or "FR1") return 1.0;
        if (majeure || i is "PO1" or "NL1" or "BE1" or "TR1" or "BRA1" or "ARG1") return 0.85;
        string t = type ?? "";
        if (t.Contains("national_team", StringComparison.OrdinalIgnoreCase)) return 0.95;
        if (t.Contains("international", StringComparison.OrdinalIgnoreCase)) return 0.9;
        return t.Contains("domestic_league", StringComparison.OrdinalIgnoreCase) ? 0.75 : 0.65;
    }

    private static Dictionary<string, double> ImporterCompetitions(SqliteConnection c, string dossier, IProgress<ProgressionImport>? p, CancellationToken ct)
    {
        var coefs = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
        string? f = Trouver(dossier, "competitions.csv.gz");
        if (f == null) return coefs;
        p?.Report(new ProgressionImport("competitions", 45, L.T("Compétitions…")));
        using var csv = LecteurCsv.Ouvrir(f);
        csv.Exiger("competitions.csv", "competition_id");
        using var tx = c.BeginTransaction();
        using var cmd = c.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "INSERT OR REPLACE INTO competitions VALUES($id,$nom,$pays,$type,$maj,$coef)";
        var pid = cmd.Parameters.Add("$id", SqliteType.Text); var pnom = cmd.Parameters.Add("$nom", SqliteType.Text);
        var ppays = cmd.Parameters.Add("$pays", SqliteType.Text); var ptype = cmd.Parameters.Add("$type", SqliteType.Text);
        var pmaj = cmd.Parameters.Add("$maj", SqliteType.Integer); var pcoef = cmd.Parameters.Add("$coef", SqliteType.Real);
        while (csv.Suivant())
        {
            ct.ThrowIfCancellationRequested();
            string id = csv.Texte("competition_id");
            if (id.Length == 0) continue;
            bool majeure = csv.Texte("is_major_national_league").Equals("true", StringComparison.OrdinalIgnoreCase);
            string type = csv.Texte("type");
            double coef = CoefCompetition(type, majeure, id);
            coefs[id] = coef;
            pid.Value = id; pnom.Value = Lisible(csv.Texte("name")); ppays.Value = csv.Texte("country_name");
            ptype.Value = type; pmaj.Value = majeure ? 1 : 0; pcoef.Value = coef;
            cmd.ExecuteNonQuery();
        }
        tx.Commit();
        return coefs;
    }

    /// <summary>"premier-league" → "Premier League".</summary>
    public static string Lisible(string s) =>
        string.Join(' ', s.Replace('-', ' ').Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Select(m => m.Length > 0 ? char.ToUpperInvariant(m[0]) + m[1..] : m));

    private static void ImporterClubs(SqliteConnection c, string dossier, CancellationToken ct)
    {
        string? f = Trouver(dossier, "clubs.csv.gz");
        if (f == null) return;
        using var csv = LecteurCsv.Ouvrir(f);
        csv.Exiger("clubs.csv", "club_id", "name");
        using var tx = c.BeginTransaction();
        using var cmd = c.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "INSERT OR REPLACE INTO clubs VALUES($id,$nom,$comp)";
        var pid = cmd.Parameters.Add("$id", SqliteType.Integer); var pnom = cmd.Parameters.Add("$nom", SqliteType.Text);
        var pcomp = cmd.Parameters.Add("$comp", SqliteType.Text);
        while (csv.Suivant())
        {
            ct.ThrowIfCancellationRequested();
            if (csv.Entier("club_id") is not long id) continue;
            pid.Value = id; pnom.Value = csv.Texte("name"); pcomp.Value = csv.Texte("domestic_competition_id");
            cmd.ExecuteNonQuery();
        }
        tx.Commit();
    }

    private static Dictionary<long, FamillePoste> ImporterJoueurs(SqliteConnection c, string dossier, IProgress<ProgressionImport>? p, StatsImport stats, CancellationToken ct)
    {
        p?.Report(new ProgressionImport("joueurs", 50, L.T("Joueurs…")));
        var postes = new Dictionary<long, FamillePoste>();
        using var csv = LecteurCsv.Ouvrir(Trouver(dossier, "players.csv.gz")!);
        csv.Exiger("players.csv", "player_id", "name");
        using var tx = c.BeginTransaction();
        using var cmd = c.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = @"INSERT OR REPLACE INTO joueurs VALUES($id,$nom,$norm,$pays,$pnaiss,$naiss,$poste,$sous,$pied,$taille,
$club_id,$club,$comp,$val,$valmax,$photo,$url,$saison,$contrat,$sel,$butsel)";
        string[] noms = { "$id", "$nom", "$norm", "$pays", "$pnaiss", "$naiss", "$poste", "$sous", "$pied", "$taille", "$club_id", "$club", "$comp", "$val", "$valmax", "$photo", "$url", "$saison", "$contrat", "$sel", "$butsel" };
        var P = noms.ToDictionary(n => n, n => cmd.Parameters.Add(n, SqliteType.Text));
        object V(long? n) => n is long v ? v : DBNull.Value;
        object T(string s) => s.Length == 0 ? DBNull.Value : s;

        while (csv.Suivant())
        {
            ct.ThrowIfCancellationRequested();
            if (csv.Entier("player_id") is not long id) continue;
            string nom = csv.Texte("name");
            if (nom.Length == 0) nom = (csv.Texte("first_name") + " " + csv.Texte("last_name")).Trim();
            if (nom.Length == 0) continue;
            string poste = csv.Texte("position");
            postes[id] = IndiceForme.Famille(poste);
            string photo = csv.Texte("image_url");
            if (!photo.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) photo = "";

            P["$id"].Value = id; P["$nom"].Value = nom; P["$norm"].Value = IdentiteJoueur.Normaliser(nom);
            P["$pays"].Value = T(csv.Texte("country_of_citizenship")); P["$pnaiss"].Value = T(csv.Texte("country_of_birth"));
            P["$naiss"].Value = T(csv.Texte("date_of_birth").Split(' ')[0]); P["$poste"].Value = T(poste);
            P["$sous"].Value = T(csv.Texte("sub_position")); P["$pied"].Value = T(csv.Texte("foot"));
            P["$taille"].Value = V(csv.Entier("height_in_cm")); P["$club_id"].Value = V(csv.Entier("current_club_id"));
            P["$club"].Value = T(csv.Texte("current_club_name")); P["$comp"].Value = T(csv.Texte("current_club_domestic_competition_id"));
            P["$val"].Value = V(csv.Entier("market_value_in_eur")); P["$valmax"].Value = V(csv.Entier("highest_market_value_in_eur"));
            P["$photo"].Value = T(photo); string url = csv.Texte("url"); P["$url"].Value = T(url.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ? url : "");
            P["$saison"].Value = V(csv.Entier("last_season")); P["$contrat"].Value = T(csv.Texte("contract_expiration_date"));
            P["$sel"].Value = V(csv.Entier("international_caps")); P["$butsel"].Value = V(csv.Entier("international_goals"));
            cmd.ExecuteNonQuery();
            stats.Joueurs++;
        }
        tx.Commit();
        return postes;
    }

    private static Dictionary<long, List<Valorisation>> ImporterValorisations(SqliteConnection c, string dossier, IProgress<ProgressionImport>? p, StatsImport stats, CancellationToken ct)
    {
        var parJoueur = new Dictionary<long, List<Valorisation>>();
        string? f = Trouver(dossier, "player_valuations.csv.gz");
        if (f == null) return parJoueur;
        p?.Report(new ProgressionImport("valeurs", 58, L.T("Valeurs marchandes…")));
        using var csv = LecteurCsv.Ouvrir(f);
        csv.Exiger("player_valuations.csv", "player_id", "date", "market_value_in_eur");
        using var tx = c.BeginTransaction();
        using var cmd = c.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "INSERT INTO valorisations VALUES($j,$d,$v)";
        var pj = cmd.Parameters.Add("$j", SqliteType.Integer); var pd = cmd.Parameters.Add("$d", SqliteType.Text); var pv = cmd.Parameters.Add("$v", SqliteType.Integer);
        while (csv.Suivant())
        {
            ct.ThrowIfCancellationRequested();
            if (csv.Entier("player_id") is not long j || csv.Entier("market_value_in_eur") is not long v) continue;
            string ds = csv.Texte("date").Split(' ')[0];
            if (!DateOnly.TryParse(ds, CultureInfo.InvariantCulture, out var d)) continue;
            pj.Value = j; pd.Value = ds; pv.Value = v;
            cmd.ExecuteNonQuery();
            if (!parJoueur.TryGetValue(j, out var l)) parJoueur[j] = l = new List<Valorisation>();
            l.Add(new Valorisation(d, v));
            stats.Valorisations++;
        }
        tx.Commit();
        return parJoueur;
    }

    private static (Dictionary<long, List<Apparition>> Recentes, DateOnly Reference) ImporterApparitions(
        SqliteConnection c, string dossier, Dictionary<string, double> coefs, IProgress<ProgressionImport>? p, StatsImport stats, CancellationToken ct,
        Dictionary<long, double>? elos = null)
    {
        // Contexte des apparitions récentes (match, club) : sert à retrouver l'adversaire pour ClubElo.
        var contextes = elos is { Count: > 0 } ? new Dictionary<long, List<ContexteMatch>>() : null;
        // Deux passes légères : la 1re trouve la date la plus récente (référence), la 2e agrège.
        string f = Trouver(dossier, "appearances.csv.gz")!;
        p?.Report(new ProgressionImport("apparitions", 62, L.T("Analyse des matchs…")));
        DateOnly reference = DateOnly.MinValue;
        using (var csv = LecteurCsv.Ouvrir(f))
        {
            csv.Exiger("appearances.csv", "player_id", "date", "minutes_played");
            while (csv.Suivant())
            {
                if ((csv.LignesLues & 0xFFFF) == 0) ct.ThrowIfCancellationRequested();
                if (DateOnly.TryParse(csv.Texte("date").Split(' ')[0], CultureInfo.InvariantCulture, out var d) && d > reference) reference = d;
            }
        }
        if (reference == DateOnly.MinValue) reference = DateOnly.FromDateTime(DateTime.Today);
        var seuil = reference.AddDays(-IndiceForme.FenetreJours - 30);

        var recentes = new Dictionary<long, List<Apparition>>();
        var saisons = new Dictionary<(long, string), int[]>(); // matchs, minutes, buts, passes, jaunes, rouges
        p?.Report(new ProgressionImport("apparitions", 70, L.T("Agrégation des saisons…")));

        using (var csv = LecteurCsv.Ouvrir(f))
        using (var tx = c.BeginTransaction())
        using (var cmd = c.CreateCommand())
        {
            cmd.Transaction = tx;
            cmd.CommandText = "INSERT INTO apparitions VALUES($j,$d,$c,$cl,$m,$b,$p,$y,$r)";
            var pj = cmd.Parameters.Add("$j", SqliteType.Integer); var pd = cmd.Parameters.Add("$d", SqliteType.Text);
            var pc = cmd.Parameters.Add("$c", SqliteType.Text); var pcl = cmd.Parameters.Add("$cl", SqliteType.Integer);
            var pm = cmd.Parameters.Add("$m", SqliteType.Integer); var pb = cmd.Parameters.Add("$b", SqliteType.Integer);
            var pp = cmd.Parameters.Add("$p", SqliteType.Integer); var py = cmd.Parameters.Add("$y", SqliteType.Integer);
            var pr = cmd.Parameters.Add("$r", SqliteType.Integer);
            while (csv.Suivant())
            {
                if ((csv.LignesLues & 0xFFFF) == 0)
                {
                    ct.ThrowIfCancellationRequested();
                    p?.Report(new ProgressionImport("apparitions", 70 + (int)Math.Min(18, csv.LignesLues / 120_000), L.F("{0:N0} apparitions lues…", csv.LignesLues)));
                }
                if (csv.Entier("player_id") is not long j) continue;
                string ds = csv.Texte("date").Split(' ')[0];
                if (!DateOnly.TryParse(ds, CultureInfo.InvariantCulture, out var d)) continue;
                int min = csv.EntierOu("minutes_played"), buts = csv.EntierOu("goals"), pass = csv.EntierOu("assists");
                int jaunes = csv.EntierOu("yellow_cards"), rouges = csv.EntierOu("red_cards");
                string comp = csv.Texte("competition_id");
                stats.Apparitions++;

                var cle = (j, IndiceForme.Saison(d));
                if (!saisons.TryGetValue(cle, out var agg)) saisons[cle] = agg = new int[6];
                agg[0]++; agg[1] += min; agg[2] += buts; agg[3] += pass; agg[4] += jaunes; agg[5] += rouges;

                if (d < seuil) continue;
                pj.Value = j; pd.Value = ds; pc.Value = comp; pcl.Value = csv.Entier("player_club_id") is long cl ? cl : DBNull.Value;
                pm.Value = min; pb.Value = buts; pp.Value = pass; py.Value = jaunes; pr.Value = rouges;
                cmd.ExecuteNonQuery();
                if (!recentes.TryGetValue(j, out var l)) recentes[j] = l = new List<Apparition>();
                l.Add(new Apparition(d, min, buts, pass, jaunes, rouges, coefs.TryGetValue(comp, out double co) ? co : 0.75));
                if (contextes != null)
                {
                    if (!contextes.TryGetValue(j, out var lc)) contextes[j] = lc = new List<ContexteMatch>();
                    lc.Add(new ContexteMatch(csv.Texte("game_id"), csv.Entier("player_club_id") ?? 0, comp));
                }
            }
            tx.Commit();
        }
        if (contextes != null)
        {
            p?.Report(new ProgressionImport("apparitions", 88, L.T("Force des adversaires (ClubElo)…")));
            int n = ClubElo.AppliquerAdversaires(recentes, contextes, elos!);
            Journal.Info(L.F("ClubElo : {0:N0} apparitions récentes ajustées selon la force de l'adversaire.", n));
        }

        p?.Report(new ProgressionImport("saisons", 88, L.F("{0:N0} saisons-joueurs…", saisons.Count)));
        using (var tx = c.BeginTransaction())
        using (var cmd = c.CreateCommand())
        {
            cmd.Transaction = tx;
            cmd.CommandText = "INSERT OR REPLACE INTO saisons VALUES($j,$s,$a,$b,$c,$d,$e,$f)";
            var ps = ParamsSaisons.Select(n => cmd.Parameters.Add(n, SqliteType.Text)).ToArray();
            foreach (var ((j, s), a) in saisons)
            {
                ps[0].Value = j; ps[1].Value = s;
                for (int k = 0; k < 6; k++) ps[k + 2].Value = a[k];
                cmd.ExecuteNonQuery();
            }
            tx.Commit();
        }
        return (recentes, reference);
    }

    private static void CalculerForme(SqliteConnection c, Dictionary<long, FamillePoste> postes,
        Dictionary<long, List<Apparition>> apps, Dictionary<long, List<Valorisation>> valos, DateOnly reference,
        IProgress<ProgressionImport>? p, CancellationToken ct)
    {
        p?.Report(new ProgressionImport("forme", 91, L.T("Calcul de l'indice de forme…")));
        var resultats = new List<(long Id, ComposantesForme F)>(postes.Count);
        foreach (var (id, famille) in postes)
        {
            ct.ThrowIfCancellationRequested();
            var a = apps.TryGetValue(id, out var la) ? la : (IReadOnlyList<Apparition>)Array.Empty<Apparition>();
            var v = valos.TryGetValue(id, out var lv) ? lv : (IReadOnlyList<Valorisation>)Array.Empty<Valorisation>();
            if (a.Count == 0 && v.Count == 0) continue;
            resultats.Add((id, IndiceForme.Calculer(a, v, famille, reference)));
        }

        // Percentile parmi les joueurs ayant joué récemment (comparaison équitable).
        var actifs = resultats.Where(r => r.F.MinutesRecentes > 0).Select(r => r.F.Indice).OrderBy(x => x).ToArray();
        int Percentile(int indice)
        {
            if (actifs.Length == 0) return 0;
            int bas = Array.BinarySearch(actifs, indice);
            if (bas < 0) bas = ~bas; else while (bas > 0 && actifs[bas - 1] == indice) bas--;
            return (int)Math.Round(100.0 * bas / actifs.Length);
        }

        using var tx = c.BeginTransaction();
        using var cmd = c.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "INSERT OR REPLACE INTO forme VALUES($id,$i,$pc,$t,$pr,$dv,$di,$m,$mi,$b,$pa,$vv,$ex)";
        var n = ParamsForme
            .ToDictionary(x => x, x => cmd.Parameters.Add(x, SqliteType.Text));
        foreach (var (id, f) in resultats)
        {
            n["$id"].Value = id; n["$i"].Value = f.Indice; n["$pc"].Value = f.MinutesRecentes > 0 ? Percentile(f.Indice) : 0;
            n["$t"].Value = f.TempsDeJeu; n["$pr"].Value = f.Production; n["$dv"].Value = f.DynamiqueValeur;
            n["$di"].Value = f.Discipline; n["$m"].Value = f.MatchsRecents; n["$mi"].Value = f.MinutesRecentes;
            n["$b"].Value = f.ButsRecents; n["$pa"].Value = f.PassesRecentes; n["$vv"].Value = f.VariationValeurPct;
            n["$ex"].Value = f.Explication;
            cmd.ExecuteNonQuery();
        }
        tx.Commit();
    }
}

public sealed class StatsImport
{
    public long Joueurs { get; set; }
    public long Apparitions { get; set; }
    public long Valorisations { get; set; }
    public DateOnly DateReference { get; set; }
}
