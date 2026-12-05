/// <summary>
/// Vérification périodique des nouvelles données de l'Observatoire pendant que l'application tourne.
/// Simple minuteur en mémoire (aucune tâche planifiée Windows, rien ne survit à la fermeture).
/// Les exécutions ne se chevauchent jamais ; l'import lui-même est déjà protégé contre les doubles lancements.
/// </summary>
public sealed class PlanificateurMonde : IDisposable
{
    public static readonly TimeSpan IntervalleParDefaut = TimeSpan.FromHours(6);

    private readonly Func<bool> _active;
    private readonly Action _verifier;
    private readonly System.Threading.Timer? _minuteur;
    private readonly object _verrou = new();
    private int _enCours;
    private DateTime _prochaine;

    public TimeSpan Intervalle { get; }
    public DateTime? DerniereVerification { get; private set; }

    /// <param name="active">Réglage lu à chaque échéance (désactivé = rien n'est fait).</param>
    /// <param name="verifier">Action exécutée à chaque échéance (sur un thread du pool).</param>
    /// <param name="demarrer">false en tests : seules les échéances appelées à la main s'exécutent.</param>
    public PlanificateurMonde(Func<bool> active, Action verifier, TimeSpan? intervalle = null, bool demarrer = true)
    {
        _active = active;
        _verifier = verifier;
        Intervalle = intervalle is { } i && i > TimeSpan.Zero ? i : IntervalleParDefaut;
        _prochaine = DateTime.Now + Intervalle;
        if (demarrer) _minuteur = new System.Threading.Timer(_ => Echeance(), null, Intervalle, Intervalle);
    }

    /// <summary>Date de la prochaine vérification, ou null si le réglage est désactivé.</summary>
    public DateTime? ProchaineVerification
    {
        get { lock (_verrou) return _active() ? _prochaine : null; }
    }

    /// <summary>Exécute une échéance. Retourne true si la vérification a réellement été lancée.</summary>
    public bool Echeance()
    {
        lock (_verrou) _prochaine = DateTime.Now + Intervalle;
        if (!_active()) return false;
        if (Interlocked.Exchange(ref _enCours, 1) == 1) return false;
        try
        {
            DerniereVerification = DateTime.Now;
            _verifier();
            return true;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // Silencieux : une vérification ratée (hors ligne…) est retentée à l'échéance suivante.
            Journal.Erreur("Vérification périodique de l'Observatoire", ex);
            return false;
        }
        finally { Interlocked.Exchange(ref _enCours, 0); }
    }

    public void Dispose() => _minuteur?.Dispose();
}
