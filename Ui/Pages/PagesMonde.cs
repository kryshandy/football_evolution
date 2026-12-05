using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace ScoutLink.Ui.Pages;

/// <summary>Éléments partagés des pages de l'Observatoire.</summary>
internal static class Monde
{
    public static readonly U.Choix[] Postes =
    {
        new("", L.T("Tous les postes")), new("Goalkeeper", L.T("Gardiens")), new("Defender", L.T("Défenseurs")),
        new("Midfield", L.T("Milieux")), new("Attack", L.T("Attaquants"))
    };

    public static Border PuceForme(int indice) =>
        U.Pastille(indice.ToString(CultureInfo.InvariantCulture), Theme.CleNiveau(indice),
            indice >= 70 ? Ic.Hausse : indice < 30 ? Ic.Baisse : null).Bulle(L.T("Indice de forme ScoutLink (0-100)"));

    public static TextBlock Variation(double pct)
    {
        string cle = pct > 2 ? "Accent" : pct < -2 ? "Danger" : "Texte2";
        return Tableau.Txt(Math.Abs(pct) < 0.5 ? "=" : U.Signe(pct), cle);
    }

    /// <summary>Ligne compacte cliquable pour les palmarès du tableau de bord.</summary>
    public static Button LigneJoueur(LigneMonde j, int rang, string metrique, string cleMetrique, FenetrePrincipale f)
    {
        var b = U.Bouton("", () => f.Aller(() => new PageFicheMonde(j.Id)), "BoutonFantome");
        b.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        b.Padding = new Thickness(6, 5, 6, 5);
        b.Content = U.Grille("22,Auto,*,Auto", 0,
            U.T(rang.ToString(CultureInfo.InvariantCulture), Theme.TailleSm, FontWeights.SemiBold, "Texte2"),
            U.Avatar(j.Nom, j.Photo, 32).Marge(0, 0, 10, 0),
            Tableau.DeuxLignes(j.Nom, L.F("{0} · {1} · {2} ans", j.Club, j.Pays, j.Age)),
            U.Pastille(metrique, cleMetrique));
        System.Windows.Automation.AutomationProperties.SetName(b, j.Nom + ", " + metrique);
        return b;
    }

    public static async Task ChoisirDossierEtImporter(FenetrePrincipale f)
    {
        var d = new Microsoft.Win32.OpenFolderDialog { Title = L.T("Dossier contenant players.csv(.gz), appearances.csv(.gz)…") };
        if (d.ShowDialog(f) != true) return;
        if (!ServiceMonde.Demarrer(d.FolderName, f.Depot)) { Notif.Attention(L.T("Une actualisation est déjà en cours.")); return; }
        f.MajPuces();
        await Task.CompletedTask;
        f.Recharger();
    }
}

/// <summary>Tableau de bord : état des données réelles, alertes de mes suivis, palmarès mondiaux.</summary>
public sealed class PageAccueil : PageBase
{
    public override string Titre => L.T("Tableau de bord");
    public override string SousTitre => L.T("Qui performe en ce moment dans le football mondial");
    public override string Cle => "accueil";

    private readonly ProgressBar _barre = new() { Maximum = 100, Margin = new Thickness(0, 8, 0, 0) };
    private readonly TextBlock _message = U.Sous("");

    public void Progression(ProgressionImport p)
    {
        _barre.Value = p.Pourcent;
        _barre.IsIndeterminate = p.Etape is "telechargement" or "demarrage";
        _message.Text = p.Message;
        if (p.Etape is "termine" or "erreur") _barre.Visibility = Visibility.Collapsed;
        else _barre.Visibility = Visibility.Visible;
    }

