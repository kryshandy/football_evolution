using System.Text.Json;

/// <summary>Service de stockage des sessions d'évaluation de style de jeu (fichier JSON local).</summary>
public static class StyleJeuService
{
    private static readonly JsonSerializerOptions JsonOpts = new() { WriteIndented = true };
    private static readonly List<EvaluationSession> _sessions = new();
    private static readonly object _verrou = new();
    private static int _nextId = 1;
    private static string _chemin = Emplacements.Chemin("style-jeu.json");
    private static bool _charge;

    /// <summary>Pointe le stockage vers un autre fichier (utilisé par les tests).</summary>
    public static void ConfigurerStockage(string chemin)
    {
        lock (_verrou)
        {
            _chemin = chemin;
            _sessions.Clear();
            _nextId = 1;
            _charge = false;
            Charger();
        }
    }

    private static void Charger()
    {
        if (_charge) return;
        _charge = true;
        try
        {
            if (!File.Exists(_chemin)) return;
            var liste = JsonSerializer.Deserialize<List<EvaluationSession>>(File.ReadAllText(_chemin));
            if (liste == null) return;
            foreach (var s in liste)
            {
                s.Id = _nextId++;
                _sessions.Add(s);
            }
        }
        catch (Exception ex)
        {
            Journal.Erreur("Chargement style de jeu", ex);
        }
    }

    private static void Sauver()
    {
        try { Emplacements.EcrireAtomique(_chemin, JsonSerializer.Serialize(_sessions, JsonOpts)); }
        catch (Exception ex) { Journal.Erreur("Sauvegarde style de jeu", ex); }
    }

    public static List<EvaluationSession> Toutes()
    {
        lock (_verrou)
        {
            Charger();
            return _sessions.OrderByDescending(s => s.Date).ToList();
        }
    }

    public static List<EvaluationSession> PourJoueur(int joueurId)
    {
        lock (_verrou)
        {
            Charger();
            return _sessions.Where(s => s.JoueurId == joueurId).OrderByDescending(s => s.Date).ToList();
        }
    }

    public static EvaluationSession? Trouver(int id)
    {
        lock (_verrou)
        {
            Charger();
            return _sessions.FirstOrDefault(s => s.Id == id);
        }
    }

    public static EvaluationSession Ajouter(NouvelleEvaluation entree, int joueurId, string nomJoueur)
    {
        lock (_verrou)
        {
            Charger();
            var tags = (entree.Tags ?? Array.Empty<string>()).Select(t => t.Trim()).Where(t => t.Length > 0).ToList();
            if (entree.ConfianceOcr is int c)
                tags.Add("ocr-confiance:" + Math.Clamp(c, 0, 100));
            var s = new EvaluationSession
            {
                Id = _nextId++,
                JoueurId = joueurId,
                NomJoueur = nomJoueur,
                Jeu = entree.Jeu!.Trim(),
                Plateforme = entree.Plateforme?.Trim() ?? "",
                Date = DateTime.Now,
                Matchs = Math.Clamp(entree.Matchs, 0, 999),
                Indicateurs = new StyleJeu
                {
                    Construction = Math.Clamp(entree.Construction, 0, 100),
                    Pression = Math.Clamp(entree.Pression, 0, 100),
                    Possession = Math.Clamp(entree.Possession, 0, 100),
                    Transition = Math.Clamp(entree.Transition, 0, 100),
                    Finition = Math.Clamp(entree.Finition, 0, 100),
                    Creativite = Math.Clamp(entree.Creativite, 0, 100),
                    Discipline = Math.Clamp(entree.Discipline, 0, 100)
                },
                Commentaire = entree.Commentaire ?? "",
                Tags = tags
            };
            _sessions.Add(s);
            Sauver();
            Journal.Info("Style de jeu: session " + s.Id + " créée pour " + s.NomJoueur);
            return s;
        }
    }

    public static bool Supprimer(int id)
    {
        lock (_verrou)
        {
            Charger();
            var s = _sessions.FirstOrDefault(x => x.Id == id);
            if (s == null) return false;
            _sessions.Remove(s);
            Sauver();
            return true;
        }
    }

    public static string ExporterJson()
    {
        lock (_verrou)
        {
            Charger();
            return JsonSerializer.Serialize(_sessions, JsonOpts);
        }
    }

    public static bool ImporterJson(string json)
    {
        try
        {
            var liste = JsonSerializer.Deserialize<List<EvaluationSession>>(json);
            if (liste == null) return false;
            lock (_verrou)
            {
                _sessions.Clear();
                _nextId = 1;
                foreach (var s in liste)
                {
                    s.Id = _nextId++;
                    _sessions.Add(s);
                }
                _charge = true;
                Sauver();
            }
            return true;
        }
        catch { return false; }
    }
}
