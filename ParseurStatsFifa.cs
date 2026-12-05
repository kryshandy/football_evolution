using ScoutLink.Ui;
﻿using System.Globalization;

/// <summary>Analyse d'un écran de statistiques FIFA/EA FC produite par OCR.</summary>
public sealed record AnalyseStyleJeuOcr(
    bool Ok,
    StyleJeu Indicateurs,
    IReadOnlyDictionary<string, double> Stats,
    int Confiance,
    IReadOnlyList<string> Avertissements,
    string TexteBrut,
    string Cote)
{
    /// <summary>Incohérences détectées entre les statistiques (à vérifier avant d'enregistrer).</summary>
    public IReadOnlyList<string> Incoherences { get; init; } = Array.Empty<string>();

    /// <summary>Corrections automatiques appliquées (confusions OCR, valeur déduite…).</summary>
    public IReadOnlyList<string> Corrections { get; init; } = Array.Empty<string>();

    /// <summary>Valeurs lues pour les deux équipes (base de la correction manuelle).</summary>
    public IReadOnlyDictionary<string, ValeursStat> Valeurs { get; init; } = new Dictionary<string, ValeursStat>();

    /// <summary>Variante d'image retenue pour l'OCR (brute, contraste, binaire…), si connue.</summary>
    public string? Variante { get; init; }
}

/// <summary>
/// Transforme un texte OCR d'écran de statistiques en indicateurs de style de jeu.
/// Le parseur est déterministe et ne dépend d'aucun modèle : il lit des libellés
/// français/anglais et des nombres positionnés à gauche et à droite de l'écran,
/// corrige les confusions OCR des zones numériques et contrôle la cohérence des valeurs
/// (voir <see cref="CoherenceStats"/>).
/// </summary>
public static class ParseurStatsFifa
{
    private sealed record Nombre(double Valeur, float X, float Y, string Brut, bool Corrige);

    private static readonly (string Cle, string Alias)[] AliasBruts =
    {
        ("possession", "possession de balle"),
        ("possession", "possession du ballon"),
        ("possession", "possession"),
        ("duelsGagnes", "duels gagnes"),
        ("duels", "duels"),
        ("precisionPasses", "precision des passes"),
        ("precisionPasses", "precision passes"),
        ("precisionPasses", "pass accuracy"),
        ("passesReussies", "passes reussies"),
        ("passes", "passes"),
        ("precisionTirs", "precision des tirs"),
        ("precisionTirs", "shot accuracy"),
        ("tirsCadres", "tirs cadres"),
        ("tirsCadres", "shots on target"),
        ("tirs", "tirs"),
        ("tirs", "shots"),
        ("tacles", "tacles"),
        ("tacles", "tackles"),
        ("interceptions", "interceptions"),
        ("fautes", "fautes"),
        ("fautes", "fouls"),
        ("cartons", "cartons"),
        ("cartons", "cards"),
        ("corners", "corners"),
        ("horsJeu", "hors jeu"),
        ("horsJeu", "offsides"),
        ("arrets", "arrets"),
        ("arrets", "saves"),
        ("xg", "buts attendus"),
        ("xg", "expected goals"),
        ("xg", "xg"),
        ("buts", "buts"),
        ("buts", "goals"),
        ("dribbles", "dribbles reussis"),
        ("dribbles", "dribbles"),
        ("distance", "distance parcourue"),
        ("distance", "distance")
    };

    private static readonly (string Cle, string Alias)[] AliasTries = AliasBruts
        .Select(a => (a.Cle, Alias: IdentiteJoueur.Normaliser(a.Alias)))
        .OrderByDescending(a => a.Alias.Count(c => c == ' '))
        .ThenByDescending(a => a.Alias.Length)
        .ToArray();

