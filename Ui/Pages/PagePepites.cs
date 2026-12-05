using System.Globalization;
using System.Windows;
using System.Windows.Controls;

namespace ScoutLink.Ui.Pages;

/// <summary>
/// Détecteur de pépites : jeunes joueurs dont la forme dépasse ce que laisse attendre leur valeur
/// marchande et/ou dont le temps de jeu progresse. Score 0-100 expliqué (formule et détail par joueur).
/// </summary>
public sealed class PagePepites : PageBase
{
    public override string Titre => "Pépites";
    public override string SousTitre => "Jeunes joueurs en forme, sous-évalués ou en pleine progression";
    public override string Cle => "pepites";

    /// <summary>Filtre mémorisé pendant la session.</summary>
    public static FiltrePepites Filtre { get; set; } = new();

    private readonly StackPanel _resultats = new();
    private int _generation;

    public override async Task ChargerAsync()
    {
        if (!ServiceMonde.Base.Existe) { Contenu(MondeClubs.SansDonnees(Shell)); return; }
        dynamic filtres = await Task.Run(ServiceMonde.Base.Filtres);
        if (!ReferenceEquals(Shell.PageCourante, this)) return;
        var pays = new List<U.Choix> { new("", "Toutes nationalités") };
        foreach (string p in filtres.pays) pays.Add(new U.Choix(p, p));
        var comps = new List<U.Choix> { new("", "Toutes compétitions") };
        foreach (var c in filtres.competitions) comps.Add(new U.Choix((string)c.id, $"{c.nom} ({c.pays})"));

        void Change(Func<FiltrePepites, FiltrePepites> f) { Filtre = f(Filtre); Tache.Lancer(Rafraichir); }
        var barre = U.Flux(10,
            U.Liste(new U.Choix[] { new("18", "18 ans et -"), new("19", "19 ans et -"), new("20", "20 ans et -"), new("21", "21 ans et -"), new("23", "23 ans et -") },
                Filtre.AgeMax.ToString(CultureInfo.InvariantCulture), v => Change(f => f with { AgeMax = int.Parse(v, CultureInfo.InvariantCulture) }), 140),
            U.Liste(Monde.Postes, Filtre.Poste ?? "", v => Change(f => f with { Poste = v.Length == 0 ? null : v }), 160),
            U.Liste(pays, Filtre.Pays ?? "", v => Change(f => f with { Pays = v.Length == 0 ? null : v }), 190),
            U.Liste(comps, Filtre.Competition ?? "", v => Change(f => f with { Competition = v.Length == 0 ? null : v }), 230),
            U.Liste(new U.Choix[] { new("0", "Toute valeur"), new("1000000", "≤ 1 M€"), new("5000000", "≤ 5 M€"), new("10000000", "≤ 10 M€"), new("25000000", "≤ 25 M€") },
                Filtre.ValeurMax.ToString(CultureInfo.InvariantCulture), v => Change(f => f with { ValeurMax = long.Parse(v, CultureInfo.InvariantCulture) }), 150),
            U.Liste(new U.Choix[] { new("0", "Tout temps de jeu"), new("180", "≥ 180 min (6 mois)"), new("450", "≥ 450 min"), new("900", "≥ 900 min") },
                Filtre.MinutesMin.ToString(CultureInfo.InvariantCulture), v => Change(f => f with { MinutesMin = int.Parse(v, CultureInfo.InvariantCulture) }), 190),
            U.Liste(new U.Choix[] { new("score", "Trier : score pépite"), new("forme", "Trier : forme"), new("rapport", "Trier : forme/valeur"),
                new("progression", "Trier : progression"), new("valeur", "Trier : moins chers"), new("age", "Trier : plus jeunes") },
                Filtre.Tri, v => Change(f => f with { Tri = v }), 200),
            U.Bouton("Réinitialiser", () => { Filtre = new FiltrePepites(); Shell.Recharger(); }, "BoutonFantome"));

        var formule = U.Carte(U.Pile(6,
            U.Section("Comment le score pépite est calculé"),
            U.T(ScorePepite.Formule, Theme.TailleSm, null, "Texte2"),
            U.T("Survolez le score d'un joueur pour voir son calcul détaillé. La forme est l'indice ScoutLink (minutes, production décisive, " +
                "valeur, discipline, niveau de compétition et, si ClubElo est actif, force des adversaires).", Theme.TailleXs, null, "Texte2")), 16);

        Contenu(U.Pile(16, barre.Repere("pepites.filtres"), formule.Repere("pepites.formule"), _resultats.Repere("pepites.liste")));
        await Rafraichir();
    }