    private Border CarteImport()
    {
        bool enCours = ServiceMonde.EnCours;
        _barre.Visibility = enCours ? Visibility.Visible : Visibility.Collapsed;
        var etat = ServiceMonde.Base.Meta();
        string details = etat.TryGetValue("date_import", out var di)
            ? L.F("Données au {0} · importées le {1} · {2}", etat.GetValueOrDefault("date_reference"), di, etat.GetValueOrDefault("source"))
            : "";
        return U.Carte(U.Pile(8,
            U.Grille("*,Auto", 16,
                U.Pile(4, U.Section(L.T("Données réelles")), U.T(details.Length > 0 ? details : L.T("Aucune donnée réelle importée."), Theme.TailleMd, null, "Texte2")),
                U.Ligne(10,
                    U.Bouton(L.T("Actualiser"), () => { if (ServiceMonde.Demarrer(null, Shell.Depot)) { Shell.MajPuces(); Shell.Recharger(); } else Notif.Attention(L.T("Actualisation déjà en cours.")); }, "", Ic.Actualiser),
                    U.BoutonAsync(L.T("Importer un dossier"), () => Monde.ChoisirDossierEtImporter(Shell), "", Ic.Dossier))),
            _barre, _message,
            U.T(ServiceMonde.Licence, Theme.TailleXs, null, "Texte2")));
    }

    public override async Task ChargerAsync()
    {
        if (!ServiceMonde.Base.Existe)
        {
            var actions = U.Ligne(12,
                U.Bouton(L.T("Télécharger les données réelles (~60 Mo)"), () =>
                {
                    if (!ServiceMonde.Demarrer(null, Shell.Depot)) { Notif.Attention(L.T("Téléchargement déjà en cours.")); return; }
                    Shell.MajPuces();
                    _barre.Visibility = Visibility.Visible;
                    _message.Text = L.T("Téléchargement en cours…");
                }, "BoutonPrimaire", Ic.Telecharger),
                U.BoutonAsync(L.T("J'ai déjà les fichiers (Kaggle)"), () => Monde.ChoisirDossierEtImporter(Shell), "", Ic.Dossier));
            _barre.Visibility = ServiceMonde.EnCours ? Visibility.Visible : Visibility.Collapsed;
            var hero = U.Carte(U.Pile(14,
                U.Pastille(L.T("Observatoire mondial"), "Info", Ic.Monde),
                U.Titre(L.T("Suivez les vrais joueurs professionnels du monde entier"), Theme.Taille3Xl),
                U.T(L.T("ScoutLink importe un jeu de données ouvert (licence CC0) : ~50 000 joueurs professionnels, plus de 1,5 million de feuilles de match ") +
                    L.T("(minutes, buts, passes décisives, cartons) dans ~30 championnats et les coupes internationales, et l'historique des valeurs marchandes. ") +
                    L.T("Tout est stocké en local (SQLite) : le classement, les fiches et l'indice de forme fonctionnent ensuite hors ligne."), Theme.TailleLg, null, "Texte2"),
                actions, _barre, _message,
                U.T(L.T("Les données sont mises à jour par leur auteur ; ScoutLink vérifie les nouvelles versions (ETag) et ne retélécharge que si nécessaire. ") +
                    L.T("Couverture : premières divisions majeures et compétitions internationales — pas les divisions amateurs."), Theme.TailleSm, null, "Texte2")), 36);
            Contenu(U.Pile(18, hero.Repere("accueil.hero"), CarteAlertes()));
            return;
        }

        Chargement(L.T("Lecture de l'Observatoire…"));
        var meta = ServiceMonde.Base.Meta();
        dynamic tableau = await Task.Run(ServiceMonde.Base.Tableau);
        var mes = Shell.Depot.Tous();

        UIElement Kpi(string v, string l, string glyphe) => U.Carte(U.Grille("*,Auto", 0,
            U.Pile(2, U.Nombre(v, 30), U.Sous(l)), U.Icone(glyphe, 22, "Texte2").Col(1)), 18);
        var kpis = U.Grille("*,*,*,*", 14,
            Kpi(long.Parse(meta.GetValueOrDefault("joueurs", "0"), CultureInfo.InvariantCulture).ToString("N0", L.Culture), L.T("joueurs réels"), Ic.Monde),
            Kpi(long.Parse(meta.GetValueOrDefault("apparitions", "0"), CultureInfo.InvariantCulture).ToString("N0", L.Culture), L.T("feuilles de match"), Ic.Graphique),
            Kpi(meta.GetValueOrDefault("date_reference", "—"), L.T("date des données"), Ic.Actualiser),
            Kpi(mes.Count(j => j.Suivi).ToString(CultureInfo.InvariantCulture), L.T("joueurs suivis"), Ic.Etoile));

        Border Palmares(string titre, string sous, List<LigneMonde> l, Func<LigneMonde, (string, string)> metrique, Action? voirTout)
        {
            var p = new StackPanel();
            int i = 1;
            foreach (var j in l) { var (m, c) = metrique(j); p.Children.Add(Monde.LigneJoueur(j, i++, m, c, Shell)); }
            if (l.Count == 0) p.Children.Add(U.Sous(L.T("Aucun joueur pour ce critère.")));
            var entete = U.Grille("*,Auto", 0, U.Pile(2, U.T(titre, Theme.TailleLg, FontWeights.SemiBold), U.Sous(sous)),
                voirTout == null ? new Border() : U.Bouton(L.T("Voir tout"), voirTout, "BoutonFantome").Col(1));
            return U.Carte(U.Pile(12, entete, p), 16);
        }

        void Classement(string tri, int ageMax = 99) { PageClassement.Filtre = PageClassement.Filtre with { Tri = tri, AgeMax = ageMax, Page = 1 }; Shell.Aller(() => new PageClassement()); }
        var grille = U.Grille("*,*", 16,
            U.Pile(16,
                Palmares(L.T("En grande forme"), L.T("Indice de forme sur 12 mois (≥ 600 min)"), tableau.forme, (Func<LigneMonde, (string, string)>)(j => (L.F("Forme {0}", j.Indice), Theme.CleNiveau(j.Indice))), () => Classement("forme")),
                Palmares(L.T("Valeurs en hausse"), L.T("Variation de valeur marchande sur 12 mois"), tableau.hausses, (Func<LigneMonde, (string, string)>)(j => (U.Signe(j.VariationValeurPct), "Accent")), () => Classement("hausse"))),
            U.Pile(16,
                Palmares(L.T("Pépites de 21 ans et moins"), L.T("Meilleur indice de forme chez les U21"), tableau.jeunes, (Func<LigneMonde, (string, string)>)(j => (L.F("Forme {0}", j.Indice), Theme.CleNiveau(j.Indice))), () => Classement("forme", 21)),
                Palmares(L.T("Les plus décisifs (6 mois)"), L.T("Buts + passes décisives"), tableau.decisifs, (Func<LigneMonde, (string, string)>)(j => (L.F("{0} B · {1} PD", j.Buts, j.Passes), "Info")), () => Classement("decisif"))));

        Contenu(U.Pile(18, kpis.Repere("accueil.kpis"), CarteAlertes(), grille.Repere("accueil.palmares"), CarteImport().Repere("accueil.import")));
    }

