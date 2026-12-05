using System.Globalization;
using System.Windows;
using System.Windows.Controls;

namespace ScoutLink.Ui.Pages;

/// <summary>Éléments partagés : courbe de forme dans le temps, alerte rapide sur un joueur, prochaine vérification.</summary>
internal static class VuesHistorique
{
    /// <summary>Glyphe « cloche » (Segoe Fluent Icons).</summary>
    public const string Cloche = "";

    public static string NoteBlessures =>
        L.T("Les blessures, suspensions et absences ne figurent pas dans les données ouvertes (transfermarkt-datasets) : ") +
        L.T("ScoutLink ne peut pas vous alerter sur une blessure et n'invente aucune information.");

    private static CultureInfo Fr => L.Culture;

    private static FenetrePrincipale Shell => FenetrePrincipale.Instance!;

    /// <summary>« 2026-05-31 » → « 31/05/26 ».</summary>
    public static string DateCourte(string d) => d.Length >= 10 ? d[8..10] + "/" + d[5..7] + "/" + d[2..4] : d;

    /// <summary>Carte « Forme dans le temps » d'un joueur réel, chargée en arrière-plan depuis l'historique.</summary>
    public static Border CarteHistorique(long idMonde)
    {
        var corps = new StackPanel();
        corps.Children.Add(U.Sous(L.T("Lecture de l'historique…")));
        var carte = U.Carte(U.Pile(8, U.Section(L.T("Forme dans le temps (historique des mises à jour)")), corps));
        bool charge = false;
        carte.Loaded += (_, _) =>
        {
            if (charge) return;
            charge = true;
            Tache.Lancer(async () =>
            {
                var points = await Task.Run(() => ServiceAlertes.Historique.Courbe(idMonde));
                corps.Children.Clear();
                corps.Children.Add(ContenuCourbe(points));
            });
        };
        return carte;
    }

    public static UIElement ContenuCourbe(IReadOnlyList<PointForme> pts)
    {
        if (pts.Count == 0)
            return U.Sous(L.T("Ce joueur ne figure pas encore dans l'historique. La courbe se construit à chaque mise à jour hebdomadaire des données."));
        var dernier = pts[^1];
        if (pts.Count == 1)
            return U.Pile(6,
                U.T(L.F("Un seul instantané pour l'instant (données au {0}) : indice {1}/100, valeur {2}, {3}.", dernier.Date, dernier.Indice, U.Euros(dernier.ValeurEur), dernier.Club),
                    Theme.TailleMd, null, "Texte2"),
                U.Pastille(L.T("La courbe se construit à chaque mise à jour hebdomadaire"), "Info", Ic.Info));

        int ecart = dernier.Indice - pts[0].Indice;
        var resume = U.Flux(8,
            U.Pastille(L.F("{0} pts depuis le {1}", (ecart > 0 ? "+" : "") + ecart.ToString(Fr), DateCourte(pts[0].Date)),
                ecart > 0 ? "Accent" : ecart < 0 ? "Attention" : "Info", ecart > 0 ? Ic.Hausse : ecart < 0 ? Ic.Baisse : null),
            U.Pastille(L.F("{0} instantanés", pts.Count), "Info"));
        bool valeurs = pts.Count <= 16;
        var forme = new Courbe(pts.Select(p => (DateCourte(p.Date), (double)p.Indice)).ToList(), min: 0, max: 100, hauteur: 200, afficherValeurs: valeurs);
        System.Windows.Automation.AutomationProperties.SetName(forme, L.F("Indice de forme de {0} à {1} sur {2} instantanés", pts[0].Indice, dernier.Indice, pts.Count));
        UIElement? valeur = pts.Any(p => p.ValeurEur > 0)
            ? new Courbe(pts.Select(p => (DateCourte(p.Date), p.ValeurEur / 1_000_000.0)).ToList(),
                x => x.ToString(x >= 10 ? "0" : "0.#", Fr) + " M€", cleCouleur: "Serie2", hauteur: 150, afficherValeurs: valeurs)
            : null;

        // Transferts détectés entre deux instantanés.
        var transferts = new List<UIElement>();
        for (int i = 1; i < pts.Count; i++)
            if (pts[i].Club.Length > 0 && pts[i - 1].Club.Length > 0 && pts[i].Club != pts[i - 1].Club)
                transferts.Add(U.Pastille(L.F("{0} : {1} → {2}", DateCourte(pts[i].Date), pts[i - 1].Club, pts[i].Club), "Info", Ic.Groupe));

        return U.Pile(8, resume, forme,
            valeur == null ? null : U.Section(L.T("Valeur marchande aux mêmes dates")).Marge(0, 8, 0, 0), valeur,
            transferts.Count > 0 ? U.Flux(8, transferts.ToArray()) : null);
    }

