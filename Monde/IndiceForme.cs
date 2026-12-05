/// <summary>Apparition d'un joueur dans un match (données réelles importées).</summary>
/// <remarks>CoefAdversaire : force de l'adversaire (ClubElo), 1 = neutre ou inconnue.</remarks>
public sealed record Apparition(DateOnly Date, int Minutes, int Buts, int Passes, int Jaunes, int Rouges, double CoefCompetition = 1.0,
    double CoefAdversaire = 1.0);

/// <summary>Valeur marchande à une date.</summary>
public sealed record Valorisation(DateOnly Date, long ValeurEur);

/// <summary>Famille de poste, utilisée pour normaliser la production offensive.</summary>
public enum FamillePoste { Gardien, Defenseur, Milieu, Attaquant, Inconnu }

/// <summary>Détail transparent de l'indice : chaque composante est sur 0-100.</summary>
public sealed record ComposantesForme(
    int Indice,
    int TempsDeJeu,
    int Production,
    int DynamiqueValeur,
    int Discipline,
    int MatchsRecents,
    int MinutesRecentes,
    int ButsRecents,
    int PassesRecentes,
    double VariationValeurPct,
    string Explication);

/// <summary>
/// Indice de forme ScoutLink (0-100) calculé UNIQUEMENT à partir de faits observés :
/// minutes jouées, buts, passes décisives, cartons, niveau de la compétition et évolution
/// de la valeur marchande. Pondération par récence (demi-vie configurable) :
/// un match d'il y a 45 jours compte moitié moins qu'un match d'hier.
/// Ce n'est pas une "note" d'expert : c'est un indicateur reproductible et explicable.
/// </summary>
public static class IndiceForme
{
    public const int FenetreJours = 365;
    public const double DemiVieJours = 45;

    /// <summary>Contributions décisives /90 considérées comme excellentes par famille de poste.</summary>
    public static double ReferenceProduction(FamillePoste f) => f switch
    {
        FamillePoste.Attaquant => 0.85,
        FamillePoste.Milieu => 0.50,
        FamillePoste.Defenseur => 0.22,
        _ => 0.50
    };

    public static FamillePoste Famille(string? poste)
    {
        string p = (poste ?? "").Trim().ToLowerInvariant();
        if (p.Contains("goal") || p.Contains("gardien") || p == "gk") return FamillePoste.Gardien;
        if (p.Contains("defen") || p.Contains("défen") || p.Contains("back")) return FamillePoste.Defenseur;
        if (p.Contains("midfield") || p.Contains("milieu")) return FamillePoste.Milieu;
        if (p.Contains("attack") || p.Contains("attaqu") || p.Contains("forward") || p.Contains("striker") || p.Contains("wing")) return FamillePoste.Attaquant;
        return FamillePoste.Inconnu;
    }

    public static string PosteFr(string? poste) => Famille(poste) switch
    {
        FamillePoste.Gardien => "Gardien",
        FamillePoste.Defenseur => "Défenseur",
        FamillePoste.Milieu => "Milieu",
        FamillePoste.Attaquant => "Attaquant",
        _ => string.IsNullOrWhiteSpace(poste) ? "Inconnu" : poste!
    };

    public static double Poids(DateOnly date, DateOnly reference) =>
        Math.Pow(0.5, Math.Max(0, reference.DayNumber - date.DayNumber) / DemiVieJours);

