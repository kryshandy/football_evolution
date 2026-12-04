using System.Globalization;
using System.Text.Json;

/// <summary>Stockage des joueurs : versioning, écritures atomiques, sauvegardes et audit.</summary>
public class Depot : IDepot
{
    public const int SchemaVersion = 2;

    private readonly string _chemin;
    private readonly object _verrou = new();
    private readonly List<Joueur> _joueurs;
    private static readonly string AuditChemin = Emplacements.Chemin("audit.jsonl");

    public string ErreurChargement { get; }

    public Depot(string? chemin = null)
    {
        _chemin = chemin ?? Emplacements.Chemin("joueurs.json");
        (_joueurs, ErreurChargement) = Charger();
    }

    private (List<Joueur> liste, string erreur) Charger()
    {
        if (!File.Exists(_chemin)) return (DonneesDeDepart(), "");
        try
        {
            string texte = File.ReadAllText(_chemin);
            try
            {
                var fichier = JsonSerializer.Deserialize<DepotFichier>(texte, Serveur.Json);
                if (fichier?.Joueurs != null)
                {
                    foreach (var j in fichier.Joueurs) Preparer(j);
                    return (fichier.Joueurs, "");
                }
            }
            catch (JsonException)
            {
                // Ancien format : une liste directe de joueurs.
                var anciens = JsonSerializer.Deserialize<List<Joueur>>(texte, Serveur.Json);
                if (anciens != null)
                {
                    foreach (var j in anciens) Preparer(j);
                    return (anciens, "");
                }
            }
        }
        catch (Exception ex)
        {
            string copie = _chemin + ".corrompu-" + DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
            try { File.Copy(_chemin, copie); } catch { }
            Journal.Erreur("Fichier de données illisible : " + _chemin, ex);
            return (new List<Joueur>(), "Fichier de données illisible. Une copie a été conservée sous « " + Path.GetFileName(copie) + " ». Importez une sauvegarde ou ajoutez vos joueurs de nouveau.");
        }
        return (new List<Joueur>(), "Fichier de données vide.");
    }

    private static void Preparer(Joueur j)
    {
        j.TrierCarriere();
        j.Commentaires ??= new List<Commentaire>();
    }

    private void Sauver()
    {
        var fichier = new DepotFichier { SchemaVersion = SchemaVersion, Joueurs = _joueurs };
        Emplacements.EcrireAtomique(_chemin, JsonSerializer.Serialize(fichier, Serveur.Json));
    }

    private void Audit(string action, string detail)
    {
        try
        {
            string ligne = JsonSerializer.Serialize(new { date = DateTime.Now, action, detail }, Serveur.Json);
            lock (_verrou) File.AppendAllText(AuditChemin, ligne + Environment.NewLine);
        }
        catch (Exception ex) { Journal.Erreur("Écriture de l'audit impossible.", ex); }
    }

    public string Exporter()
    {
        lock (_verrou) return JsonSerializer.Serialize(new DepotFichier { SchemaVersion = SchemaVersion, Joueurs = _joueurs }, Serveur.Json);
    }

    public void Remplacer(List<Joueur> joueurs)
    {
        lock (_verrou)
        {
            _joueurs.Clear();
            int id = 1;
            foreach (var j in joueurs)
            {
                j.Id = id++;
                Preparer(j);
                _joueurs.Add(j);
            }
            Sauver();
            Audit("import", _joueurs.Count + " joueurs importés");
        }
    }

    public List<Joueur> Tous() { lock (_verrou) return _joueurs.Select(Cloner).ToList(); }

    private static Joueur Cloner(Joueur j)
    {
        var copie = JsonSerializer.Deserialize<Joueur>(JsonSerializer.Serialize(j, Serveur.Json), Serveur.Json)!;
        return copie;
    }

    public Joueur? Trouver(int id) { lock (_verrou) return _joueurs.FirstOrDefault(x => x.Id == id) is { } j ? Cloner(j) : null; }

    public Joueur? TrouverReel(string? idExterne, string? idApi)
    {
        lock (_verrou) return _joueurs.FirstOrDefault(x => x.Reel &&
            ((!string.IsNullOrEmpty(idApi) && x.IdApi == idApi) ||
             (!string.IsNullOrEmpty(idExterne) && x.IdExterne == idExterne))) is { } j ? Cloner(j) : null;
    }

