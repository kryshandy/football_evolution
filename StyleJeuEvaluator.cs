using ScoutLink.Ui;
/// <summary>
/// Moteur d'évaluation déterministe du style de jeu FIFA/EA FC.
/// Toutes les règles sont transparentes, configurables et sans entraînement ML.
/// </summary>
public static class StyleJeuEvaluator
{
    /// <summary>Pondérations par indicateur (somme = 100). Modifiables via config si nécessaire.</summary>
    private static readonly int[] Poids = { 15, 15, 15, 15, 15, 15, 10 }; // Construction, Pression, Possession, Transition, Finition, Creativite, Discipline

    /// <summary>Seuils pour qualifier un indicateur de "dominant" (>= 70).</summary>
    public const int SeuilDominant = 70;
    public const int SeuilFaible = 40;

    /// <summary>Calcule le score global pondéré à partir des indicateurs bruts.</summary>
    public static int CalculerScoreGlobal(StyleJeu s) =>
        (s.Construction * Poids[0] + s.Pression * Poids[1] + s.Possession * Poids[2] +
         s.Transition * Poids[3] + s.Finition * Poids[4] + s.Creativite * Poids[5] + s.Discipline * Poids[6]) / 100;

    /// <summary>Retourne les forces (indicateurs >= seuil dominant).</summary>
    public static List<string> Forces(StyleJeu s)
    {
        var f = new List<string>();
        if (s.Construction >= SeuilDominant) f.Add("Construction de jeu");
        if (s.Pression >= SeuilDominant) f.Add("Pressing");
        if (s.Possession >= SeuilDominant) f.Add("Possession");
        if (s.Transition >= SeuilDominant) f.Add("Transition rapide");
        if (s.Finition >= SeuilDominant) f.Add("Finition");
        if (s.Creativite >= SeuilDominant) f.Add("Créativité");
        if (s.Discipline >= SeuilDominant) f.Add("Discipline");
        return f;
    }

    /// <summary>Retourne les faiblesses (indicateurs <= seuil faible).</summary>
    public static List<string> Faiblesses(StyleJeu s)
    {
        var f = new List<string>();
        if (s.Construction <= SeuilFaible) f.Add("Construction de jeu");
        if (s.Pression <= SeuilFaible) f.Add("Pressing");
        if (s.Possession <= SeuilFaible) f.Add("Possession");
        if (s.Transition <= SeuilFaible) f.Add("Transition rapide");
        if (s.Finition <= SeuilFaible) f.Add("Finition");
        if (s.Creativite <= SeuilFaible) f.Add("Créativité");
        if (s.Discipline <= SeuilFaible) f.Add("Discipline");
        return f;
    }

    /// <summary>Résumé textuel déterministe.</summary>
    public static string Resume(StyleJeu s)
    {
        var forces = Forces(s);
        var faiblesses = Faiblesses(s);
        if (forces.Count == 0 && faiblesses.Count == 0)
            return L.T("Style équilibré, sans dominante ni faiblesse marquée.");
        var parties = new List<string>();
        if (forces.Count > 0) parties.Add(L.F("Fort sur : {0}", string.Join(", ", forces.Select(x => L.T(x)))));
        if (faiblesses.Count > 0) parties.Add(L.F("À travailler : {0}", string.Join(", ", faiblesses.Select(x => L.T(x)))));
        return string.Join(". ", parties) + ".";
    }

    /// <summary>Profil type prédéfini.</summary>
    public static StyleJeu Profil(string nom)
    {
        return nom.ToLowerInvariant() switch
        {
            "tiki-taka" => new() { Construction = 85, Pression = 75, Possession = 90, Transition = 60, Finition = 65, Creativite = 80, Discipline = 70 },
            "contre-attaque" => new() { Construction = 55, Pression = 60, Possession = 45, Transition = 85, Finition = 75, Creativite = 70, Discipline = 65 },
            "pressing-haut" => new() { Construction = 70, Pression = 90, Possession = 70, Transition = 75, Finition = 60, Creativite = 65, Discipline = 55 },
            "possession-directe" => new() { Construction = 75, Pression = 65, Possession = 80, Transition = 70, Finition = 70, Creativite = 75, Discipline = 60 },
            _ => new() { Construction = 60, Pression = 60, Possession = 60, Transition = 60, Finition = 60, Creativite = 60, Discipline = 60 }
        };
    }

