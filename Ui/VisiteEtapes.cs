using ScoutLink.Ui.Pages;

namespace ScoutLink.Ui;

/// <summary>
/// Contenu de la visite guidée : chaque fonctionnalité phare, montrée sur le vrai écran.
/// Les étapes qui dépendent des données (base mondiale importée, joueur suivi) ne s'affichent que si elles ont du sens.
/// Les repères (« classement.filtres »…) sont posés dans les pages avec <see cref="Visite.Repere{T}"/>.
/// </summary>
public static class VisiteEtapes
{
    private const string Bienvenue = "Bienvenue";
    private const string Observatoire = "Observatoire mondial";
    private const string Alertes = "Historique & alertes";
    private const string Clubs = "Clubs & pépites";
    private const string Scouting = "Mon scouting";
    private const string Jeu = "Mode jeu";
    private const string Reglages = "Réglages & aide";

    private static bool Donnees() => ServiceMonde.Base.Existe;

    // Calculé une seule fois par visite (Liste() est rappelée à chaque démarrage) : évite une requête SQLite par étape.
    private static Lazy<long?> _vedette = new(Vedette);
    private static long? JoueurVedette() => _vedette.Value;

    /// <summary>Meilleur joueur actuel de l'Observatoire (pour montrer une vraie fiche).</summary>
    private static long? Vedette()
    {
        if (!Donnees()) return null;
        try { return ServiceMonde.Base.Classement(new FiltreMonde(Taille: 1, Tri: "forme", MinutesMin: 300)).Lignes.FirstOrDefault()?.Id; }
        catch (Exception ex) when (ex is not OutOfMemoryException) { Journal.Erreur("Visite : joueur vedette", ex); return null; }
    }

    private static int? JoueurSuivi() =>
        FenetrePrincipale.Instance?.Depot.Tous().OrderByDescending(j => j.Suivi).FirstOrDefault()?.Id;

    public static IReadOnlyList<EtapeVisite> Liste()
    {
        _vedette = new Lazy<long?>(Vedette);
        return Construire();
    }

