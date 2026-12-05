using System.Globalization;
using Microsoft.Data.Sqlite;
using ScoutLink.Ui;

/// <summary>Synthèse d'une compétition (championnat national) de l'Observatoire.</summary>
public sealed record ResumeCompetition(
    string Id, string Nom, string Pays, string Type, int Clubs, int Joueurs, double FormeMoyenne, long ValeurTotale, double? EloMoyen);

/// <summary>Synthèse d'un club : effectif actuel, forme moyenne, valeur, âge, force Elo.</summary>
public sealed record ResumeClub(
    long Id, string Nom, string CompetitionId, string Competition, string Pays, int Joueurs, double FormeMoyenne,
    long ValeurTotale, double AgeMoyen, double? Elo, int? RangElo, int? RangEloPays);

/// <summary>Fiche club complète.</summary>
public sealed record FicheClub(ResumeClub Club, List<LigneMonde> Effectif, List<(string Poste, int Nombre)> Postes, string DateReference);

/// <summary>Critères du détecteur de pépites.</summary>
public sealed record FiltrePepites(
    int AgeMax = 21, string? Poste = null, string? Pays = null, string? Competition = null, long ValeurMax = 0,
    string Tri = "score", int MinutesMin = 180, int Taille = 100);

/// <summary>Une pépite : joueur + score détaillé.</summary>
public sealed record LignePepite(LigneMonde Joueur, ScorePepite.Detail Detail);

/// <summary>
/// Score « pépite » 0-100, entièrement transparent :
/// 40 % forme + 20 % jeunesse + 25 % rapport forme/valeur + 15 % progression du temps de jeu.
/// </summary>
public static class ScorePepite
{
    public const double PoidsForme = 0.40, PoidsJeunesse = 0.20, PoidsValeur = 0.25, PoidsProgression = 0.15;

    /// <summary>Jours comparés pour la progression : 90 derniers jours contre les 90 précédents.</summary>
    public const int PeriodeJours = 90;

    public sealed record Detail(int Score, int Forme, int Jeunesse, int RapportValeur, int Progression,
        int FormeAttendue, int MinutesRecentes, int MinutesAvant, string Explication);

    public static string Formule =>
        L.T("Score pépite = 40 % forme + 20 % jeunesse + 25 % rapport forme/valeur + 15 % progression du temps de jeu. ") +
        L.T("Jeunesse : 100 à 17 ans, 0 à 24 ans (linéaire). Rapport forme/valeur : 50 + 1,5 × (forme − forme attendue pour sa valeur), ") +
        L.T("la forme attendue valant 35 à 1 M€ et +8 points chaque fois que la valeur double. ") +
        L.T("Progression : minutes des 90 derniers jours comparées aux 90 jours précédents (50 = stable).");

    /// <summary>100 à 17 ans ou moins, 0 à 24 ans ou plus.</summary>
    public static int Jeunesse(int age) => age <= 0 ? 0 : Arr((24 - age) / 7.0 * 100);

    /// <summary>Forme « normale » pour une valeur marchande : 35 à 1 M€, +8 par doublement (valeur inconnue ≈ 250 k€).</summary>
    public static int FormeAttendue(long valeurEur) => Arr(35 + 8 * Math.Log2(Math.Max(valeurEur, 250_000) / 1_000_000.0));

    public static int RapportValeur(int forme, long valeurEur) => Arr(50 + 1.5 * (forme - FormeAttendue(valeurEur)));

    public static int Progression(int minutesRecentes, int minutesAvant)
    {
        double base_ = Math.Max(270, Math.Max(minutesRecentes, minutesAvant));
        return Arr(50 + 50 * (minutesRecentes - minutesAvant) / base_);
    }

    public static Detail Calculer(int forme, int age, long valeurEur, int minutesRecentes, int minutesAvant)
    {
        forme = Math.Clamp(forme, 0, 100);
        int j = Jeunesse(age), rv = RapportValeur(forme, valeurEur), pr = Progression(minutesRecentes, minutesAvant);
        int score = Arr(PoidsForme * forme + PoidsJeunesse * j + PoidsValeur * rv + PoidsProgression * pr);
        string expl = $"Forme {forme} × 40 % + jeunesse {j} ({age} ans) × 20 % + forme/valeur {rv} (attendue {FormeAttendue(valeurEur)}) × 25 % " +
                      $"+ progression {pr} ({minutesRecentes} min sur 90 j contre {minutesAvant}) × 15 % = {score}";
        return new Detail(score, forme, j, rv, pr, FormeAttendue(valeurEur), minutesRecentes, minutesAvant, expl);
    }

