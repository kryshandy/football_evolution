using System.Globalization;
using Microsoft.Data.Sqlite;

/// <summary>Ligne de classement mondial.</summary>
public sealed record LigneMonde(
    long Id, string Nom, string Pays, int Age, string Poste, string SousPoste, string Club, string Competition,
    long ValeurEur, string Photo, int Indice, int Percentile, int TempsDeJeu, int Production, int DynamiqueValeur,
    int Discipline, int Matchs, int Minutes, int Buts, int Passes, double VariationValeurPct);

/// <summary>Critères de recherche dans le classement mondial.</summary>
public sealed record FiltreMonde(
    string? Q = null, string? Pays = null, string? Poste = null, string? Competition = null,
    int AgeMin = 0, int AgeMax = 99, string Tri = "forme", int Page = 1, int Taille = 50, int MinutesMin = 0);

/// <summary>
/// Base SQLite locale des joueurs professionnels réels (%LOCALAPPDATA%\ScoutLink\monde\monde.db).
/// Elle est reconstruite entièrement dans un fichier temporaire à chaque import, puis échangée :
/// une lecture ne voit jamais un import à moitié terminé.
/// </summary>
public sealed class BaseMonde
{
    public string Chemin { get; }

    public BaseMonde(string? chemin = null)
    {
        Chemin = chemin ?? Path.Combine(Emplacements.SousDossier("monde"), "monde.db");
    }

    public bool Existe => File.Exists(Chemin);

    /// <summary>Pooling désactivé : sinon le fichier reste verrouillé et l'échange atomique échoue.</summary>
    public static SqliteConnection Ouvrir(string chemin, bool lectureSeule)
    {
        var cs = new SqliteConnectionStringBuilder
        {
            DataSource = chemin,
            Mode = lectureSeule ? SqliteOpenMode.ReadOnly : SqliteOpenMode.ReadWriteCreate,
            Pooling = false
        }.ToString();
        var c = new SqliteConnection(cs);
        c.Open();
        return c;
    }

    public const string Schema = @"
CREATE TABLE meta(cle TEXT PRIMARY KEY, valeur TEXT);
CREATE TABLE competitions(id TEXT PRIMARY KEY, nom TEXT, pays TEXT, type TEXT, majeure INTEGER, coef REAL);
CREATE TABLE clubs(id INTEGER PRIMARY KEY, nom TEXT, competition_id TEXT);
CREATE TABLE joueurs(
  id INTEGER PRIMARY KEY, nom TEXT NOT NULL, nom_norm TEXT, pays TEXT, pays_naissance TEXT, naissance TEXT,
  poste TEXT, sous_poste TEXT, pied TEXT, taille_cm INTEGER, club_id INTEGER, club TEXT, competition_id TEXT,
  valeur_eur INTEGER, valeur_max_eur INTEGER, photo TEXT, url TEXT, derniere_saison INTEGER, contrat_fin TEXT,
  selections INTEGER, buts_selection INTEGER);
CREATE TABLE valorisations(joueur_id INTEGER, date TEXT, valeur_eur INTEGER);
CREATE TABLE apparitions(joueur_id INTEGER, date TEXT, competition_id TEXT, club_id INTEGER,
  minutes INTEGER, buts INTEGER, passes INTEGER, jaunes INTEGER, rouges INTEGER);
CREATE TABLE saisons(joueur_id INTEGER, saison TEXT, matchs INTEGER, minutes INTEGER, buts INTEGER,
  passes INTEGER, jaunes INTEGER, rouges INTEGER, PRIMARY KEY(joueur_id, saison));
CREATE TABLE forme(joueur_id INTEGER PRIMARY KEY, indice INTEGER, percentile INTEGER, temps_jeu INTEGER,
  production INTEGER, dyn_valeur INTEGER, discipline INTEGER, matchs INTEGER, minutes INTEGER, buts INTEGER,
  passes INTEGER, variation_valeur REAL, explication TEXT);";

