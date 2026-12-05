using System.Globalization;
using ScoutLink.Ui;

/// <summary>Verdict de la comparaison entre la note d'un jeu et l'indice de forme réel.</summary>
public enum VerdictJeu { Indetermine, SousNote, Coherent, SurNote }

/// <summary>Résultat lisible de la comparaison pour une note de jeu.</summary>
public sealed record ComparaisonJeu(
    NoteJeu Note, string JeuLibelle, int EquivalentIndice, int FormeReelle, int Ecart, VerdictJeu Verdict, string Libelle);

/// <summary>
/// Compare la note d'un joueur dans un jeu (EA SPORTS FC, Football Manager) à l'indice de forme réel
/// de l'Observatoire. Les deux échelles ne mesurent pas la même chose : la règle de conversion est
/// volontairement simple, linéaire et affichée à l'utilisateur.
/// </summary>
public static class NoteJeuVsReel
{
    /// <summary>Écart (en points d'indice) à partir duquel la note du jeu est jugée différente du réel.</summary>
    public const int SeuilEcart = 12;

    // EA SPORTS FC : note générale 50 → indice 0, 90 → indice 100 (un 70 vaut donc 50).
    public const int EaMin = 50, EaMax = 90;
    // Football Manager : capacité actuelle 60 → indice 0, 170 → indice 100 (un 115 vaut donc 50).
    public const int FmMin = 60, FmMax = 170;

    /// <summary>Un FM « étoiles » (0,5 à 5) est converti en capacité 1-200 (5 étoiles = 200).</summary>
    public static int EtoilesVersCapacite(double etoiles) =>
        (int)Math.Round(Math.Clamp(etoiles, 0.5, 5) * 40, MidpointRounding.AwayFromZero);

    public static string NomJeu(string? jeu) => jeu == "FM" ? L.T("Football Manager") : L.T("EA SPORTS FC");

    /// <summary>Convertit une note de jeu en équivalent d'indice de forme (0-100).</summary>
    public static int VersIndice(string? jeu, int note)
    {
        (int min, int max) = jeu == "FM" ? (FmMin, FmMax) : (EaMin, EaMax);
        double v = (note - min) * 100.0 / (max - min);
        return (int)Math.Round(Math.Clamp(v, 0, 100), MidpointRounding.AwayFromZero);
    }

    /// <summary>Retranscrit un indice de forme dans l'échelle du jeu (conversion inverse).</summary>
    public static int VersNoteJeu(string? jeu, int indice)
    {
        (int min, int max) = jeu == "FM" ? (FmMin, FmMax) : (EaMin, EaMax);
        return (int)Math.Round(min + Math.Clamp(indice, 0, 100) * (max - min) / 100.0, MidpointRounding.AwayFromZero);
    }

    public static string Regle(string? jeu) => jeu == "FM"
        ? L.F("Football Manager : capacité actuelle {0} = indice 0, {1} = indice 100 (interpolation linéaire). Étoiles : 1 étoile = 40 points de capacité.", FmMin, FmMax)
        : L.F("EA SPORTS FC : note générale {0} = indice 0, {1} = indice 100 (interpolation linéaire).", EaMin, EaMax);

    public static VerdictJeu Verdict(int equivalentIndice, int formeReelle)
    {
        if (formeReelle < 0) return VerdictJeu.Indetermine;
        int ecart = equivalentIndice - formeReelle;
        if (ecart <= -SeuilEcart) return VerdictJeu.SousNote;
        if (ecart >= SeuilEcart) return VerdictJeu.SurNote;
        return VerdictJeu.Coherent;
    }

    public static string LibelleVerdict(VerdictJeu v) => v switch
    {
        VerdictJeu.SousNote => L.T("Sous-noté dans le jeu"),
        VerdictJeu.SurNote => L.T("Sur-noté dans le jeu"),
        VerdictJeu.Coherent => L.T("Cohérent"),
        _ => L.T("Indéterminé")
    };

    public static ComparaisonJeu Comparer(NoteJeu n, int formeReelle)
    {
        int eq = VersIndice(n.Jeu, n.Note);
        var verdict = Verdict(eq, formeReelle);
        int ecart = formeReelle < 0 ? 0 : eq - formeReelle;
        string signe = ecart.ToString("+0;-0;0", CultureInfo.InvariantCulture);
        string detail = verdict switch
        {
            VerdictJeu.Indetermine => L.T("la forme réelle n'est pas connue : suivez le joueur depuis l'Observatoire pour la comparer."),
            VerdictJeu.SousNote => L.F("le jeu le note moins bien que sa forme réelle ne le suggère ({0} pts).", signe),
            VerdictJeu.SurNote => L.F("le jeu le note mieux que sa forme réelle ne le suggère ({0} pts).", signe),
            _ => L.T("la note du jeu est en phase avec sa forme réelle.")
        };
        return new ComparaisonJeu(n, NomJeu(n.Jeu), eq, formeReelle, ecart, verdict, LibelleVerdict(verdict) + " : " + detail);
    }

    /// <summary>Dernière note de chaque jeu (la plus récente par date puis par ordre de saisie).</summary>
    public static List<NoteJeu> DernieresNotes(Joueur j) =>
        j.NotesJeu.Select((n, i) => (n, i))
            .GroupBy(x => x.n.Jeu == "FM" ? "FM" : "EAFC")
            .Select(g => g.OrderBy(x => x.n.Date, StringComparer.Ordinal).ThenBy(x => x.i).Last().n)
            .OrderBy(n => n.Jeu, StringComparer.Ordinal)
            .ToList();

    public static List<ComparaisonJeu> Comparaisons(Joueur j) =>
        DernieresNotes(j).Select(n => Comparer(n, j.Forme)).ToList();

    /// <summary>Comparaison à l'écart le plus fort (valeur absolue) : sert au tri et à la colonne récapitulative.</summary>
    public static ComparaisonJeu? Principale(Joueur j) =>
        Comparaisons(j).OrderByDescending(c => c.Verdict == VerdictJeu.Indetermine ? -1 : Math.Abs(c.Ecart)).FirstOrDefault();
}