    private async Task Rafraichir()
    {
        int g = ++_generation;
        var f = Filtre;
        var lignes = await Task.Run(() => ServiceMonde.Base.Pepites(f));
        if (g != _generation || !ReferenceEquals(Shell.PageCourante, this)) return;

        var t = new Tableau(new Colonne[]
        {
            new("#", "40"), new("Joueur", "2.3*"), new("Âge", "52", true, "age"), new("Poste", "0.9*"),
            new("Score", "80", true, "score"), new("Forme", "80", true, "forme"), new("Forme/valeur", "104", true, "rapport"),
            new("Progression", "100", true, "progression"), new("Valeur", "92", true, "valeur"), new("", "110")
        }, f.Tri);
        t.TriDemande += (cle, _) => { Filtre = Filtre with { Tri = cle }; Tache.Lancer(Rafraichir); };
        int rang = 1;
        foreach (var p in lignes)
        {
            var j = p.Joueur;
            var d = p.Detail;
            long id = j.Id;
            var score = U.Pastille(d.Score.ToString(CultureInfo.InvariantCulture), Theme.CleNiveau(d.Score), d.Score >= 70 ? Ic.Etoile : null).Bulle(d.Explication);
            t.Ajouter(() => Shell.Aller(() => new PageFicheMonde(id)),
                Tableau.Txt(rang++.ToString(CultureInfo.InvariantCulture), "Texte2"),
                U.Ligne(10, U.Avatar(j.Nom, j.Photo, 30), Tableau.DeuxLignes(j.Nom, $"{j.Club} · {j.Pays}")),
                Tableau.Txt(j.Age > 0 ? j.Age.ToString(CultureInfo.InvariantCulture) : "—"),
                Tableau.Txt(j.Poste, "Texte2"),
                score,
                Monde.PuceForme(j.Indice),
                Tableau.Txt(d.RapportValeur.ToString(CultureInfo.InvariantCulture), d.RapportValeur >= 65 ? "Accent" : "Texte")
                    .Bulle($"Forme {d.Forme} contre {d.FormeAttendue} attendue pour {U.Euros(j.ValeurEur)}"),
                Tableau.Txt(d.Progression.ToString(CultureInfo.InvariantCulture), d.Progression >= 65 ? "Accent" : d.Progression <= 35 ? "Danger" : "Texte")
                    .Bulle($"{d.MinutesRecentes} min sur les 90 derniers jours contre {d.MinutesAvant} les 90 jours précédents"),
                Tableau.Txt(U.Euros(j.ValeurEur), "Texte", true),
                BoutonSuivre(id, j.Nom));
        }

        _resultats.Children.Clear();
        _resultats.Children.Add(lignes.Count == 0
            ? U.Vide(Ic.Recherche, "Aucune pépite", "Aucun joueur ne correspond à ces filtres. Élargissez l'âge, la valeur maximale ou le temps de jeu.")
            : U.Carte(t, 8));
        _resultats.Children.Add(U.Sous($"{lignes.Count} joueur(s) affiché(s) · 100 meilleurs selon le tri choisi").Marge(4, 10, 4, 0));
    }

    private static Button BoutonSuivre(long id, string nom)
    {
        var local = Shell.Depot.TrouverReel(ServiceMonde.PrefixeId + id.ToString(CultureInfo.InvariantCulture), null);
        if (local != null && local.Suivi)
        {
            var suivi = U.Bouton("Suivi", () => Shell.Aller(() => new PageFicheJoueur(local.Id)), "BoutonFantome", Ic.EtoilePleine);
            suivi.ToolTip = "Ouvrir ma fiche suivie";
            return suivi;
        }
        Button? b = null;
        b = U.BoutonAsync("Suivre", async () =>
        {
            var j = await Task.Run(() => ServiceMonde.Suivre(id, Shell.Depot));
            if (j == null) { Notif.Erreur("Suivi impossible."); return; }
            Notif.Info(nom + " est suivi.", "Ouvrir", () => Shell.Aller(() => new PageFicheJoueur(j.Id)));
            if (b != null) { b.Content = "Suivi ✓"; b.ToolTip = "Joueur suivi"; }
        }, "", Ic.Etoile);
        return b;
    }
}
