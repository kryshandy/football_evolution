using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace ScoutLink.Ui.Pages;

/// <summary>Éléments partagés des pages Clubs et Compétitions.</summary>
internal static class MondeClubs
{
    public static CultureInfo Fr => L.Culture;

    public static bool EloVisible => Config.MondeClubElo;

    public static string Elo(double? elo) => elo is double e && EloVisible ? e.ToString("0", Fr) : "—";

    public static string Moyenne(double v) => v > 0 ? v.ToString("0", Fr) : "—";

    public static UIElement Kpi(string valeur, string libelle, string glyphe) => U.Carte(U.Grille("*,Auto", 0,
        U.Pile(2, U.Nombre(valeur, 26), U.Sous(libelle)), U.Icone(glyphe, 20, "Texte2").Col(1)), 16);

    public static UIElement SansDonnees(FenetrePrincipale f) =>
        U.Vide(Ic.Monde, L.T("Aucune donnée réelle"), L.T("Téléchargez d'abord les données de l'Observatoire depuis le tableau de bord."),
            U.Bouton(L.T("Ouvrir le tableau de bord"), () => f.Aller(() => new PageAccueil()), "BoutonPrimaire"));

    /// <summary>Tableau de clubs (clic → fiche club).</summary>
    public static Tableau TableauClubs(IReadOnlyList<ResumeClub> clubs, FenetrePrincipale f, bool afficherCompetition, string? tri = null, Action<string>? trier = null)
    {
        var cols = new List<Colonne> { new("#", "40"), new(L.T("Club"), "2*") };
        if (afficherCompetition) cols.Add(new(L.T("Compétition"), "1.3*"));
        cols.AddRange(new Colonne[]
        {
            new(L.T("Joueurs"), "70", true), new(L.T("Forme moy."), "92", true, "forme"), new(L.T("Valeur effectif"), "120", true, "valeur"),
            new(L.T("Âge moy."), "80", true), new(L.T("Elo"), "70", true, EloVisible ? "elo" : null), new(L.T("Rang Elo"), "84", true)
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
                Tableau.Txt(c.RangElo is int r && EloVisible ? "n° " + r.ToString(Fr) : "—", "Texte2").Bulle(L.T("Rang mondial ClubElo"))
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
    public override string Titre => L.T("Clubs & championnats");
    public override string SousTitre => L.T("Forme moyenne, valeur des effectifs et force Elo des clubs réels");
    public override string Cle => "clubs";

    private static string _recherche = "";
    private readonly StackPanel _clubs = new();
    private readonly DispatcherTimer _delai = new() { Interval = TimeSpan.FromMilliseconds(300) };
    private int _generation;

    public override async Task ChargerAsync()
    {
        if (!ServiceMonde.Base.Existe) { Contenu(MondeClubs.SansDonnees(Shell)); return; }
        Chargement(L.T("Lecture des championnats…"));
        var comps = await Task.Run(() => ServiceMonde.Base.Competitions());
        if (!ReferenceEquals(Shell.PageCourante, this)) return;

        var recherche = U.Champ(L.T("Rechercher un club…"), _recherche, 320);
        recherche.TextChanged += (_, _) => { _delai.Stop(); _delai.Start(); };
        _delai.Tick += (_, _) => { _delai.Stop(); _recherche = recherche.Text; Tache.Lancer(RafraichirClubs); };

        var t = new Tableau(new Colonne[]
        {
            new(L.T("Championnat"), "2*"), new(L.T("Pays"), "1.2*"), new(L.T("Clubs"), "70", true), new(L.T("Joueurs"), "80", true),
            new(L.T("Forme moy."), "92", true), new(L.T("Valeur totale"), "120", true), new(L.T("Elo moyen"), "92", true)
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
        string noteElo = !Config.MondeClubElo ? L.T("ClubElo est désactivé dans les paramètres.")
            : meta.TryGetValue("clubelo_date", out var de)
                ? L.F("Force Elo : ClubElo (clubelo.com) au {0} · {1} clubs associés", de, meta.GetValueOrDefault("clubelo_clubs", "0")) +
                  (meta.TryGetValue("clubelo_taux_grands", out var tx) && tx.Length > 0 ? L.F(" ({0} % des clubs des 5 grands championnats).", tx) : ".")
                : L.T("Force Elo indisponible : actualisez les données pour télécharger ClubElo.");

        Contenu(U.Pile(18,
            U.Carte(U.Pile(10, U.Section(L.T("Rechercher un club")), recherche, _clubs), 16).Repere("clubs.recherche"),
            U.Carte(U.Pile(10, U.Section(L.T("Championnats")), t.Nombre > 0 ? t : U.Sous(L.T("Aucun championnat dans les données.")),
                U.T(L.T("Forme moyenne : indice de forme moyen des joueurs de l'effectif ayant joué récemment. ") + noteElo, Theme.TailleXs, null, "Texte2")), 8)));
        await RafraichirClubs();
    }

    private async Task RafraichirClubs()
    {
        int g = ++_generation;
        string q = _recherche;
        var clubs = await Task.Run(() => ServiceMonde.Base.RechercherClubs(q, q.Trim().Length == 0 ? 20 : 50));
        if (g != _generation || !ReferenceEquals(Shell.PageCourante, this)) return;
        _clubs.Children.Clear();
        _clubs.Children.Add(U.Sous(q.Trim().Length == 0 ? L.T("Les 20 effectifs les plus valorisés :") : L.F("{0} club(s) trouvé(s)", clubs.Count)));
        _clubs.Children.Add(clubs.Count == 0 ? U.Sous(L.T("Aucun club ne correspond.")) : MondeClubs.TableauClubs(clubs, Shell, true));
    }
}

/// <summary>Un championnat : classement des clubs (forme moyenne, valeur, Elo) et meilleurs joueurs.</summary>
public sealed class PageCompetition : PageBase
{
    private readonly string _id;
    private string _tri = "forme";
    public PageCompetition(string id) { _id = id; }
    public override string Titre => L.T("Championnat");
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
            Contenu(U.Vide(Ic.Trophee, L.T("Championnat introuvable"), L.T("Ce championnat n'a pas d'effectif actuel dans les données importées.")));
            return;
        }
        Shell.DefinirTitre(comp.Nom, comp.Pays);

        var kpis = U.Grille("*,*,*,*", 14,
            MondeClubs.Kpi(comp.Clubs.ToString(CultureInfo.InvariantCulture), "clubs", Ic.Trophee),
            MondeClubs.Kpi(U.Euros(comp.ValeurTotale), L.T("valeur totale des effectifs"), Ic.Graphique),
            MondeClubs.Kpi(MondeClubs.Moyenne(comp.FormeMoyenne), L.T("forme moyenne des joueurs"), Ic.Hausse),
            MondeClubs.Kpi(MondeClubs.Elo(comp.EloMoyen), L.T("Elo moyen (ClubElo)"), Ic.Monde));

        var zoneClubs = new Border();
        void Afficher()
        {
            var tries = MondeClubs.Trier(clubs, _tri).ToList();
            zoneClubs.Child = MondeClubs.TableauClubs(tries, Shell, false, _tri, cle => { _tri = cle; Afficher(); });
        }
        Afficher();
        var segments = U.Segments(
            U.Segment(L.T("Forme moyenne"), "tri-comp", _tri == "forme", () => { _tri = "forme"; Afficher(); }),
            U.Segment(L.T("Valeur"), "tri-comp", _tri == "valeur", () => { _tri = "valeur"; Afficher(); }),
            U.Segment(L.T("Elo"), "tri-comp", _tri == "elo", () => { _tri = "elo"; Afficher(); }));

        var top = clubs.OrderByDescending(c => c.FormeMoyenne).Take(10).ToList();
        UIElement graphique = top.Count > 0
            ? new Barres(top.Select(c => c.Nom.Length > 12 ? c.Nom[..11] + "…" : c.Nom).ToList(),
                new (string, string, IReadOnlyList<double>)[] { (L.T("Forme moyenne"), "Serie1", top.Select(c => Math.Round(c.FormeMoyenne)).ToList()) }, 220)
            : U.Sous(L.T("Aucun club."));

        var liste = new StackPanel();
        int i = 1;
        foreach (var j in meilleurs) liste.Children.Add(Monde.LigneJoueur(j, i++, L.F("Forme {0}", j.Indice), Theme.CleNiveau(j.Indice), Shell));
        if (meilleurs.Count == 0) liste.Children.Add(U.Sous(L.T("Aucun joueur avec assez de temps de jeu (≥ 450 min).")));
        var voirTout = U.Bouton(L.T("Voir tout"), () =>
        {
            PageClassement.Filtre = PageClassement.Filtre with { Competition = _id, Tri = "forme", Page = 1 };
            Shell.Aller(() => new PageClassement());
        }, "BoutonFantome");

        Contenu(U.Pile(18, kpis,
            U.Grille("1.6*,*", 18,
                U.Carte(U.Pile(12, U.Grille("*,Auto", 0, U.Section(L.T("Classement des clubs")), segments.Col(1)), zoneClubs), 12),
                U.Pile(18,
                    U.Carte(U.Pile(10, U.Section(L.T("Forme moyenne — 10 meilleurs clubs")), graphique), 16),
                    U.Carte(U.Pile(10, U.Grille("*,Auto", 0, U.Section(L.T("Meilleurs joueurs du championnat")), voirTout.Col(1)), liste), 16)))));
    }
}

/// <summary>Un club : effectif avec la forme de chaque joueur, valeur, âge moyen, Elo, répartition par poste.</summary>
public sealed class PageClub : PageBase
{
    private readonly long _id;
    public PageClub(long id) { _id = id; }
    public override string Titre => L.T("Club");
    public override string Cle => "clubs";

    public override async Task ChargerAsync()
    {
        if (!ServiceMonde.Base.Existe) { Contenu(MondeClubs.SansDonnees(Shell)); return; }
        Chargement();
        var fiche = await Task.Run(() => ServiceMonde.Base.Club(_id));
        if (!ReferenceEquals(Shell.PageCourante, this)) return;
        if (fiche == null)
        {
            Contenu(U.Vide(Ic.Trophee, L.T("Club introuvable"), L.T("Ce club n'existe pas (ou plus) dans les données importées.")));
            return;
        }
        var c = fiche.Club;
        Shell.DefinirTitre(c.Nom, c.Competition);

        var lienCompetition = U.T(c.Competition.Length > 0 ? c.Competition : "—", Theme.TailleLg, FontWeights.SemiBold, "Accent");
        if (c.CompetitionId.Length > 0)
        {
            string comp = c.CompetitionId;
            U.Lien(lienCompetition, () => Shell.Aller(() => new PageCompetition(comp)));
            lienCompetition.ToolTip = L.T("Ouvrir le championnat");
        }
        string elo = MondeClubs.Elo(c.Elo);
        string rangs = c.RangElo is int r && MondeClubs.EloVisible
            ? L.F("n° {0} mondial", r.ToString(MondeClubs.Fr)) + (c.RangEloPays is int rp ? L.F(" · n° {0} du pays", rp.ToString(MondeClubs.Fr)) : "")
            : MondeClubs.EloVisible ? L.T("non associé à ClubElo") : L.T("ClubElo désactivé");

        var entete = U.Carte(U.Pile(12,
            U.Titre(c.Nom, Theme.Taille3Xl),
            U.Ligne(10, lienCompetition, c.Pays.Length > 0 ? U.Pastille(c.Pays, "Info") : null),
            U.Grille("*,*,*,*", 14,
                MondeClubs.Kpi(MondeClubs.Moyenne(c.FormeMoyenne), L.T("forme moyenne (joueurs actifs)"), Ic.Hausse),
                MondeClubs.Kpi(U.Euros(c.ValeurTotale), L.T("valeur de l'effectif"), Ic.Graphique),
                MondeClubs.Kpi(c.AgeMoyen > 0 ? L.F("{0} ans", c.AgeMoyen.ToString("0.0", MondeClubs.Fr)) : "—", L.T("âge moyen"), Ic.Personne),
                MondeClubs.Kpi(elo, L.F("Elo · {0}", rangs), Ic.Monde))), 22);

        // ---- Répartition par poste
        UIElement postes = fiche.Postes.Count > 0
            ? new Barres(fiche.Postes.Select(p => L.T(p.Poste)).ToList(),
                new (string, string, IReadOnlyList<double>)[] { (L.T("Joueurs"), "Serie1", fiche.Postes.Select(p => (double)p.Nombre).ToList()) }, 220)
            : U.Sous(L.T("Effectif inconnu."));

        // ---- Meilleurs joueurs du moment
        var meilleurs = new StackPanel();
        int i = 1;
        foreach (var j in fiche.Effectif.Where(j => j.Minutes > 0).Take(5))
            meilleurs.Children.Add(Monde.LigneJoueur(j, i++, L.F("Forme {0}", j.Indice), Theme.CleNiveau(j.Indice), Shell));
        if (meilleurs.Children.Count == 0) meilleurs.Children.Add(U.Sous(L.T("Aucun joueur n'a joué récemment.")));

        // ---- Effectif
        var t = new Tableau(new Colonne[]
        {
            new(L.T("Joueur"), "2.4*"), new(L.T("Âge"), "52", true), new(L.T("Poste"), "0.9*"), new(L.T("Forme"), "86", true),
            new(L.T("Valeur"), "92", true), new(L.T("12 mois"), "84", true), new(L.T("Matchs"), "64", true), new(L.T("Buts"), "56", true), new(L.T("PD"), "50", true)
        });
        foreach (var j in fiche.Effectif)
        {
            long id = j.Id;
            t.Ajouter(() => Shell.Aller(() => new PageFicheMonde(id)),
                U.Ligne(10, U.Avatar(j.Nom, j.Photo, 30), Tableau.DeuxLignes(j.Nom, j.Pays + (string.IsNullOrEmpty(j.SousPoste) ? "" : " · " + j.SousPoste))),
                Tableau.Txt(j.Age > 0 ? j.Age.ToString(CultureInfo.InvariantCulture) : "—"),
                Tableau.Txt(L.T(j.Poste), "Texte2"),
                Monde.PuceForme(j.Indice),
                Tableau.Txt(U.Euros(j.ValeurEur), "Texte", true),
                Monde.Variation(j.VariationValeurPct),
                Tableau.Txt(j.Matchs.ToString(CultureInfo.InvariantCulture)),
                Tableau.Txt(j.Buts.ToString(CultureInfo.InvariantCulture)),
                Tableau.Txt(j.Passes.ToString(CultureInfo.InvariantCulture)));
        }

        Contenu(U.Pile(18, entete,
            U.Grille("*,*", 18,
                U.Carte(U.Pile(10, U.Section(L.T("Répartition par poste")), postes), 16),
                U.Carte(U.Pile(10, U.Section(L.T("En forme en ce moment")), meilleurs), 16)),
            U.Carte(U.Pile(10, U.Section(L.F("Effectif ({0} joueurs)", fiche.Effectif.Count)),
                t.Nombre > 0 ? t : U.Sous(L.T("Aucun joueur actuel dans les données.")),
                U.T(L.T("Matchs, buts et PD sur les 6 derniers mois des données (au ") + fiche.DateReference + L.T("). Effectif : joueurs rattachés au club dont la dernière saison est récente."),
                    Theme.TailleXs, null, "Texte2")), 12)));
    }
}
