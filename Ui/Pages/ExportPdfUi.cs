using System.ComponentModel;
using System.Diagnostics;
using ScoutLink.Rapports;

namespace ScoutLink.Ui.Pages;

/// <summary>
/// Parcours d'export PDF commun à toutes les pages : « Enregistrer sous », génération hors du fil de l'interface,
/// puis proposition d'ouvrir le fichier avec l'application PDF par défaut de l'utilisateur.
/// </summary>
internal static class ExportPdfUi
{
    /// <summary>Nom de fichier sûr : « prefixe-nom-aaaa-mm-jj.pdf ».</summary>
    public static string NomFichier(string prefixe, string nom)
    {
        var interdits = Path.GetInvalidFileNameChars();
        string propre = new string(nom.Select(c => interdits.Contains(c) || char.IsControl(c) ? '-' : c).ToArray()).Trim(' ', '.', '-');
        if (propre.Length > 60) propre = propre[..60].TrimEnd(' ', '.', '-');
        return $"{prefixe}{(propre.Length > 0 ? "-" + propre : "")}-{DateTime.Now:yyyy-MM-dd}.pdf";
    }

    /// <summary>Demande l'emplacement, appelle <paramref name="generer"/> (thread d'arrière-plan) puis propose d'ouvrir le PDF.</summary>
    public static async Task Exporter(string titre, string nomFichier, Action<string> generer)
    {
        var d = new Microsoft.Win32.SaveFileDialog
        {
            Title = titre, Filter = L.T("Document PDF|*.pdf"), FileName = nomFichier, DefaultExt = ".pdf", AddExtension = true, OverwritePrompt = true
        };
        if (d.ShowDialog(FenetrePrincipale.Instance) != true) return;
        string chemin = d.FileName;
        Notif.Info(L.T("Création du rapport PDF…"));
        try { await Task.Run(() => generer(chemin)); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Journal.Erreur("Export PDF", ex);
            Notif.Erreur(L.F("Impossible de créer le PDF (fichier ouvert dans un lecteur, dossier protégé, police absente ?) : {0}", ex.Message));
            return;
        }
        if (await Dialogue.Confirmer(L.T("Rapport créé"), L.F("« {0} » a été enregistré. L'ouvrir maintenant ?", Path.GetFileName(chemin)), L.T("Ouvrir")))
            Ouvrir(chemin);
    }

    /// <summary>Ouvre un PDF que l'application vient d'écrire (jamais un autre type de fichier).</summary>
    private static void Ouvrir(string chemin)
    {
        if (!string.Equals(Path.GetExtension(chemin), ".pdf", StringComparison.OrdinalIgnoreCase) || !File.Exists(chemin)) return;
        try { Process.Start(new ProcessStartInfo(chemin) { UseShellExecute = true }); }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
        {
            Journal.Erreur("Ouverture du PDF", ex);
            Notif.Attention(L.T("Aucune application PDF n'est associée : ouvrez le fichier depuis l'Explorateur."));
        }
    }

    public static Task ExporterJoueur(Joueur j) =>
        Exporter(L.T("Enregistrer le rapport du joueur"), NomFichier("rapport", j.Nom),
            chemin => RapportPdf.GenererJoueur(ConstructeurRapports.DepuisJoueur(j, FicheLiee(j)), chemin));

    public static Task ExporterJoueurs(IReadOnlyList<Joueur> joueurs) =>
        Exporter(L.T("Enregistrer le rapport de comparaison"), NomFichier("comparaison", string.Join("-", joueurs.Select(j => j.Nom.Split(' ')[^1]))),
            chemin => RapportPdf.GenererComparaison(joueurs.Select(j => ConstructeurRapports.DepuisJoueur(j, FicheLiee(j))).ToList(), chemin));

    /// <summary>Rapport d'un joueur de l'Observatoire ; s'il est suivi, ses notes, commentaires et notes de jeu y figurent aussi.</summary>
    public static Task ExporterFicheMonde(FicheMonde fiche, Joueur? suivi) =>
        Exporter(L.T("Enregistrer le rapport du joueur"), NomFichier("rapport", fiche.Joueur.Nom),
            chemin => RapportPdf.GenererJoueur(suivi != null ? ConstructeurRapports.DepuisJoueur(suivi, fiche) : ConstructeurRapports.DepuisFicheMonde(fiche), chemin));

    /// <summary>Fiche Observatoire d'un joueur suivi (pour enrichir son rapport), ou null s'il n'est pas lié.</summary>
    public static FicheMonde? FicheLiee(Joueur j)
    {
        if (!j.IdExterne.StartsWith(ServiceMonde.PrefixeId, StringComparison.Ordinal) ||
            !long.TryParse(j.IdExterne.AsSpan(ServiceMonde.PrefixeId.Length), System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out long id)) return null;
        try { return ServiceMonde.Base.Existe ? ServiceMonde.Base.Fiche(id) : null; }
        catch (Exception ex) when (ex is Microsoft.Data.Sqlite.SqliteException or IOException)
        {
            Journal.Erreur("Lecture de la fiche Observatoire pour le rapport", ex);
            return null;
        }
    }
}
