using System.Globalization;
using System.Text;
using ScoutLink.Ui;

/// <summary>
/// Règles d'identité et de fusion des joueurs importés depuis le web.
/// La fusion ne touche jamais aux notes manuelles, aux saisons, au suivi ni aux commentaires existants.
/// </summary>
public static class IdentiteJoueur
{
    /// <summary>Normalise un nom : minuscules, sans accents, sans ponctuation, espaces simples.</summary>
    public static string Normaliser(string? nom)
    {
        if (string.IsNullOrWhiteSpace(nom)) return "";
        string decompose = nom.Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(decompose.Length);
        foreach (char c in decompose)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark) continue;
            sb.Append(char.IsLetterOrDigit(c) ? char.ToLowerInvariant(c) : ' ');
        }
        return string.Join(' ', sb.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries));
    }

    /// <summary>Compare deux noms en ignorant accents, casse et ponctuation.</summary>
    public static bool MemeNom(string? a, string? b)
    {
        string x = Normaliser(a), y = Normaliser(b);
        return x.Length > 0 && x == y;
    }

    /// <summary>
    /// Fusionne les informations factuelles d'une source dans une fiche existante.
    /// Les champs absents ou par défaut sont complétés ; les valeurs déjà saisies sont conservées.
    /// </summary>
    public static bool Fusionner(Joueur cible, Joueur source)
    {
        bool change = false;

        if (string.IsNullOrWhiteSpace(cible.Nom) && !string.IsNullOrWhiteSpace(source.Nom))
        { cible.Nom = source.Nom; change = true; }

        if (string.IsNullOrWhiteSpace(cible.IdExterne) && !string.IsNullOrWhiteSpace(source.IdExterne))
        { cible.IdExterne = source.IdExterne; change = true; }

        if (string.IsNullOrWhiteSpace(cible.IdApi) && !string.IsNullOrWhiteSpace(source.IdApi))
        { cible.IdApi = source.IdApi; change = true; }

        if (EstVide(cible.Pays) && !EstVide(source.Pays))
        { cible.Pays = source.Pays; change = true; }

        if (cible.Age <= 0 && source.Age > 0)
        { cible.Age = source.Age; change = true; }

        if (EstInconnu(cible.Poste) && !EstInconnu(source.Poste))
        { cible.Poste = source.Poste; change = true; }

        if (EstSansClub(cible.Club) && !EstSansClub(source.Club))
        { cible.Club = source.Club; change = true; }

        if (string.IsNullOrWhiteSpace(cible.Photo) && !string.IsNullOrWhiteSpace(source.Photo))
        { cible.Photo = source.Photo; change = true; }

        if (source.Reel && !cible.Reel)
        { cible.Reel = true; change = true; }

        // Volontairement ignorés : Vitesse, Technique, Passes, Placement, Carriere,
        // Commentaires, Suivi et Id. Ce sont des données de scout ou des choix utilisateur.
        return change;
    }

    /// <summary>Ajoute un commentaire de provenance unique pour la journée.</summary>
    public static bool AjouterProvenance(Joueur joueur, string origine, string? details = null)
    {
        if (string.IsNullOrWhiteSpace(origine)) return false;
        string aujourdHui = DateTime.Now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        string texte = L.F("Mise à jour depuis {0}", origine) + (string.IsNullOrWhiteSpace(details) ? "" : " (" + details + ")");
        if (joueur.Commentaires.Any(c =>
                c.Date.StartsWith(aujourdHui, StringComparison.Ordinal) &&
                c.Texte.Contains(origine, StringComparison.OrdinalIgnoreCase)))
            return false;

        joueur.Commentaires.Add(new Commentaire
        {
            Date = DateTime.Now.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture),
            Texte = texte
        });
        return true;
    }

    private static bool EstVide(string? valeur) =>
        string.IsNullOrWhiteSpace(valeur) || valeur.Equals("Inconnu", StringComparison.OrdinalIgnoreCase);

    private static bool EstInconnu(string? valeur) =>
        string.IsNullOrWhiteSpace(valeur) || valeur.Equals("Inconnu", StringComparison.OrdinalIgnoreCase);

    private static bool EstSansClub(string? valeur) =>
        string.IsNullOrWhiteSpace(valeur) || valeur.Equals("Sans club", StringComparison.OrdinalIgnoreCase);
}
