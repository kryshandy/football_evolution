using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using ScoutLink.Ui.Pages;

namespace ScoutLink.Ui;

/// <summary>
/// Palette de commandes (Ctrl+K) : pages, actions, mes joueurs et joueurs réels de l'Observatoire,
/// avec recherche insensible aux accents et navigation au clavier (↑ ↓ Entrée Échap).
/// </summary>
public static class Palette
{
    private sealed record Resultat(string Glyphe, string Titre, string Detail, Action Action);

    public static void Ouvrir(FenetrePrincipale f)
    {
        var champ = U.Champ(L.T("Tapez un nom de joueur, une page ou une action…"));
        champ.FontSize = Theme.TailleLg;
        var liste = new ListBox { Height = 380, Margin = new Thickness(0, 12, 0, 0) };
        ScrollViewer.SetHorizontalScrollBarVisibility(liste, ScrollBarVisibility.Disabled);
        Action fermer = () => { };
        var minuteur = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(180) };
        int generation = 0;

        var statiques = new List<Resultat>
        {
            new(Ic.Accueil, L.T("Tableau de bord"), L.T("Observatoire mondial"), () => f.Aller(() => new PageAccueil())),
            new(Ic.Monde, L.T("Classement mondial"), L.T("Tous les joueurs réels par indice de forme"), () => f.Aller(() => new PageClassement())),
            new(VuesHistorique.Cloche, L.T("Alertes"), L.T("Forme, valeur, transferts des joueurs suivis"), () => f.Aller(() => new PageAlertes())),
            new(Ic.Trophee, L.T("Clubs & championnats"), L.T("Effectifs, force ClubElo, forme moyenne"), () => f.Aller(() => new PageClubsCompetitions())),
            new(Ic.Etoile, L.T("Pépites"), L.T("Jeunes talents sous-cotés"), () => f.Aller(() => new PagePepites())),
            new(Ic.Groupe, L.T("Mes joueurs"), L.T("Fiches suivies et talents"), () => f.Aller(() => new PageJoueurs())),
            new(Ic.Comparer, L.T("Comparer"), L.T("Jusqu'à 3 joueurs"), () => f.Aller(() => new PageComparer())),
            new(Ic.Web, L.T("Recherche en ligne"), "TheSportsDB / API-Football", () => f.Aller(() => new PageRecherche())),
            new(Ic.Manette, L.T("Mode jeu & style"), L.T("Capture OCR des stats EA FC / eFootball"), () => f.Aller(() => new PageJeu())),
            new(Ic.Reglages, L.T("Paramètres"), L.T("Sources, clés, OCR, thème"), () => f.Aller(() => new PageParametres())),
            new(Ic.Info, L.T("Aide"), L.T("F1 · raccourcis, questions fréquentes"), () => f.Aller(() => new PageAide())),
            new(Ic.Info, L.T("Visite guidée"), L.T("Découvrir toutes les fonctionnalités pas à pas"), () => Visite.Demarrer()),
            new(Ic.Ajouter, L.T("Nouveau joueur"), "Ctrl+N", () => PageJoueurs.NouveauJoueur(f)),
            new(Ic.Telecharger, L.T("Actualiser les données réelles"), L.T("Télécharge le dernier jeu de données ouvert"), () => { if (!ServiceMonde.Demarrer(null, f.Depot)) Notif.Attention(L.T("Une actualisation est déjà en cours.")); else f.MajPuces(); }),
            new(Ic.Camera, L.T("Capturer les stats du jeu"), L.T("Fenêtre au premier plan → OCR"), () => f.Aller(() => new PageJeu(captureImmediate: true))),
            new(Ic.Exporter, L.T("Exporter mes joueurs (CSV)"), L.T("Pour Excel"), () => Tache.Lancer(() => PageJoueurs.ExporterCsv(f.Depot))),
            new(Ic.Clavier, L.T("Raccourcis clavier"), L.T("Ctrl+1…7 pages · Ctrl+K palette · Alt+← retour · F5 recharger · Ctrl+Maj+S capture en jeu"), () => Notif.Info(L.T("Ctrl+1…7 : pages · Ctrl+K : palette · Ctrl+N : nouveau joueur · Alt+← : retour · F5 : recharger · Ctrl+Maj+S : capture pendant le jeu (global).")))
        };

