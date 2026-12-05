using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using ScoutLink.Ui;

/// <summary>Résultat du traitement d'un import : instantané d'historique puis évaluation des alertes.</summary>
public sealed record TraitementImport(ResultatInstantane? Instantane, int NouvellesAlertes);

/// <summary>
/// Historique de forme et alertes personnalisées de l'Observatoire.
/// Règles : monde\alertes-regles.json ; alertes déclenchées (lues / non lues) : monde\alertes.json.
/// Après chaque import réussi : instantané daté, puis comparaison des deux derniers instantanés.
/// </summary>
public static class ServiceAlertes
{
    /// <summary>Alertes conservées (les plus anciennes sont oubliées au-delà).</summary>
    public const int AlertesMax = 500;

    private static readonly object _verrou = new();
    private static readonly JsonSerializerOptions _json = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() }
    };

    private static string? _dossier;
    private static HistoriqueForme? _historique;

    private static string Dossier => _dossier ??= Emplacements.SousDossier("monde");
    private static string CheminRegles => Path.Combine(Dossier, "alertes-regles.json");
    private static string CheminAlertes => Path.Combine(Dossier, "alertes.json");

    public static HistoriqueForme Historique => _historique ??= new HistoriqueForme(Path.Combine(Dossier, "historique.db"));

    /// <summary>Notification (titre, message) posée par la fenêtre : bulle Windows si elle est inactive. Null en tests.</summary>
    public static Action<string, string>? Notifier { get; set; }

    /// <summary>Levé quand les alertes ou les règles changent (compteur du menu).</summary>
    public static event Action? Change;

    /// <summary>Vérification périodique en cours d'exécution (null tant qu'elle n'est pas démarrée).</summary>
    public static PlanificateurMonde? Planificateur { get; private set; }

    /// <summary>Redirige le stockage (tests).</summary>
    public static void ConfigurerStockage(string dossier)
    {
        lock (_verrou)
        {
            Directory.CreateDirectory(dossier);
            _dossier = dossier;
            _historique = new HistoriqueForme(Path.Combine(dossier, "historique.db"));
        }
    }

    private static void Signaler()
    {
        try { Change?.Invoke(); }
        catch (Exception ex) when (ex is InvalidOperationException) { Journal.Erreur("Mise à jour du compteur d'alertes", ex); }
    }

    // ------------------------------------------------------------------ règles

    /// <summary>Règles utiles par défaut pour les joueurs suivis (créées au premier usage).</summary>
    public static List<RegleAlerte> ReglesParDefaut()
    {
        string d = DateTime.Now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        return new List<RegleAlerte>
        {
            new() { Type = TypeRegleAlerte.VariationForme, Sens = SensAlerte.LesDeux, Seuil = 10, Cible = CibleAlerte.Suivis, CreeeLe = d },
            new() { Type = TypeRegleAlerte.SeuilForme, Sens = SensAlerte.Hausse, Seuil = 80, Cible = CibleAlerte.Suivis, CreeeLe = d },
            new() { Type = TypeRegleAlerte.VariationValeur, Sens = SensAlerte.LesDeux, Seuil = 20, Cible = CibleAlerte.Suivis, CreeeLe = d },
            new() { Type = TypeRegleAlerte.Transfert, Cible = CibleAlerte.Suivis, CreeeLe = d },
            new() { Type = TypeRegleAlerte.EntreeTop, Seuil = 100, Cible = CibleAlerte.Filtre, Active = false, CreeeLe = d }
        };
    }

    private static bool TenterLire<T>(string chemin, out T? valeur) where T : class
    {
        try
        {
            valeur = JsonSerializer.Deserialize<T>(File.ReadAllText(chemin), _json);
            if (valeur != null) return true;
        }
        catch (Exception ex) when (ex is JsonException or IOException or NotSupportedException or UnauthorizedAccessException)
        {
            Journal.Erreur("Lecture impossible : " + Path.GetFileName(chemin), ex);
        }
        valeur = null;
        return false;
    }

    /// <summary>
    /// Lecture tolérante : fichier principal, sinon copie « .bak » (restaurée), sinon le fichier corrompu est
    /// mis de côté (« .corrompu-aaaaMMjjHHmmss ») et l'appelant repart des valeurs par défaut.
    /// La copie de secours n'est jamais écrasée par des valeurs par défaut.
    /// </summary>
    private static bool LireAvecSecours<T>(string chemin, out T? valeur) where T : class
    {
        string bak = chemin + ".bak";
        bool principalExiste = File.Exists(chemin);
        if (principalExiste && TenterLire(chemin, out valeur)) return true;
        if (File.Exists(bak) && TenterLire(bak, out valeur))
        {
            Journal.Info($"{Path.GetFileName(chemin)} restauré depuis la copie de secours.");
            try { File.Copy(bak, chemin, true); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Journal.Erreur("Restauration de " + Path.GetFileName(chemin), ex); }
            return true;
        }
        if (principalExiste)
        {
            string quarantaine = chemin + ".corrompu-" + DateTime.Now.ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture);
            try
            {
                File.Move(chemin, quarantaine, true);
                Journal.Info($"{Path.GetFileName(chemin)} illisible : mis de côté dans {Path.GetFileName(quarantaine)}.");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Journal.Erreur("Mise de côté de " + Path.GetFileName(chemin), ex); }
        }
        valeur = null;
        return false;
    }

    public static List<RegleAlerte> Regles()
    {
        lock (_verrou)
        {
            if (!LireAvecSecours<List<RegleAlerte>>(CheminRegles, out var l) || l == null)
            {
                var defaut = ReglesParDefaut();
                try { EcrireRegles(defaut); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Journal.Erreur("Écriture des règles d'alerte par défaut impossible", ex); }
                return defaut;
            }
            return l.Where(r => r != null && Enum.IsDefined(r.Type)).Select(r => r.Normaliser()).ToList();
        }
    }

    private static void EcrireRegles(List<RegleAlerte> regles) =>
        Emplacements.EcrireAtomique(CheminRegles, JsonSerializer.Serialize(regles, _json));

    public static void EnregistrerRegles(List<RegleAlerte> regles)
    {
        lock (_verrou) EcrireRegles(regles.Select(r => r.Normaliser()).ToList());
        Signaler();
    }

    public static RegleAlerte AjouterRegle(RegleAlerte r)
    {
        r.Normaliser();
        if (string.IsNullOrEmpty(r.CreeeLe)) r.CreeeLe = DateTime.Now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        lock (_verrou)
        {
            var l = Regles();
            l.RemoveAll(x => x.Id == r.Id);
            l.Add(r);
            EcrireRegles(l);
        }
        Signaler();
        return r;
    }

    public static bool SupprimerRegle(string id)
    {
        bool ok;
        lock (_verrou)
        {
            var l = Regles();
            ok = l.RemoveAll(x => x.Id == id) > 0;
            if (ok) EcrireRegles(l);
        }
        if (ok) Signaler();
        return ok;
    }

    public static void ActiverRegle(string id, bool active)
    {
        lock (_verrou)
        {
            var l = Regles();
            var r = l.FirstOrDefault(x => x.Id == id);
            if (r == null) return;
            r.Active = active;
            EcrireRegles(l);
        }
        Signaler();
    }

    /// <summary>Règles rapides « M'alerter sur ce joueur » (forme ±, seuil 80, valeur ±, transfert).</summary>
    public static int AjouterReglesJoueur(long idMonde, string nom, IEnumerable<TypeRegleAlerte> types)
    {
        int n = 0;
        lock (_verrou)
        {
            var l = Regles();
            foreach (var t in types.Distinct())
            {
                if (l.Any(r => r.Cible == CibleAlerte.Joueur && r.JoueurId == idMonde && r.Type == t)) continue;
                l.Add(new RegleAlerte
                {
                    Type = t, Cible = CibleAlerte.Joueur, JoueurId = idMonde, NomJoueur = nom,
                    Sens = t == TypeRegleAlerte.SeuilForme ? SensAlerte.Hausse : SensAlerte.LesDeux,
                    Seuil = RegleAlerte.SeuilParDefaut(t),
                    CreeeLe = DateTime.Now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
                }.Normaliser());
                n++;
            }
            if (n > 0) EcrireRegles(l);
        }
        if (n > 0) Signaler();
        return n;
    }

    public static bool AUneRegleJoueur(long idMonde) =>
        Regles().Any(r => r.Cible == CibleAlerte.Joueur && r.JoueurId == idMonde);

    // ------------------------------------------------------------------ alertes déclenchées

    public static List<AlerteMonde> Alertes()
    {
        lock (_verrou)
        {
            if (!LireAvecSecours<List<AlerteMonde>>(CheminAlertes, out var l) || l == null) return new();
            return l.Where(a => a != null && a.Id.Length > 0).ToList();
        }
    }

    private static void EcrireAlertes(List<AlerteMonde> l) =>
        Emplacements.EcrireAtomique(CheminAlertes, JsonSerializer.Serialize(l, _json));

    // Identifiants d'alertes déjà vues (même supprimées) : évite qu'une réévaluation des mêmes données les ressuscite.

    /// <summary>Nombre maximal d'identifiants d'alertes déjà vues conservés.</summary>
    public const int VuesMax = 5000;

    private static string CheminVues => Path.Combine(Dossier, "alertes-vues.json");

    private static List<string> LireVues() =>
        LireAvecSecours<List<string>>(CheminVues, out var v) && v != null ? v.Where(s => !string.IsNullOrEmpty(s)).ToList() : new();

    private static void EcrireVues(List<string> vues)
    {
        if (vues.Count > VuesMax) vues.RemoveRange(0, vues.Count - VuesMax);
        try { Emplacements.EcrireAtomique(CheminVues, JsonSerializer.Serialize(vues, _json)); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Journal.Erreur("Écriture des alertes déjà vues impossible", ex); }
    }

    public static int NonLues() => Alertes().Count(a => !a.Lue);

    /// <summary>Ajoute les alertes absentes (dédoublonnées par clé), les plus récentes en premier.</summary>
    public static List<AlerteMonde> AjouterAlertes(IEnumerable<AlerteMonde> nouvelles)
    {
        List<AlerteMonde> ajoutees;
        lock (_verrou)
        {
            var l = Alertes();
            var ids = l.Select(a => a.Id).ToHashSet(StringComparer.Ordinal);
            var vues = LireVues();
            ids.UnionWith(vues);
            ajoutees = nouvelles.Where(a => ids.Add(a.Id)).ToList();
            if (ajoutees.Count == 0) return ajoutees;
            l.InsertRange(0, ajoutees);
            if (l.Count > AlertesMax) l.RemoveRange(AlertesMax, l.Count - AlertesMax);
            EcrireAlertes(l);
            vues.AddRange(ajoutees.Select(a => a.Id));
            EcrireVues(vues);
        }
        Signaler();
        return ajoutees;
    }

    public static void MarquerLue(string id, bool lue = true)
    {
        lock (_verrou)
        {
            var l = Alertes();
            var a = l.FirstOrDefault(x => x.Id == id);
            if (a == null || a.Lue == lue) return;
            a.Lue = lue;
            EcrireAlertes(l);
        }
        Signaler();
    }

    public static int ToutMarquerLu()
    {
        int n;
        lock (_verrou)
        {
            var l = Alertes();
            n = l.Count(a => !a.Lue);
            if (n == 0) return 0;
            foreach (var a in l) a.Lue = true;
            EcrireAlertes(l);
        }
        Signaler();
        return n;
    }

    public static int SupprimerLues()
    {
        int n;
        lock (_verrou)
        {
            var l = Alertes();
            var supprimees = l.Where(a => a.Lue).Select(a => a.Id).ToList();
            n = l.RemoveAll(a => a.Lue);
            if (n == 0) return 0;
            EcrireAlertes(l);
            var vues = LireVues();
            var connues = vues.ToHashSet(StringComparer.Ordinal);
            vues.AddRange(supprimees.Where(connues.Add));
            EcrireVues(vues);
        }
        Signaler();
        return n;
    }

    // ------------------------------------------------------------------ import → instantané → alertes

    /// <summary>Identifiants Transfermarkt des joueurs suivis et liés à l'Observatoire.</summary>
    public static HashSet<long> Suivis(IDepot depot) =>
        depot.Tous()
            .Where(j => j.Suivi && j.IdExterne.StartsWith(ServiceMonde.PrefixeId, StringComparison.Ordinal))
            .Select(j => long.TryParse(j.IdExterne.AsSpan(ServiceMonde.PrefixeId.Length), NumberStyles.Integer, CultureInfo.InvariantCulture, out long v) ? v : 0)
            .Where(v => v > 0).ToHashSet();

    /// <summary>Compare les deux derniers instantanés avec les règles actives et stocke les nouvelles alertes.</summary>
    public static List<AlerteMonde> Evaluer(IDepot depot)
    {
        var (precedent, courant) = Historique.DeuxDerniers();
        if (precedent == null || courant == null) return new();
        var nouvelles = EvaluateurAlertes.Evaluer(Regles(), precedent, courant, Suivis(depot));
        return AjouterAlertes(nouvelles);
    }

    /// <summary>
    /// Après un import réussi (ou au démarrage) : enregistre l'instantané de la base mondiale,
    /// puis, s'il s'agit d'une nouvelle date de référence, évalue les règles et notifie.
    /// Ne lève jamais : un échec de l'historique ne doit pas faire échouer l'import.
    /// </summary>
    public static TraitementImport TraiterImport(BaseMonde b, IDepot depot, bool remplacer = true)
    {
        try
        {
            var r = Historique.Enregistrer(b, remplacer);
            if (r.Joueurs > 0)
                Journal.Info($"Historique de forme : instantané du {r.Date} ({r.Joueurs} joueurs, {r.Duree.TotalMilliseconds:0} ms, {r.Purges} purgé(s)).");
            if (!r.Nouveau) return new TraitementImport(r, 0);
            var nouvelles = Evaluer(depot);
            if (nouvelles.Count > 0)
            {
                string titre = nouvelles.Count == 1 ? L.T("ScoutLink — nouvelle alerte") : L.F("ScoutLink — {0} nouvelles alertes", nouvelles.Count);
                string msg = nouvelles[0].Message + (nouvelles.Count > 1 ? L.F(" (et {0} autre(s))", nouvelles.Count - 1) : "");
                Notifier?.Invoke(titre, msg);
            }
            return new TraitementImport(r, nouvelles.Count);
        }
        catch (Exception ex) when (ex is Microsoft.Data.Sqlite.SqliteException or IOException or UnauthorizedAccessException or ArgumentException or JsonException)
        {
            Journal.Erreur("Historique de forme / alertes après import", ex);
            return new TraitementImport(null, 0);
        }
    }

    /// <summary>
    /// Démarrage de l'application : premier instantané à partir de la base existante si l'historique ne la contient pas,
    /// puis vérification périodique (toutes les 6 h) des nouvelles données tant que l'application tourne.
    /// </summary>
    public static void DemarrerArrierePlan(IDepot depot)
    {
        _ = Task.Run(() =>
        {
            try
            {
                // Si un import tourne déjà, c'est lui qui enregistrera l'instantané à la fin.
                if (!ServiceMonde.EnCours && ServiceMonde.Base.Existe) TraiterImport(ServiceMonde.Base, depot, remplacer: false);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException) { Journal.Erreur("Instantané initial de l'historique de forme", ex); }
        });
        Planificateur?.Dispose();
        Planificateur = new PlanificateurMonde(
            () => Config.MondeVerificationPeriodique && Config.MondeActualisationAutoJours > 0,
            () => { if (!ServiceMonde.EnCours) ServiceMonde.ActualiserSiNecessaire(depot); });
    }

    public static void Arreter()
    {
        Planificateur?.Dispose();
        Planificateur = null;
    }
}