    private static Border CarteAlertes()
    {
        var alertes = Shell.Depot.Alertes();
        if (alertes.Count == 0) return new Border();
        var p = new StackPanel();
        foreach (var a in alertes.Take(8))
        {
            string cle = a.Type is "regression" or "forme" ? "Danger" : a.Type is "donnees" ? "Texte2" : "Accent";
            var b = U.Bouton("", () => Shell.Aller(() => new PageFicheJoueur(a.JoueurId)), "BoutonFantome");
            b.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            b.Content = U.Grille("Auto,180,*", 0, U.Icone(a.Type is "regression" or "forme" ? Ic.Baisse : a.Type == "donnees" ? Ic.Info : Ic.Hausse, 14, cle).Marge(0, 0, 10, 0),
                Tableau.Txt(a.Nom, "Texte", true), U.T(a.Message, Theme.TailleMd, null, "Texte2"));
            p.Children.Add(b);
        }
        return U.Carte(U.Pile(8, U.Section(L.T("Alertes de mes joueurs suivis")), p), 16);
    }
}

/// <summary>Classement mondial filtrable et paginé (requêtes SQLite paramétrées).</summary>
public sealed class PageClassement : PageBase
{
    public override string Titre => L.T("Classement mondial");
    public override string SousTitre => L.T("Joueurs professionnels réels, triés par forme, valeur ou efficacité");
    public override string Cle => "classement";

