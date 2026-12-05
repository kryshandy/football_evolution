using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Threading;
using ScoutLink.Ui;

public static class Program
{
    internal const string MessageAfficher = "ScoutLink.AfficherFenetre";
    internal const string NomMutex = @"Local\ScoutLink_Instance";

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    internal static extern uint RegisterWindowMessage(string lpString);

    [DllImport("user32.dll")]
    private static extern bool PostMessage(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    private static readonly IntPtr HwndBroadcast = new(0xffff);

    [STAThread]
    public static void Main()
    {
        // Nom fixe (indépendant de la version) : l'installateur peut ainsi fermer proprement
        // n'importe quelle version en cours d'exécution avant une mise à jour.
        using var mutex = new Mutex(true, NomMutex, out bool premiereInstance);
        if (!premiereInstance)
        {
            // Une instance tourne déjà : on lui demande de se réafficher.
            PostMessage(HwndBroadcast, RegisterWindowMessage(MessageAfficher), IntPtr.Zero, IntPtr.Zero);
            return;
        }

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
            try { Notif.Erreur("Une erreur inattendue est survenue : " + e.Exception.Message + " (détail dans le journal)."); }
            catch (Exception ex) { Journal.Erreur("Affichage de l'erreur impossible", ex); }
        };
        TaskScheduler.UnobservedTaskException += (_, e) => { Journal.Erreur("Tâche non observée", e.Exception); e.SetObserved(); };

        var depot = new Depot();
        Serveur.DefinirDepot(depot);
        var fenetre = new FenetrePrincipale(depot);
        fenetre.Show();
        app.Run();
        Journal.Info("Arrêt de ScoutLink");
    }
}
