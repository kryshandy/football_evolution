using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows.Forms;

public static class Program
{
    internal const string MessageAfficher = "ScoutLink.AfficherFenetre";

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    internal static extern uint RegisterWindowMessage(string lpString);

    [DllImport("user32.dll")]
    private static extern bool PostMessage(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    private static readonly IntPtr HwndBroadcast = new(0xffff);

    [STAThread]
    public static void Main()
    {
        using var mutex = new Mutex(true, @"Local\ScoutLink_" + Config.Version, out bool premiereInstance);
        if (!premiereInstance)
        {
            uint msg = RegisterWindowMessage(MessageAfficher);
            PostMessage(HwndBroadcast, msg, IntPtr.Zero, IntPtr.Zero);
            return;
        }

        Journal.Info("Démarrage de ScoutLink " + Config.Version);
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        Application.Run(new Fenetre());
        Journal.Info("Arrêt de ScoutLink");
    }
}