        void Remplir(IEnumerable<Resultat> r)
        {
            liste.Items.Clear();
            foreach (var x in r)
            {
                var item = new ListBoxItem
                {
                    Tag = x,
                    Content = U.Grille("Auto,*", 0, U.Icone(x.Glyphe, 16, "Texte2").Marge(0, 0, 12, 0),
                        U.Pile(1, U.T(x.Titre, Theme.TailleMd, FontWeights.SemiBold), U.T(x.Detail, Theme.TailleSm, null, "Texte2")).Col(1))
                };
                item.MouseLeftButtonUp += (_, _) => Executer(x);
                liste.Items.Add(item);
            }
            if (liste.Items.Count > 0) liste.SelectedIndex = 0;
        }

        void Executer(Resultat r) { fermer(); r.Action(); }

        async void Chercher()
        {
            int g = ++generation;
            string q = IdentiteJoueur.Normaliser(champ.Text);
            var res = statiques.Where(s => q.Length == 0 || IdentiteJoueur.Normaliser(s.Titre + " " + s.Detail).Contains(q, StringComparison.Ordinal)).ToList();
            if (q.Length >= 2)
            {
                res.AddRange(f.Depot.Tous().Where(j => IdentiteJoueur.Normaliser(j.Nom).Contains(q, StringComparison.Ordinal)).Take(6)
                    .Select(j => new Resultat(Ic.Personne, j.Nom, L.F("Mes joueurs · {0} · {1}", j.Club, j.Pays), () => f.Aller(() => new PageFicheJoueur(j.Id)))));
                if (ServiceMonde.Base.Existe)
                {
                    string texte = champ.Text; // lu sur le thread UI : un TextBox n'est pas accessible depuis Task.Run
                    var monde = await Task.Run(() => ServiceMonde.Base.Classement(new FiltreMonde(Q: texte, Taille: 8, Tri: "valeur")).Lignes);
                    if (g != generation) return;
                    res.AddRange(monde.Select(m => new Resultat(Ic.Monde, m.Nom, L.F("Observatoire · {0} · {1} · forme {2}", m.Club, m.Pays, m.Indice), () => f.Aller(() => new PageFicheMonde(m.Id)))));
                }
            }
            if (g == generation) Remplir(res.Take(30));
        }

        minuteur.Tick += (_, _) => { minuteur.Stop(); Chercher(); };
        champ.TextChanged += (_, _) => { minuteur.Stop(); minuteur.Start(); };
        champ.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Down && liste.Items.Count > 0) { liste.SelectedIndex = Math.Min(liste.Items.Count - 1, liste.SelectedIndex + 1); liste.ScrollIntoView(liste.SelectedItem); e.Handled = true; }
            else if (e.Key == Key.Up && liste.Items.Count > 0) { liste.SelectedIndex = Math.Max(0, liste.SelectedIndex - 1); liste.ScrollIntoView(liste.SelectedItem); e.Handled = true; }
            else if (e.Key == Key.Enter && liste.SelectedItem is ListBoxItem { Tag: Resultat r }) { Executer(r); e.Handled = true; }
        };
        liste.KeyDown += (_, e) => { if (e.Key == Key.Enter && liste.SelectedItem is ListBoxItem { Tag: Resultat r }) Executer(r); };

        Remplir(statiques);
        fermer = Dialogue.Ouvrir(L.T("Aller à…"), U.Pile(0, champ, liste), Array.Empty<(string, string, Func<bool>)>(), null, champ, 640);
    }
}