    public const string Index = @"
CREATE INDEX ix_val_joueur ON valorisations(joueur_id, date);
CREATE INDEX ix_app_joueur ON apparitions(joueur_id, date);
CREATE INDEX ix_joueurs_pays ON joueurs(pays);
CREATE INDEX ix_joueurs_comp ON joueurs(competition_id);
CREATE INDEX ix_joueurs_norm ON joueurs(nom_norm);
CREATE INDEX ix_forme_indice ON forme(indice DESC);";

    public Dictionary<string, string> Meta()
    {
        var d = new Dictionary<string, string>();
        if (!Existe) return d;
        try
        {
            using var c = Ouvrir(Chemin, true);
            using var cmd = c.CreateCommand();
            cmd.CommandText = "SELECT cle, valeur FROM meta";
            using var r = cmd.ExecuteReader();
            while (r.Read()) d[r.GetString(0)] = r.IsDBNull(1) ? "" : r.GetString(1);
        }
        catch (SqliteException ex)
        {
            // Base vide, d'un ancien schéma ou en cours de remplacement : l'interface reste utilisable.
            Journal.Erreur("Lecture des métadonnées de l'Observatoire", ex);
            d.Clear();
        }
        return d;
    }

    public long Compter(string table)
    {
        if (!Existe) return 0;
        if (table is not ("joueurs" or "apparitions" or "valorisations" or "clubs" or "competitions" or "forme")) throw new ArgumentException("Table inconnue.", nameof(table));
        using var c = Ouvrir(Chemin, true);
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT COUNT(*) FROM " + table;
        return (long)(cmd.ExecuteScalar() ?? 0L);
    }

    private static int AgeDepuis(string? naissance, DateOnly reference)
    {
        if (!DateOnly.TryParse((naissance ?? "").Split(' ')[0], CultureInfo.InvariantCulture, out var n)) return 0;
        int age = reference.Year - n.Year;
        if (reference < n.AddYears(age)) age--;
        return Math.Max(0, age);
    }

    public DateOnly DateReference()
    {
        var m = Meta();
        return m.TryGetValue("date_reference", out var s) && DateOnly.TryParse(s, CultureInfo.InvariantCulture, out var d)
            ? d : DateOnly.FromDateTime(DateTime.Today);
    }

