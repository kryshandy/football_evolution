using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace ScoutLink.Ui.Pages;

/// <summary>Éléments partagés des pages Clubs et Compétitions.</summary>
internal static class MondeClubs
{
    public static readonly CultureInfo Fr = CultureInfo.GetCultureInfo("fr-FR");

    public static bool EloVisible => Config.MondeClubElo;

    public static string Elo(double? elo) => elo is double e && EloVisible ? e.ToString("0", Fr) : "—";

    public static string Moyenne(double v) => v > 0 ? v.ToString("0", Fr) : "—";

    public static UIElement Kpi(string valeur, string libelle, string glyphe) => U.Carte(U.Grille("*,Auto", 0,
        U.Pile(2, U.Nombre(valeur, 26), U.Sous(libelle)), U.Icone(glyphe, 20, "Texte2").Col(1)), 16);

    public static UIElement SansDonnees(FenetrePrincipale f) =>
        U.Vide(Ic.Monde, "Aucune donnée réelle", "Téléchargez d'abord les données de l'Observatoire depuis le tableau de bord.",
            U.Bouton("Ouvrir le tableau de bord", () => f.Aller(() => new PageAccueil()), "BoutonPrimaire"));

    /// <summary>Tableau de clubs (clic → fiche club).</summary>
    public static Tableau TableauClubs(IReadOnlyList<ResumeClub> clubs, FenetrePrincipale f, bool afficherCompetition, string? tri = null, Action<string>? trier = null)
    {
        var cols = new List<Colonne> { new("#", "40"), new("Club", "2*") };
        if (afficherCompetition) cols.Add(new("Compétition", "1.3*"));
        cols.AddRange(new Colonne[]
        {
            new("Joueurs", "70", true), new("Forme moy.", "92", true, "forme"), new("Valeur effectif", "120", true, "valeur"),
            new("Âge moy.", "80", true), new("Elo", "70", true, EloVisible ? "elo" : null), new("Rang Elo", "84", true)
        });
        var t = new Tableau(cols, tri);
        if (trier != null) t.TriDemande += (cle, _) => trier(cle);
        int rang = 1;
        foreach (var c in clubs)
        {
            long id = c.Id;
            var cellules = new List<UIElement>
            {
                Tableau.Txt(rang++.ToString(CultureInfo.InvariantCulture), "Texte2"),
                Tableau.DeuxLignes(c.Nom, c.Pays)
            };
            if (afficherCompetition) cellules.Add(Tableau.Txt(c.Competition, "Texte2"));
            cellules.AddRange(new UIElement[]
            {
                Tableau.Txt(c.Joueurs.ToString(CultureInfo.InvariantCulture)),
                c.FormeMoyenne > 0 ? Monde.PuceForme((int)Math.Round(c.FormeMoyenne)) : Tableau.Txt("—", "Texte2"),
                Tableau.Txt(U.Euros(c.ValeurTotale), "Texte", true),
                Tableau.Txt(c.AgeMoyen > 0 ? c.AgeMoyen.ToString("0.0", Fr) : "—", "Texte2"),
                Tableau.Txt(Elo(c.Elo)),
                Tableau.Txt(c.RangElo is int r && EloVisible ? "n° " + r.ToString(Fr) : "—", "Texte2").Bulle("Rang mondial ClubElo")
            });
            t.Ajouter(() => f.Aller(() => new PageClub(id)), cellules.ToArray());
        }
        return t;
    }

    public static IEnumerable<ResumeClub> Trier(IEnumerable<ResumeClub> clubs, string tri) => tri switch
    {
        "valeur" => clubs.OrderByDescending(c => c.ValeurTotale),
        "elo" => clubs.OrderByDescending(c => c.Elo ?? 0).ThenByDescending(c => c.ValeurTotale),
        _ => clubs.OrderByDescending(c => c.FormeMoyenne).ThenByDescending(c => c.ValeurTotale)
    };
}

/// <summary>Liste et recherche des championnats et des clubs de l'Observatoire.</summary>
public sealed class PageClubsCompetitions : PageBase
{
    public override string Titre => "Clubs & championnats";
    public override string SousTitre => "Forme moyenne, valeur des effectifs et force Elo des clubs réels";
    public override string Cle => "clubs";

    private static string _recherche = "";
    private readonly StackPanel _clubs = new();
    private readonly DispatcherTimer _delai = new() { Interval = TimeSpan.FromMilliseconds(300) };
    private int _generation;

