using System.Globalization;

namespace ScoutLink.Rapports;

/// <summary>Contenu d'un rapport de joueur : données déjà mises en forme, indépendantes de l'interface.</summary>
public sealed class DonneesJoueurPdf
{
    public string Nom { get; set; } = "";
    public string Origine { get; set; } = "";
    public int Age { get; set; }
    public string Poste { get; set; } = "";
    public string Club { get; set; } = "";
    public string Pays { get; set; } = "";
    public long ValeurEur { get; set; }
    /// <summary>Indice de forme 0-100 ; -1 = inconnu.</summary>
    public int Forme { get; set; } = -1;
    /// <summary>Rang centile Observatoire (« meilleur que P % ») ; -1 = inconnu.</summary>
    public int Percentile { get; set; } = -1;
    public string TexteForme { get; set; } = "";
    public List<(string Libelle, int Valeur)> Composantes { get; set; } = new();
    public int Score { get; set; }
    public string Progression { get; set; } = "";
    public int Delta { get; set; }
    public int[]? NotesObservation { get; set; }
    public List<(string Etiquette, double Valeur)> CourbeNotes { get; set; } = new();
    public List<(string Etiquette, double Valeur)> CourbeValeur { get; set; } = new();
    public string[] EnteteSaisons { get; set; } = { "Saison", "Club", "Matchs", "Buts", "PD", "Note" };
    public List<string[]> Saisons { get; set; } = new();
    public List<string[]> DerniersMatchs { get; set; } = new();
    public List<(string Date, string Texte)> Commentaires { get; set; } = new();
    public List<string> NotesJeu { get; set; } = new();
    public int Buts { get; set; }
    public int PassesDecisives { get; set; }
    public int NbSaisons { get; set; }
    public string DateReference { get; set; } = "";
}

/// <summary>Construction des données de rapport à partir d'une fiche suivie et/ou d'une fiche de l'Observatoire.</summary>
public static class ConstructeurRapports
{
    public const string Source = "Données : transfermarkt-datasets, licence CC0";
    public static readonly string[] AxesNotes = { "Vitesse", "Technique", "Passes", "Placement" };
    private static readonly CultureInfo Fr = CultureInfo.GetCultureInfo("fr-FR");

    public const string ExplicationIndice =
        "L'indice de forme (0 à 100) est calculé uniquement à partir de faits observés : minutes jouées, buts, passes décisives, " +
        "cartons, niveau de la compétition et évolution de la valeur marchande, pondérés par récence (demi-vie de 45 jours sur 12 mois). " +
        "Pondération : temps de jeu 35 %, production décisive 35 %, dynamique de valeur 20 %, discipline 10 % (gardiens : 60 / 30 / 10). " +
        "Ce n'est pas la note d'un expert : c'est un indicateur reproductible et explicable.";

    public static string Euros(long v) => v switch
    {
        <= 0 => "inconnue",
        >= 1_000_000 => (v / 1_000_000.0).ToString(v >= 10_000_000 ? "0" : "0.#", Fr) + " M€",
        >= 1_000 => (v / 1_000.0).ToString("0", Fr) + " k€",
        _ => v.ToString(Fr) + " €"
    };

    private static string Percent(int p) => $"Meilleur que {p} % des joueurs ayant joué récemment (Observatoire).";