    /// <summary>Filtre mémorisé pendant la session (retour arrière, F5).</summary>
    public static FiltreMonde Filtre { get; set; } = new(Taille: 50, MinutesMin: 300);

    private readonly StackPanel _resultats = new();
    private readonly DispatcherTimer _delai = new() { Interval = TimeSpan.FromMilliseconds(300) };
    private int _generation;

    public override async Task ChargerAsync()
    {
        if (!ServiceMonde.Base.Existe)
        {
            Contenu(U.Vide(Ic.Monde, L.T("Aucune donnée réelle"), L.T("Téléchargez d'abord les données de l'Observatoire depuis le tableau de bord."),
                U.Bouton(L.T("Ouvrir le tableau de bord"), () => Shell.Aller(() => new PageAccueil()), "BoutonPrimaire")));
            return;
        }
        dynamic filtres = await Task.Run(ServiceMonde.Base.Filtres);
        var pays = new List<U.Choix> { new("", L.T("Toutes nationalités")) };
        foreach (string p in filtres.pays) pays.Add(new U.Choix(p, p));
        var comps = new List<U.Choix> { new("", L.T("Toutes compétitions")) };
        foreach (var c in filtres.competitions) comps.Add(new U.Choix((string)c.id, $"{c.nom} ({c.pays})"));

        var recherche = U.Champ(L.T("Nom du joueur…"), Filtre.Q ?? "", 220);
        recherche.TextChanged += (_, _) => { _delai.Stop(); _delai.Start(); };
        _delai.Tick += (_, _) => { _delai.Stop(); Filtre = Filtre with { Q = recherche.Text, Page = 1 }; Tache.Lancer(Rafraichir); };

        void Change(Func<FiltreMonde, FiltreMonde> f) { Filtre = f(Filtre) with { Page = 1 }; Tache.Lancer(Rafraichir); }
        var barre = U.Flux(10,
            recherche,
            U.Liste(pays, Filtre.Pays ?? "", v => Change(f => f with { Pays = v.Length == 0 ? null : v }), 190),
            U.Liste(comps, Filtre.Competition ?? "", v => Change(f => f with { Competition = v.Length == 0 ? null : v }), 230),
            U.Liste(Monde.Postes, Filtre.Poste ?? "", v => Change(f => f with { Poste = v.Length == 0 ? null : v }), 160),
            U.Liste(new U.Choix[] { new("99", L.T("Tous âges")), new("19", L.T("19 ans et -")), new("21", L.T("21 ans et -")), new("23", L.T("23 ans et -")), new("27", L.T("27 ans et -")) },
                Filtre.AgeMax.ToString(CultureInfo.InvariantCulture), v => Change(f => f with { AgeMax = int.Parse(v, CultureInfo.InvariantCulture) }), 140),
            U.Liste(new U.Choix[] { new("0", L.T("Tout temps de jeu")), new("300", L.T("≥ 300 min (12 mois)")), new("900", L.T("≥ 900 min")), new("1800", L.T("≥ 1 800 min")) },
                Filtre.MinutesMin.ToString(CultureInfo.InvariantCulture), v => Change(f => f with { MinutesMin = int.Parse(v, CultureInfo.InvariantCulture) }), 190),
            U.Liste(new U.Choix[] { new("forme", L.T("Trier : forme")), new("valeur", L.T("Trier : valeur marchande")), new("hausse", L.T("Trier : hausse de valeur")),
                new("decisif", L.T("Trier : buts + passes (6 mois)")), new("buts", L.T("Trier : buts (6 mois)")), new("jeunes", L.T("Trier : plus jeunes")), new("nom", L.T("Trier : nom")) },
                Filtre.Tri, v => Change(f => f with { Tri = v }), 230),
            U.Bouton(L.T("Réinitialiser"), () => { Filtre = new FiltreMonde(Taille: 50, MinutesMin: 300); Shell.Recharger(); }, "BoutonFantome"));

        Contenu(U.Pile(16, barre.Repere("classement.filtres"), _resultats.Repere("classement.tableau")));
        await Rafraichir();
    }