    public Joueur Ajouter(Joueur j)
    {
        lock (_verrou)
        {
            j.Id = _joueurs.Count == 0 ? 1 : _joueurs.Max(x => x.Id) + 1;
            Preparer(j);
            _joueurs.Add(j);
            Sauver();
            Audit("ajout", j.Id + " : " + j.Nom);
            return Cloner(j);
        }
    }

    /// <summary>
    /// Met à jour une fiche existante à partir d'une source web, sans écraser les notes,
    /// les saisons, le suivi ni les commentaires. Retourne null si aucun joueur ne correspond.
    /// </summary>
    public Joueur? Fusionner(Joueur source, string? origine = null)
    {
        lock (_verrou)
        {
            Joueur? cible = null;
            if (!string.IsNullOrWhiteSpace(source.IdExterne))
                cible = _joueurs.FirstOrDefault(x => x.Reel && x.IdExterne == source.IdExterne);
            if (cible == null && !string.IsNullOrWhiteSpace(source.IdApi))
                cible = _joueurs.FirstOrDefault(x => x.Reel && x.IdApi == source.IdApi);
            if (cible == null)
                cible = _joueurs.FirstOrDefault(x => IdentiteJoueur.MemeNom(x.Nom, source.Nom));

            if (cible == null) return null;

            cible.Commentaires ??= new List<Commentaire>();
            bool modifie = IdentiteJoueur.Fusionner(cible, source);
            bool provenance = IdentiteJoueur.AjouterProvenance(cible, origine ?? source.IdExterne ?? "source web");
            if (!modifie && !provenance) return Cloner(cible);

            Sauver();
            Audit("fusion-web", cible.Id + " : " + cible.Nom);
            if (modifie) Journal.Info("Fiche mise à jour depuis le web : " + cible.Nom);
            return Cloner(cible);
        }
    }

    public Joueur? Restaurer(Joueur j)
    {
        lock (_verrou)
        {
            Preparer(j);
            if (_joueurs.Any(x => x.Id == j.Id)) j.Id = _idSuivant();
            _joueurs.Add(j);
            Sauver();
            Audit("restauration", j.Id + " : " + j.Nom);
            return Cloner(j);
        }
    }

    private int _idSuivant() => _joueurs.Count == 0 ? 1 : _joueurs.Max(x => x.Id) + 1;

    public Joueur? Basculer(int id)
    {
        lock (_verrou)
        {
            var j = _joueurs.FirstOrDefault(x => x.Id == id);
            if (j == null) return null;
            j.Suivi = !j.Suivi;
            Sauver();
            Audit("suivi", j.Id + " : " + j.Suivi);
            return Cloner(j);
        }
    }

    public bool Supprimer(int id)
    {
        lock (_verrou)
        {
            var j = _joueurs.FirstOrDefault(x => x.Id == id);
            bool ok = j != null && _joueurs.Remove(j);
            if (ok) { Sauver(); Audit("suppression", id + " : " + j!.Nom); }
            return ok;
        }
    }

    public Joueur? ImporterSaisons(int id, List<Saison> nouvelles, string idApi)
    {
        lock (_verrou)
        {
            var j = _joueurs.FirstOrDefault(x => x.Id == id);
            if (j == null) return null;
            foreach (var s in nouvelles)
            {
                j.Carriere.RemoveAll(x => x.Periode == s.Periode);
                j.Carriere.Add(s);
            }
            j.IdApi = idApi;
            j.TrierCarriere();
            if (j.Carriere.Count > 0 && j.Carriere[^1].Club != "") j.Club = j.Carriere[^1].Club;
            Sauver();
            Audit("import-saisons", id + " : " + nouvelles.Count + " saisons");
            return Cloner(j);
        }
    }

    public Joueur? AjouterSaison(int id, NouvelleSaison s)
    {
        lock (_verrou)
        {
            var j = _joueurs.FirstOrDefault(x => x.Id == id);
            if (j == null) return null;
            int note = Math.Clamp(s.Note, 0, 100);
            if (note == 0) note = Math.Min(99, 50 + (int)Math.Round(60.0 * (s.Buts + s.PassesDecisives) / Math.Max(s.Matchs, 1)));
            string club = string.IsNullOrWhiteSpace(s.Club) ? j.Club : s.Club.Trim();
            j.Carriere.Add(new Saison
            {
                Periode = s.Periode!.Trim(), Club = club, Matchs = Math.Max(0, s.Matchs),
                Buts = Math.Max(0, s.Buts), PassesDecisives = Math.Max(0, s.PassesDecisives), Note = note
            });
            j.TrierCarriere();
            j.Club = j.Carriere[^1].Club;
            Sauver();
            Audit("saison-ajoutée", id + " : " + s.Periode);
            return Cloner(j);
        }
    }