    public override async Task ChargerAsync()
    {
        if (!ServiceMonde.Base.Existe) { Contenu(MondeClubs.SansDonnees(Shell)); return; }
        Chargement("Lecture des championnats…");
        var comps = await Task.Run(() => ServiceMonde.Base.Competitions());
        if (!ReferenceEquals(Shell.PageCourante, this)) return;

        var recherche = U.Champ("Rechercher un club…", _recherche, 320);
        recherche.TextChanged += (_, _) => { _delai.Stop(); _delai.Start(); };
        _delai.Tick += (_, _) => { _delai.Stop(); _recherche = recherche.Text; Tache.Lancer(RafraichirClubs); };

        var t = new Tableau(new Colonne[]
        {
            new("Championnat", "2*"), new("Pays", "1.2*"), new("Clubs", "70", true), new("Joueurs", "80", true),
            new("Forme moy.", "92", true), new("Valeur totale", "120", true), new("Elo moyen", "92", true)
        });
        foreach (var c in comps)
        {
            string id = c.Id;
            t.Ajouter(() => Shell.Aller(() => new PageCompetition(id)),
                Tableau.Txt(c.Nom, "Texte", true), Tableau.Txt(c.Pays.Length > 0 ? c.Pays : "—", "Texte2"),
                Tableau.Txt(c.Clubs.ToString(CultureInfo.InvariantCulture)), Tableau.Txt(c.Joueurs.ToString("N0", MondeClubs.Fr)),
                c.FormeMoyenne > 0 ? Monde.PuceForme((int)Math.Round(c.FormeMoyenne)) : Tableau.Txt("—", "Texte2"),
                Tableau.Txt(U.Euros(c.ValeurTotale), "Texte", true), Tableau.Txt(MondeClubs.Elo(c.EloMoyen)));
        }
        var meta = ServiceMonde.Base.Meta();
        string noteElo = !Config.MondeClubElo ? "ClubElo est désactivé dans les paramètres."
            : meta.TryGetValue("clubelo_date", out var de)
                ? $"Force Elo : ClubElo (clubelo.com) au {de} · {meta.GetValueOrDefault("clubelo_clubs", "0")} clubs associés" +
                  (meta.TryGetValue("clubelo_taux_grands", out var tx) && tx.Length > 0 ? $" ({tx} % des clubs des 5 grands championnats)." : ".")
                : "Force Elo indisponible : actualisez les données pour télécharger ClubElo.";

        Contenu(U.Pile(18,
            U.Carte(U.Pile(10, U.Section("Rechercher un club"), recherche, _clubs), 16).Repere("clubs.recherche"),
            U.Carte(U.Pile(10, U.Section("Championnats"), t.Nombre > 0 ? t : U.Sous("Aucun championnat dans les données."),
                U.T("Forme moyenne : indice de forme moyen des joueurs de l'effectif ayant joué récemment. " + noteElo, Theme.TailleXs, null, "Texte2")), 8)));
        await RafraichirClubs();
    }

    private async Task RafraichirClubs()
    {
        int g = ++_generation;
        string q = _recherche;
        var clubs = await Task.Run(() => ServiceMonde.Base.RechercherClubs(q, q.Trim().Length == 0 ? 20 : 50));
        if (g != _generation || !ReferenceEquals(Shell.PageCourante, this)) return;
        _clubs.Children.Clear();
        _clubs.Children.Add(U.Sous(q.Trim().Length == 0 ? "Les 20 effectifs les plus valorisés :" : $"{clubs.Count} club(s) trouvé(s)"));
        _clubs.Children.Add(clubs.Count == 0 ? U.Sous("Aucun club ne correspond.") : MondeClubs.TableauClubs(clubs, Shell, true));
    }
}

/// <summary>Un championnat : classement des clubs (forme moyenne, valeur, Elo) et meilleurs joueurs.</summary>
public sealed class PageCompetition : PageBase
{
    private readonly string _id;
    private string _tri = "forme";
    public PageCompetition(string id) { _id = id; }
    public override string Titre => "Championnat";
    public override string Cle => "clubs";