    /// <summary>Bouton « M'alerter sur ce joueur » : crée en un clic les règles utiles pour ce joueur.</summary>
    public static Button BoutonAlerte(long idMonde, string nom)
    {
        if (ServiceAlertes.AUneRegleJoueur(idMonde))
            return U.Bouton(L.T("Alertes configurées"), () => Shell.Aller(() => new PageAlertes()), "", Cloche).Bulle(L.T("Voir ou modifier les alertes de ce joueur"));
        return U.Bouton(L.T("M'alerter sur ce joueur"), () => DialogueAlerte(idMonde, nom), "", Cloche)
            .Bulle(L.T("Forme, valeur marchande et transfert : vérifiés à chaque mise à jour des données"));
    }

    private static void DialogueAlerte(long idMonde, string nom)
    {
        var choix = new (TypeRegleAlerte Type, CheckBox Case)[]
        {
            (TypeRegleAlerte.VariationForme, U.Interrupteur(L.T("Forme en hausse ou en baisse d'au moins 10 points"), true)),
            (TypeRegleAlerte.SeuilForme, U.Interrupteur(L.T("Forme qui dépasse 80"), true)),
            (TypeRegleAlerte.VariationValeur, U.Interrupteur(L.T("Valeur marchande en hausse ou en baisse d'au moins 20 %"), true)),
            (TypeRegleAlerte.Transfert, U.Interrupteur(L.T("Changement de club (transfert)"), true))
        };
        var corps = U.Pile(10, new UIElement[] { U.T(L.T("Les alertes sont évaluées après chaque mise à jour des données, en comparant les deux derniers instantanés."), Theme.TailleMd, null, "Texte2") }
            .Concat(choix.Select(c => (UIElement)c.Case))
            .Append(U.T(NoteBlessures, Theme.TailleXs, null, "Texte2")).ToArray());
        Dialogue.Ouvrir(L.F("M'alerter sur {0}", nom), corps, new[]
        {
            (L.T("Créer les alertes"), "BoutonPrimaire", (Func<bool>)(() =>
            {
                var types = choix.Where(c => c.Case.IsChecked == true).Select(c => c.Type).ToList();
                if (types.Count == 0) { Notif.Attention(L.T("Cochez au moins une condition.")); return false; }
                int n = ServiceAlertes.AjouterReglesJoueur(idMonde, nom, types);
                Notif.Info(n > 0 ? L.F("{0} alerte(s) créée(s) pour {1}.", n, nom) : L.T("Ces alertes existent déjà."), L.T("Voir"), () => Shell.Aller(() => new PageAlertes()));
                Shell.Recharger();
                return true;
            })),
            (L.T("Annuler"), "", () => true)
        });
    }