    public Joueur? SupprimerSaison(int id, int index)
    {
        lock (_verrou)
        {
            var j = _joueurs.FirstOrDefault(x => x.Id == id);
            if (j == null || index < 0 || index >= j.Carriere.Count) return null;
            string periode = j.Carriere[index].Periode;
            j.Carriere.RemoveAt(index);
            Sauver();
            Audit("saison-supprimée", id + " : " + periode);
            return Cloner(j);
        }
    }

    public Joueur? MettreNotes(int id, NotesEntree notes)
    {
        lock (_verrou)
        {
            var j = _joueurs.FirstOrDefault(x => x.Id == id);
            if (j == null) return null;
            j.Vitesse = Math.Clamp(notes.Vitesse, 0, 100);
            j.Technique = Math.Clamp(notes.Technique, 0, 100);
            j.Passes = Math.Clamp(notes.Passes, 0, 100);
            j.Placement = Math.Clamp(notes.Placement, 0, 100);
            Sauver();
            Audit("notes", id + " : " + j.Score);
            return Cloner(j);
        }
    }

    public Joueur? AjouterCommentaire(int id, string texte)
    {
        lock (_verrou)
        {
            var j = _joueurs.FirstOrDefault(x => x.Id == id);
            if (j == null) return null;
            j.Commentaires.Add(new Commentaire { Date = DateTime.Now.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture), Texte = texte });
            Sauver();
            Audit("commentaire", id.ToString(CultureInfo.InvariantCulture));
            return Cloner(j);
        }
    }

    public Joueur? DefinirIdApi(int id, string idApi)
    {
        lock (_verrou)
        {
            var j = _joueurs.FirstOrDefault(x => x.Id == id);
            if (j == null) return null;
            j.IdApi = idApi.Trim();
            Sauver();
            Audit("id-api", id + " : " + j.IdApi);
            return Cloner(j);
        }
    }

    public List<Alerte> Alertes()
    {
        lock (_verrou) return _joueurs.Where(j => j.Suivi).Select(j =>
        {
            if (j.Niveau == "mediocre" && j.Delta < 0)
                return new Alerte("regression", j.Id, j.Nom, "Régression de " + j.Delta + " sur la période récente.");
            if (j.Niveau == "bon" && j.Carriere.Count > 0 && j.Carriere[^1].Note >= Config.SeuilElite)
                return new Alerte("elite", j.Id, j.Nom, "Niveau élite atteint (" + j.Carriere[^1].Note + ").");
            if (j.Carriere.Count < 2)
                return new Alerte("donnees", j.Id, j.Nom, "Pas assez de saisons pour évaluer la progression.");
            return null;
        }).Where(a => a != null).Select(a => a!).ToList();
    }

    private static Saison S(string p, string c, int m, int b, int d, int note) =>
        new() { Periode = p, Club = c, Matchs = m, Buts = b, PassesDecisives = d, Note = note };

    private static List<Joueur> DonneesDeDepart() => new()
    {
        new() { Id = 1, Nom = "Idrissa Kamga", Pays = "Cameroun", Age = 17, Poste = "Attaquant", Club = "Académie Yaoundé FC", Vitesse = 88, Technique = 79, Passes = 70, Placement = 76, Carriere = { S("2024-25", "Académie Yaoundé U15", 22, 14, 3, 70), S("2025-26", "Académie Yaoundé U17", 27, 19, 6, 78) } },
        new() { Id = 2, Nom = "Mateo Quispe", Pays = "Pérou", Age = 16, Poste = "Milieu", Club = "Cantera Lima", Vitesse = 72, Technique = 86, Passes = 90, Placement = 81, Carriere = { S("2024-25", "Cantera Lima U15", 25, 6, 11, 76), S("2025-26", "Cantera Lima U17", 28, 9, 15, 82) } },
        new() { Id = 3, Nom = "Aarav Mehta", Pays = "Inde", Age = 18, Poste = "Défenseur", Club = "Pune Youth", Vitesse = 75, Technique = 68, Passes = 72, Placement = 89, Carriere = { S("2023-24", "Pune Youth U17", 20, 1, 2, 74), S("2024-25", "Pune Youth U19", 24, 2, 3, 75), S("2025-26", "Pune Youth U19", 26, 3, 4, 76) } },
        new() { Id = 4, Nom = "Samuel Boateng", Pays = "Ghana", Age = 15, Poste = "Milieu", Club = "Accra Stars", Vitesse = 80, Technique = 82, Passes = 77, Placement = 70, Carriere = { S("2025-26", "Accra Stars U15", 24, 8, 9, 77) } },
        new() { Id = 5, Nom = "Kenji Aoyama", Pays = "Japon", Age = 19, Poste = "Gardien", Club = "Osaka Next", Vitesse = 64, Technique = 70, Passes = 80, Placement = 91, Carriere = { S("2023-24", "Osaka Next U18", 18, 0, 0, 75), S("2024-25", "Osaka Next U20", 22, 0, 1, 76), S("2025-26", "Osaka Next U20", 25, 0, 1, 76) } },
        new() { Id = 6, Nom = "Lucas Ferreira", Pays = "Brésil", Age = 17, Poste = "Attaquant", Club = "Santos Base", Vitesse = 84, Technique = 90, Passes = 74, Placement = 78, Carriere = { S("2024-25", "Santos Base U15", 23, 17, 5, 74), S("2025-26", "Santos Base U17", 26, 21, 8, 82) } },
        new() { Id = 7, Nom = "Omar Diallo", Pays = "Sénégal", Age = 16, Poste = "Défenseur", Club = "Dakar Académie", Vitesse = 83, Technique = 66, Passes = 69, Placement = 84, Carriere = { S("2025-26", "Dakar Académie U17", 27, 2, 2, 76) } },
        new() { Id = 8, Nom = "Noah Verhoeven", Pays = "Pays-Bas", Age = 18, Poste = "Milieu", Club = "Utrecht Jong", Vitesse = 70, Technique = 84, Passes = 88, Placement = 86, Carriere = { S("2023-24", "Utrecht U17", 21, 4, 8, 76), S("2024-25", "Utrecht U19", 24, 6, 10, 80), S("2025-26", "Utrecht U19", 26, 7, 13, 82) } },
        new() { Id = 9, Nom = "Yusuf Demir", Pays = "Turquie", Age = 17, Poste = "Attaquant", Club = "Istanbul Akademi", Vitesse = 86, Technique = 80, Passes = 72, Placement = 77, Carriere = { S("2024-25", "Istanbul Akademi U16", 24, 12, 4, 71), S("2025-26", "Istanbul Akademi U18", 28, 18, 7, 79) } },
        new() { Id = 10, Nom = "Amara Traoré", Pays = "Mali", Age = 16, Poste = "Milieu", Club = "Bamako Foot", Vitesse = 74, Technique = 83, Passes = 85, Placement = 79, Carriere = { S("2023-24", "Bamako Foot U15", 20, 3, 6, 75), S("2024-25", "Bamako Foot U17", 25, 5, 9, 79), S("2025-26", "Bamako Foot U17", 27, 5, 10, 80) } },
        new() { Id = 11, Nom = "Diego Salazar", Pays = "Colombie", Age = 18, Poste = "Défenseur", Club = "Medellín Joven", Vitesse = 78, Technique = 70, Passes = 72, Placement = 87, Carriere = { S("2023-24", "Medellín Joven U17", 22, 1, 2, 70), S("2024-25", "Medellín Joven U19", 26, 2, 3, 74), S("2025-26", "Medellín Joven U19", 27, 3, 4, 77) } },
        new() { Id = 12, Nom = "Min-jun Park", Pays = "Corée du Sud", Age = 17, Poste = "Gardien", Club = "Seoul Next", Vitesse = 66, Technique = 68, Passes = 78, Placement = 90, Carriere = { S("2023-24", "Seoul Next U16", 16, 0, 0, 70), S("2024-25", "Seoul Next U18", 21, 0, 1, 74), S("2025-26", "Seoul Next U18", 24, 0, 1, 76) } },
    };
}
