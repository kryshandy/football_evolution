using System.Diagnostics;
using System.Globalization;
using Microsoft.Data.Sqlite;
using ScoutLink.Ui;

/// <summary>État d'un joueur réel dans un instantané (une date de référence des données).</summary>
public sealed record EtatJoueurMonde(
    long Id, string Nom, string Poste, string Pays, int Indice, int Percentile, long ValeurEur,
    long ClubId, string Club, string CompetitionId, string Competition);

/// <summary>Point de la courbe de forme d'un joueur.</summary>
public sealed record PointForme(string Date, int Indice, int Percentile, long ValeurEur, string Club, string Competition);

/// <summary>Résultat d'un enregistrement d'instantané.</summary>
public sealed record ResultatInstantane(bool Nouveau, string Date, int Joueurs, int Purges, TimeSpan Duree);

/// <summary>Instantané complet chargé en mémoire (pour comparer deux dates).</summary>
public sealed class InstantaneForme
{
    public string Date { get; init; } = "";
    public Dictionary<long, EtatJoueurMonde> Joueurs { get; init; } = new();
}

/// <summary>
/// Historique persistant de l'indice de forme (%LOCALAPPDATA%\ScoutLink\monde\historique.db).
/// monde.db est reconstruite à chaque import : cette base séparée garde, pour chaque date de référence
/// des données, l'indice, le percentile, la valeur, le club et la compétition de chaque joueur actif.
/// Stockage compact : clubs et compétitions dans des tables de correspondance, points en WITHOUT ROWID.
/// </summary>
public sealed class HistoriqueForme
{
    /// <summary>Deux ans d'instantanés hebdomadaires.</summary>
    public const int InstantanesMax = 104;

    private static readonly object _verrou = new();
    public string Chemin { get; }

    public HistoriqueForme(string? chemin = null)
    {
        Chemin = chemin ?? Path.Combine(Emplacements.SousDossier("monde"), "historique.db");
    }

    public bool Existe => File.Exists(Chemin);

    private const string Schema = @"
CREATE TABLE IF NOT EXISTS instantanes(id INTEGER PRIMARY KEY, date_reference TEXT NOT NULL UNIQUE, cree_le TEXT, joueurs INTEGER);
CREATE TABLE IF NOT EXISTS points(instantane_id INTEGER NOT NULL, joueur_id INTEGER NOT NULL, indice INTEGER, percentile INTEGER,
  valeur_eur INTEGER, club_id INTEGER, competition_id TEXT, PRIMARY KEY(instantane_id, joueur_id)) WITHOUT ROWID;
CREATE TABLE IF NOT EXISTS joueurs(id INTEGER PRIMARY KEY, nom TEXT, poste TEXT, pays TEXT);
CREATE TABLE IF NOT EXISTS clubs(id INTEGER PRIMARY KEY, nom TEXT);
CREATE TABLE IF NOT EXISTS competitions(id TEXT PRIMARY KEY, nom TEXT);";

