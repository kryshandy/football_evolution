using System.Runtime.CompilerServices;
using Xunit;

// Le routeur possède un dépôt statique : les tests ne doivent pas s'exécuter en parallèle.
[assembly: CollectionBehavior(DisableTestParallelization = true)]

namespace ScoutLink.Tests;

internal static class IsolationDonnees
{
    /// <summary>
    /// Exécuté avant tout test (et avant l'initialisation statique d'Emplacements) :
    /// les tests écrivent dans un dossier temporaire, jamais dans %LOCALAPPDATA%\ScoutLink.
    /// </summary>
    [ModuleInitializer]
    internal static void Initialiser()
    {
        string d = Path.Combine(Path.GetTempPath(), "ScoutLink.Tests", Environment.ProcessId.ToString(System.Globalization.CultureInfo.InvariantCulture));
        Directory.CreateDirectory(d);
        Environment.SetEnvironmentVariable("SCOUTLINK_DONNEES", d);
        Environment.SetEnvironmentVariable("APIFOOTBALL_KEY", null);
    }
}
