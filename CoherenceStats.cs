using ScoutLink.Ui;
﻿using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

/// <summary>Valeurs lues pour une statistique : équipe de gauche et équipe de droite de l'écran.</summary>
public sealed record ValeursStat(double? Gauche, double? Droite)
{
    public double? Cote(bool gauche) => gauche ? Gauche : Droite;
    public double? Oppose(bool gauche) => gauche ? Droite : Gauche;
}

/// <summary>Incohérence détectée dans les statistiques lues. Gravité : pénalité appliquée à la confiance.</summary>
public sealed record IncoherenceStat(string Cle, string Message, int Gravite)
{
    public const int Mineure = 8;
    public const int Majeure = 20;
}

/// <summary>
/// Fiabilisation des statistiques lues par OCR :
/// 1) correction des confusions de caractères dans les zones numériques (O→0, l→1, S→5, B→8…) ;
/// 2) contrôles de cohérence (possession ≈ 100 %, tirs cadrés ≤ tirs, passes réussies ≤ passes, buts ≤ tirs cadrés…) ;
/// 3) score de confiance combinant couverture, cohérence et corrections.
/// </summary>
public static class CoherenceStats
{
    private static readonly Regex NombreRegex = new(@"^\d{1,4}(?:[.,]\d{1,2})?%?$", RegexOptions.Compiled | RegexOptions.CultureInvariant);

    /// <summary>Caractères souvent confondus avec des chiffres par l'OCR (polices de jeux, petites tailles).</summary>
    private static readonly Dictionary<char, char> Confusions = new()
    {
        ['O'] = '0', ['o'] = '0', ['D'] = '0', ['Q'] = '0', ['°'] = '0',
        ['l'] = '1', ['I'] = '1', ['i'] = '1', ['|'] = '1', ['!'] = '1',
        ['Z'] = '2', ['z'] = '2',
        ['S'] = '5', ['s'] = '5',
        ['G'] = '6', ['b'] = '6',
        ['B'] = '8',
        ['g'] = '9'
    };