    public static ComposantesForme Calculer(
        IReadOnlyList<Apparition> apparitions,
        IReadOnlyList<Valorisation> valorisations,
        FamillePoste famille,
        DateOnly reference)
    {
        var fenetre = apparitions
            .Where(a => a.Date <= reference && reference.DayNumber - a.Date.DayNumber <= FenetreJours)
            .ToList();

        // 1. Temps de jeu : minutes pondérées / minutes "attendues" (un match complet par semaine).
        double minutesPond = 0, attendues = 0, prodPond = 0, cartonsPond = 0;
        for (int jour = 0; jour < FenetreJours; jour += 7)
            attendues += 90 * Math.Pow(0.5, jour / DemiVieJours);
        foreach (var a in fenetre)
        {
            double w = Poids(a.Date, reference);
            int min = Math.Clamp(a.Minutes, 0, 130);
            minutesPond += w * min;
            prodPond += w * (a.Buts + a.Passes) * Math.Clamp(a.CoefCompetition, 0.3, 1.2)
                        * Math.Clamp(a.CoefAdversaire, ClubElo.CoefMin, ClubElo.CoefMax);
            cartonsPond += w * (a.Jaunes + 3 * a.Rouges);
        }
        double tempsDeJeu = attendues > 0 ? Math.Min(1, minutesPond / attendues) * 100 : 0;

        // 2. Production décisive par 90 minutes, ajustée au niveau de compétition et au poste.
        //    Lissage bayésien : on ajoute 270 minutes "neutres" pour éviter qu'un but en 10 min = génie.
        double per90 = minutesPond > 0 ? prodPond / ((minutesPond + 270) / 90.0) : 0;
        double production = famille == FamillePoste.Gardien ? 0
            : Math.Min(100, per90 / ReferenceProduction(famille) * 80);

        // 3. Discipline : 100 = aucun carton ; un carton (pondéré) par 90 min = 0.
        double cartons90 = minutesPond > 0 ? cartonsPond / (minutesPond / 90.0) : 0;
        double discipline = minutesPond > 0 ? Math.Clamp(100 - cartons90 * 100, 0, 100) : 50;

        // 4. Dynamique de valeur marchande sur ~12 mois (50 = stable).
        var (dynamique, variationPct) = DynamiqueValeur(valorisations, reference);

        double indice = famille == FamillePoste.Gardien
            ? 0.60 * tempsDeJeu + 0.30 * dynamique + 0.10 * discipline
            : 0.35 * tempsDeJeu + 0.35 * production + 0.20 * dynamique + 0.10 * discipline;

        // Sans aucune minute récente, la forme ne peut pas être bonne, quelle que soit la valeur.
        if (minutesPond <= 0) indice = Math.Min(indice, 25);

        var recents = fenetre.Where(a => reference.DayNumber - a.Date.DayNumber <= 180).ToList();
        string explication = $"Temps de jeu {Arr(tempsDeJeu)}/100 · production {Arr(production)}/100 · " +
                             $"valeur {Arr(dynamique)}/100 ({variationPct:+0;-0;0} %) · discipline {Arr(discipline)}/100";
        // Force des adversaires (ClubElo) : mentionnée seulement si elle a été appliquée.
        var ajustees = fenetre.Where(a => a.CoefAdversaire != 1.0).ToList();
        if (ajustees.Count > 0)
        {
            double niveau = fenetre.Sum(a => Poids(a.Date, reference) * Math.Clamp(a.CoefAdversaire, ClubElo.CoefMin, ClubElo.CoefMax))
                            / Math.Max(1e-9, fenetre.Sum(a => Poids(a.Date, reference)));
            explication += " · adversaires (Elo) ×" + niveau.ToString("0.00", System.Globalization.CultureInfo.GetCultureInfo("fr-FR"));
        }

        return new ComposantesForme(
            Arr(indice), Arr(tempsDeJeu), Arr(production), Arr(dynamique), Arr(discipline),
            recents.Count, recents.Sum(a => a.Minutes), recents.Sum(a => a.Buts), recents.Sum(a => a.Passes),
            Math.Round(variationPct, 1), explication);
    }

    /// <summary>Compare la dernière valeur connue à celle d'il y a ~12 mois (log-ratio borné).</summary>
    public static (double Score, double VariationPct) DynamiqueValeur(IReadOnlyList<Valorisation> valorisations, DateOnly reference)
    {
        var tri = valorisations.Where(v => v.Date <= reference && v.ValeurEur > 0).OrderBy(v => v.Date).ToList();
        if (tri.Count < 2) return (50, 0);
        var derniere = tri[^1];
        var cible = derniere.Date.AddDays(-365);
        var ancienne = tri.LastOrDefault(v => v.Date <= cible) ?? tri[0];
        if (ancienne == derniere || ancienne.ValeurEur <= 0) return (50, 0);
        double ratio = (double)derniere.ValeurEur / ancienne.ValeurEur;
        double score = Math.Clamp(50 + 50 * Math.Log2(ratio) / 2, 0, 100); // ×4 → 100, ÷4 → 0
        return (score, (ratio - 1) * 100);
    }

    /// <summary>
    /// Note de saison 0-100 pour la carrière d'une fiche suivie, dérivée des faits de la saison :
    /// volume de jeu + contributions décisives par 90, normalisées par poste.
    /// </summary>
    public static int NoteSaison(int matchs, int minutes, int buts, int passes, FamillePoste famille)
    {
        if (matchs <= 0 && minutes <= 0) return 0;
        if (minutes <= 0) minutes = matchs * 70;
        double volume = Math.Min(1, minutes / 2700.0);          // ~30 matchs complets
        double per90 = (buts + passes) / ((minutes + 270) / 90.0);
        double prod = famille == FamillePoste.Gardien ? volume : Math.Min(1, per90 / ReferenceProduction(famille));
        double note = 45 + 30 * volume + 24 * prod;
        return Math.Clamp((int)Math.Round(note, MidpointRounding.AwayFromZero), 1, 99);
    }

    /// <summary>Saison sportive européenne : juillet-juin → "2024-25".</summary>
    public static string Saison(DateOnly date)
    {
        int debut = date.Month >= 7 ? date.Year : date.Year - 1;
        return $"{debut}-{(debut + 1) % 100:00}";
    }

    private static int Arr(double v) => (int)Math.Round(Math.Clamp(v, 0, 100), MidpointRounding.AwayFromZero);
}