    private static List<EtapeVisite> Construire() => new()
    {
        // ------------------------------------------------------------------ Bienvenue
        new(Bienvenue, "Bienvenue dans ScoutLink",
            "ScoutLink suit les vrais joueurs de football du monde entier et vous accompagne quand vous jouez sur PC, console ou mobile. Cette visite vous montre chaque fonctionnalité sur le vrai écran, en 3 à 5 minutes. Vous pouvez la quitter à tout moment et la relancer depuis l'Aide (F1).",
            nameof(PageAccueil), () => new PageAccueil()),
        new(Bienvenue, "Le menu",
            "Toutes les pages sont ici, regroupées en trois espaces : l'Observatoire mondial (les vrais joueurs), votre scouting (vos fiches) et le jeu vidéo. Les pages principales ont un raccourci Ctrl+1 à Ctrl+7.",
            Cible: "nav", Raccourci: "Ctrl+1 … Ctrl+7"),
        new(Bienvenue, "La recherche globale",
            "Tapez un nom de joueur réel ou suivi, une page ou une action (« exporter », « capturer »…) : la palette de commandes trouve tout, sans souris.",
            Cible: "barre.recherche", Raccourci: "Ctrl+K"),
        new(Bienvenue, "L'état des données",
            "Cette pastille indique la date des données réelles. Cliquez dessus pour revenir au tableau de bord. Quand un jeu de football est détecté, une seconde pastille apparaît à côté avec le raccourci de capture.",
            Cible: "barre.donnees"),

        // ------------------------------------------------------------------ Observatoire
        new(Observatoire, "Importer les vrais joueurs",
            "Un clic suffit : ScoutLink télécharge un jeu de données ouvert (licence CC0) d'environ 50 000 joueurs professionnels, leurs matchs et leurs valeurs marchandes, puis le garde en local. Tout fonctionne ensuite hors ligne.",
            nameof(PageAccueil), () => new PageAccueil(), "accueil.hero", Condition: () => !Donnees()),
        new(Observatoire, "Le tableau de bord",
            "Les chiffres clés de l'Observatoire : nombre de joueurs réels, de feuilles de match, date des données et nombre de joueurs que vous suivez.",
            nameof(PageAccueil), () => new PageAccueil(), "accueil.kpis", Condition: Donnees),
        new(Observatoire, "Qui est en forme ?",
            "Les palmarès se mettent à jour à chaque import : joueurs en grande forme, valeurs en hausse, meilleurs moins de 21 ans, joueurs les plus décisifs. « Voir tout » ouvre le classement complet avec le bon tri.",
            nameof(PageAccueil), () => new PageAccueil(), "accueil.palmares", Condition: Donnees),
        new(Observatoire, "Mise à jour des données",
            "ScoutLink vérifie lui-même les nouvelles données (chaque semaine par défaut, et toutes les 6 h tant qu'il est ouvert) et ne télécharge que ce qui a changé. Vous pouvez aussi actualiser ici à tout moment.",
            nameof(PageAccueil), () => new PageAccueil(), "accueil.import", Condition: Donnees),
        new(Observatoire, "Le classement mondial",
            "Filtrez tous les joueurs réels par pays, championnat, poste, âge et temps de jeu, puis triez par forme, valeur, hausse de valeur ou efficacité. Vos filtres sont conservés pendant la session.",
            nameof(PageClassement), () => new PageClassement(), "classement.filtres", Condition: Donnees),
        new(Observatoire, "Le tableau des joueurs",
            "Chaque ligne montre l'indice de forme (0 à 100), sa tendance et les statistiques récentes. Cliquez sur un joueur pour ouvrir sa fiche.",
            nameof(PageClassement), () => new PageClassement(), "classement.tableau", Condition: Donnees),
        new(Observatoire, "La fiche d'un vrai joueur",
            "Identité, club, championnat (cliquables), valeur marchande… Les boutons permettent de suivre le joueur, de créer une alerte sur lui ou d'exporter sa fiche de recrutement en PDF.",
            nameof(PageFicheMonde), () => new PageFicheMonde(JoueurVedette() ?? 0), "fiche.entete", Condition: () => JoueurVedette() != null),
        new(Observatoire, "L'indice de forme expliqué",
            "L'indice combine le temps de jeu récent, les buts et passes décisives par 90 minutes selon le poste, le niveau de la compétition et la force des adversaires (ClubElo), la valeur marchande et la discipline. Les matchs récents comptent plus. Le détail du calcul est affiché pour chaque joueur.",
            nameof(PageFicheMonde), () => new PageFicheMonde(JoueurVedette() ?? 0), "fiche.forme", Condition: () => JoueurVedette() != null),

        // ------------------------------------------------------------------ Historique & alertes
        new(Alertes, "La forme dans le temps",
            "À chaque mise à jour, ScoutLink enregistre la forme et la valeur de chaque joueur. Cette courbe se construit semaine après semaine et révèle les progressions et les baisses de régime.",
            nameof(PageFicheMonde), () => new PageFicheMonde(JoueurVedette() ?? 0), "fiche.historique", Condition: () => JoueurVedette() != null),
        new(Alertes, "Vos alertes",
            "Quand un joueur franchit un seuil de forme, voit sa valeur bondir, change de club ou entre dans un top mondial, une alerte apparaît ici et une notification Windows vous prévient, même fenêtre fermée.",
            nameof(PageAlertes), () => new PageAlertes(), "alertes.liste"),
        new(Alertes, "Vos règles",
            "Créez vos propres règles : sur un joueur précis, sur tous vos joueurs suivis, ou sur un filtre (poste, pays, championnat). Des règles utiles sont déjà prêtes pour vos joueurs suivis.",
            nameof(PageAlertes), () => new PageAlertes(), "alertes.regles"),

        // ------------------------------------------------------------------ Clubs & pépites
        new(Clubs, "Clubs & championnats",
            "Cherchez un club pour voir son effectif avec la forme de chaque joueur, sa valeur totale, son âge moyen et sa force ClubElo. Les championnats se comparent par forme moyenne, valeur et force.",
            nameof(PageClubsCompetitions), () => new PageClubsCompetitions(), "clubs.recherche", Condition: Donnees),
        new(Clubs, "Le détecteur de pépites",
            "Les jeunes joueurs dont la forme est élevée par rapport à leur âge et à leur valeur, et dont le temps de jeu augmente. La formule du score est affichée et détaillée pour chaque joueur.",
            nameof(PagePepites), () => new PagePepites(), "pepites.formule", Condition: Donnees),
        new(Clubs, "Affiner la recherche",
            "Réglez l'âge maximum, le poste, le pays, le championnat et la valeur maximale, puis cliquez sur « Suivre » pour ajouter une pépite à votre scouting.",
            nameof(PagePepites), () => new PagePepites(), "pepites.filtres", Condition: Donnees),

        // ------------------------------------------------------------------ Mon scouting
        new(Scouting, "Mes joueurs",
            "Vos fiches de scouting : les joueurs suivis depuis l'Observatoire et ceux que vous ajoutez vous-même (Ctrl+N). Importez, exportez (JSON, CSV) et mettez à jour depuis le web ici.",
            nameof(PageJoueurs), () => new PageJoueurs(), "joueurs.barre", Raccourci: "Ctrl+N"),
        new(Scouting, "Votre liste",
            "Filtrez et triez vos joueurs, y compris par écart entre la note dans les jeux vidéo et la forme réelle. Cliquez sur un joueur pour ouvrir sa fiche.",
            nameof(PageJoueurs), () => new PageJoueurs(), "joueurs.liste"),
        new(Scouting, "Une fiche de scouting",
            "Vos notes par qualité sur un radar, la progression avec projection, les saisons, vos commentaires. Les joueurs liés à l'Observatoire se mettent à jour tout seuls, et la fiche s'exporte en PDF.",
            nameof(PageFicheJoueur), () => new PageFicheJoueur(JoueurSuivi() ?? 0), "fichej.notes", Condition: () => JoueurSuivi() != null),
        new(Scouting, "Note en jeu ou réalité ?",
            "Saisissez la note du joueur dans EA SPORTS FC ou Football Manager : ScoutLink la compare à sa forme réelle et vous dit s'il est sous-noté, cohérent ou sur-noté dans le jeu.",
            nameof(PageFicheJoueur), () => new PageFicheJoueur(JoueurSuivi() ?? 0), "fichej.notejeu", Condition: () => JoueurSuivi() != null),
        new(Scouting, "Comparer",
            "Comparez jusqu'à trois joueurs sur un même radar et un tableau de statistiques, puis exportez la comparaison en PDF.",
            nameof(PageComparer), () => new PageComparer()),
        new(Scouting, "Recherche en ligne",
            "Pour un joueur absent des données ouvertes : cherchez-le dans les sources web (TheSportsDB, API-Football) et importez ses informations dans une fiche.",
            nameof(PageRecherche), () => new PageRecherche(), "recherche.champ"),

        // ------------------------------------------------------------------ Mode jeu
        new(Jeu, "Votre jeu est détecté",
            "Activez « Détecter automatiquement les jeux » ici (désactivé par défaut), puis lancez EA SPORTS FC, eFootball, Football Manager ou UFL : ScoutLink le reconnaît par son nom de programme, sans lire sa mémoire ni rien injecter (compatible avec les anti-triches), et vous prévient.",
            nameof(PageJeu), () => new PageJeu(), "jeu.etat"),
        new(Jeu, "Capturer les stats d'un match",
            "Sur l'écran de statistiques de fin de match, appuyez sur Ctrl+Maj+S, même en plein jeu : la fenêtre est capturée et les statistiques sont lues sur votre PC. Les valeurs incohérentes sont signalées pour que vous les corrigiez.",
            nameof(PageJeu), () => new PageJeu(), "jeu.capture", Raccourci: "Ctrl+Maj+S"),
        new(Jeu, "Sur console ou sur mobile",
            "Démarrez le compagnon mobile et scannez le QR code avec votre téléphone : photographiez l'écran de stats de la télé, la photo arrive directement ici par votre Wi-Fi. Vous pouvez aussi importer une capture d'écran.",
            nameof(PageJeu), () => new PageJeu(), "jeu.compagnon"),
        new(Jeu, "Saisie manuelle",
            "Pas de capture possible ? Saisissez les statistiques à la main : elles alimentent l'analyse de la même façon.",
            nameof(PageJeu), () => new PageJeu(), "jeu.manuelle"),
        new(Jeu, "Analyse de votre jeu",
            "Après quelques matchs, ScoutLink montre vos tendances, vos points forts et vos points faibles avec des conseils concrets, et compare la période récente à la précédente. Le rapport s'exporte en PDF.",
            nameof(PageJeu), () => new PageJeu(), "jeu.analyse"),

        // ------------------------------------------------------------------ Réglages & aide
        new(Reglages, "Apparence et langue",
            "Thème sombre « Stade » ou clair, et langue de l'interface (français ou anglais).",
            nameof(PageParametres), () => new PageParametres(), "parametres.apparence"),
        new(Reglages, "Données et mises à jour",
            "Fréquence de mise à jour des données réelles, vérification automatique, force des clubs ClubElo et import d'un dossier local.",
            nameof(PageParametres), () => new PageParametres(), "parametres.observatoire"),
        new(Reglages, "Réglages du mode jeu",
            "Jeux surveillés, enregistrement automatique des captures fiables, méthode de capture et confiance minimale de lecture.",
            nameof(PageParametres), () => new PageParametres(), "parametres.jeu"),
        new(Reglages, "Toujours de l'aide sous la main",
            "Appuyez sur F1 pour l'aide : raccourcis, questions fréquentes, et cette visite à relancer en entier ou par chapitre. Bonne découverte !",
            Cible: "nav.aide", Raccourci: "F1"),
    };
}
