using System.Diagnostics;

/// <summary>Jeu de football détecté en cours d'exécution.</summary>
public sealed record JeuDetecte(string Exe, string Nom, int Pid, DateTime Depuis);

/// <summary>
/// Détecte le lancement d'un jeu de football par simple ÉNUMÉRATION des processus (toutes les 10 s, et seulement si l'utilisateur l'a activée).
/// Aucun droit administrateur, aucune ouverture de handle sur le jeu, aucune lecture mémoire :
/// c'est l'énumération standard qu'effectuent tous les lanceurs, compatible avec les anti-triche.
/// </summary>
public sealed class SurveillanceJeux : IDisposable
{
    private readonly Func<IEnumerable<string>> _exesConnus;
    private readonly Func<string, IReadOnlyList<(int Pid, bool AFenetre)>> _lister;
    private readonly System.Threading.Timer _minuteur;
    private readonly object _verrou = new();
    private JeuDetecte? _actuel;

    public event Action<JeuDetecte>? JeuDemarre;
    public event Action<JeuDetecte>? JeuArrete;

    public JeuDetecte? Actuel { get { lock (_verrou) return _actuel; } }

    /// <param name="lister">Injection pour les tests : nom d'exe → processus (pid, fenêtre principale créée ?).</param>
    public SurveillanceJeux(Func<IEnumerable<string>> exesConnus, Func<string, IReadOnlyList<(int, bool)>>? lister = null, bool demarrer = true)
    {
        _exesConnus = exesConnus;
        _lister = lister ?? ListerProcessus;
        _minuteur = new System.Threading.Timer(_ => Verifier(), null, demarrer ? TimeSpan.FromSeconds(2) : Timeout.InfiniteTimeSpan, demarrer ? TimeSpan.FromSeconds(10) : Timeout.InfiniteTimeSpan);
    }

    public static string NomLisible(string exe) => exe.ToUpperInvariant() switch
    {
        "FC26" => "EA SPORTS FC 26",
        "FC25" => "EA SPORTS FC 25",
        "FC24" => "EA SPORTS FC 24",
        "FIFA23" => "FIFA 23",
        "EFOOTBALL" => "eFootball",
        "FM" => "Football Manager",
        "UFL" => "UFL",
        _ => exe
    };

    private static List<(int, bool)> ListerProcessus(string nom)
    {
        var l = new List<(int, bool)>();
        foreach (var p in Process.GetProcessesByName(nom))
        {
            using (p)
            {
                bool fenetre;
                // MainWindowHandle = 0 tant que le jeu n'a pas créé sa fenêtre
                // (ex. FC26 démarré suspendu par l'anti-triche avant d'être relancé).
                try { fenetre = p.MainWindowHandle != IntPtr.Zero; } catch (InvalidOperationException) { continue; }
                l.Add((p.Id, fenetre));
            }
        }
        return l;
    }

    /// <summary>Un tick de surveillance (public pour les tests).</summary>
    public void Verifier()
    {
        try
        {
            JeuDetecte? avant, apres = null;
            lock (_verrou) avant = _actuel;

            if (avant != null && _lister(avant.Exe).Any(x => x.Pid == avant.Pid))
                return; // toujours en cours

            foreach (string exe in _exesConnus())
            {
                var candidat = _lister(exe).FirstOrDefault(x => x.AFenetre);
                if (candidat.Pid > 0)
                {
                    apres = new JeuDetecte(exe, NomLisible(exe), candidat.Pid, DateTime.Now);
                    break;
                }
            }

            lock (_verrou) _actuel = apres;
            if (avant != null) JeuArrete?.Invoke(avant);
            if (apres != null) JeuDemarre?.Invoke(apres);
        }
        catch (Exception ex) { Journal.Erreur("Surveillance des jeux", ex); }
    }

    public void Dispose() => _minuteur.Dispose();
}