    public override async Task ChargerAsync()
    {
        if (!ServiceMonde.Base.Existe) { Contenu(MondeClubs.SansDonnees(Shell)); return; }
        Chargement();
        var (comp, clubs, meilleurs) = await Task.Run(() =>
        {
            var b = ServiceMonde.Base;
            return (b.Competitions().FirstOrDefault(c => c.Id == _id), b.Clubs(_id), b.MeilleursJoueurs(_id, 12));
        });
        if (!ReferenceEquals(Shell.PageCourante, this)) return;
        if (comp == null)
        {
            Contenu(U.Vide(Ic.Trophee, "Championnat introuvable", "Ce championnat n'a pas d'effectif actuel dans les données importées."));
            return;
        }
        Shell.DefinirTitre(comp.Nom, comp.Pays);

        var kpis = U.Grille("*,*,*,*", 14,
            MondeClubs.Kpi(comp.Clubs.ToString(CultureInfo.InvariantCulture), "clubs", Ic.Trophee),
            MondeClubs.Kpi(U.Euros(comp.ValeurTotale), "valeur totale des effectifs", Ic.Graphique),
            MondeClubs.Kpi(MondeClubs.Moyenne(comp.FormeMoyenne), "forme moyenne des joueurs", Ic.Hausse),
            MondeClubs.Kpi(MondeClubs.Elo(comp.EloMoyen), "Elo moyen (ClubElo)", Ic.Monde));

        var zoneClubs = new Border();
        void Afficher()
        {
            var tries = MondeClubs.Trier(clubs, _tri).ToList();
            zoneClubs.Child = MondeClubs.TableauClubs(tries, Shell, false, _tri, cle => { _tri = cle; Afficher(); });
        }
        Afficher();
        var segments = U.Segments(
            U.Segment("Forme moyenne", "tri-comp", _tri == "forme", () => { _tri = "forme"; Afficher(); }),
            U.Segment("Valeur", "tri-comp", _tri == "valeur", () => { _tri = "valeur"; Afficher(); }),
            U.Segment("Elo", "tri-comp", _tri == "elo", () => { _tri = "elo"; Afficher(); }));

        var top = clubs.OrderByDescending(c => c.FormeMoyenne).Take(10).ToList();
        UIElement graphique = top.Count > 0
            ? new Barres(top.Select(c => c.Nom.Length > 12 ? c.Nom[..11] + "…" : c.Nom).ToList(),
                new (string, string, IReadOnlyList<double>)[] { ("Forme moyenne", "Serie1", top.Select(c => Math.Round(c.FormeMoyenne)).ToList()) }, 220)
            : U.Sous("Aucun club.");

        var liste = new StackPanel();
        int i = 1;
        foreach (var j in meilleurs) liste.Children.Add(Monde.LigneJoueur(j, i++, "Forme " + j.Indice, Theme.CleNiveau(j.Indice), Shell));
        if (meilleurs.Count == 0) liste.Children.Add(U.Sous("Aucun joueur avec assez de temps de jeu (≥ 450 min)."));
        var voirTout = U.Bouton("Voir tout", () =>
        {
            PageClassement.Filtre = PageClassement.Filtre with { Competition = _id, Tri = "forme", Page = 1 };
            Shell.Aller(() => new PageClassement());
        }, "BoutonFantome");

        Contenu(U.Pile(18, kpis,
            U.Grille("1.6*,*", 18,
                U.Carte(U.Pile(12, U.Grille("*,Auto", 0, U.Section("Classement des clubs"), segments.Col(1)), zoneClubs), 12),
                U.Pile(18,
                    U.Carte(U.Pile(10, U.Section("Forme moyenne — 10 meilleurs clubs"), graphique), 16),
                    U.Carte(U.Pile(10, U.Grille("*,Auto", 0, U.Section("Meilleurs joueurs du championnat"), voirTout.Col(1)), liste), 16)))));
    }
}

/// <summary>Un club : effectif avec la forme de chaque joueur, valeur, âge moyen, Elo, répartition par poste.</summary>
public sealed class PageClub : PageBase
{
    private readonly long _id;
    public PageClub(long id) { _id = id; }
    public override string Titre => "Club";
    public override string Cle => "clubs";

