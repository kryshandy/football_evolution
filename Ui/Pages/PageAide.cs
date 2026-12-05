using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;

namespace ScoutLink.Ui.Pages;

/// <summary>
/// Centre d'aide (F1) : visite guidée complète ou par chapitre, raccourcis clavier, questions fréquentes.
/// </summary>
public sealed class PageAide : PageBase
{
    public override string Titre => L.T("Aide & visite guidée");
    public override string SousTitre => L.T("Tout pour se retrouver dans ScoutLink");
    public override string Cle => "aide";

    public static readonly (string Touches, string Action)[] Raccourcis =
    {
        ("Ctrl+K", "Recherche globale et palette de commandes"),
        ("Ctrl+1 … Ctrl+7", "Aller aux pages principales du menu"),
        ("Ctrl+N", "Nouveau joueur suivi"),
        ("Ctrl+Maj+S", "Capturer les statistiques du jeu en cours (fonctionne même quand le jeu est au premier plan)"),
        ("F1", "Ouvrir cette aide"),
        ("F5", "Actualiser la page"),
        ("Alt+← ou bouton latéral de la souris", "Page précédente"),
        ("Échap", "Fermer un dialogue ou quitter la visite guidée"),
        ("Ctrl+Q", "Quitter ScoutLink (la fermeture de la fenêtre le laisse dans la zone de notification)"),
    };

    public static readonly (string Question, string Reponse)[] Faq =
    {
        ("D'où viennent les données des vrais joueurs ?",
         "Du projet ouvert transfermarkt-datasets (licence CC0), mis à jour chaque semaine : environ 50 000 joueurs, leurs matchs, buts, passes décisives, minutes et valeurs marchandes. ScoutLink les télécharge et les garde dans une base locale ; il vérifie régulièrement s'il existe une version plus récente."),
        ("Comment est calculé l'indice de forme ?",
         "C'est une note de 0 à 100 qui combine le temps de jeu récent, l'efficacité décisive (buts et passes par 90 minutes, normalisés selon le poste), le niveau de la compétition et de l'adversaire, l'évolution de la valeur marchande et la discipline. Les matchs récents comptent plus (demi-vie de 45 jours). Chaque fiche détaille le calcul."),
        ("Pourquoi certains joueurs ou championnats manquent-ils ?",
         "Aucune base publique ne couvre tous les joueurs enregistrés à la FIFA (ce registre n'est pas public). Les données ouvertes couvrent une trentaine de championnats majeurs, les coupes européennes et les sélections. Pour les autres joueurs, créez une fiche dans « Mes joueurs » et enrichissez-la avec la recherche en ligne."),
        ("Comment utiliser ScoutLink pendant que je joue sur PC ?",
         "Activez « Détecter automatiquement les jeux » dans Mode jeu (désactivé par défaut) et laissez ScoutLink ouvert (il peut rester dans la zone de notification). Quand votre jeu est détecté, une notification apparaît. Sur l'écran de statistiques de fin de match, appuyez sur Ctrl+Maj+S : la fenêtre du jeu est capturée et les statistiques sont lues localement."),
        ("Et sur console (PS5, Xbox, Switch) ou sur mobile ?",
         "Ouvrez Mode jeu, démarrez le compagnon mobile et scannez le QR code avec votre téléphone : photographiez l'écran de statistiques, la photo est envoyée à ScoutLink sur votre réseau local. Vous pouvez aussi importer une capture d'écran ou une photo depuis un fichier."),
        ("ScoutLink est-il compatible avec les anti-triches des jeux ?",
         "Oui. ScoutLink ne lit pas la mémoire des jeux, n'injecte rien et n'installe aucun pilote : il repère le jeu par son nom de processus et capture l'image de sa fenêtre avec les API officielles de Windows, comme l'outil Capture d'écran."),
        ("Mon antivirus ou Windows SmartScreen affiche un avertissement.",
         "ScoutLink est une application récente : tant que l'installateur n'est pas signé par un certificat de signature de code, SmartScreen peut afficher « Éditeur inconnu » (cliquez sur « Informations complémentaires » puis « Exécuter quand même »). Certains antivirus en mode renforcé bloquent tout programme non signé lancé depuis Téléchargements ou %TEMP% : autorisez l'installateur ou installez-le hors de ce mode. L'application installée ne lit aucune mémoire, ne crée ni service ni tâche planifiée, et ne se lance au démarrage que si vous l'avez choisi (simple raccourci)."),
        ("Où sont mes données ? Sont-elles envoyées en ligne ?",
         "Tout reste sur votre PC, dans %LOCALAPPDATA%\\ScoutLink : vos fiches, la base mondiale, l'historique de forme, les alertes et les réglages. Les clés d'API sont chiffrées par Windows (DPAPI). Les seules connexions sortantes sont les téléchargements de données publiques (en HTTPS) et les sources web que vous activez."),
        ("Les blessures sont-elles suivies ?",
         "Non : aucune source ouverte et fiable ne publie les blessures. Les alertes couvrent la forme, la valeur marchande, les transferts et les classements ; une baisse brutale du temps de jeu est souvent le premier signe d'une absence."),
        ("Comment sauvegarder ou transférer mes fiches ?",
         "Dans « Mes joueurs », utilisez Exporter (JSON) pour une sauvegarde complète, puis Importer sur l'autre PC. L'export CSV sert à ouvrir les données dans Excel."),
    };