    /// <summary>Classement paginé. Tous les filtres sont paramétrés (aucune concaténation de saisie).</summary>
    public (List<LigneMonde> Lignes, int Total) Classement(FiltreMonde f)
    {
        if (!Existe) return (new(), 0);
        var reference = DateReference();
        using var c = Ouvrir(Chemin, true);
        using var cmd = c.CreateCommand();
        var where = new List<string> { "1=1" };

        if (!string.IsNullOrWhiteSpace(f.Q))
        {
            where.Add("j.nom_norm LIKE $q");
            cmd.Parameters.AddWithValue("$q", "%" + IdentiteJoueur.Normaliser(f.Q) + "%");
        }
        if (!string.IsNullOrWhiteSpace(f.Pays)) { where.Add("j.pays = $pays"); cmd.Parameters.AddWithValue("$pays", f.Pays); }
        if (!string.IsNullOrWhiteSpace(f.Competition)) { where.Add("j.competition_id = $comp"); cmd.Parameters.AddWithValue("$comp", f.Competition); }
        if (!string.IsNullOrWhiteSpace(f.Poste)) { where.Add("j.poste = $poste"); cmd.Parameters.AddWithValue("$poste", f.Poste); }
        if (f.MinutesMin > 0) { where.Add("IFNULL(fo.minutes,0) >= $minmin"); cmd.Parameters.AddWithValue("$minmin", f.MinutesMin); }
        // Âge : converti en bornes de date de naissance pour rester indexable.
        if (f.AgeMax < 99)
        {
            where.Add("j.naissance >= $nmin");
            cmd.Parameters.AddWithValue("$nmin", reference.AddYears(-(f.AgeMax + 1)).AddDays(1).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        }
        if (f.AgeMin > 0)
        {
            where.Add("j.naissance <= $nmax");
            cmd.Parameters.AddWithValue("$nmax", reference.AddYears(-f.AgeMin).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        }
        // Les joueurs retraités ou disparus des effectifs n'ont plus de saison récente.
        where.Add("IFNULL(j.derniere_saison, 0) >= $saisonMin");
        cmd.Parameters.AddWithValue("$saisonMin", reference.Year - 2);

        string ordre = f.Tri switch
        {
            "valeur" => "IFNULL(j.valeur_eur,0) DESC",
            "hausse" => "IFNULL(fo.variation_valeur,0) DESC, IFNULL(j.valeur_eur,0) DESC",
            "buts" => "IFNULL(fo.buts,0) DESC, IFNULL(fo.minutes,0) ASC",
            "decisif" => "(IFNULL(fo.buts,0)+IFNULL(fo.passes,0)) DESC",
            "jeunes" => "j.naissance DESC",
            "nom" => "j.nom COLLATE NOCASE ASC",
            _ => "IFNULL(fo.indice,0) DESC, IFNULL(j.valeur_eur,0) DESC"
        };
        string clause = string.Join(" AND ", where);
        int taille = Math.Clamp(f.Taille, 1, 200);
        int page = Math.Max(1, f.Page);

        cmd.CommandText = $@"SELECT COUNT(*) FROM joueurs j LEFT JOIN forme fo ON fo.joueur_id=j.id WHERE {clause};";
        int total = Convert.ToInt32(cmd.ExecuteScalar() ?? 0, CultureInfo.InvariantCulture);

        cmd.CommandText = $@"
SELECT j.id, j.nom, IFNULL(j.pays,''), IFNULL(j.naissance,''), IFNULL(j.poste,''), IFNULL(j.sous_poste,''),
       IFNULL(j.club,''), IFNULL(co.nom, IFNULL(j.competition_id,'')), IFNULL(j.valeur_eur,0), IFNULL(j.photo,''),
       IFNULL(fo.indice,0), IFNULL(fo.percentile,0), IFNULL(fo.temps_jeu,0), IFNULL(fo.production,0),
       IFNULL(fo.dyn_valeur,50), IFNULL(fo.discipline,50), IFNULL(fo.matchs,0), IFNULL(fo.minutes,0),
       IFNULL(fo.buts,0), IFNULL(fo.passes,0), IFNULL(fo.variation_valeur,0)
FROM joueurs j LEFT JOIN forme fo ON fo.joueur_id=j.id LEFT JOIN competitions co ON co.id=j.competition_id
WHERE {clause} ORDER BY {ordre} LIMIT $lim OFFSET $off;";
        cmd.Parameters.AddWithValue("$lim", taille);
        cmd.Parameters.AddWithValue("$off", (page - 1) * taille);

        var lignes = new List<LigneMonde>();
        using var r = cmd.ExecuteReader();
        while (r.Read()) lignes.Add(LireLigne(r, reference));
        return (lignes, total);
    }

    private static LigneMonde LireLigne(SqliteDataReader r, DateOnly reference) => new(
        r.GetInt64(0), r.GetString(1), r.GetString(2), AgeDepuis(r.GetString(3), reference),
        IndiceForme.PosteFr(r.GetString(4)), r.GetString(5), r.GetString(6), r.GetString(7), r.GetInt64(8), r.GetString(9),
        r.GetInt32(10), r.GetInt32(11), r.GetInt32(12), r.GetInt32(13), r.GetInt32(14), r.GetInt32(15),
        r.GetInt32(16), r.GetInt32(17), r.GetInt32(18), r.GetInt32(19), r.GetDouble(20));

    public object Filtres()
    {
        if (!Existe) return new { pays = Array.Empty<string>(), competitions = Array.Empty<object>(), postes = Array.Empty<string>() };
        using var c = Ouvrir(Chemin, true);
        var pays = new List<string>();
        using (var cmd = c.CreateCommand())
        {
            cmd.CommandText = "SELECT pays, COUNT(*) n FROM joueurs WHERE IFNULL(pays,'')<>'' GROUP BY pays ORDER BY pays";
            using var r = cmd.ExecuteReader();
            while (r.Read()) pays.Add(r.GetString(0));
        }
        var comps = new List<object>();
        using (var cmd = c.CreateCommand())
        {
            cmd.CommandText = @"SELECT co.id, IFNULL(co.nom,co.id), IFNULL(co.pays,''), COUNT(j.id) n FROM competitions co
JOIN joueurs j ON j.competition_id=co.id GROUP BY co.id ORDER BY co.majeure DESC, n DESC";
            using var r = cmd.ExecuteReader();
            while (r.Read()) comps.Add(new { id = r.GetString(0), nom = r.GetString(1), pays = r.GetString(2), joueurs = r.GetInt64(3) });
        }
        var postes = new List<string>();
        using (var cmd = c.CreateCommand())
        {
            cmd.CommandText = "SELECT DISTINCT poste FROM joueurs WHERE IFNULL(poste,'')<>'' ORDER BY poste";
            using var r = cmd.ExecuteReader();
            while (r.Read()) postes.Add(r.GetString(0));
        }
        return new { pays, competitions = comps, postes = postes.Select(p => new { id = p, nom = IndiceForme.PosteFr(p) }) };
    }

    /// <summary>Fiche complète d'un joueur réel.</summary>
    public FicheMonde? Fiche(long id)
    {
        if (!Existe) return null;
        var reference = DateReference();
        using var c = Ouvrir(Chemin, true);
        LigneMonde? ligne;
        string naissance = "", pied = "", url = "", contrat = "", paysNaissance = "";
        int taille = 0; long valeurMax = 0;
        using (var cmd = c.CreateCommand())
        {
            cmd.CommandText = @"
SELECT j.id, j.nom, IFNULL(j.pays,''), IFNULL(j.naissance,''), IFNULL(j.poste,''), IFNULL(j.sous_poste,''),
       IFNULL(j.club,''), IFNULL(co.nom, IFNULL(j.competition_id,'')), IFNULL(j.valeur_eur,0), IFNULL(j.photo,''),
       IFNULL(fo.indice,0), IFNULL(fo.percentile,0), IFNULL(fo.temps_jeu,0), IFNULL(fo.production,0),
       IFNULL(fo.dyn_valeur,50), IFNULL(fo.discipline,50), IFNULL(fo.matchs,0), IFNULL(fo.minutes,0),
       IFNULL(fo.buts,0), IFNULL(fo.passes,0), IFNULL(fo.variation_valeur,0),
       IFNULL(j.pied,''), IFNULL(j.taille_cm,0), IFNULL(j.url,''), IFNULL(j.contrat_fin,''), IFNULL(j.valeur_max_eur,0),
       IFNULL(j.pays_naissance,''), IFNULL(fo.explication,''), IFNULL(j.selections,0), IFNULL(j.buts_selection,0)
FROM joueurs j LEFT JOIN forme fo ON fo.joueur_id=j.id LEFT JOIN competitions co ON co.id=j.competition_id
WHERE j.id=$id";
            cmd.Parameters.AddWithValue("$id", id);
            using var r = cmd.ExecuteReader();
            if (!r.Read()) return null;
            ligne = LireLigne(r, reference);
            naissance = r.GetString(3);
            pied = r.GetString(21); taille = r.GetInt32(22); url = r.GetString(23); contrat = r.GetString(24);
            valeurMax = r.GetInt64(25); paysNaissance = r.GetString(26);
            var expl = r.GetString(27);
            int selections = r.GetInt32(28), butsSelection = r.GetInt32(29);
            naissance = naissance.Split(' ')[0];
            var saisons = Saisons(c, id);
            var vals = Valorisations(c, id);
            var apps = DernieresApparitions(c, id, 15);
            return new FicheMonde(ligne, naissance, pied, taille, url, contrat.Split(' ')[0], valeurMax, paysNaissance,
                expl, saisons, vals, apps, reference.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), selections, butsSelection);
        }
    }

    public List<SaisonMonde> Saisons(long id)
    {
        if (!Existe) return new();
        using var c = Ouvrir(Chemin, true);
        return Saisons(c, id);
    }

    private static List<SaisonMonde> Saisons(SqliteConnection c, long id)
    {
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT saison, matchs, minutes, buts, passes, jaunes, rouges FROM saisons WHERE joueur_id=$id ORDER BY saison";
        cmd.Parameters.AddWithValue("$id", id);
        using var r = cmd.ExecuteReader();
        var l = new List<SaisonMonde>();
        while (r.Read()) l.Add(new SaisonMonde(r.GetString(0), r.GetInt32(1), r.GetInt32(2), r.GetInt32(3), r.GetInt32(4), r.GetInt32(5), r.GetInt32(6)));
        return l;
    }

    private static List<object> Valorisations(SqliteConnection c, long id)
    {
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT date, valeur_eur FROM valorisations WHERE joueur_id=$id ORDER BY date";
        cmd.Parameters.AddWithValue("$id", id);
        using var r = cmd.ExecuteReader();
        var l = new List<object>();
        while (r.Read()) l.Add(new { date = r.GetString(0).Split(' ')[0], valeur = r.GetInt64(1) });
        return l;
    }

    private static List<object> DernieresApparitions(SqliteConnection c, long id, int n)
    {
        using var cmd = c.CreateCommand();
        cmd.CommandText = @"SELECT a.date, IFNULL(co.nom, a.competition_id), a.minutes, a.buts, a.passes, a.jaunes, a.rouges
FROM apparitions a LEFT JOIN competitions co ON co.id=a.competition_id WHERE a.joueur_id=$id ORDER BY a.date DESC LIMIT $n";
        cmd.Parameters.AddWithValue("$id", id);
        cmd.Parameters.AddWithValue("$n", n);
        using var r = cmd.ExecuteReader();
        var l = new List<object>();
        while (r.Read()) l.Add(new { date = r.GetString(0), competition = r.IsDBNull(1) ? "" : r.GetString(1), minutes = r.GetInt32(2), buts = r.GetInt32(3), passes = r.GetInt32(4), jaunes = r.GetInt32(5), rouges = r.GetInt32(6) });
        return l;
    }

    /// <summary>Tableau de bord : plusieurs palmarès en une seule lecture.</summary>
    public object Tableau()
    {
        List<LigneMonde> Top(FiltreMonde f) => Classement(f).Lignes;
        return new
        {
            forme = Top(new FiltreMonde(Tri: "forme", Taille: 10, MinutesMin: 600)),
            jeunes = Top(new FiltreMonde(Tri: "forme", AgeMax: 21, Taille: 10, MinutesMin: 450)),
            hausses = Top(new FiltreMonde(Tri: "hausse", Taille: 10, MinutesMin: 300)),
            decisifs = Top(new FiltreMonde(Tri: "decisif", Taille: 10)),
            valeurs = Top(new FiltreMonde(Tri: "valeur", Taille: 10))
        };
    }
}

public sealed record SaisonMonde(string Saison, int Matchs, int Minutes, int Buts, int Passes, int Jaunes, int Rouges);

public sealed record FicheMonde(
    LigneMonde Joueur, string Naissance, string Pied, int TailleCm, string Url, string ContratFin, long ValeurMaxEur,
    string PaysNaissance, string Explication, List<SaisonMonde> Saisons, List<object> Valorisations,
    List<object> Apparitions, string DateReference, int Selections, int ButsSelection);
