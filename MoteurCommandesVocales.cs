using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

/// <summary>Commande reconnue par le moteur de matching (indépendant du moteur audio).</summary>
public sealed record CommandeVocaleResult(
    string Action,
    string? Parametre,
    bool Dictee,
    string Phrase,
    double Score);

/// <summary>Suggestion affichée quand la phrase ressemble à une commande connue.</summary>
public sealed record SuggestionVocale(string Phrase, double Score);

/// <summary>
/// Matching des commandes vocales : normalisation, synonymes, expressions à paramètre
/// et correction floue. Aucune donnée d'entraînement n'est utilisée : tout est déterministe.
/// </summary>
public static class MoteurCommandesVocales
{
    private sealed record Definition(string Phrase, string Action, string? Cible, bool Dictee = false, string? Exemple = null);

    private static readonly Definition[] Definitions =
    {
        new("ouvrir talents", "ouvrir", "talents", Exemple: "ouvrir talents"),
        new("afficher les talents", "ouvrir", "talents"),
        new("montrer les talents", "ouvrir", "talents"),
        new("aller aux talents", "ouvrir", "talents"),
        new("talents", "ouvrir", "talents"),
        new("ouvrir carriere", "ouvrir", "carriere"),
        new("afficher la carriere", "ouvrir", "carriere"),
        new("montrer la carriere", "ouvrir", "carriere"),
        new("carriere", "ouvrir", "carriere"),
        new("ajouter un joueur", "ouvrir", "ajout"),
        new("ouvrir ajout", "ouvrir", "ajout"),
        new("nouveau joueur", "ouvrir", "ajout"),
        new("ouvrir joueurs reels", "ouvrir", "reels"),
        new("afficher les joueurs reels", "ouvrir", "reels"),
        new("joueurs reels", "ouvrir", "reels"),
        new("ouvrir comparer", "ouvrir", "comparer"),
        new("comparateur", "ouvrir", "comparer"),
        new("comparer les joueurs", "ouvrir", "comparer"),
        new("comparer", "ouvrir", "comparer"),
        new("ouvrir style de jeu", "ouvrir", "style"),
        new("afficher le style de jeu", "ouvrir", "style"),
        new("style de jeu", "ouvrir", "style"),
        new("ouvrir aide", "aide", null),
        new("afficher aide", "aide", null),
        new("aide", "aide", null),
        new("a propos", "apropos", null),
        new("exporter json", "exporter-json", null),
        new("exporter csv", "exporter-csv", null),
        new("importer sauvegarde", "importer", null),
        new("importer", "importer", null),
        new("actualiser", "actualiser", null),
        new("rafraichir", "actualiser", null),
        new("mettre a jour les donnees web", "maj-web", null),
        new("mets a jour les donnees web", "maj-web", null),
        new("mise a jour web", "maj-web", null),
        new("maj web", "maj-web", null),
        new("synchroniser les donnees", "maj-web", null),
        new("analyser le style de jeu", "ocr-style", null),
        new("capturer l ecran", "ocr-style", null),
        new("capture l ecran", "ocr-style", null),
        new("rechercher joueur", "rechercher", null, true, "rechercher joueur <nom>"),
        new("ouvrir joueur", "ouvrir-joueur", null, true, "ouvrir joueur <nom>"),
        new("comparer", "comparer", null, true, "comparer <nom> et <nom>")
    };