    /// <summary>Libellés lisibles des clés de statistiques.</summary>
    public static readonly IReadOnlyDictionary<string, string> Libelles = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["possession"] = L.T("Possession (%)"),
        ["tirs"] = L.T("Tirs"),
        ["tirsCadres"] = L.T("Tirs cadrés"),
        ["precisionTirs"] = L.T("Précision des tirs (%)"),
        ["passes"] = L.T("Passes"),
        ["passesReussies"] = L.T("Passes réussies"),
        ["precisionPasses"] = L.T("Précision des passes (%)"),
        ["duels"] = L.T("Duels"),
        ["duelsGagnes"] = L.T("Duels gagnés"),
        ["tacles"] = L.T("Tacles"),
        ["interceptions"] = L.T("Interceptions"),
        ["fautes"] = L.T("Fautes"),
        ["cartons"] = L.T("Cartons"),
        ["corners"] = L.T("Corners"),
        ["horsJeu"] = L.T("Hors-jeu"),
        ["arrets"] = L.T("Arrêts"),
        ["xg"] = L.T("Buts attendus (xG)"),
        ["buts"] = L.T("Buts"),
        ["dribbles"] = L.T("Dribbles"),
        ["distance"] = L.T("Distance (km)")
    };

    /// <summary>Bornes plausibles d'un match de football (par équipe).</summary>
    private static readonly Dictionary<string, (double Min, double Max)> Bornes = new(StringComparer.Ordinal)
    {
        ["possession"] = (0, 100),
        ["precisionPasses"] = (0, 100),
        ["precisionTirs"] = (0, 100),
        ["duelsGagnes"] = (0, 300),
        ["duels"] = (0, 300),
        ["passes"] = (0, 1500),
        ["passesReussies"] = (0, 1500),
        ["tirs"] = (0, 60),
        ["tirsCadres"] = (0, 40),
        ["tacles"] = (0, 100),
        ["interceptions"] = (0, 100),
        ["fautes"] = (0, 40),
        ["cartons"] = (0, 12),
        ["corners"] = (0, 30),
        ["horsJeu"] = (0, 20),
        ["arrets"] = (0, 30),
        ["xg"] = (0, 10),
        ["buts"] = (0, 20),
        ["dribbles"] = (0, 150),
        ["distance"] = (0, 200)
    };

    public static string Libelle(string cle) => Libelles.TryGetValue(cle, out var l) ? l : cle;

    // ------------------------------------------------------------------ nombres OCR

    /// <summary>
    /// Interprète un mot OCR comme un nombre en corrigeant les confusions classiques, uniquement s'il s'agit
    /// d'une zone numérique : le mot contient déjà un chiffre, ou est très court et entièrement composé de
    /// caractères confusables (« O », « lS »…). Les libellés (« Tirs », « Possession ») ne sont jamais modifiés.
    /// </summary>
    public static bool EssayerLireNombre(string? mot, out double valeur, out bool corrige)
    {
        valeur = 0;
        corrige = false;
        string brut = (mot ?? "").Trim().Trim('(', ')', '[', ']', ':', ';', '"', '\'');
        if (brut.EndsWith('.') && brut.Length > 1 && !brut[..^1].Contains('.', StringComparison.Ordinal)) brut = brut[..^1];
        if (brut.Length == 0 || brut.Length > 8) return false;

        // Variantes du symbole « % » lues par l'OCR (« 55°/o », « 55 o/o »).
        foreach (string pourcent in new[] { "°/o", "o/o", "°/0", "0/0" })
            if (brut.Length > pourcent.Length && brut.EndsWith(pourcent, StringComparison.Ordinal)) { brut = brut[..^pourcent.Length] + "%"; corrige = true; break; }

        bool contientChiffre = brut.Any(char.IsAsciiDigit);
        bool toutConfusable = brut.All(c => Confusions.ContainsKey(c) || c == '%');
        if (!contientChiffre && !(brut.Length <= 3 && toutConfusable && brut.Any(c => c != '%'))) return false;

        var sb = new StringBuilder(brut.Length);
        foreach (char c in brut)
        {
            if (char.IsAsciiDigit(c) || c is '%' or '.' or ',') sb.Append(c);
            else if (c is '·' or '\'') { sb.Append('.'); corrige = true; }
            else if (Confusions.TryGetValue(c, out char chiffre)) { sb.Append(chiffre); corrige = true; }
            else return false; // lettre non confusable : ce n'est pas un nombre
        }
        string propre = sb.ToString();
        if (!NombreRegex.IsMatch(propre)) return false;
        return double.TryParse(propre.TrimEnd('%').Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out valeur);
    }

    /// <summary>Statistiques exprimées en pourcentage (symbole « % » souvent mal lu).</summary>
    public static bool EstPourcentage(string cle) => cle is "possession" or "precisionPasses" or "precisionTirs";

    /// <summary>
    /// Le symbole « % » collé au nombre est souvent lu « 96 », « 0/0 » ou « 0,6 » (« 45% » → « 4596 »).
    /// Pour une statistique en pourcentage dont la valeur dépasse 100, on retire ce suffixe parasite
    /// si le reste est un pourcentage valide.
    /// </summary>
    public static bool CorrigerPourcent(string? brut, out double valeur)
    {
        valeur = 0;
        string m = (brut ?? "").Trim().TrimEnd('%');
        foreach (string suffixe in new[] { "96", "9/6", "0/0", "o/o", "°/o", "0,6", "0.6", "%6", "/0", "%o", "%0", "6" })
        {
            if (m.Length <= suffixe.Length || !m.EndsWith(suffixe, StringComparison.Ordinal)) continue;
            string reste = m[..^suffixe.Length].TrimEnd(' ', ',', '.');
            if (EssayerLireNombre(reste, out double v, out _) && v is >= 0 and <= 100) { valeur = v; return true; }
        }
        return false;
    }

    // ------------------------------------------------------------------ cohérence

    /// <summary>
    /// Vérifie (et répare quand c'est sans ambiguïté) les valeurs lues. Les valeurs impossibles sont retirées
    /// pour ne pas fausser les indicateurs ; les incohérences entre statistiques sont signalées sans être devinées.
    /// </summary>
    public static List<IncoherenceStat> Verifier(Dictionary<string, ValeursStat> valeurs, List<string> corrections)
    {
        ArgumentNullException.ThrowIfNull(valeurs);
        ArgumentNullException.ThrowIfNull(corrections);
        var inco = new List<IncoherenceStat>();

        // 1. Virgule décimale perdue sur les xG (« 18 » pour 1,8).
        if (valeurs.TryGetValue("xg", out var xg))
        {
            double? g = CorrigerXg(xg.Gauche, "gauche", corrections), d = CorrigerXg(xg.Droite, "droite", corrections);
            valeurs["xg"] = new ValeursStat(g, d);
        }

        // 2. Bornes plausibles.
        foreach (var cle in valeurs.Keys.ToList())
        {
            if (!Bornes.TryGetValue(cle, out var b)) continue;
            var v = valeurs[cle];
            double? g = v.Gauche, d = v.Droite;
            if (g is double vg && (vg < b.Min || vg > b.Max)) { inco.Add(new(cle, L.F("{0} : valeur improbable à gauche ({1}), ignorée.", Libelle(cle), Format(vg)), IncoherenceStat.Majeure)); g = null; }
            if (d is double vd && (vd < b.Min || vd > b.Max)) { inco.Add(new(cle, L.F("{0} : valeur improbable à droite ({1}), ignorée.", Libelle(cle), Format(vd)), IncoherenceStat.Majeure)); d = null; }
            if (g == null && d == null) valeurs.Remove(cle);
            else valeurs[cle] = new ValeursStat(g, d);
        }

        // 3. Possession : les deux équipes totalisent 100 %.
        if (valeurs.TryGetValue("possession", out var pos))
        {
            if (pos.Gauche is double pg && pos.Droite is double pd)
            {
                double somme = pg + pd;
                if (Math.Abs(somme - 100) > 2.5)
                    inco.Add(new("possession", L.F("Possession incohérente : {0} % + {1} % = {2} % (attendu ≈ 100 %).", Format(pg), Format(pd), Format(somme)), IncoherenceStat.Majeure));
            }
            else if (pos.Gauche is double seuleG)
            {
                valeurs["possession"] = pos with { Droite = 100 - seuleG };
                corrections.Add(L.F("Possession à droite déduite : {0} %.", Format(100 - seuleG)));
            }
            else if (pos.Droite is double seuleD)
            {
                valeurs["possession"] = pos with { Gauche = 100 - seuleD };
                corrections.Add(L.F("Possession à gauche déduite : {0} %.", Format(100 - seuleD)));
            }
        }

        // 4. Relations d'inclusion, pour chaque équipe.
        foreach (bool gauche in new[] { true, false })
        {
            string cote = gauche ? L.T("à gauche") : L.T("à droite");
            double? Val(string cle) => valeurs.TryGetValue(cle, out var v) ? v.Cote(gauche) : null;

            if (Val("tirsCadres") is double cadres && Val("tirs") is double tirs && cadres > tirs)
                inco.Add(new("tirsCadres", L.F("Tirs cadrés ({0}) supérieurs aux tirs ({1}) {2}.", Format(cadres), Format(tirs), cote), IncoherenceStat.Majeure));

            if (Val("passesReussies") is double reussies && Val("passes") is double passes && reussies > passes)
                inco.Add(new("passesReussies", L.F("Passes réussies ({0}) supérieures aux passes ({1}) {2}.", Format(reussies), Format(passes), cote), IncoherenceStat.Majeure));

            if (Val("duelsGagnes") is double dg && Val("duels") is double du && dg > du)
                inco.Add(new("duelsGagnes", L.F("Duels gagnés ({0}) supérieurs aux duels ({1}) {2}.", Format(dg), Format(du), cote), IncoherenceStat.Mineure));

            // Un but marqué vient (presque) toujours d'un tir cadré ; tolérance d'un but (but contre son camp).
            if (Val("buts") is double buts)
            {
                if (Val("tirsCadres") is double tc && buts > tc + 1)
                    inco.Add(new("buts", L.F("Buts ({0}) supérieurs aux tirs cadrés ({1}) {2}.", Format(buts), Format(tc), cote), IncoherenceStat.Mineure));
                else if (Val("tirsCadres") == null && Val("tirs") is double t && buts > t + 1)
                    inco.Add(new("buts", L.F("Buts ({0}) supérieurs aux tirs ({1}) {2}.", Format(buts), Format(t), cote), IncoherenceStat.Mineure));
            }

            if (Val("precisionPasses") is double pp && Val("passesReussies") is double r2 && Val("passes") is double p2 && p2 > 0 && r2 <= p2
                && Math.Abs(pp - r2 / p2 * 100) > 5)
                inco.Add(new("precisionPasses", L.F("Précision des passes ({0} %) incompatible avec {1}/{2} passes réussies {3}.", Format(pp), Format(r2), Format(p2), cote), IncoherenceStat.Mineure));

            if (Val("precisionTirs") is double pt && Val("tirsCadres") is double c2 && Val("tirs") is double t2 && t2 > 0 && c2 <= t2
                && Math.Abs(pt - c2 / t2 * 100) > 6)
                inco.Add(new("precisionTirs", L.F("Précision des tirs ({0} %) incompatible avec {1}/{2} tirs cadrés {3}.", Format(pt), Format(c2), Format(t2), cote), IncoherenceStat.Mineure));
        }
        return inco;
    }

    private static double? CorrigerXg(double? v, string cote, List<string> corrections)
    {
        if (v is double x && x > 10 && x < 100 && Math.Abs(x - Math.Round(x)) < 1e-9)
        {
            double corrige = x / 10;
            corrections.Add(L.F("xG {0} : « {1} » lu comme {2} (virgule décimale manquante).", cote, Format(x), Format(corrige)));
            return corrige;
        }
        return v;
    }

    /// <summary>
    /// Confiance (0–100) : part des 7 indicateurs calculés, moins les incohérences (8 ou 20 points chacune)
    /// et les corrections OCR (2 points chacune, 10 au plus). Plafonnée à 40 si la lecture n'est pas exploitable.
    /// </summary>
    public static int Confiance(int nbIndicateurs, IReadOnlyCollection<IncoherenceStat> incoherences, int nbCorrections, bool ok)
    {
        double c = Math.Clamp(nbIndicateurs, 0, 7) / 7.0 * 100;
        c -= (incoherences ?? Array.Empty<IncoherenceStat>()).Sum(i => i.Gravite);
        c -= Math.Min(10, Math.Max(0, nbCorrections) * 2);
        if (!ok) c = Math.Min(c, 40);
        return (int)Math.Round(Math.Clamp(c, 0, 100));
    }

    private static string Format(double v) => v.ToString("0.##", L.Culture);
}