    /// <summary>Texte de la prochaine vérification automatique (Paramètres, page Alertes).</summary>
    public static string TexteProchaineVerification()
    {
        if (!Config.MondeVerificationPeriodique) return L.T("Vérification périodique désactivée.");
        if (Config.MondeActualisationAutoJours <= 0) return L.T("Vérification périodique inactive : la fréquence de mise à jour est réglée sur « Jamais ».");
        var p = ServiceAlertes.Planificateur?.ProchaineVerification;
        string quand = p is DateTime d ? d.ToString("dddd d MMMM 'à' HH:mm", Fr) : L.T("dans 6 h");
        return L.F("Prochaine vérification automatique : {0} (toutes les 6 h, téléchargement seulement si les données ont plus de {1} jour(s)).", quand, Config.MondeActualisationAutoJours);
    }
}

/// <summary>Alertes de l'Observatoire : alertes déclenchées (lues / non lues) et éditeur de règles.</summary>
public sealed class PageAlertes : PageBase
{
    public override string Titre => L.T("Alertes");
    public override string SousTitre => L.T("Seuils de forme, variations, transferts et entrées dans les tops");
    public override string Cle => "alertes";

    private static CultureInfo Fr => L.Culture;

    private static readonly U.Choix[] Types =
    {
        new(nameof(TypeRegleAlerte.SeuilForme), L.T("Seuil de forme franchi")),
        new(nameof(TypeRegleAlerte.VariationForme), L.T("Variation de forme (points)")),
        new(nameof(TypeRegleAlerte.VariationValeur), L.T("Variation de valeur (%)")),
        new(nameof(TypeRegleAlerte.Transfert), L.T("Changement de club")),
        new(nameof(TypeRegleAlerte.EntreeTop), L.T("Entrée dans un top N"))
    };

    public override async Task ChargerAsync()
    {
        Chargement(L.T("Lecture des alertes…"));
        var (alertes, regles, dates) = await Task.Run(() => (ServiceAlertes.Alertes(), ServiceAlertes.Regles(), ServiceAlertes.Historique.Dates()));
        object? filtres = ServiceMonde.Base.Existe ? await Task.Run(ServiceMonde.Base.Filtres) : null;
        if (!ReferenceEquals(Shell.PageCourante, this)) return;

        int nonLues = alertes.Count(a => !a.Lue);
        var barre = U.Grille("*,Auto", 16,
            U.Ligne(10,
                U.Pastille(nonLues == 0 ? L.T("Aucune alerte non lue") : L.F("{0} non lue(s)", nonLues), nonLues > 0 ? "Danger" : "Info", VuesHistorique.Cloche),
                U.Sous(L.F("{0} alerte(s) · {1} règle(s) active(s)", alertes.Count, regles.Count(r => r.Active)))),
            U.Ligne(8,
                U.Bouton(L.T("Tout marquer comme lu"), () => { ServiceAlertes.ToutMarquerLu(); Shell.Recharger(); }, "", Ic.Valider),
                U.Bouton(L.T("Supprimer les lues"), () => { ServiceAlertes.SupprimerLues(); Shell.Recharger(); }, "BoutonFantome", Ic.Supprimer),
                U.BoutonAsync(L.T("Évaluer maintenant"), async () =>
                {
                    var n = await Task.Run(() => ServiceAlertes.Evaluer(Shell.Depot));
                    if (dates.Count < 2) Notif.Attention(L.T("Il faut au moins deux instantanés (deux mises à jour des données) pour comparer."));
                    else Notif.Info(n.Count > 0 ? L.F("{0} nouvelle(s) alerte(s).", n.Count) : L.T("Aucune nouvelle alerte entre les deux derniers instantanés."));
                    Shell.Recharger();
                }, "", Ic.Actualiser).Bulle(L.T("Réévalue les règles sur les deux derniers instantanés (utile après avoir ajouté une règle)"))).Col(1));

        Contenu(U.Pile(16, barre,
            U.Grille("1.25*,*", 18, CarteAlertes(alertes).Repere("alertes.liste"), U.Pile(16, CarteRegles(regles, filtres).Repere("alertes.regles"), CarteHistorique(dates)))));
    }