    /// <summary>Analyse un résultat OCR. <paramref name="cote"/> vaut « gauche » ou « droite ».</summary>
    public static AnalyseStyleJeuOcr Analyser(ResultatOcr ocr, string? cote = "droite")
    {
        ArgumentNullException.ThrowIfNull(ocr);

        var nombres = new List<Nombre>();
        foreach (var ligne in ocr.Lignes)
        {
            // Les mots d'un libellé reconnu ne sont jamais « corrigés » en nombres.
            foreach (var mot in ligne.Mots)
            {
                if (!CoherenceStats.EssayerLireNombre(mot.Texte, out double valeur, out bool corrige)) continue;
                if (corrige && CleDeLigne(mot.Texte) != null) continue;
                nombres.Add(new Nombre(valeur, mot.CentreX, mot.CentreY, (mot.Texte ?? "").Trim(), corrige));
            }
        }

        var lectures = new Dictionary<string, ValeursStat>(StringComparer.Ordinal);
        var nombresUtilises = new HashSet<Nombre>();
        var corrections = new List<string>();

        foreach (var ligne in ocr.Lignes.OrderBy(l => l.CentreY))
        {
            string? cle = CleDeLigne(ligne.Texte);
            if (cle == null || lectures.ContainsKey(cle)) continue;

            float tolerance = Math.Max(18f, ligne.Hauteur * 0.9f);
            var proches = nombres
                .Where(n => !nombresUtilises.Contains(n) && Math.Abs(n.Y - ligne.CentreY) <= tolerance)
                .ToList();

            if (proches.Count == 0)
            {
                proches = nombres
                    .Where(n => !nombresUtilises.Contains(n) && Math.Abs(n.Y - ligne.CentreY) <= 55f)
                    .ToList();
            }
            if (proches.Count == 0) continue;

            float milieu = ocr.Largeur / 2f;
            var gaucheDispo = proches.Where(n => n.X < milieu).ToList();
            var droiteDispo = proches.Where(n => n.X >= milieu).ToList();

            Nombre? choixGauche = PlusProche(gaucheDispo, milieu * 0.35f);
            Nombre? choixDroite = PlusProche(droiteDispo, milieu * 1.65f);

            // Écran à une seule colonne : on réutilise la valeur disponible pour le côté demandé.
            if (choixGauche == null && choixDroite == null) continue;
            if (choixGauche == null && proches.Count == 1) choixGauche = proches[0];
            if (choixDroite == null && proches.Count == 1) choixDroite = proches[0];

            lectures[cle] = new ValeursStat(ValeurCorrigee(cle, choixGauche, corrections), ValeurCorrigee(cle, choixDroite, corrections));
            foreach (var n in new[] { choixGauche, choixDroite })
            {
                if (n == null || !nombresUtilises.Add(n) || !n.Corrige) continue;
                corrections.Add(L.F("{0} : « {1} » lu comme {2}.", CoherenceStats.Libelle(cle), n.Brut, n.Valeur.ToString("0.##", L.Culture)));
            }
        }

        return AnalyserValeurs(lectures, cote, ocr.Texte, corrections, depuisOcr: true);
    }