    public static IReadOnlyList<string> NomsProfils { get; } = new[]
    {
        "tiki-taka", "contre-attaque", "pressing-haut", "possession-directe", "equilibre"
    };

    public static object ComparerProfils(StyleJeu s)
    {
        var comparaisons = NomsProfils.Select(nom =>
        {
            var p = Profil(nom);
            int ecart = (Math.Abs(s.Construction - p.Construction) +
                         Math.Abs(s.Pression - p.Pression) +
                         Math.Abs(s.Possession - p.Possession) +
                         Math.Abs(s.Transition - p.Transition) +
                         Math.Abs(s.Finition - p.Finition) +
                         Math.Abs(s.Creativite - p.Creativite) +
                         Math.Abs(s.Discipline - p.Discipline)) / 7;
            int similitude = Math.Max(0, 100 - ecart);
            return new
            {
                profil = nom,
                similitude,
                ecarts = new
                {
                    construction = s.Construction - p.Construction,
                    pression = s.Pression - p.Pression,
                    possession = s.Possession - p.Possession,
                    transition = s.Transition - p.Transition,
                    finition = s.Finition - p.Finition,
                    creativite = s.Creativite - p.Creativite,
                    discipline = s.Discipline - p.Discipline
                }
            };
        }).OrderByDescending(x => x.similitude).ToList();
        return new { plusProche = comparaisons.FirstOrDefault()?.profil, comparaisons };
    }

    public static object Agreger(IEnumerable<EvaluationSession> sessions)
    {
        var liste = sessions.OrderBy(s => s.Date).ToList();
        if (liste.Count == 0) return new { nb = 0 };
        int Moy(Func<StyleJeu, int> sel) => (int)Math.Round(liste.Average(s => sel(s.Indicateurs)));
        var moy = new StyleJeu
        {
            Construction = Moy(x => x.Construction),
            Pression = Moy(x => x.Pression),
            Possession = Moy(x => x.Possession),
            Transition = Moy(x => x.Transition),
            Finition = Moy(x => x.Finition),
            Creativite = Moy(x => x.Creativite),
            Discipline = Moy(x => x.Discipline)
        };
        string Tendance(Func<StyleJeu, int> sel)
        {
            if (liste.Count < 2) return "stable";
            int delta = sel(liste[^1].Indicateurs) - sel(liste[0].Indicateurs);
            return delta >= 5 ? "hausse" : delta <= -5 ? "baisse" : "stable";
        }
        var dernier = liste[^1];
        return new
        {
            nb = liste.Count,
            matchs = liste.Sum(s => Math.Max(1, s.Matchs)),
            dateDebut = liste[0].Date.ToString("yyyy-MM-dd HH:mm", System.Globalization.CultureInfo.InvariantCulture),
            dateFin = dernier.Date.ToString("yyyy-MM-dd HH:mm", System.Globalization.CultureInfo.InvariantCulture),
            indicateurs = new
            {
                moy.Construction, moy.Pression, moy.Possession, moy.Transition, moy.Finition, moy.Creativite, moy.Discipline,
                score = CalculerScoreGlobal(moy),
                resume = Resume(moy)
            },
            tendances = new
            {
                construction = Tendance(x => x.Construction),
                pression = Tendance(x => x.Pression),
                possession = Tendance(x => x.Possession),
                transition = Tendance(x => x.Transition),
                finition = Tendance(x => x.Finition),
                creativite = Tendance(x => x.Creativite),
                discipline = Tendance(x => x.Discipline)
            },
            profil = ComparerProfils(moy)
        };
    }
}