    private async Task Rafraichir()
    {
        int g = ++_generation;
        var f = Filtre;
        var (lignes, total) = await Task.Run(() => ServiceMonde.Base.Classement(f));
        if (g != _generation) return;

        var t = new Tableau(new Colonne[]
        {
            new("#", "46"), new(L.T("Joueur"), "2.4*"), new(L.T("Âge"), "52", true, "jeunes"), new(L.T("Poste"), "0.9*"), new(L.T("Compétition"), "1.3*"),
            new(L.T("Forme"), "86", true, "forme"), new(L.T("Rang"), "84", true), new(L.T("Valeur"), "92", true, "valeur"), new(L.T("12 mois"), "84", true, "hausse"),
            new(L.T("Matchs"), "64", true), new(L.T("Buts"), "56", true, "buts"), new(L.T("PD"), "50", true, "decisif")
        }, f.Tri);
        t.TriDemande += (cle, descendant) => { Filtre = Filtre with { Tri = cle, Page = 1 }; Tache.Lancer(Rafraichir); };
        int rang = (f.Page - 1) * f.Taille + 1;
        foreach (var j in lignes)
        {
            var id = j.Id;
            t.Ajouter(() => Shell.Aller(() => new PageFicheMonde(id)),
                Tableau.Txt(rang++.ToString(CultureInfo.InvariantCulture), "Texte2"),
                U.Ligne(10, U.Avatar(j.Nom, j.Photo, 30), Tableau.DeuxLignes(j.Nom, $"{j.Club} · {j.Pays}")),
                Tableau.Txt(j.Age > 0 ? j.Age.ToString(CultureInfo.InvariantCulture) : "—"),
                Tableau.Txt(L.T(j.Poste), "Texte2"),
                Tableau.Txt(j.Competition, "Texte2"),
                Monde.PuceForme(j.Indice),
                Tableau.Txt(j.Minutes > 0 ? L.F("Top {0} %", Math.Max(1, 100 - j.Percentile)) : "—", "Texte2").Bulle(L.T("Rang centile parmi les joueurs ayant joué récemment")),
                Tableau.Txt(U.Euros(j.ValeurEur), "Texte", true),
                Monde.Variation(j.VariationValeurPct),
                Tableau.Txt(j.Matchs.ToString(CultureInfo.InvariantCulture)),
                Tableau.Txt(j.Buts.ToString(CultureInfo.InvariantCulture)),
                Tableau.Txt(j.Passes.ToString(CultureInfo.InvariantCulture)));
        }

        int pages = Math.Max(1, (int)Math.Ceiling(total / (double)f.Taille));
        var pied = U.Grille("*,Auto", 0,
            U.Sous(L.F("{0:N0} joueurs · page {1}/{2} · matchs, buts et PD sur les 6 derniers mois des données", total, f.Page, pages)),
            U.Ligne(8,
                U.Bouton(L.T("Précédent"), () => { Filtre = Filtre with { Page = Math.Max(1, f.Page - 1) }; Tache.Lancer(Rafraichir); }, "", Ic.Retour).Bulle(L.T("Page précédente")),
                U.Bouton(L.T("Suivant"), () => { Filtre = Filtre with { Page = Math.Min(pages, f.Page + 1) }; Tache.Lancer(Rafraichir); }, "")).Col(1));
        ((Button)((StackPanel)pied.Children[1]).Children[0]).IsEnabled = f.Page > 1;
        ((Button)((StackPanel)pied.Children[1]).Children[1]).IsEnabled = f.Page < pages;

        _resultats.Children.Clear();
        _resultats.Children.Add(lignes.Count == 0
            ? U.Vide(Ic.Recherche, L.T("Aucun joueur"), L.T("Aucun joueur ne correspond à ces filtres. Élargissez l'âge, le temps de jeu ou la compétition."))
            : U.Carte(t, 8));
        _resultats.Children.Add(pied.Marge(4, 12, 4, 0));
    }
}