    private static int Arr(double v) => (int)Math.Round(Math.Clamp(v, 0, 100), MidpointRounding.AwayFromZero);
}

/// <summary>Requêtes Clubs, Compétitions et Pépites sur monde.db (lecture seule, paramétrées).</summary>
public static class RequetesClubs
{
    private const string ColonnesLigne = @"j.id, j.nom, IFNULL(j.pays,''), IFNULL(j.naissance,''), IFNULL(j.poste,''), IFNULL(j.sous_poste,''),
       IFNULL(j.club,''), IFNULL(co.nom, IFNULL(j.competition_id,'')), IFNULL(j.valeur_eur,0), IFNULL(j.photo,''),
       IFNULL(fo.indice,0), IFNULL(fo.percentile,0), IFNULL(fo.temps_jeu,0), IFNULL(fo.production,0),
       IFNULL(fo.dyn_valeur,50), IFNULL(fo.discipline,50), IFNULL(fo.matchs,0), IFNULL(fo.minutes,0),
       IFNULL(fo.buts,0), IFNULL(fo.passes,0), IFNULL(fo.variation_valeur,0)";

    private static LigneMonde Lire(SqliteDataReader r, DateOnly reference) => new(
        r.GetInt64(0), r.GetString(1), r.GetString(2), Age(r.GetString(3), reference),
        IndiceForme.PosteFr(r.GetString(4)), r.GetString(5), r.GetString(6), r.GetString(7), r.GetInt64(8), r.GetString(9),
        r.GetInt32(10), r.GetInt32(11), r.GetInt32(12), r.GetInt32(13), r.GetInt32(14), r.GetInt32(15),
        r.GetInt32(16), r.GetInt32(17), r.GetInt32(18), r.GetInt32(19), r.GetDouble(20));

    public static int Age(string? naissance, DateOnly reference)
    {
        if (!DateOnly.TryParse((naissance ?? "").Split(' ')[0], CultureInfo.InvariantCulture, out var n)) return 0;
        int age = reference.Year - n.Year;
        if (reference < n.AddYears(age)) age--;
        return Math.Max(0, age);
    }

    /// <summary>Effectif « actuel » : joueurs dont la dernière saison couvre la saison précédente ou en cours.</summary>
    public static int SaisonMin(DateOnly reference) => (reference.Month >= 7 ? reference.Year : reference.Year - 1) - 1;

    private static string Iso(DateOnly d) => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    public static bool AvecElo(SqliteConnection c)
    {
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT COUNT(*) FROM sqlite_master WHERE type='table' AND name='elo_clubs'";
        return Convert.ToInt64(cmd.ExecuteScalar() ?? 0L, CultureInfo.InvariantCulture) > 0;
    }

    // ------------------------------------------------------------------ compétitions