    /// <summary>Rapport d'un joueur suivi ; la fiche Observatoire (facultative) apporte matchs récents et composantes.</summary>
    public static DonneesJoueurPdf DepuisJoueur(Joueur j, FicheMonde? fiche = null)
    {
        var d = new DonneesJoueurPdf
        {
            Nom = j.Nom, Origine = j.Reel ? "Joueur réel suivi" : "Talent observé", Age = j.Age, Poste = j.Poste, Club = j.Club, Pays = j.Pays,
            ValeurEur = j.ValeurEur, Forme = j.Forme, Score = j.Score, Progression = j.TexteProgres, Delta = j.Delta,
            Buts = j.Carriere.Sum(s => s.Buts), PassesDecisives = j.Carriere.Sum(s => s.PassesDecisives), NbSaisons = j.Carriere.Count
        };
        if (j.Vitesse + j.Technique + j.Passes + j.Placement > 0)
            d.NotesObservation = new[] { j.Vitesse, j.Technique, j.Passes, j.Placement };

        if (j.Carriere.Count >= 1) d.CourbeNotes = j.Carriere.Select(s => (s.Periode, (double)s.Note)).ToList();
        foreach (var s in j.Carriere.AsEnumerable().Reverse())
            d.Saisons.Add(new[] { s.Periode, s.Club, s.Matchs.ToString(Fr), s.Buts.ToString(Fr), s.PassesDecisives.ToString(Fr), s.Note > 0 ? s.Note.ToString(Fr) : "—" });
        d.Commentaires = j.Commentaires.AsEnumerable().Reverse().Take(30).Select(c => (c.Date, c.Texte)).ToList();

        if (fiche != null) AppliquerFiche(d, fiche, completerIdentite: false);
        else if (j.Forme >= 0)
            d.TexteForme = $"Indice de forme réel : {j.Forme}/100" + (string.IsNullOrEmpty(j.SynchroLe) ? "." : $" (dernière synchronisation : {j.SynchroLe}).");
        else d.TexteForme = "Aucune forme réelle connue pour ce joueur : suivez-le depuis l'Observatoire mondial pour la calculer.";

        foreach (var c in NoteJeuVsReel.Comparaisons(j))
            d.NotesJeu.Add($"{c.JeuLibelle}{(c.Note.Edition.Length > 0 ? " " + c.Note.Edition : "")} ({c.Note.Date}) : {c.Note.Note}" +
                           (c.Note.Potentiel > 0 ? $" (potentiel {c.Note.Potentiel})" : "") +
                           $", soit un équivalent de {c.EquivalentIndice}/100. {c.Libelle}");
        if (d.NotesJeu.Count > 0) d.NotesJeu.Add("Règles de conversion : " + NoteJeuVsReel.Regle("EAFC") + " " + NoteJeuVsReel.Regle("FM"));
        return d;
    }

    /// <summary>Rapport d'un joueur de l'Observatoire (non suivi).</summary>
    public static DonneesJoueurPdf DepuisFicheMonde(FicheMonde fiche)
    {
        var l = fiche.Joueur;
        var d = new DonneesJoueurPdf
        {
            Nom = l.Nom, Origine = "Observatoire mondial", Age = l.Age, Poste = IndiceForme.PosteFr(l.Poste), Club = l.Club, Pays = l.Pays, ValeurEur = l.ValeurEur
        };
        AppliquerFiche(d, fiche, completerIdentite: true);
        return d;
    }

    private static void AppliquerFiche(DonneesJoueurPdf d, FicheMonde fiche, bool completerIdentite)
    {
        var l = fiche.Joueur;
        d.Forme = l.Indice;
        d.Percentile = l.Minutes > 0 ? l.Percentile : -1;
        d.DateReference = fiche.DateReference;
        d.TexteForme = (l.Minutes > 0
            ? $"{Percent(l.Percentile)} Sur 6 mois : {l.Matchs} matchs, {l.Minutes.ToString("N0", Fr)} minutes, {l.Buts} buts, {l.Passes} passes décisives."
            : "Aucune minute jouée dans la fenêtre récente des données : l'indice est plafonné.") + (fiche.DateReference.Length > 0 ? $" Données au {fiche.DateReference}." : "");
        d.Composantes = new()
        {
            ("Temps de jeu (35 %)", l.TempsDeJeu),
            (l.Poste == "Gardien" ? "Production (non utilisée)" : "Production décisive (35 %)", l.Production),
            ("Dynamique de valeur (20 %)", l.DynamiqueValeur),
            ("Discipline (10 %)", l.Discipline)
        };
        if (completerIdentite)
        {
            d.Buts = fiche.Saisons.Sum(s => s.Buts);
            d.PassesDecisives = fiche.Saisons.Sum(s => s.Passes);
            d.NbSaisons = fiche.Saisons.Count;
            d.EnteteSaisons = new[] { "Saison", "Club", "Matchs", "Buts", "PD", "Minutes" };
            foreach (var s in fiche.Saisons.TakeLast(10).Reverse())
                d.Saisons.Add(new[] { s.Saison, "—", s.Matchs.ToString(Fr), s.Buts.ToString(Fr), s.Passes.ToString(Fr), s.Minutes.ToString("N0", Fr) });
        }

        d.CourbeValeur = fiche.Valorisations.Select(v => (dynamic)v)
            .Select(v => (Date: (string)v.date, Valeur: (long)v.valeur))
            .Select(v => (v.Date.Length >= 7 ? v.Date[5..7] + "/" + v.Date[2..4] : v.Date, v.Valeur / 1_000_000.0)).ToList();

        d.DerniersMatchs = fiche.Apparitions.Select(a => (dynamic)a).Select(a => new[]
        {
            (string)a.date, ImportMonde.Lisible((string)a.competition), ((int)a.minutes).ToString(Fr) + "'",
            ((int)a.buts).ToString(Fr), ((int)a.passes).ToString(Fr),
            (int)a.rouges > 0 ? "Rouge" : (int)a.jaunes > 0 ? "Jaune" : "—"
        }).ToList();
    }
}
