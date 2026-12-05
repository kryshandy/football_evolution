using System.Windows;
using System.Windows.Threading;
using ScoutLink.Ui;

public static class Program
{
    internal const string NomMutex = @"Local\ScoutLink_Instance";

    /// <summary>
    /// Signaux nommés (session courante uniquement) qu'une seconde instance déclenche pour réafficher la fenêtre
    /// ou lancer la visite : aucun message diffusé à toutes les fenêtres du système.
    /// </summary>
    internal static EventWaitHandle? SignalAfficher { get; private set; }
    internal static EventWaitHandle? SignalVisite { get; private set; }

    /// <summary>Arguments de la ligne de commande : --visite (visite guidée), --reduit (démarrage dans la zone de notification).</summary>
    public static IReadOnlyList<string> Arguments { get; private set; } = Array.Empty<string>();

    /// <summary>
    /// Instance unique par dossier de données : l'installation normale utilise le nom fixe (connu de l'installateur) ;
    /// une instance de test ou de développement sur un autre dossier (SCOUTLINK_DONNEES) n'interfère pas avec elle.
    /// </summary>
    internal static string NomMutexPourDonnees()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("SCOUTLINK_DONNEES"))) return NomMutex;
        byte[] h = System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(Emplacements.Dossier.ToUpperInvariant()));
        return NomMutex + "_" + Convert.ToHexString(h, 0, 8);
    }

    public static bool Option(string nom) => Arguments.Any(a => string.Equals(a, nom, StringComparison.OrdinalIgnoreCase));

    [STAThread]
    public static void Main(string[] args)
    {
        Arguments = args;
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            try { Journal.Erreur("Exception fatale" + (e.IsTerminating ? " (arrêt)" : ""), e.ExceptionObject as Exception ?? new InvalidOperationException(e.ExceptionObject?.ToString())); }
            catch (Exception) { /* le journal lui-même est inaccessible : rien de plus à faire */ }
        };
        // Nom fixe (indépendant de la version) : l'installateur peut ainsi fermer proprement
        // n'importe quelle version en cours d'exécution avant une mise à jour.
        using var mutex = new Mutex(false, NomMutexPourDonnees());
        bool premiereInstance;
        try { premiereInstance = mutex.WaitOne(Option("--redemarrage") ? TimeSpan.FromSeconds(15) : TimeSpan.Zero); }
        catch (AbandonedMutexException) { premiereInstance = true; } // l'instance précédente s'est arrêtée brutalement
        string nom = NomMutexPourDonnees();
        if (!premiereInstance)
        {
            // Une instance tourne déjà : on lui demande de se réafficher (ou de lancer la visite).
            if (EventWaitHandle.TryOpenExisting(nom + (Option("--visite") ? "_Visite" : "_Afficher"), out var signal))
                using (signal) signal.Set();
            return;
        }
        SignalAfficher = new EventWaitHandle(false, EventResetMode.AutoReset, nom + "_Afficher");
        SignalVisite = new EventWaitHandle(false, EventResetMode.AutoReset, nom + "_Visite");

        L.Initialiser(Preferences.Lire("langue"));
        Journal.Info("Démarrage de ScoutLink " + Config.Version + " (interface native WPF)");
        System.Windows.Forms.Application.EnableVisualStyles();

        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("/ScoutLink;component/Ui/Theme.xaml", UriKind.Relative) });
        Theme.Appliquer(Preferences.Theme == "clair" ? Theme.Clair : Theme.Stade, app.Resources);

        app.DispatcherUnhandledException += (_, e) =>
        {
            e.Handled = true;
            Journal.Erreur("Exception non gérée (interface)", e.Exception);
            // Le gestionnaire ne doit jamais lever lui-même : sinon l'application se ferme.
            try { Notif.Erreur(L.F("Une erreur inattendue est survenue : {0} (détail dans le journal).", e.Exception.Message)); }
            catch (Exception ex) { Journal.Erreur("Affichage de l'erreur impossible", ex); }
        };
        TaskScheduler.UnobservedTaskException += (_, e) => { Journal.Erreur("Tâche non observée", e.Exception); e.SetObserved(); };

        var depot = new Depot();
        Serveur.DefinirDepot(depot);
        var fenetre = new FenetrePrincipale(depot) { DemarrerReduit = Option("--reduit") };
        if (fenetre.DemarrerReduit) { fenetre.ShowActivated = false; fenetre.WindowState = WindowState.Minimized; }
        fenetre.Show();
        app.Run();
        try { mutex.ReleaseMutex(); } catch (ApplicationException) { /* déjà libéré */ }
        Journal.Info("Arrêt de ScoutLink");
    }
}