    private SqliteConnection Ouvrir(bool lectureSeule)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(Chemin))!);
        var c = BaseMonde.Ouvrir(Chemin, lectureSeule);
        if (!lectureSeule)
        {
            using var cmd = c.CreateCommand();
            cmd.CommandText = "PRAGMA synchronous=NORMAL;" + Schema;
            cmd.ExecuteNonQuery();
        }
        return c;
    }

    /// <summary>Extrait l'état courant des joueurs actifs de la base mondiale (même critère que le classement).</summary>
    public static (string Date, List<EtatJoueurMonde> Joueurs) Extraire(BaseMonde b)
    {
        var l = new List<EtatJoueurMonde>();
        if (!b.Existe) return ("", l);
        var reference = b.DateReference();
        using var c = BaseMonde.Ouvrir(b.Chemin, true);
        using var cmd = c.CreateCommand();
        cmd.CommandText = @"
SELECT j.id, IFNULL(j.nom,''), IFNULL(j.poste,''), IFNULL(j.pays,''), IFNULL(fo.indice,0), IFNULL(fo.percentile,0), IFNULL(j.valeur_eur,0),
       IFNULL(j.club_id,0), IFNULL(j.club,''), IFNULL(j.competition_id,''), IFNULL(co.nom, IFNULL(j.competition_id,''))
FROM joueurs j LEFT JOIN forme fo ON fo.joueur_id=j.id LEFT JOIN competitions co ON co.id=j.competition_id
WHERE IFNULL(j.derniere_saison,0) >= $saisonMin";
        cmd.Parameters.AddWithValue("$saisonMin", reference.Year - 2);
        using var r = cmd.ExecuteReader();
        while (r.Read())
            l.Add(new EtatJoueurMonde(r.GetInt64(0), r.GetString(1), r.GetString(2), r.GetString(3), r.GetInt32(4), r.GetInt32(5),
                r.GetInt64(6), r.GetInt64(7), r.GetString(8), r.GetString(9), r.GetString(10)));
        return (reference.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), l);
    }

    /// <summary>Enregistre l'instantané de la base mondiale. Voir <see cref="Enregistrer(string, IReadOnlyCollection{EtatJoueurMonde}, bool, int)"/>.</summary>
    public ResultatInstantane Enregistrer(BaseMonde b, bool remplacer = true, int garder = InstantanesMax)
    {
        if (!b.Existe) return new ResultatInstantane(false, "", 0, 0, TimeSpan.Zero);
        // Instantané déjà présent et rien à remplacer : on évite de relire 50 000 joueurs.
        if (!remplacer)
        {
            string d = b.DateReference().ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            if (Dates().Contains(d)) return new ResultatInstantane(false, d, 0, 0, TimeSpan.Zero);
        }
        var (date, joueurs) = Extraire(b);
        return Enregistrer(date, joueurs, remplacer, garder);
    }

    /// <summary>
    /// Enregistre un instantané daté, en une seule transaction et avec une commande préparée.
    /// Idempotent : pour une date déjà connue, les points sont remplacés (remplacer=true) ou laissés tels quels.
    /// <c>Nouveau</c> n'est vrai que si la date n'existait pas encore (sert à déclencher les alertes une seule fois).
    /// Les instantanés les plus anciens au-delà de <paramref name="garder"/> sont purgés.
    /// </summary>
    public ResultatInstantane Enregistrer(string date, IReadOnlyCollection<EtatJoueurMonde> joueurs, bool remplacer = true, int garder = InstantanesMax)
    {
        if (!DateOnly.TryParseExact(date, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _))
            throw new ArgumentException(L.F("Date de référence invalide : {0}", date), nameof(date));
        var chrono = Stopwatch.StartNew();
        lock (_verrou)
        {
            using var c = Ouvrir(false);
            using var tx = c.BeginTransaction();
            long? existant;
            using (var cmd = c.CreateCommand())
            {
                cmd.Transaction = tx;
                cmd.CommandText = "SELECT id FROM instantanes WHERE date_reference=$d";
                cmd.Parameters.AddWithValue("$d", date);
                existant = cmd.ExecuteScalar() is long v ? v : null;
            }
            if (existant != null && !remplacer)
                return new ResultatInstantane(false, date, 0, 0, chrono.Elapsed);

            long id;
            using (var cmd = c.CreateCommand())
            {
                cmd.Transaction = tx;
                if (existant is long e)
                {
                    cmd.CommandText = "DELETE FROM points WHERE instantane_id=$id; UPDATE instantanes SET cree_le=$c, joueurs=$n WHERE id=$id;";
                    cmd.Parameters.AddWithValue("$id", e);
                    id = e;
                }
                else
                {
                    cmd.CommandText = "INSERT INTO instantanes(date_reference, cree_le, joueurs) VALUES($d,$c,$n); SELECT last_insert_rowid();";
                    cmd.Parameters.AddWithValue("$d", date);
                    id = 0;
                }
                cmd.Parameters.AddWithValue("$c", DateTime.Now.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture));
                cmd.Parameters.AddWithValue("$n", joueurs.Count);
                object? r = cmd.ExecuteScalar();
                if (existant == null) id = Convert.ToInt64(r, CultureInfo.InvariantCulture);
            }

            using (var pts = c.CreateCommand())
            using (var jou = c.CreateCommand())
            using (var clu = c.CreateCommand())
            using (var com = c.CreateCommand())
            {
                pts.Transaction = jou.Transaction = clu.Transaction = com.Transaction = tx;
                pts.CommandText = "INSERT OR REPLACE INTO points VALUES($i,$j,$ind,$pc,$v,$cl,$co)";
                jou.CommandText = "INSERT OR REPLACE INTO joueurs VALUES($j,$nom,$poste,$pays)";
                clu.CommandText = "INSERT OR REPLACE INTO clubs VALUES($id,$nom)";
                com.CommandText = "INSERT OR REPLACE INTO competitions VALUES($id,$nom)";
                var pI = pts.Parameters.Add("$i", SqliteType.Integer); var pJ = pts.Parameters.Add("$j", SqliteType.Integer);
                var pInd = pts.Parameters.Add("$ind", SqliteType.Integer); var pPc = pts.Parameters.Add("$pc", SqliteType.Integer);
                var pV = pts.Parameters.Add("$v", SqliteType.Integer); var pCl = pts.Parameters.Add("$cl", SqliteType.Integer);
                var pCo = pts.Parameters.Add("$co", SqliteType.Text);
                var jJ = jou.Parameters.Add("$j", SqliteType.Integer); var jNom = jou.Parameters.Add("$nom", SqliteType.Text);
                var jPoste = jou.Parameters.Add("$poste", SqliteType.Text); var jPays = jou.Parameters.Add("$pays", SqliteType.Text);
                var cId = clu.Parameters.Add("$id", SqliteType.Integer); var cNom = clu.Parameters.Add("$nom", SqliteType.Text);
                var oId = com.Parameters.Add("$id", SqliteType.Text); var oNom = com.Parameters.Add("$nom", SqliteType.Text);
                pts.Prepare(); jou.Prepare(); clu.Prepare(); com.Prepare();

                var clubsVus = new HashSet<long>();
                var compsVues = new HashSet<string>(StringComparer.Ordinal);
                pI.Value = id;
                foreach (var j in joueurs)
                {
                    pJ.Value = j.Id; pInd.Value = j.Indice; pPc.Value = j.Percentile; pV.Value = j.ValeurEur;
                    pCl.Value = j.ClubId; pCo.Value = j.CompetitionId;
                    pts.ExecuteNonQuery();
                    jJ.Value = j.Id; jNom.Value = j.Nom; jPoste.Value = j.Poste; jPays.Value = j.Pays;
                    jou.ExecuteNonQuery();
                    if (j.ClubId > 0 && clubsVus.Add(j.ClubId)) { cId.Value = j.ClubId; cNom.Value = j.Club; clu.ExecuteNonQuery(); }
                    if (j.CompetitionId.Length > 0 && compsVues.Add(j.CompetitionId)) { oId.Value = j.CompetitionId; oNom.Value = j.Competition; com.ExecuteNonQuery(); }
                }
            }

            int purges = Purger(c, tx, Math.Max(1, garder));
            tx.Commit();
            return new ResultatInstantane(existant == null, date, joueurs.Count, purges, chrono.Elapsed);
        }
    }

    private static int Purger(SqliteConnection c, SqliteTransaction tx, int garder)
    {
        var anciens = new List<long>();
        using (var cmd = c.CreateCommand())
        {
            cmd.Transaction = tx;
            cmd.CommandText = "SELECT id FROM instantanes ORDER BY date_reference DESC LIMIT -1 OFFSET $g";
            cmd.Parameters.AddWithValue("$g", garder);
            using var r = cmd.ExecuteReader();
            while (r.Read()) anciens.Add(r.GetInt64(0));
        }
        if (anciens.Count == 0) return 0;
        using (var cmd = c.CreateCommand())
        {
            cmd.Transaction = tx;
            cmd.CommandText = "DELETE FROM points WHERE instantane_id=$id; DELETE FROM instantanes WHERE id=$id;";
            var p = cmd.Parameters.Add("$id", SqliteType.Integer);
            foreach (long id in anciens) { p.Value = id; cmd.ExecuteNonQuery(); }
        }
        return anciens.Count;
    }

    /// <summary>Dates de référence enregistrées, de la plus ancienne à la plus récente.</summary>
    public List<string> Dates()
    {
        var l = new List<string>();
        if (!Existe) return l;
        lock (_verrou)
        {
            try
            {
                using var c = Ouvrir(true);
                using var cmd = c.CreateCommand();
                cmd.CommandText = "SELECT date_reference FROM instantanes ORDER BY date_reference";
                using var r = cmd.ExecuteReader();
                while (r.Read()) l.Add(r.GetString(0));
            }
            catch (SqliteException ex) { Journal.Erreur("Lecture de l'historique de forme", ex); l.Clear(); }
        }
        return l;
    }

    /// <summary>Courbe d'un joueur : un point par instantané où il figure (lecture par clé primaire).</summary>
    public List<PointForme> Courbe(long joueurId)
    {
        var l = new List<PointForme>();
        if (!Existe) return l;
        lock (_verrou)
        {
            try
            {
                using var c = Ouvrir(true);
                using var cmd = c.CreateCommand();
                // CROSS JOIN : SQLite parcourt les instantanés (≤ 104) et fait une recherche par clé dans points.
                cmd.CommandText = @"
SELECT i.date_reference, p.indice, p.percentile, p.valeur_eur, IFNULL(cl.nom,''), IFNULL(co.nom, IFNULL(p.competition_id,''))
FROM instantanes i CROSS JOIN points p ON p.instantane_id=i.id AND p.joueur_id=$j
LEFT JOIN clubs cl ON cl.id=p.club_id LEFT JOIN competitions co ON co.id=p.competition_id
ORDER BY i.date_reference";
                cmd.Parameters.AddWithValue("$j", joueurId);
                using var r = cmd.ExecuteReader();
                while (r.Read())
                    l.Add(new PointForme(r.GetString(0), r.GetInt32(1), r.GetInt32(2), r.GetInt64(3), r.GetString(4), r.GetString(5)));
            }
            catch (SqliteException ex) { Journal.Erreur("Lecture de la courbe de forme", ex); l.Clear(); }
        }
        return l;
    }

    /// <summary>Charge un instantané complet.</summary>
    public InstantaneForme? Charger(string date)
    {
        if (!Existe) return null;
        lock (_verrou)
        {
            using var c = Ouvrir(true);
            using var cmd = c.CreateCommand();
            cmd.CommandText = @"
SELECT p.joueur_id, IFNULL(j.nom,''), IFNULL(j.poste,''), IFNULL(j.pays,''), p.indice, p.percentile, p.valeur_eur,
       IFNULL(p.club_id,0), IFNULL(cl.nom,''), IFNULL(p.competition_id,''), IFNULL(co.nom, IFNULL(p.competition_id,''))
FROM instantanes i JOIN points p ON p.instantane_id=i.id
LEFT JOIN joueurs j ON j.id=p.joueur_id LEFT JOIN clubs cl ON cl.id=p.club_id LEFT JOIN competitions co ON co.id=p.competition_id
WHERE i.date_reference=$d";
            cmd.Parameters.AddWithValue("$d", date);
            var inst = new InstantaneForme { Date = date };
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                var e = new EtatJoueurMonde(r.GetInt64(0), r.GetString(1), r.GetString(2), r.GetString(3), r.GetInt32(4), r.GetInt32(5),
                    r.GetInt64(6), r.GetInt64(7), r.GetString(8), r.GetString(9), r.GetString(10));
                inst.Joueurs[e.Id] = e;
            }
            return inst;
        }
    }

    /// <summary>Les deux derniers instantanés (précédent, courant), ou null s'il en manque.</summary>
    public (InstantaneForme? Precedent, InstantaneForme? Courant) DeuxDerniers()
    {
        var d = Dates();
        if (d.Count < 2) return (null, d.Count == 1 ? Charger(d[0]) : null);
        return (Charger(d[^2]), Charger(d[^1]));
    }
}