    private static string Glyphe(AlerteMonde a) => a.Type switch
    {
        TypeRegleAlerte.Transfert => Ic.Groupe,
        TypeRegleAlerte.EntreeTop => Ic.Trophee,
        _ => a.Niveau == "Attention" ? Ic.Baisse : Ic.Hausse
    };

    private static Border CarteAlertes(List<AlerteMonde> alertes)
    {
        if (alertes.Count == 0)
            return U.Vide(VuesHistorique.Cloche, L.T("Aucune alerte pour l'instant"),
                L.T("Les règles sont évaluées après chaque mise à jour des données, en comparant les deux derniers instantanés de l'historique."));
        var p = new StackPanel();
        foreach (var a in alertes.Take(200))
        {
            var alerte = a;
            var nom = U.T(a.Nom, Theme.TailleMd, FontWeights.SemiBold);
            U.Lien(nom, () => { ServiceAlertes.MarquerLue(alerte.Id); Shell.Aller(() => new PageFicheMonde(alerte.JoueurId)); });
            nom.ToolTip = L.T("Ouvrir la fiche Observatoire");
            UIElement etat = a.Lue
                ? U.BoutonIcone(Ic.Retour, L.T("Marquer comme non lue"), () => { ServiceAlertes.MarquerLue(alerte.Id, false); Shell.Recharger(); })
                : U.BoutonIcone(Ic.Valider, L.T("Marquer comme lue"), () => { ServiceAlertes.MarquerLue(alerte.Id); Shell.Recharger(); }, "Accent");
            var ligne = U.Grille("Auto,*,Auto,Auto", 0,
                U.Icone(Glyphe(a), 16, a.Niveau).Marge(0, 2, 12, 0),
                U.Pile(2, nom, U.T(a.Message, Theme.TailleMd, null, a.Lue ? "Texte2" : "Texte"),
                    U.Sous(L.F("Données au {0}", a.DateReference) + (a.DatePrecedente.Length > 0 ? L.F(" (comparées au {0})", a.DatePrecedente) : ""))),
                a.Lue ? new Border() : U.Pastille(L.T("Nouvelle"), "Accent").Marge(8, 0, 4, 0),
                etat);
            ((FrameworkElement)ligne.Children[0]).VerticalAlignment = VerticalAlignment.Top;
            var b = new Border { Padding = new Thickness(10, 8, 6, 8), CornerRadius = new CornerRadius(8), Margin = new Thickness(0, 0, 0, 4), Child = ligne };
            if (!a.Lue) b.SetResourceReference(Border.BackgroundProperty, "Surface2");
            p.Children.Add(b);
        }
        return U.Carte(U.Pile(10, U.Section(L.T("Alertes déclenchées")), p), 16);
    }