    public static List<ResumeCompetition> Competitions(this BaseMonde b)
    {
        var l = new List<ResumeCompetition>();
        if (!b.Existe) return l;
        var reference = b.DateReference();
        using var c = BaseMonde.Ouvrir(b.Chemin, true);
        var elos = new Dictionary<string, double>();
        if (AvecElo(c))
        {
            using var cmd = c.CreateCommand();
            cmd.CommandText = "SELECT cl.competition_id, AVG(e.elo) FROM elo_clubs e JOIN clubs cl ON cl.id=e.club_id GROUP BY cl.competition_id";
            using var r = cmd.ExecuteReader();
            while (r.Read()) if (!r.IsDBNull(0)) elos[r.GetString(0)] = r.GetDouble(1);
        }
        using (var cmd = c.CreateCommand())
        {
            cmd.CommandText = @"
SELECT co.id, IFNULL(co.nom,co.id), IFNULL(co.pays,''), IFNULL(co.type,''), COUNT(DISTINCT j.club_id), COUNT(j.id),
       IFNULL(AVG(CASE WHEN fo.minutes > 0 THEN fo.indice END), 0), IFNULL(SUM(j.valeur_eur), 0)
FROM competitions co
JOIN joueurs j ON j.competition_id = co.id AND IFNULL(j.derniere_saison,0) >= $s
LEFT JOIN forme fo ON fo.joueur_id = j.id
GROUP BY co.id ORDER BY co.majeure DESC, 8 DESC";
            cmd.Parameters.AddWithValue("$s", SaisonMin(reference));
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                string id = r.GetString(0);
                l.Add(new ResumeCompetition(id, r.GetString(1), r.GetString(2), r.GetString(3), r.GetInt32(4), r.GetInt32(5),
                    Math.Round(r.GetDouble(6), 1), r.GetInt64(7), elos.TryGetValue(id, out double e) ? Math.Round(e) : null));
            }
        }
        return l;
    }

    // ------------------------------------------------------------------ clubs

    private static string RequeteClubs(bool avecElo, string filtre) => $@"
SELECT j.club_id, IFNULL(MAX(cl.nom), MAX(j.club)), IFNULL(MAX(j.competition_id),''), IFNULL(MAX(co.nom), IFNULL(MAX(j.competition_id),'')),
       IFNULL(MAX(co.pays),''), COUNT(j.id), IFNULL(AVG(CASE WHEN fo.minutes > 0 THEN fo.indice END), 0), IFNULL(SUM(j.valeur_eur), 0),
       IFNULL(AVG(CASE WHEN j.naissance IS NOT NULL THEN (julianday($ref) - julianday(j.naissance)) / 365.25 END), 0),
       {(avecElo ? "MAX(e.elo), MAX(e.rang), MAX(e.rang_pays)" : "NULL, NULL, NULL")}