    /// <summary>Mots de politesse retirés avant l'interprétation.</summary>
    private static readonly Regex Politesse = new(
        @"\b(s il te plait|s il vous plait|stp|svp|please|merci)\b",
        RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static readonly Regex Espaces = new(@"\s+", RegexOptions.Compiled | RegexOptions.CultureInvariant);

    /// <summary>Normalise : minuscules, sans accents, sans ponctuation, espaces simples.</summary>
    public static string Normaliser(string? texte)
    {
        if (string.IsNullOrWhiteSpace(texte)) return "";
        string decompose = texte.Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(decompose.Length);
        foreach (char c in decompose)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark) continue;
            if (char.IsLetterOrDigit(c)) sb.Append(char.ToLowerInvariant(c));
            else sb.Append(' ');
        }
        return Espaces.Replace(sb.ToString(), " ").Trim();
    }

    /// <summary>
    /// Interprète une phrase. Retourne null si aucune commande n'est reconnue.
    /// </summary>
    public static CommandeVocaleResult? Interpreter(string? texte)
    {
        string n = Normaliser(texte);
        if (n.Length < 2) return null;
        n = Espaces.Replace(Politesse.Replace(n, " "), " ").Trim();

        // 1. Expressions à paramètre libre : elles sont testées avant les mots-clés
        //    pour que « comparer Mbappé Haaland » ne soit pas réduit à « ouvrir comparer ».
        var resultat = ChercherParametre(n);
        if (resultat != null) return resultat;

        // 2. Navigation et actions : correspondance exacte, puis contenue, puis floue.
        Definition? meilleure = null;
        double meilleurScore = 0;

        foreach (var d in Definitions.Where(x => !x.Dictee))
        {
            string p = Normaliser(d.Phrase);
            double score;
            if (n == p) score = 1.0;
            else if (ContientMots(n, p)) score = 0.94;
            else score = Similarite(n, p);

            if (score > meilleurScore)
            {
                meilleurScore = score;
                meilleure = d;
            }
        }

        if (meilleure != null && meilleurScore >= 0.80)
            return new CommandeVocaleResult(meilleure.Action, meilleure.Cible, false, meilleure.Phrase, meilleurScore);

        return null;
    }

    /// <summary>Meilleure commande proche, pour proposer « Vouliez-vous dire… ? ».</summary>
    public static SuggestionVocale? SuggestionProche(string? texte, double seuil = 0.62)
    {
        string n = Normaliser(texte);
        if (n.Length < 3) return null;

        SuggestionVocale? meilleure = null;
        foreach (var d in Definitions.Where(x => !x.Dictee))
        {
            string p = Normaliser(d.Phrase);
            double score = n == p ? 1 : Math.Max(Similarite(n, p), ScoreContenu(n, p));
            if (score >= seuil && (meilleure == null || score > meilleure.Score))
                meilleure = new SuggestionVocale(d.Exemple ?? d.Phrase, score);
        }
        return meilleure;
    }

    /// <summary>Distance de Levenshtein (insertion, suppression, substitution).</summary>
    public static int Levenshtein(string? a, string? b)
    {
        a ??= "";
        b ??= "";
        if (a.Length == 0) return b.Length;
        if (b.Length == 0) return a.Length;

        int[] precedente = new int[b.Length + 1];
        for (int j = 0; j <= b.Length; j++) precedente[j] = j;

        for (int i = 1; i <= a.Length; i++)
        {
            int[] courante = new int[b.Length + 1];
            courante[0] = i;
            for (int j = 1; j <= b.Length; j++)
            {
                int cout = a[i - 1] == b[j - 1] ? 0 : 1;
                courante[j] = Math.Min(
                    Math.Min(courante[j - 1] + 1, precedente[j] + 1),
                    precedente[j - 1] + cout);
            }
            precedente = courante;
        }
        return precedente[b.Length];
    }

    /// <summary>Similarité normalisée entre 0 et 1, insensible aux mots vides de début.</summary>
    public static double Similarite(string? a, string? b)
    {
        string x = Normaliser(a), y = Normaliser(b);
        if (x.Length == 0 && y.Length == 0) return 1;
        if (x.Length == 0 || y.Length == 0) return 0;
        int distance = Levenshtein(x, y);
        return 1.0 - (double)distance / Math.Max(x.Length, y.Length);
    }

    private static CommandeVocaleResult? ChercherParametre(string n)
    {
        // rechercher / chercher / trouver [le] joueur <nom>
        var m = Regex.Match(n,
            @"^(?:rechercher|recherche|chercher|cherche|trouver|trouve)\s+(?:(?:le|la|un|une|des)\s+)?(?:(?:joueur|joueuse|profil)\s+)?(.+)$");
        if (m.Success)
        {
            string nom = NettoyerParametre(m.Groups[1].Value);
            if (nom.Length >= 2) return new CommandeVocaleResult("rechercher", nom, true, "rechercher joueur", 0.95);
        }

        // ouvrir / afficher / montrer [le] joueur <nom>
        m = Regex.Match(n,
            @"^(?:ouvrir|ouvre|afficher|affiche|montrer|montre)\s+(?:(?:le|la|un|une)\s+)?(?:joueur|joueuse|profil)\s+(.+)$");
        if (m.Success)
        {
            string nom = NettoyerParametre(m.Groups[1].Value);
            if (nom.Length >= 2) return new CommandeVocaleResult("ouvrir-joueur", nom, true, "ouvrir joueur", 0.95);
        }

        // comparer <nom> [et <nom>]
        m = Regex.Match(n, @"^(?:comparer|compare)\s+(.+)$");
        if (m.Success)
        {
            string reste = NettoyerParametre(m.Groups[1].Value);
            if (reste.Length >= 2 && !reste.StartsWith("joueur", StringComparison.Ordinal))
            {
                string[] parties = Regex.Split(reste, @"\s+(?:et|avec|contre)\s+")
                    .Select(NettoyerParametre)
                    .Where(p => p.Length >= 2)
                    .Take(2)
                    .ToArray();
                string parametre = parties.Length > 1 ? string.Join("|", parties) : reste;
                return new CommandeVocaleResult("comparer", parametre, true, "comparer", 0.95);
            }
        }

        // Navigation avec verbe : « va à la carrière », « ouvre les talents »…
        m = Regex.Match(n,
            @"^(?:va|vas|aller|ouvre|ouvrir|affiche|afficher|montre|montrer)\s+(?:(?:a|au|aux|la|le|les|l|dans)\s+)?(talents?|carrieres?|carriere|ajout|reels?|joueurs reels|comparateur|comparer|aide|a propos|style(?: de jeu)?)$");
        if (m.Success)
        {
            string cible = m.Groups[1].Value switch
            {
                "talents" or "talent" => "talents",
                "carriere" or "carrieres" => "carriere",
                "ajout" => "ajout",
                "reel" or "reels" or "joueurs reels" => "reels",
                "comparateur" or "comparer" => "comparer",
                "aide" => "aide",
                "a propos" => "apropos",
                _ => "style"
            };
            string action = cible is "aide" or "apropos" ? cible : "ouvrir";
            return new CommandeVocaleResult(action, action == "ouvrir" ? cible : null, false, m.Value, 0.93);
        }

        return null;
    }

    private static string NettoyerParametre(string valeur) =>
        Espaces.Replace(Politesse.Replace(valeur, " "), " ").Trim();

    /// <summary>Vrai si la phrase contient la commande comme suite de mots entiers.</summary>
    private static bool ContientMots(string texte, string phrase)
    {
        if (phrase.Length == 0) return false;
        return (" " + texte + " ").Contains(" " + phrase + " ", StringComparison.Ordinal);
    }

    /// <summary>Part des mots de la commande présents dans la phrase (tolère un mot erroné).</summary>
    private static double ScoreContenu(string texte, string phrase)
    {
        string[] mots = phrase.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (mots.Length == 0) return 0;
        string[] saisis = texte.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        int trouves = 0;
        foreach (string mot in mots)
        {
            if (saisis.Any(s => s == mot || Similarite(s, mot) >= 0.78)) trouves++;
        }
        return (double)trouves / mots.Length;
    }
}