    /// <summary>
    /// Calcule les indicateurs à partir de valeurs déjà extraites (OCR ou correction manuelle),
    /// après contrôle de cohérence.
    /// </summary>
    public static AnalyseStyleJeuOcr AnalyserValeurs(
        IReadOnlyDictionary<string, ValeursStat> valeurs, string? cote = "droite", string texteBrut = "",
        IEnumerable<string>? correctionsInitiales = null, bool depuisOcr = false)
    {
        ArgumentNullException.ThrowIfNull(valeurs);
        bool gauche = (cote ?? "droite").Trim().StartsWith("g", StringComparison.OrdinalIgnoreCase);
        string coteNormalise = gauche ? "gauche" : "droite";
        var avertissements = new List<string>();
        var corrections = new List<string>(correctionsInitiales ?? Array.Empty<string>());

        var lectures = new Dictionary<string, ValeursStat>(valeurs, StringComparer.Ordinal);
        var incoherences = CoherenceStats.Verifier(lectures, corrections);

        var indicateurs = new Dictionary<string, double>(StringComparer.Ordinal);
        void Ajouter(string nom, double? valeur)
        {
            if (valeur is double v && !double.IsNaN(v)) indicateurs[nom] = Math.Clamp(v, 0, 100);
        }

        double? V(string cle) => lectures.TryGetValue(cle, out var l) ? l.Cote(gauche) : null;
        double? O(string cle) => lectures.TryGetValue(cle, out var l) ? l.Oppose(gauche) : null;

        double? Partage(string cle)
        {
            double? a = V(cle), b = O(cle);
            if (a is double x && b is double y && x + y > 0) return x / (x + y) * 100;
            return null;
        }

        double? PartageSomme(params string[] cles)
        {
            double somme = 0, adverse = 0;
            bool trouve = false;
            foreach (string c in cles)
            {
                if (V(c) is double a) { somme += a; trouve = true; }
                if (O(c) is double b) { adverse += b; trouve = true; }
            }
            if (!trouve || somme + adverse <= 0) return null;
            return somme / (somme + adverse) * 100;
        }

        double? precisionPasses = V("precisionPasses");
        if (precisionPasses == null && V("passesReussies") is double reussies && V("passes") is double totales && totales > 0)
            precisionPasses = Math.Min(100, reussies / totales * 100);

        double? partPasses = Partage("passes");
        if (precisionPasses is double acc)
            Ajouter("Construction", acc * 0.8 + (partPasses ?? 50) * 0.2);
        else if (partPasses is double part)
            Ajouter("Construction", 40 + part * 0.6);

        double? duelsGagnes = V("duelsGagnes");
        double? partDuels = PartageSomme("tacles", "interceptions");
        double? volumePression = (V("tacles") ?? 0) + (V("interceptions") ?? 0);
        if (duelsGagnes is double duels)
            Ajouter("Pression", V("duels") is double total && total > 0 && duels <= total ? duels / total * 100 : duels);
        else if (partDuels is double pd)
            Ajouter("Pression", 15 + pd * 0.7);
        else if (V("tacles") != null || V("interceptions") != null)
            Ajouter("Pression", 35 + volumePression.Value * 5);

        double? partTirs = Partage("tirs");
        double? partDribbles = Partage("dribbles");
        if (partTirs != null || partDribbles != null)
            Ajouter("Transition", 50 + ((partTirs ?? 50) - 50) * 0.6 + ((partDribbles ?? 50) - 50) * 0.4);
        else if (V("tirs") is double tirs)
            Ajouter("Transition", 35 + tirs * 4);

        double? precisionTirs = V("precisionTirs");
        if (precisionTirs == null && V("tirsCadres") is double cadres && V("tirs") is double tirsTotal && tirsTotal > 0)
            precisionTirs = Math.Min(100, cadres / tirsTotal * 100);

        var composantesFinition = new List<(double Valeur, double Poids)>();
        if (precisionTirs is double pt) composantesFinition.Add((pt, 0.55));
        if (V("xg") is double xg) composantesFinition.Add((40 + xg * 25, 0.25));
        if (V("buts") is double buts) composantesFinition.Add((40 + buts * 12, 0.20));
        if (composantesFinition.Count > 0)
        {
            double sommePoids = composantesFinition.Sum(c => c.Poids);
            Ajouter("Finition", composantesFinition.Sum(c => c.Valeur * c.Poids) / sommePoids);
        }

        var composantesCreativite = new List<double>();
        if (partDribbles is double dribbles) composantesCreativite.Add(dribbles);
        if (Partage("corners") is double corners) composantesCreativite.Add(corners);
        if (V("dribbles") is double volumeDribbles) composantesCreativite.Add(Math.Min(100, 30 + volumeDribbles * 8));
        if (composantesCreativite.Count > 0)
            Ajouter("Creativite", composantesCreativite.Average());

        double? fautes = V("fautes");
        double? cartons = V("cartons");
        double? horsJeu = V("horsJeu");
        if (fautes != null || cartons != null || horsJeu != null)
        {
            double discipline = 100 - (fautes ?? 0) * 7 - (cartons ?? 0) * 20 - (horsJeu ?? 0) * 3;
            if (fautes is double f && O("fautes") is double fa)
                discipline = (discipline + (50 + (fa - f) * 4)) / 2;
            Ajouter("Discipline", discipline);
        }

        var style = new StyleJeu
        {
            Construction = (int)Math.Round(indicateurs.GetValueOrDefault("Construction", 60)),
            Pression = (int)Math.Round(indicateurs.GetValueOrDefault("Pression", 60)),
            Possession = (int)Math.Round(indicateurs.GetValueOrDefault("Possession", V("possession") ?? 60)),
            Transition = (int)Math.Round(indicateurs.GetValueOrDefault("Transition", 60)),
            Finition = (int)Math.Round(indicateurs.GetValueOrDefault("Finition", 60)),
            Creativite = (int)Math.Round(indicateurs.GetValueOrDefault("Creativite", 60)),
            Discipline = (int)Math.Round(indicateurs.GetValueOrDefault("Discipline", 60))
        };

        // La possession est déjà un pourcentage : on l'utilise directement.
        if (V("possession") is double possession)
        {
            style.Possession = (int)Math.Round(Math.Clamp(possession, 0, 100));
            indicateurs["Possession"] = style.Possession;
        }

        var stats = new Dictionary<string, double>(StringComparer.Ordinal);
        foreach (var (cle, lecture) in lectures)
        {
            double? v = lecture.Cote(gauche);
            if (v is double valeur) stats[cle] = valeur;
        }

        if (depuisOcr && string.IsNullOrWhiteSpace(texteBrut))
            avertissements.Add("Aucun texte n'a été détecté. Vérifiez que l'écran de statistiques est bien visible et que la langue OCR est installée.");
        if (lectures.Count == 0)
            avertissements.Add("Aucune statistique reconnue. Cadrez l'écran de stats FIFA/EA FC (possession, tirs, passes…) et réessayez.");
        if (lectures.Count > 0 && indicateurs.Count < 7)
            avertissements.Add("Certaines statistiques n'ont pas été reconnues : complétez ou corrigez les indicateurs avant d'enregistrer.");
        if (lectures.Count > 0 && !lectures.Keys.Any(k => k is "possession" or "passes" or "tirs"))
            avertissements.Add(L.T("L'écran ne ressemble pas à un écran de statistiques de match. Utilisez l'écran « Statistiques » après le match."));
        if (incoherences.Count > 0)
            avertissements.Add(L.F("{0} incohérence(s) détectée(s) dans les statistiques lues : vérifiez-les avant d'enregistrer.", incoherences.Count));

        bool ok = lectures.Count > 0 && indicateurs.Count >= 3 &&
                  lectures.Keys.Any(k => k is "possession" or "passes" or "tirs" or "precisionPasses");

        int confiance = CoherenceStats.Confiance(indicateurs.Count, incoherences, corrections.Count, ok);

        return new AnalyseStyleJeuOcr(
            ok,
            style,
            stats,
            confiance,
            avertissements.Distinct().ToList(),
            texteBrut,
            coteNormalise)
        {
            Incoherences = incoherences.Select(i => i.Message).Distinct().ToList(),
            Corrections = corrections.Distinct().ToList(),
            Valeurs = lectures
        };
    }