    private Border CarteRegles(List<RegleAlerte> regles, object? listesFiltres)
    {
        dynamic? filtres = listesFiltres;
        var liste = new StackPanel();
        foreach (var r in regles)
        {
            var regle = r;
            var actif = U.Interrupteur("", r.Active, v => ServiceAlertes.ActiverRegle(regle.Id, v)).Bulle(r.Active ? L.T("Désactiver la règle") : L.T("Activer la règle"));
            System.Windows.Automation.AutomationProperties.SetName(actif, L.F("Règle active : {0}", r.Description()));
            liste.Children.Add(U.Grille("Auto,*,Auto", 0,
                actif.Marge(0, 0, 6, 0),
                U.Pile(2, U.T(r.DescriptionCondition(), Theme.TailleMd, FontWeights.SemiBold, r.Active ? "Texte" : "Texte2"), U.Sous(r.DescriptionCible())),
                U.BoutonIcone(Ic.Supprimer, L.F("Supprimer la règle « {0} »", r.Description()), () => { ServiceAlertes.SupprimerRegle(regle.Id); Shell.Recharger(); }, "Danger"))
                .Marge(0, 0, 0, 8));
        }
        if (regles.Count == 0) liste.Children.Add(U.Sous(L.T("Aucune règle : ajoutez-en une ci-dessous.")));

        // ---- Éditeur
        var aide = U.Sous("");
        var seuil = U.ChampNombre(80, 1, 1000, 80);
        var sens = U.Liste(new U.Choix[] { new(nameof(SensAlerte.Hausse), L.T("Hausse")), new(nameof(SensAlerte.Baisse), L.T("Baisse")), new(nameof(SensAlerte.LesDeux), L.T("Hausse ou baisse")) },
            nameof(SensAlerte.Hausse), null, 160);
        var type = U.Liste(Types, nameof(TypeRegleAlerte.SeuilForme), null, 220);
        void MajType()
        {
            var t = Enum.Parse<TypeRegleAlerte>(type.Valeur());
            seuil.Text = RegleAlerte.SeuilParDefaut(t).ToString(CultureInfo.InvariantCulture);
            seuil.IsEnabled = t != TypeRegleAlerte.Transfert;
            sens.IsEnabled = t is TypeRegleAlerte.SeuilForme or TypeRegleAlerte.VariationForme or TypeRegleAlerte.VariationValeur;
            aide.Text = t switch
            {
                TypeRegleAlerte.SeuilForme => L.T("Seuil : indice de forme de 1 à 100 (ex. « dépasse 80 »)."),
                TypeRegleAlerte.VariationForme => L.T("Seuil : écart en points d'indice entre les deux derniers instantanés."),
                TypeRegleAlerte.VariationValeur => L.T("Seuil : variation de la valeur marchande en %."),
                TypeRegleAlerte.Transfert => L.T("Club différent entre les deux derniers instantanés (clubs inconnus ignorés)."),
                _ => L.T("Seuil : taille du top (ex. 100). Poste, pays et compétition ci-dessous délimitent le classement.")
            };
        }
        type.SelectionChanged += (_, _) => MajType();
        MajType();

        var pays = new List<U.Choix> { new("", L.T("Toutes nationalités")) };
        var comps = new List<U.Choix> { new("", L.T("Toutes compétitions")) };
        if (filtres != null)
        {
            foreach (string x in filtres.pays) pays.Add(new U.Choix(x, x));
            foreach (var c in filtres.competitions) comps.Add(new U.Choix((string)c.id, (string)c.nom));
        }
        var poste = U.Liste(Monde.Postes, "", null, 170);
        var listePays = U.Liste(pays, "", null, 190);
        var listeComp = U.Liste(comps, "", null, 220);

        var joueurs = U.Liste(Array.Empty<U.Choix>(), null, null, 260);
        var recherche = U.Champ(L.T("Nom du joueur…"), "", 200);
        async Task Chercher()
        {
            string q = recherche.Text.Trim();
            if (q.Length < 2) { Notif.Attention(L.T("Tapez au moins deux lettres.")); return; }
            var l = await Task.Run(() => ServiceMonde.Base.Classement(new FiltreMonde(Q: q, Taille: 15, Tri: "valeur")).Lignes);
            joueurs.Items.Clear();
            foreach (var j in l) joueurs.Items.Add(new U.Choix(j.Id.ToString(CultureInfo.InvariantCulture), L.F("{0} ({1})", j.Nom, j.Club)));
            if (joueurs.Items.Count > 0) joueurs.SelectedIndex = 0; else Notif.Attention(L.T("Aucun joueur trouvé dans l'Observatoire."));
        }
        var zoneJoueur = U.Flux(10, recherche, U.BoutonAsync(L.T("Chercher"), Chercher, "", Ic.Recherche), joueurs);
        var zoneFiltre = U.Flux(10, poste, listePays, listeComp);
        var cible = U.Liste(new U.Choix[] { new(nameof(CibleAlerte.Suivis), L.T("Mes joueurs suivis")), new(nameof(CibleAlerte.Joueur), L.T("Un joueur précis")), new(nameof(CibleAlerte.Filtre), L.T("Filtre (poste / pays / compétition)")) },
            nameof(CibleAlerte.Suivis), null, 260);
        void MajCible()
        {
            var c = Enum.Parse<CibleAlerte>(cible.Valeur());
            zoneJoueur.Visibility = c == CibleAlerte.Joueur ? Visibility.Visible : Visibility.Collapsed;
            // Pour un top N, les filtres délimitent le classement quelle que soit la cible.
            zoneFiltre.Visibility = c == CibleAlerte.Filtre || type.Valeur() == nameof(TypeRegleAlerte.EntreeTop) ? Visibility.Visible : Visibility.Collapsed;
        }
        cible.SelectionChanged += (_, _) => MajCible();
        type.SelectionChanged += (_, _) => MajCible();
        MajCible();

        var ajouter = U.Bouton(L.T("Ajouter la règle"), () =>
        {
            var r = new RegleAlerte
            {
                Type = Enum.Parse<TypeRegleAlerte>(type.Valeur()),
                Sens = Enum.Parse<SensAlerte>(sens.Valeur()),
                Seuil = U.Entier(seuil.Text, 0),
                Cible = Enum.Parse<CibleAlerte>(cible.Valeur())
            };
            if (r.Cible == CibleAlerte.Joueur)
            {
                if (joueurs.SelectedItem is not U.Choix j) { Notif.Erreur(L.T("Cherchez puis choisissez un joueur.")); return; }
                r.JoueurId = long.Parse(j.Valeur, CultureInfo.InvariantCulture);
                r.NomJoueur = j.Libelle.Split(" (")[0];
            }
            if (r.Cible == CibleAlerte.Filtre || r.Type == TypeRegleAlerte.EntreeTop)
            {
                r.Poste = poste.Valeur(); r.Pays = listePays.Valeur(); r.Competition = listeComp.Valeur();
                r.CompetitionNom = r.Competition.Length > 0 && listeComp.SelectedItem is U.Choix c ? c.Libelle : "";
            }
            ServiceAlertes.AjouterRegle(r);
            Notif.Info(L.F("Règle ajoutée : {0}.", r.Description()));
            Shell.Recharger();
        }, "BoutonPrimaire", Ic.Ajouter).Gauche();

        var editeur = U.Pile(10,
            U.Section(L.T("Nouvelle règle")),
            U.Flux(10, U.Etiquette(L.T("Condition"), type), U.Etiquette(L.T("Sens"), sens), U.Etiquette(L.T("Seuil"), seuil)),
            aide,
            U.Etiquette(L.T("Joueurs visés"), cible),
            zoneJoueur, zoneFiltre, ajouter);

        return U.Carte(U.Pile(10, U.Section(L.T("Mes règles")), liste, U.Separateur(6), editeur), 16);
    }

    private static Border CarteHistorique(List<string> dates)
    {
        string etat = dates.Count switch
        {
            0 => L.T("Aucun instantané : il sera créé au prochain import des données réelles."),
            1 => L.F("1 instantané (données au {0}). Les comparaisons commencent à la prochaine mise à jour hebdomadaire.", dates[0]),
            _ => L.F("{0} instantanés, du {1} au {2} (les {3} plus récents sont conservés).", dates.Count, dates[0], dates[^1], HistoriqueForme.InstantanesMax)
        };
        return U.Carte(U.Pile(8,
            U.Section(L.T("Historique et vérification automatique")),
            U.T(etat, Theme.TailleMd, null, "Texte2"),
            U.T(VuesHistorique.TexteProchaineVerification(), Theme.TailleMd, null, "Texte2"),
            U.Bouton(L.T("Régler dans les Paramètres"), () => Shell.Aller(() => new PageParametres()), "BoutonFantome", Ic.Reglages).Gauche(),
            U.T(VuesHistorique.NoteBlessures, Theme.TailleXs, null, "Texte2")), 16);
    }
}
