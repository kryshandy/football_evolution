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
    public override string Titre => L.T("Pépites");
    public override string SousTitre => L.T("Jeunes joueurs en forme, sous-évalués ou en pleine progression");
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
        var pays = new List<U.Choix> { new("", L.T("Toutes nationalités")) };
        foreach (string p in filtres.pays) pays.Add(new U.Choix(p, p));
        var comps = new List<U.Choix> { new("", L.T("Toutes compétitions")) };
        foreach (var c in filtres.competitions) comps.Add(new U.Choix((string)c.id, $"{c.nom} ({c.pays})"));

        void Change(Func<FiltrePepites, FiltrePepites> f) { Filtre = f(Filtre); Tache.Lancer(Rafraichir); }
        var barre = U.Flux(10,
            U.Liste(new U.Choix[] { new("18", L.T("18 ans et -")), new("19", L.T("19 ans et -")), new("20", L.T("20 ans et -")), new("21", L.T("21 ans et -")), new("23", L.T("23 ans et -")) },
                Filtre.AgeMax.ToString(CultureInfo.InvariantCulture), v => Change(f => f with { AgeMax = int.Parse(v, CultureInfo.InvariantCulture) }), 140),
            U.Liste(Monde.Postes, Filtre.Poste ?? "", v => Change(f => f with { Poste = v.Length == 0 ? null : v }), 160),
            U.Liste(pays, Filtre.Pays ?? "", v => Change(f => f with { Pays = v.Length == 0 ? null : v }), 190),
            U.Liste(comps, Filtre.Competition ?? "", v => Change(f => f with { Competition = v.Length == 0 ? null : v }), 230),
            U.Liste(new U.Choix[] { new("0", L.T("Toute valeur")), new("1000000", "≤ 1 M€"), new("5000000", "≤ 5 M€"), new("10000000", "≤ 10 M€"), new("25000000", "≤ 25 M€") },
                Filtre.ValeurMax.ToString(CultureInfo.InvariantCulture), v => Change(f => f with { ValeurMax = long.Parse(v, CultureInfo.InvariantCulture) }), 150),
            U.Liste(new U.Choix[] { new("0", L.T("Tout temps de jeu")), new("180", L.T("≥ 180 min (6 mois)")), new("450", L.T("≥ 450 min")), new("900", L.T("≥ 900 min")) },
                Filtre.MinutesMin.ToString(CultureInfo.InvariantCulture), v => Change(f => f with { MinutesMin = int.Parse(v, CultureInfo.InvariantCulture) }), 190),
            U.Liste(new U.Choix[] { new("score", L.T("Trier : score pépite")), new("forme", L.T("Trier : forme")), new("rapport", L.T("Trier : forme/valeur")),
                new("progression", L.T("Trier : progression")), new("valeur", L.T("Trier : moins chers")), new("age", L.T("Trier : plus jeunes")) },
                Filtre.Tri, v => Change(f => f with { Tri = v }), 200),
            U.Bouton(L.T("Réinitialiser"), () => { Filtre = new FiltrePepites(); Shell.Recharger(); }, "BoutonFantome"));

        var formule = U.Carte(U.Pile(6,
            U.Section(L.T("Comment le score pépite est calculé")),
            U.T(ScorePepite.Formule, Theme.TailleSm, null, "Texte2"),
            U.T(L.T("Survolez le score d'un joueur pour voir son calcul détaillé. La forme est l'indice ScoutLink (minutes, production décisive, ") +
                L.T("valeur, discipline, niveau de compétition et, si ClubElo est actif, force des adversaires)."), Theme.TailleXs, null, "Texte2")), 16);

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
            new("#", "40"), new(L.T("Joueur"), "2.3*"), new(L.T("Âge"), "52", true, "age"), new(L.T("Poste"), "0.9*"),
            new(L.T("Score"), "80", true, "score"), new(L.T("Forme"), "80", true, "forme"), new(L.T("Forme/valeur"), "104", true, "rapport"),
            new(L.T("Progression"), "100", true, "progression"), new(L.T("Valeur"), "92", true, "valeur"), new("", "110")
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
                Tableau.Txt(L.T(j.Poste), "Texte2"),
                score,
                Monde.PuceForme(j.Indice),
                Tableau.Txt(d.RapportValeur.ToString(CultureInfo.InvariantCulture), d.RapportValeur >= 65 ? "Accent" : "Texte")
                    .Bulle(L.F("Forme {0} contre {1} attendue pour {2}", d.Forme, d.FormeAttendue, U.Euros(j.ValeurEur))),
                Tableau.Txt(d.Progression.ToString(CultureInfo.InvariantCulture), d.Progression >= 65 ? "Accent" : d.Progression <= 35 ? "Danger" : "Texte")
                    .Bulle(L.F("{0} min sur les 90 derniers jours contre {1} les 90 jours précédents", d.MinutesRecentes, d.MinutesAvant)),
                Tableau.Txt(U.Euros(j.ValeurEur), "Texte", true),
                BoutonSuivre(id, j.Nom));
        }

        _resultats.Children.Clear();
        _resultats.Children.Add(lignes.Count == 0
            ? U.Vide(Ic.Recherche, L.T("Aucune pépite"), L.T("Aucun joueur ne correspond à ces filtres. Élargissez l'âge, la valeur maximale ou le temps de jeu."))
            : U.Carte(t, 8));
        _resultats.Children.Add(U.Sous(L.F("{0} joueur(s) affiché(s) · 100 meilleurs selon le tri choisi", lignes.Count)).Marge(4, 10, 4, 0));
    }

    private static Button BoutonSuivre(long id, string nom)
    {
        var local = Shell.Depot.TrouverReel(ServiceMonde.PrefixeId + id.ToString(CultureInfo.InvariantCulture), null);
        if (local != null && local.Suivi)
        {
            var suivi = U.Bouton(L.T("Suivi"), () => Shell.Aller(() => new PageFicheJoueur(local.Id)), "BoutonFantome", Ic.EtoilePleine);
            suivi.ToolTip = L.T("Ouvrir ma fiche suivie");
            return suivi;
        }
        Button? b = null;
        b = U.BoutonAsync(L.T("Suivre"), async () =>
        {
            var j = await Task.Run(() => ServiceMonde.Suivre(id, Shell.Depot));
            if (j == null) { Notif.Erreur(L.T("Suivi impossible.")); return; }
            Notif.Info(L.F("{0} est suivi.", nom), L.T("Ouvrir"), () => Shell.Aller(() => new PageFicheJoueur(j.Id)));
            if (b != null) { b.Content = L.T("Suivi ✓"); b.ToolTip = L.T("Joueur suivi"); }
        }, "", Ic.Etoile);
        return b;
    }
}