    /// <summary>Clé de statistique reconnue sur une ligne, ou null.</summary>
    public static string? CleDeLigne(string? texte)
    {
        string n = IdentiteJoueur.Normaliser(texte);
        if (n.Length == 0) return null;
        foreach (var (cle, alias) in AliasTries)
        {
            if (ContientMots(n, alias)) return cle;
        }
        return null;
    }

    /// <summary>« 4596 » pour une possession : le « % » a été lu « 96 » → 45.</summary>
    private static double? ValeurCorrigee(string cle, Nombre? n, List<string> corrections)
    {
        if (n == null || !CoherenceStats.EstPourcentage(cle) || n.Valeur <= 100 || !CoherenceStats.CorrigerPourcent(n.Brut, out double v)) return n?.Valeur;
        corrections.Add(L.F("{0} : « {1} » lu comme {2} % (symbole % mal reconnu).", CoherenceStats.Libelle(cle), n.Brut, v.ToString("0.##", L.Culture)));
        return v;
    }

    private static Nombre? PlusProche(List<Nombre> nombres, float cible)
    {
        if (nombres.Count == 0) return null;
        return nombres.OrderBy(n => Math.Abs(n.X - cible)).First();
    }

    private static bool ContientMots(string texte, string phrase)
    {
        if (phrase.Length == 0) return false;
        return (" " + texte + " ").Contains(" " + phrase + " ", StringComparison.Ordinal);
    }
}