FROM joueurs j
LEFT JOIN forme fo ON fo.joueur_id = j.id
LEFT JOIN clubs cl ON cl.id = j.club_id
LEFT JOIN competitions co ON co.id = j.competition_id
{(avecElo ? "LEFT JOIN elo_clubs e ON e.club_id = j.club_id" : "")}
WHERE j.club_id IS NOT NULL AND IFNULL(j.derniere_saison,0) >= $s {filtre}
GROUP BY j.club_id";

    private static ResumeClub LireClub(SqliteDataReader r) => new(
        r.GetInt64(0), r.IsDBNull(1) ? "" : r.GetString(1), r.GetString(2), r.GetString(3), r.GetString(4), r.GetInt32(5),
        Math.Round(r.GetDouble(6), 1), r.GetInt64(7), Math.Round(r.GetDouble(8), 1),
        r.IsDBNull(9) ? null : Math.Round(r.GetDouble(9)), r.IsDBNull(10) ? null : r.GetInt32(10), r.IsDBNull(11) ? null : r.GetInt32(11));

    /// <summary>Tous les clubs ayant un effectif actuel, éventuellement limités à une compétition.</summary>
    public static List<ResumeClub> Clubs(this BaseMonde b, string? competition = null)
    {
        var l = new List<ResumeClub>();
        if (!b.Existe) return l;
        var reference = b.DateReference();
        using var c = BaseMonde.Ouvrir(b.Chemin, true);
        using var cmd = c.CreateCommand();
        cmd.CommandText = RequeteClubs(AvecElo(c), string.IsNullOrWhiteSpace(competition) ? "" : "AND j.competition_id = $comp");
        cmd.Parameters.AddWithValue("$ref", Iso(reference));
        cmd.Parameters.AddWithValue("$s", SaisonMin(reference));
        if (!string.IsNullOrWhiteSpace(competition)) cmd.Parameters.AddWithValue("$comp", competition);
        using var r = cmd.ExecuteReader();
        while (r.Read()) l.Add(LireClub(r));
        return l;
    }

    /// <summary>Recherche de clubs par nom (accents et casse ignorés).</summary>
    public static List<ResumeClub> RechercherClubs(this BaseMonde b, string? q, int max = 50)
    {
        string n = IdentiteJoueur.Normaliser(q);
        return b.Clubs()
            .Where(x => n.Length == 0 || IdentiteJoueur.Normaliser(x.Nom).Contains(n, StringComparison.Ordinal))
            .OrderByDescending(x => x.ValeurTotale).Take(max).ToList();
    }

    /// <summary>Fiche d'un club : synthèse, effectif trié par forme, répartition par poste.</summary>
    public static FicheClub? Club(this BaseMonde b, long id)
    {
        if (!b.Existe) return null;
        var reference = b.DateReference();
        using var c = BaseMonde.Ouvrir(b.Chemin, true);
        bool avecElo = AvecElo(c);
        ResumeClub? resume = null;
        using (var cmd = c.CreateCommand())
        {
            cmd.CommandText = RequeteClubs(avecElo, "AND j.club_id = $id");
            cmd.Parameters.AddWithValue("$ref", Iso(reference));
            cmd.Parameters.AddWithValue("$s", SaisonMin(reference));
            cmd.Parameters.AddWithValue("$id", id);
            using var r = cmd.ExecuteReader();
            if (r.Read()) resume = LireClub(r);
        }
        if (resume == null)
        {
            // Club connu mais sans effectif actuel dans les données.
            using var cmd = c.CreateCommand();
            cmd.CommandText = @"SELECT cl.nom, IFNULL(cl.competition_id,''), IFNULL(co.nom, IFNULL(cl.competition_id,'')), IFNULL(co.pays,'')
FROM clubs cl LEFT JOIN competitions co ON co.id = cl.competition_id WHERE cl.id = $id";
            cmd.Parameters.AddWithValue("$id", id);
            using var r = cmd.ExecuteReader();
            if (!r.Read()) return null;
            resume = new ResumeClub(id, r.IsDBNull(0) ? "" : r.GetString(0), r.GetString(1), r.GetString(2), r.GetString(3), 0, 0, 0, 0, null, null, null);
        }

        var effectif = new List<LigneMonde>();
        using (var cmd = c.CreateCommand())
        {
            cmd.CommandText = $@"SELECT {ColonnesLigne}
FROM joueurs j LEFT JOIN forme fo ON fo.joueur_id = j.id LEFT JOIN competitions co ON co.id = j.competition_id
WHERE j.club_id = $id AND IFNULL(j.derniere_saison,0) >= $s
ORDER BY IFNULL(fo.indice,0) DESC, IFNULL(j.valeur_eur,0) DESC";
            cmd.Parameters.AddWithValue("$id", id);
            cmd.Parameters.AddWithValue("$s", SaisonMin(reference));
            using var r = cmd.ExecuteReader();
            while (r.Read()) effectif.Add(Lire(r, reference));
        }
        string[] ordre = { "Gardien", "Défenseur", "Milieu", "Attaquant" };
        var postes = effectif.GroupBy(j => j.Poste)
            .Select(g => (Poste: g.Key, Nombre: g.Count()))
            .OrderBy(p => Array.IndexOf(ordre, p.Poste) is int i && i >= 0 ? i : 99).ToList();
        return new FicheClub(resume, effectif, postes, Iso(reference));
    }

    /// <summary>Identifiants du club et de la compétition actuels d'un joueur (0 / "" si inconnus).</summary>
    public static (long ClubId, string CompetitionId) ClubEtCompetition(this BaseMonde b, long joueurId)
    {
        if (!b.Existe) return (0, "");
        using var c = BaseMonde.Ouvrir(b.Chemin, true);
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT IFNULL(club_id,0), IFNULL(competition_id,'') FROM joueurs WHERE id = $id";
        cmd.Parameters.AddWithValue("$id", joueurId);
        using var r = cmd.ExecuteReader();
        return r.Read() ? (r.GetInt64(0), r.GetString(1)) : (0, "");
    }

    /// <summary>Meilleurs joueurs (forme) d'une compétition.</summary>
    public static List<LigneMonde> MeilleursJoueurs(this BaseMonde b, string competition, int n = 15) =>
        b.Classement(new FiltreMonde(Competition: competition, Tri: "forme", Taille: n, MinutesMin: 450)).Lignes;

    // ------------------------------------------------------------------ pépites

    /// <summary>
    /// Détecteur de pépites : jeunes joueurs actifs, score calculé en C# à partir d'une seule requête
    /// (forme + minutes des 180 derniers jours agrégées par SQLite).
    /// </summary>
    public static List<LignePepite> Pepites(this BaseMonde b, FiltrePepites f)
    {
        var l = new List<LignePepite>();
        if (!b.Existe) return l;
        var reference = b.DateReference();
        using var c = BaseMonde.Ouvrir(b.Chemin, true);
        using var cmd = c.CreateCommand();
        var where = new List<string>
        {
            "j.naissance >= $nmin", "IFNULL(j.derniere_saison,0) >= $s", "IFNULL(fo.minutes,0) >= $minmin"
        };
        int ageMax = Math.Clamp(f.AgeMax, 15, 40);
        cmd.Parameters.AddWithValue("$nmin", Iso(reference.AddYears(-(ageMax + 1)).AddDays(1)));
        cmd.Parameters.AddWithValue("$s", SaisonMin(reference));
        cmd.Parameters.AddWithValue("$minmin", Math.Max(0, f.MinutesMin));
        cmd.Parameters.AddWithValue("$ref", Iso(reference));
        cmd.Parameters.AddWithValue("$d90", Iso(reference.AddDays(-ScorePepite.PeriodeJours)));
        cmd.Parameters.AddWithValue("$d180", Iso(reference.AddDays(-2 * ScorePepite.PeriodeJours)));
        if (!string.IsNullOrWhiteSpace(f.Pays)) { where.Add("j.pays = $pays"); cmd.Parameters.AddWithValue("$pays", f.Pays); }
        if (!string.IsNullOrWhiteSpace(f.Competition)) { where.Add("j.competition_id = $comp"); cmd.Parameters.AddWithValue("$comp", f.Competition); }
        if (!string.IsNullOrWhiteSpace(f.Poste)) { where.Add("j.poste = $poste"); cmd.Parameters.AddWithValue("$poste", f.Poste); }
        if (f.ValeurMax > 0) { where.Add("IFNULL(j.valeur_eur,0) <= $vmax"); cmd.Parameters.AddWithValue("$vmax", f.ValeurMax); }

        cmd.CommandText = $@"
SELECT {ColonnesLigne}, IFNULL(m.m1,0), IFNULL(m.m0,0)
FROM joueurs j
JOIN forme fo ON fo.joueur_id = j.id
LEFT JOIN competitions co ON co.id = j.competition_id
LEFT JOIN (
  SELECT a.joueur_id,
         SUM(CASE WHEN a.date > $d90 THEN a.minutes ELSE 0 END) m1,
         SUM(CASE WHEN a.date <= $d90 THEN a.minutes ELSE 0 END) m0
  FROM apparitions a
  WHERE a.joueur_id IN (SELECT id FROM joueurs WHERE naissance >= $nmin) AND a.date > $d180 AND a.date <= $ref
  GROUP BY a.joueur_id) m ON m.joueur_id = j.id
WHERE {string.Join(" AND ", where)}";
        using (var r = cmd.ExecuteReader())
        {
            while (r.Read())
            {
                var j = Lire(r, reference);
                var d = ScorePepite.Calculer(j.Indice, j.Age, j.ValeurEur, r.GetInt32(21), r.GetInt32(22));
                l.Add(new LignePepite(j, d));
            }
        }
        IEnumerable<LignePepite> tri = f.Tri switch
        {
            "forme" => l.OrderByDescending(p => p.Joueur.Indice).ThenByDescending(p => p.Detail.Score),
            "progression" => l.OrderByDescending(p => p.Detail.Progression).ThenByDescending(p => p.Detail.Score),
            "valeur" => l.OrderBy(p => p.Joueur.ValeurEur).ThenByDescending(p => p.Detail.Score),
            "rapport" => l.OrderByDescending(p => p.Detail.RapportValeur).ThenByDescending(p => p.Detail.Score),
            "age" => l.OrderBy(p => p.Joueur.Age).ThenByDescending(p => p.Detail.Score),
            _ => l.OrderByDescending(p => p.Detail.Score).ThenByDescending(p => p.Joueur.Indice)
        };
        return tri.Take(Math.Clamp(f.Taille, 1, 500)).ToList();
    }
}
