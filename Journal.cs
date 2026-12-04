using System.Globalization;
using System.Text;

/// <summary>Journal des événements dans %LOCALAPPDATA%\ScoutLink\logs.</summary>
public static class Journal
{
    private static readonly object Verrou = new();
    private static readonly string Chemin = Emplacements.Chemin("logs", "scoutlink.log");

    public static void Info(string message) => Ecrire("INFO", message, null);
    public static void Erreur(string message, Exception? ex = null) => Ecrire("ERREUR", message, ex);

    private static void Ecrire(string niveau, string message, Exception? ex)
    {
        lock (Verrou)
        {
            try
            {
                var ligne = new StringBuilder()
                    .Append(DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture))
                    .Append(" [").Append(niveau).Append("] ").AppendLine(message);
                if (ex != null) ligne.AppendLine(ex.ToString());
                File.AppendAllText(Chemin, ligne.ToString());
            }
            catch { /* la journalisation ne doit jamais faire planter l'application */ }
        }
    }
}