    public override async Task ChargerAsync()
    {
        if (!ServiceMonde.Base.Existe) { Contenu(MondeClubs.SansDonnees(Shell)); return; }
        Chargement();
        var fiche = await Task.Run(() => ServiceMonde.Base.Club(_id));
        if (!ReferenceEquals(Shell.PageCourante, this)) return;
        if (fiche == null)
        {
            Contenu(U.Vide(Ic.Trophee, "Club introuvable", "Ce club n'existe pas (ou plus) dans les données importées."));
            return;
        }
        var c = fiche.Club;
        Shell.DefinirTitre(c.Nom, c.Competition);

        var lienCompetition = U.T(c.Competition.Length > 0 ? c.Competition : "—", Theme.TailleLg, FontWeights.SemiBold, "Accent");
        if (c.CompetitionId.Length > 0)
        {
            string comp = c.CompetitionId;
            U.Lien(lienCompetition, () => Shell.Aller(() => new PageCompetition(comp)));
            lienCompetition.ToolTip = "Ouvrir le championnat";
        }
        string elo = MondeClubs.Elo(c.Elo);
        string rangs = c.RangElo is int r && MondeClubs.EloVisible
            ? $"n° {r.ToString(MondeClubs.Fr)} mondial" + (c.RangEloPays is int rp ? $" · n° {rp.ToString(MondeClubs.Fr)} du pays" : "")
            : MondeClubs.EloVisible ? "non associé à ClubElo" : "ClubElo désactivé";

        var entete = U.Carte(U.Pile(12,
            U.Titre(c.Nom, Theme.Taille3Xl),
            U.Ligne(10, lienCompetition, c.Pays.Length > 0 ? U.Pastille(c.Pays, "Info") : null),
            U.Grille("*,*,*,*", 14,
                MondeClubs.Kpi(MondeClubs.Moyenne(c.FormeMoyenne), "forme moyenne (joueurs actifs)", Ic.Hausse),
                MondeClubs.Kpi(U.Euros(c.ValeurTotale), "valeur de l'effectif", Ic.Graphique),
                MondeClubs.Kpi(c.AgeMoyen > 0 ? c.AgeMoyen.ToString("0.0", MondeClubs.Fr) + " ans" : "—", "âge moyen", Ic.Personne),
                MondeClubs.Kpi(elo, "Elo · " + rangs, Ic.Monde))), 22);

        // ---- Répartition par poste
        UIElement postes = fiche.Postes.Count > 0
            ? new Barres(fiche.Postes.Select(p => p.Poste).ToList(),
                new (string, string, IReadOnlyList<double>)[] { ("Joueurs", "Serie1", fiche.Postes.Select(p => (double)p.Nombre).ToList()) }, 220)
            : U.Sous("Effectif inconnu.");

        // ---- Meilleurs joueurs du moment
        var meilleurs = new StackPanel();
        int i = 1;
        foreach (var j in fiche.Effectif.Where(j => j.Minutes > 0).Take(5))
            meilleurs.Children.Add(Monde.LigneJoueur(j, i++, "Forme " + j.Indice, Theme.CleNiveau(j.Indice), Shell));
        if (meilleurs.Children.Count == 0) meilleurs.Children.Add(U.Sous("Aucun joueur n'a joué récemment."));

        // ---- Effectif
        var t = new Tableau(new Colonne[]
        {
            new("Joueur", "2.4*"), new("Âge", "52", true), new("Poste", "0.9*"), new("Forme", "86", true),
            new("Valeur", "92", true), new("12 mois", "84", true), new("Matchs", "64", true), new("Buts", "56", true), new("PD", "50", true)
        });
        foreach (var j in fiche.Effectif)
        {
            long id = j.Id;
            t.Ajouter(() => Shell.Aller(() => new PageFicheMonde(id)),
                U.Ligne(10, U.Avatar(j.Nom, j.Photo, 30), Tableau.DeuxLignes(j.Nom, $"{j.Pays}{(string.IsNullOrEmpty(j.SousPoste) ? "" : " · " + j.SousPoste)}")),
                Tableau.Txt(j.Age > 0 ? j.Age.ToString(CultureInfo.InvariantCulture) : "—"),
                Tableau.Txt(j.Poste, "Texte2"),
                Monde.PuceForme(j.Indice),
                Tableau.Txt(U.Euros(j.ValeurEur), "Texte", true),
                Monde.Variation(j.VariationValeurPct),
                Tableau.Txt(j.Matchs.ToString(CultureInfo.InvariantCulture)),
                Tableau.Txt(j.Buts.ToString(CultureInfo.InvariantCulture)),
                Tableau.Txt(j.Passes.ToString(CultureInfo.InvariantCulture)));
        }

        Contenu(U.Pile(18, entete,
            U.Grille("*,*", 18,
                U.Carte(U.Pile(10, U.Section("Répartition par poste"), postes), 16),
                U.Carte(U.Pile(10, U.Section("En forme en ce moment"), meilleurs), 16)),
            U.Carte(U.Pile(10, U.Section($"Effectif ({fiche.Effectif.Count} joueurs)"),
                t.Nombre > 0 ? t : U.Sous("Aucun joueur actuel dans les données."),
                U.T("Matchs, buts et PD sur les 6 derniers mois des données (au " + fiche.DateReference + "). Effectif : joueurs rattachés au club dont la dernière saison est récente.",
                    Theme.TailleXs, null, "Texte2")), 12)));
    }
}