    public override Task ChargerAsync()
    {
        var pile = U.Pile(18);

        // Visite guidée
        var demarrer = U.Bouton(L.T("Lancer la visite guidée complète"), () => Visite.Demarrer(), "BoutonPrimaire", Ic.Info);
        var chapitres = U.Flux(10);
        foreach (var (chapitre, _, nombre) in Visite.Chapitres())
            chapitres.Children.Add(U.Bouton(L.F("{0} ({1} étapes)", L.T(chapitre), nombre), () => Visite.DemarrerChapitre(chapitre)));
        pile.Children.Add(U.Carte(U.Pile(12,
            U.T(L.T("Visite guidée"), Theme.TailleLg, FontWeights.SemiBold),
            U.Sous(L.T("Une présentation pas à pas de chaque fonctionnalité, directement sur les vrais écrans. Comptez 3 à 5 minutes ; vous pouvez la quitter à tout moment (Échap) et la reprendre par chapitre.")),
            demarrer.Gauche(),
            U.T(L.T("Ou commencer à un chapitre :"), Theme.TailleSm, null, "Texte2"),
            chapitres)).Repere("aide.visite"));

        // Raccourcis
        var grille = new Grid();
        grille.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(260) });
        grille.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        for (int i = 0; i < Raccourcis.Length; i++)
        {
            grille.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            grille.Children.Add(U.Pastille(L.T(Raccourcis[i].Touches), "Info").Gauche().Marge(0, 4, 0, 4).Lig(i));
            var t = U.T(L.T(Raccourcis[i].Action));
            t.TextWrapping = TextWrapping.Wrap;
            t.VerticalAlignment = VerticalAlignment.Center;
            grille.Children.Add(t.Col(1).Lig(i));
        }
        pile.Children.Add(U.Carte(U.Pile(12, U.T(L.T("Raccourcis clavier"), Theme.TailleLg, FontWeights.SemiBold), grille)).Repere("aide.raccourcis"));

        // FAQ
        var faq = U.Pile(14, U.T(L.T("Questions fréquentes"), Theme.TailleLg, FontWeights.SemiBold));
        foreach (var (q, r) in Faq)
        {
            var reponse = U.T(L.T(r), Theme.TailleMd, null, "Texte2");
            reponse.TextWrapping = TextWrapping.Wrap;
            faq.Children.Add(U.Pile(4, U.T(L.T(q), Theme.TailleMd, FontWeights.SemiBold), reponse));
        }
        pile.Children.Add(U.Carte(faq).Repere("aide.faq"));

        // Liens utiles
        pile.Children.Add(U.Carte(U.Pile(12,
            U.T(L.T("Aller plus loin"), Theme.TailleLg, FontWeights.SemiBold),
            U.Flux(10,
                U.Bouton(L.T("Ouvrir le dossier de mes données"), OuvrirDossierDonnees, "", Ic.Dossier),
                U.Bouton(L.T("Ouvrir le journal"), () => OuvrirDossier(Path.Combine(Emplacements.Dossier, "logs")), "", Ic.Notes),
                U.Bouton(L.T("Projet sur GitHub"), () => U.OuvrirUrl("https://github.com/kryshandy/football_evolution"), "", Ic.Lien)),
            U.Sous(L.F("ScoutLink {0} · données : transfermarkt-datasets (CC0), Wikidata (CC0), ClubElo.", Config.Version)))));

        Contenu(pile);
        return Task.CompletedTask;
    }

    private static void OuvrirDossierDonnees() => OuvrirDossier(Emplacements.Dossier);

    /// <summary>Ouvre un dossier de ScoutLink dans l'Explorateur (uniquement nos propres dossiers).</summary>
    private static void OuvrirDossier(string dossier)
    {
        try
        {
            Directory.CreateDirectory(dossier);
            Process.Start(new ProcessStartInfo(dossier) { UseShellExecute = true })?.Dispose();
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or IOException or UnauthorizedAccessException)
        {
            Notif.Erreur(L.T("Impossible d'ouvrir le dossier : ") + ex.Message);
        }
    }
}
