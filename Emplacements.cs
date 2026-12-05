/// <summary>Chemins des données utilisateur et écritures sûres.</summary>
public static class Emplacements
{
    /// <summary>
    /// %LOCALAPPDATA%\ScoutLink, ou le dossier indiqué par SCOUTLINK_DONNEES
    /// (utilisé par les tests pour ne jamais toucher aux vraies données de l'utilisateur).
    /// </summary>
    public static string Dossier { get; } = DossierRacine();

    private static string DossierRacine()
    {
        string? force = Environment.GetEnvironmentVariable("SCOUTLINK_DONNEES");
        string d = !string.IsNullOrWhiteSpace(force) && Path.IsPathFullyQualified(force)
            ? force
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ScoutLink");
        Directory.CreateDirectory(d);
        return d;
    }

    public static string SousDossier(string nom)
    {
        string chemin = Path.Combine(Dossier, nom);
        Directory.CreateDirectory(chemin);
        return chemin;
    }

    /// <summary>Chemin dans %LOCALAPPDATA%, avec reprise des anciens fichiers du dossier du programme.</summary>
    public static string Chemin(params string[] parties)
    {
        string cible = Path.Combine(new[] { Dossier }.Concat(parties).ToArray());
        Directory.CreateDirectory(Path.GetDirectoryName(cible)!);

        if (!File.Exists(cible))
        {
            string ancien = Path.Combine(new[] { AppContext.BaseDirectory }.Concat(parties).ToArray());
            if (File.Exists(ancien)) File.Copy(ancien, cible);
        }
        return cible;
    }

    /// <summary>
    /// Écrit d'abord dans un fichier temporaire, garde une copie de secours, puis remplace.
    /// <paramref name="sauvegarde"/> = false pour les fichiers sensibles (clés, configuration) : aucune copie n'est
    /// conservée et une ancienne copie éventuelle (qui pourrait contenir une valeur en clair) est supprimée.
    /// </summary>
    public static void EcrireAtomique(string chemin, string contenu, bool sauvegarde = true)
    {
        string temporaire = chemin + ".tmp";
        File.WriteAllText(temporaire, contenu);
        if (sauvegarde && File.Exists(chemin)) File.Copy(chemin, chemin + ".bak", true);
        File.Move(temporaire, chemin, true);
        if (!sauvegarde && File.Exists(chemin + ".bak")) File.Delete(chemin + ".bak");
    }
}
