using System.ComponentModel.DataAnnotations;
using ScoutLink.Ui;

/// <summary>Modèles de domaine partagés par le dépôt, l'API et l'interface.</summary>
public class Saison
{
    public string Periode { get; set; } = "";
    public string Club { get; set; } = "";
    public int Matchs { get; set; }
    public int Buts { get; set; }
    public int PassesDecisives { get; set; }
    public int Note { get; set; }
}

public class Commentaire
{
    public string Date { get; set; } = "";
    public string Texte { get; set; } = "";
}

/// <summary>Note d'un joueur dans un jeu : EAFC = note générale 0-99, FM = capacité actuelle 1-200 (potentiel facultatif).</summary>
public class NoteJeu
{
    public string Jeu { get; set; } = "EAFC";      // "EAFC" ou "FM"
    public string Edition { get; set; } = "";       // ex. « FC 26 », « FM 26 »
    public string Date { get; set; } = "";          // yyyy-MM-dd
    public int Note { get; set; }
    public int Potentiel { get; set; }              // 0 = inconnu
}

public class Joueur
{
    public int Id { get; set; }
    public string Nom { get; set; } = "";
    public string Pays { get; set; } = "";
    public int Age { get; set; }
    public string Poste { get; set; } = "";
    public string Club { get; set; } = "";
    public int Vitesse { get; set; }
    public int Technique { get; set; }
    public int Passes { get; set; }
    public int Placement { get; set; }
    public bool Suivi { get; set; }
    public bool Reel { get; set; }
    public string IdExterne { get; set; } = "";
    public string IdApi { get; set; } = "";
    public string Photo { get; set; } = "";
    /// <summary>Indice de forme réel (0-100) issu de l'Observatoire mondial ; -1 = inconnu.</summary>
    public int Forme { get; set; } = -1;
    /// <summary>Valeur marchande connue (EUR), 0 = inconnue.</summary>
    public long ValeurEur { get; set; }
    /// <summary>Date de la dernière synchronisation avec les données réelles.</summary>
    public string SynchroLe { get; set; } = "";
    public List<Saison> Carriere { get; set; } = new();
    public List<Commentaire> Commentaires { get; set; } = new();
    /// <summary>Notes relevées dans les jeux vidéo (EA SPORTS FC, Football Manager) ; absent des anciens fichiers.</summary>
    public List<NoteJeu> NotesJeu { get; set; } = new();

    // Propriétés calculées : envoyées à la page, ignorées à la lecture du fichier.
    public int Score
    {
        get
        {
            int somme = Vitesse + Technique + Passes + Placement;
            if (somme > 0) return (somme + 2) / 4;
            return Carriere.Count > 0 ? Carriere[^1].Note : 0;
        }
    }
    public string Niveau => Calcul().niveau;
    public int Delta => Calcul().delta;
    public string TexteProgres => Calcul().texte;

    /// <summary>Pente de la note sur toutes les saisons (plus robuste qu'un simple delta).</summary>
    private (string niveau, int delta, string texte) Calcul()
    {
        int n = Carriere.Count;
        if (n < 2) return ("inconnu", 0, L.T("Pas assez de données"));

        double sommeX = 0, sommeY = 0, sommeXY = 0, sommeXX = 0;
        for (int i = 0; i < n; i++)
        {
            double y = Carriere[i].Note;
            sommeX += i;
            sommeY += y;
            sommeXY += i * y;
            sommeXX += (double)i * i;
        }
        double denominateur = n * sommeXX - sommeX * sommeX;
        double pente = denominateur == 0 ? 0 : (n * sommeXY - sommeX * sommeY) / denominateur;
        int d = (int)Math.Round(pente, MidpointRounding.AwayFromZero);
        int dernier = Carriere[^1].Note;

        if (dernier >= Config.SeuilElite && d >= 0) return ("bon", d, L.F("Niveau élite maintenu ({0})", dernier));
        if (d >= Config.SeuilBonneProgression) return ("bon", d, L.F("Bonne progression (+{0})", d));
        if (d >= 0) return ("mediocre", d, L.F("Progression médiocre (+{0})", d));
        return ("mediocre", d, L.F("Régression ({0})", d));
    }

    public void TrierCarriere() =>
        Carriere = Carriere.OrderBy(s => s.Periode, StringComparer.Ordinal).ToList();
}

public record NouveauJoueur(
    [property: Required, StringLength(80)] string? Nom,
    [property: Required, StringLength(60)] string? Pays,
    [property: Range(10, 40)] int Age,
    [property: StringLength(30)] string? Poste,
    [property: StringLength(80)] string? Club,
    string? Video, long Taille);

public record JoueurReel(
    [property: Required, StringLength(80)] string? Nom,
    [property: StringLength(60)] string? Pays,
    int Age, string? Poste, string? Club, string? IdExterne, string? Photo, string? IdApi);

public record ConfigEntree(string? Cle = null, ParametresEntree? Parametres = null);