/// <summary>Fiche d'un joueur réel : profil, indice de forme expliqué, valeur marchande, saisons, derniers matchs.</summary>
public sealed class PageFicheMonde : PageBase
{
    private readonly long _id;
    public PageFicheMonde(long id) { _id = id; }
    public override string Titre => L.T("Fiche joueur");
    public override string Cle => "classement";

    public override async Task ChargerAsync()
    {
        Chargement();
        var fiche = await Task.Run(() => ServiceMonde.Base.Fiche(_id));
        var (clubId, competitionId) = await Task.Run(() => ServiceMonde.Base.ClubEtCompetition(_id));
        if (!ReferenceEquals(Shell.PageCourante, this)) return; // l'utilisateur est déjà ailleurs
        if (fiche == null)
        {
            Contenu(U.Vide(Ic.Personne, L.T("Joueur introuvable"), L.T("Ce joueur n'existe pas (ou plus) dans les données importées.")));
            return;
        }
        var j = fiche.Joueur;
        Shell.DefinirTitre(j.Nom, $"{j.Club} · {j.Competition}");
        var local = Shell.Depot.TrouverReel(ServiceMonde.PrefixeId + _id.ToString(CultureInfo.InvariantCulture), null);
        var fr = L.Culture;

        // ---- En-tête
        UIElement Info(string l, string v) => U.Pile(2, U.Sous(l), U.T(v, Theme.TailleMd, FontWeights.SemiBold));
        UIElement InfoLien(string l, string v, Action? aller)
        {
            var t = U.T(v, Theme.TailleMd, FontWeights.SemiBold, aller != null ? "Accent" : "Texte");
            if (aller != null) { U.Lien(t, aller); t.ToolTip = L.F("Ouvrir la page {0}", l.ToLowerInvariant()); }
            return U.Pile(2, U.Sous(l), t);
        }
        var actions = U.Ligne(10,
            local != null && local.Suivi
                ? U.Bouton(L.T("Ouvrir ma fiche suivie"), () => Shell.Aller(() => new PageFicheJoueur(local.Id)), "", Ic.EtoilePleine)
                : U.BoutonAsync(L.T("Suivre ce joueur"), async () =>
                {
                    var suivi = await Task.Run(() => ServiceMonde.Suivre(_id, Shell.Depot));
                    if (suivi == null) { Notif.Erreur(L.T("Suivi impossible.")); return; }
                    Notif.Info(L.F("{0} est suivi : sa carrière et sa forme seront mises à jour à chaque actualisation.", j.Nom), L.T("Ouvrir"), () => Shell.Aller(() => new PageFicheJoueur(suivi.Id)));
                    Shell.Recharger();
                }, "BoutonPrimaire", Ic.Etoile),
            VuesHistorique.BoutonAlerte(_id, j.Nom),
            U.BoutonAsync(L.T("Exporter en PDF"), () => ExportPdfUi.ExporterFicheMonde(fiche, local), "", Ic.Exporter).Bulle(L.T("Fiche de recrutement A4 de ce joueur")),
            string.IsNullOrEmpty(fiche.Url) ? null : U.Bouton(L.T("Voir la source"), () => U.OuvrirUrl(fiche.Url), "", Ic.Lien));

        var entete = U.Carte(U.Grille("Auto,*,Auto", 24,
            U.Avatar(j.Nom, j.Photo, 104),
            U.Pile(10,
                U.Titre(j.Nom, Theme.Taille3Xl),
                U.Flux(8, U.Pastille(L.T(j.Poste), "Info"), U.Pastille(j.Age > 0 ? L.F("{0} ans", j.Age) : L.T("âge ?"), "Info"), U.Pastille(j.Pays, "Info"),
                    string.IsNullOrEmpty(j.SousPoste) ? null : U.Pastille(j.SousPoste, "Info")),
                U.Flux(28, InfoLien(L.T("Club"), j.Club, clubId > 0 ? () => Shell.Aller(() => new PageClub(clubId)) : null),
                    InfoLien(L.T("Compétition"), j.Competition, competitionId.Length > 0 ? () => Shell.Aller(() => new PageCompetition(competitionId)) : null), Info(L.T("Valeur"), U.Euros(j.ValeurEur)), Info(L.T("Record de valeur"), U.Euros(fiche.ValeurMaxEur)),
                    Info(L.T("Né le"), fiche.Naissance), Info(L.T("Pied"), string.IsNullOrEmpty(fiche.Pied) ? "—" : fiche.Pied), Info(L.T("Taille"), fiche.TailleCm > 0 ? L.F("{0} cm", fiche.TailleCm) : "—"),
                    Info(L.T("Fin de contrat"), string.IsNullOrEmpty(fiche.ContratFin) ? "—" : fiche.ContratFin), Info(L.T("Sélections"), fiche.Selections > 0 ? L.F("{0} ({1} buts)", fiche.Selections, fiche.ButsSelection) : "—")),
                actions),
            new Anneau(j.Indice, 120, null, "forme").Col(4)), 24);

        // ---- Forme expliquée
        var forme = U.Carte(U.Pile(10,
            U.Section(L.T("Indice de forme — comment il est calculé")),
            U.T(j.Minutes > 0
                ? L.F("Meilleur que {0} % des joueurs ayant joué récemment. Sur 6 mois : {1} matchs, {2} minutes, {3} buts, {4} passes décisives.", j.Percentile, j.Matchs, j.Minutes.ToString("N0", fr), j.Buts, j.Passes)
                : L.T("Aucune minute jouée dans la fenêtre récente des données : l'indice est plafonné."), Theme.TailleMd, null, "Texte2"),
            new Jauge(L.T("Temps de jeu (35 %)"), j.TempsDeJeu),
            new Jauge(j.Poste == "Gardien" ? L.T("Production (non utilisée)") : L.T("Production décisive (35 %)"), j.Production),
            new Jauge(L.T("Dynamique de valeur (20 %)"), j.DynamiqueValeur),
            new Jauge(L.T("Discipline (10 %)"), j.Discipline),
            U.T(L.T("Fenêtre de 12 mois pondérée par récence (demi-vie 45 jours) ; buts et passes /90 ajustés au niveau de la compétition et au poste ; ") +
                L.T("valeur marchande comparée à celle d'il y a 12 mois. Gardiens : temps de jeu 60 %, valeur 30 %, discipline 10 %. Données au ") + fiche.DateReference + ".",
                Theme.TailleXs, null, "Texte2"),
            U.T(CoefNiveauTexte(fiche.Explication), Theme.TailleXs, null, "Texte2")));

        // ---- Valeur marchande
        var vals = fiche.Valorisations.Select(v => (dynamic)v).Select(v => (Date: (string)v.date, Valeur: (long)v.valeur)).ToList();
        UIElement courbeValeur = vals.Count >= 2
            ? new Courbe(vals.Select(v => (v.Date.Length >= 7 ? v.Date[5..7] + "/" + v.Date[2..4] : v.Date, v.Valeur / 1_000_000.0)).ToList(),
                x => x.ToString(x >= 10 ? "0" : "0.#", fr) + " M€", afficherValeurs: vals.Count <= 14)
            : U.Sous(L.T("Historique de valeur marchande indisponible."));
        var valeur = U.Carte(U.Pile(6, U.Section(L.T("Valeur marchande")), courbeValeur));

        // ---- Saisons
        var saisons = fiche.Saisons.TakeLast(10).ToList();
        var tableSaisons = new Tableau(new Colonne[] { new(L.T("Saison"), "*"), new(L.T("Matchs"), "*", true), new(L.T("Minutes"), "*", true), new(L.T("Buts"), "*", true),
            new(L.T("PD"), "*", true), new(L.T("(B+PD)/90"), "*", true), new(L.T("Cartons"), "*", true) });
        foreach (var s in saisons.AsEnumerable().Reverse())
            tableSaisons.Ajouter(null, Tableau.Txt(s.Saison, "Texte", true), Tableau.Txt(s.Matchs.ToString(fr)), Tableau.Txt(s.Minutes.ToString("N0", fr)),
                Tableau.Txt(s.Buts.ToString(fr)), Tableau.Txt(s.Passes.ToString(fr)),
                Tableau.Txt(s.Minutes > 0 ? ((s.Buts + s.Passes) * 90.0 / s.Minutes).ToString("0.00", fr) : "—"),
                Tableau.Txt(s.Rouges > 0 ? L.F("{0} J · {1} R", s.Jaunes, s.Rouges) : L.F("{0} J", s.Jaunes), "Texte2"));
        var carteSaisons = U.Carte(U.Pile(10, U.Section(L.T("Saisons (toutes compétitions couvertes)")),
            saisons.Count > 0
                ? new Barres(saisons.Select(s => s.Saison).ToList(), new (string, string, IReadOnlyList<double>)[]
                    { (L.T("Buts"), "Serie1", saisons.Select(s => (double)s.Buts).ToList()), (L.T("Passes décisives"), "Serie2", saisons.Select(s => (double)s.Passes).ToList()) })
                : U.Sous(L.T("Aucune saison dans les données.")),
            tableSaisons));

        // ---- Derniers matchs
        var tm = new Tableau(new Colonne[] { new(L.T("Date"), "110"), new(L.T("Compétition"), "2*"), new(L.T("Minutes"), "*", true), new(L.T("Buts"), "*", true), new(L.T("PD"), "*", true), new(L.T("Cartons"), "*", true) });
        foreach (dynamic a in fiche.Apparitions)
            tm.Ajouter(null, Tableau.Txt((string)a.date), Tableau.Txt(Monde_Lisible((string)a.competition), "Texte2"), Tableau.Txt(((int)a.minutes).ToString(fr) + "'"),
                Tableau.Txt(((int)a.buts).ToString(fr), (int)a.buts > 0 ? "Accent" : "Texte", (int)a.buts > 0),
                Tableau.Txt(((int)a.passes).ToString(fr), (int)a.passes > 0 ? "Info" : "Texte", (int)a.passes > 0),
                Tableau.Txt((int)a.rouges > 0 ? L.T("Rouge") : (int)a.jaunes > 0 ? L.T("Jaune") : "—", (int)a.rouges > 0 ? "Danger" : (int)a.jaunes > 0 ? "Attention" : "Texte2"));
        var matchs = U.Carte(U.Pile(10, U.Section(L.T("Derniers matchs")), tm.Nombre > 0 ? tm : U.Sous(L.T("Aucun match récent dans les données."))));

        Contenu(U.Pile(18, entete.Repere("fiche.entete"), U.Grille("*,1.4*", 18, forme.Repere("fiche.forme"), valeur), VuesHistorique.CarteHistorique(_id).Repere("fiche.historique"), carteSaisons, matchs));
    }

    private static string Monde_Lisible(string s) => ImportMonde.Lisible(s);

    /// <summary>Détail du calcul + explication du coefficient de force des adversaires (ClubElo).</summary>
    private static string CoefNiveauTexte(string explication) =>
        (explication.Length > 0 ? L.F("Détail : {0}. ", explication) : "") +
        (explication.Contains("adversaires (Elo)", StringComparison.Ordinal)
            ? L.T("Force des adversaires (ClubElo) : chaque but ou passe est multiplié par 1 + (Elo de l'adversaire − Elo moyen des adversaires de la compétition) / 800, ") +
              L.T("borné entre ×0,85 et ×1,20, en plus du coefficient de compétition. La valeur affichée est la moyenne pondérée par récence.")
            : L.T("Force des adversaires (ClubElo) non appliquée pour ce joueur (ClubElo désactivé, indisponible ou adversaires non identifiés)."));
}