public record NouvelleSaison(
    [property: Required, StringLength(20), RegularExpression(@"^\d{4}(-\d{2})?$", ErrorMessage = "Saison au format 2025-26 (ou 2025).")] string? Periode,
    [property: StringLength(80)] string? Club,
    [property: Range(0, 200)] int Matchs,
    [property: Range(0, 200)] int Buts,
    [property: Range(0, 200)] int PassesDecisives,
    [property: Range(0, 100)] int Note);

public record NotesEntree(
    [property: Range(0, 100)] int Vitesse,
    [property: Range(0, 100)] int Technique,
    [property: Range(0, 100)] int Passes,
    [property: Range(0, 100)] int Placement);

public record NoteJeuEntree(
    [property: Required, RegularExpression("^(EAFC|FM)$", ErrorMessage = "Jeu : EAFC ou FM.")] string? Jeu,
    [property: StringLength(20)] string? Edition,
    [property: Range(1, 200, ErrorMessage = "Note : 1 à 200 (0 à 99 pour EA SPORTS FC).")] int Note,
    [property: Range(0, 200)] int Potentiel = 0,
    [property: StringLength(10)] string? Date = null) : IValidatableObject
{
    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (Jeu == "EAFC" && (Note > 99 || Potentiel > 99))
            yield return new ValidationResult(L.T("Dans EA SPORTS FC, les notes vont de 1 à 99."));
        if (!string.IsNullOrEmpty(Date) && !DateOnly.TryParseExact(Date, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out _))
            yield return new ValidationResult(L.T("Date au format aaaa-mm-jj."));
    }
}

public record CommentaireEntree([property: Required, StringLength(1000)] string? Texte);
public record IdApiEntree([property: Required, StringLength(40)] string? IdApi);
public record Alerte(string Type, int JoueurId, string Nom, string Message);

public class DepotFichier
{
    public int SchemaVersion { get; set; } = 2;
    /// <summary>Prochain identifiant à attribuer (jamais réutilisé).</summary>
    public int ProchainId { get; set; } = 1;
    public List<Joueur> Joueurs { get; set; } = new();
}

/// <summary>Profil de style de jeu FIFA/EA FC — indicateurs normalisés 0-100.</summary>
public class StyleJeu
{
    public int Construction { get; set; }       // jeu de passe, relance
    public int Pression { get; set; }           // pressing défensif
    public int Possession { get; set; }         // conservation du ballon
    public int Transition { get; set; }         // vitesse de transition attaque/défense
    public int Finition { get; set; }           // efficacité devant le but
    public int Creativite { get; set; }         // dribbles, passes clés
    public int Discipline { get; set; }         // fautes, cartes, positionnement

    public int ScoreGlobal =>
        (Construction + Pression + Possession + Transition + Finition + Creativite + Discipline) / 7;

    public string Resume
    {
        get
        {
            var forces = new List<string>();
            if (Construction >= 70) forces.Add(L.T("construction"));
            if (Pression >= 70) forces.Add(L.T("pressing"));
            if (Possession >= 70) forces.Add(L.T("possession"));
            if (Transition >= 70) forces.Add(L.T("transition rapide"));
            if (Finition >= 70) forces.Add(L.T("finition"));
            if (Creativite >= 70) forces.Add(L.T("créativité"));
            if (Discipline >= 70) forces.Add(L.T("discipline"));
            return forces.Count > 0
                ? L.F("Style axé sur : {0}", string.Join(", ", forces))
                : L.T("Style équilibré, sans dominante forte.");
        }
    }
}

/// <summary>Session d'évaluation de style de jeu, associée à un joueur ScoutLink.</summary>
public class EvaluationSession
{
    public int Id { get; set; }
    public int JoueurId { get; set; }
    public string NomJoueur { get; set; } = "";
    public string Jeu { get; set; } = "";           // FIFA, EA FC, etc.
    public string Plateforme { get; set; } = "";     // PS5, Xbox, PC, etc.
    public DateTime Date { get; set; } = DateTime.Now;
    public StyleJeu Indicateurs { get; set; } = new();
    public int Matchs { get; set; }                  // nb de matchs analysés
    public string Commentaire { get; set; } = "";
    public List<string> Tags { get; set; } = new();  // ex: "tiki-taka", "contre-attaque"
}

/// <summary>Entrée pour créer/mettre à jour une évaluation.</summary>
public record NouvelleEvaluation(
    [property: Required, StringLength(80)] string? NomJoueur,
    [property: Required, StringLength(20)] string? Jeu,
    [property: StringLength(20)] string? Plateforme,
    int Matchs,
    [property: Range(0, 100)] int Construction,
    [property: Range(0, 100)] int Pression,
    [property: Range(0, 100)] int Possession,
    [property: Range(0, 100)] int Transition,
    [property: Range(0, 100)] int Finition,
    [property: Range(0, 100)] int Creativite,
    [property: Range(0, 100)] int Discipline,
    string? Commentaire,
    string[]? Tags,
    int? JoueurId = null,
    int? ConfianceOcr = null);

/// <summary>Données réelles appliquées à une fiche suivie lors d'une synchronisation.</summary>
public sealed record SynchroReelle(string Club, int Age, string Poste, string Pays, string Photo, int Forme, long ValeurEur, List<Saison> Saisons);
