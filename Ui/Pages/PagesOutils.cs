using System.Globalization;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;

namespace ScoutLink.Ui.Pages;

/// <summary>Recherche d'un joueur : Observatoire local d'abord, puis TheSportsDB / API-Football en ligne.</summary>
public sealed class PageRecherche : PageBase
{
    private readonly string? _q;
    public PageRecherche(string? q = null) { _q = q; }
    public override string Titre => L.T("Recherche en ligne");
    public override string SousTitre => L.T("Trouvez un joueur réel et ajoutez-le à vos suivis");
    public override string Cle => "recherche";

    private readonly StackPanel _resultats = new();
    private TextBox _champ = new();

    public override Task ChargerAsync()
    {
        _champ = U.Champ(L.T("Nom du joueur (ex. Lamine Yamal)"), _q ?? "", 360);
        _champ.KeyDown += (_, e) => { if (e.Key == System.Windows.Input.Key.Enter) _ = Chercher(); };
        var source = Secrets.EstConfiguree
            ? U.Pastille(L.F("API-Football · {0} requête(s) restante(s) aujourd'hui", CacheApi.Restantes()), "Accent", Ic.Valider)
            : U.Pastille(L.T("TheSportsDB (gratuit) — ajoutez une clé API-Football pour les statistiques par saison"), "Info", Ic.Info);

        var cle = new PasswordBox { Width = 300 };
        System.Windows.Automation.AutomationProperties.SetName(cle, L.T("Clé API-Football"));
        var carteCle = U.Carte(U.Pile(10,
            U.Section(L.T("Clé API-Football (facultative)")),
            U.T(L.T("Gratuite sur dashboard.api-football.com (100 requêtes/jour). Elle est chiffrée avec votre compte Windows (DPAPI) et ne quitte jamais ce PC, sauf vers API-Football."), Theme.TailleSm, null, "Texte2"),
            U.Ligne(10, cle, U.Bouton(Secrets.EstConfiguree ? L.T("Remplacer la clé") : L.T("Enregistrer la clé"), () =>
            {
                string v = cle.Password.Trim();
                if (v.Length < 10 || v.Length > 200) { Notif.Erreur(L.T("Clé invalide.")); return; }
                Secrets.Definir(v);
                cle.Clear();
                Notif.Info(L.T("Clé enregistrée (chiffrée)."));
                Shell.Recharger();
            }, "")),
            Secrets.EstConfiguree ? U.Pastille(L.T("Clé configurée"), "Accent", Ic.Valider) : null));

        Contenu(U.Pile(16,
            U.Carte(U.Pile(12, U.Ligne(10, _champ, U.BoutonAsync(L.T("Rechercher"), Chercher, "BoutonPrimaire", Ic.Recherche)), source)).Repere("recherche.champ"),
            _resultats, carteCle));
        if (!string.IsNullOrWhiteSpace(_q)) _ = Chercher();
        else Dispatcher.BeginInvoke(() => _champ.Focus());
        return Task.CompletedTask;
    }

    private async Task Chercher()
    {
        string nom = _champ.Text.Trim();
        if (nom.Length < 2) { Notif.Attention(L.T("Tapez au moins deux lettres.")); return; }
        _resultats.Children.Clear();
        _resultats.Children.Add(U.Pile(8, new ProgressBar { IsIndeterminate = true, Width = 200 }.Gauche(), U.Sous(L.T("Recherche…"))));

        // 1) Observatoire local : instantané, hors ligne, avec indice de forme.
        List<LigneMonde> monde = new();
        if (ServiceMonde.Base.Existe)
            monde = await Task.Run(() => ServiceMonde.Base.Classement(new FiltreMonde(Q: nom, Taille: 8, Tri: "valeur")).Lignes);

        // 2) Source en ligne.
        List<Joueur> enLigne = new();
        string? erreur = null;
        try { enLigne = Secrets.EstConfiguree ? await ApiFootball.RechercherAsync(nom) : await TheSportsDb.RechercherAsync(nom); }
        catch (ApiException ex) { erreur = ex.Message; }
        catch (TaskCanceledException) { erreur = L.T("La recherche en ligne met trop de temps à répondre."); }
        catch (Exception ex) when (ex is HttpRequestException or JsonException) { erreur = L.T("Recherche en ligne impossible : vérifiez votre connexion."); }

        _resultats.Children.Clear();
        if (monde.Count > 0)
        {
            var t = new Tableau(new Colonne[] { new(L.T("Joueur"), "2.4*"), new(L.T("Âge"), "52", true), new(L.T("Poste"), "*"), new(L.T("Forme"), "86", true), new(L.T("Valeur"), "92", true) });
            foreach (var j in monde)
            {
                long id = j.Id;
                t.Ajouter(() => Shell.Aller(() => new PageFicheMonde(id)),
                    U.Ligne(10, U.Avatar(j.Nom, j.Photo, 30), Tableau.DeuxLignes(j.Nom, $"{j.Club} · {j.Pays}")),
                    Tableau.Txt(j.Age > 0 ? j.Age.ToString(CultureInfo.InvariantCulture) : "—"), Tableau.Txt(L.T(j.Poste), "Texte2"),
                    Monde.PuceForme(j.Indice), Tableau.Txt(U.Euros(j.ValeurEur), "Texte", true));
            }
            _resultats.Children.Add(U.Carte(U.Pile(8, U.Section(L.T("Dans l'Observatoire (données réelles locales)")), t), 12));
        }

        if (erreur != null) _resultats.Children.Add(U.Carte(U.T(erreur, Theme.TailleMd, null, "Danger")));
        else if (enLigne.Count == 0 && monde.Count == 0)
            _resultats.Children.Add(U.Vide(Ic.Recherche, L.T("Aucun joueur trouvé"), L.T("Vérifiez l'orthographe, ou essayez le nom de famille seul.")));
        else if (enLigne.Count > 0)
        {
            var t = new Tableau(new Colonne[] { new(L.T("Joueur"), "2.4*"), new(L.T("Âge"), "52", true), new(L.T("Poste"), "*"), new("", "150") });
            foreach (var r in enLigne.Take(20))
            {
                var existant = Shell.Depot.TrouverReel(r.IdExterne, r.IdApi);
                var action = existant != null
                    ? U.Bouton(L.T("Ouvrir"), () => Shell.Aller(() => new PageFicheJoueur(existant.Id)), "BoutonFantome")
                    : U.Bouton(L.T("Suivre"), () =>
                    {
                        var j = Shell.Depot.Ajouter(new Joueur
                        {
                            Nom = r.Nom, Pays = r.Pays, Age = r.Age, Poste = string.IsNullOrWhiteSpace(r.Poste) ? "Inconnu" : r.Poste,
                            Club = string.IsNullOrWhiteSpace(r.Club) ? "Sans club" : r.Club, Reel = true, Suivi = true,
                            IdExterne = r.IdExterne, IdApi = r.IdApi, Photo = r.Photo
                        });
                        Notif.Info(L.F("{0} ajouté à vos suivis.", j.Nom), L.T("Ouvrir"), () => Shell.Aller(() => new PageFicheJoueur(j.Id)));
                        _ = Chercher();
                    }, "BoutonPrimaire", Ic.Etoile);
                t.Ajouter(null, U.Ligne(10, U.Avatar(r.Nom, r.Photo, 30), Tableau.DeuxLignes(r.Nom, $"{r.Club} · {r.Pays}")),
                    Tableau.Txt(r.Age > 0 ? r.Age.ToString(CultureInfo.InvariantCulture) : "—"), Tableau.Txt(L.T(r.Poste), "Texte2"), action);
            }
            _resultats.Children.Add(U.Carte(U.Pile(8, U.Section(Secrets.EstConfiguree ? "API-Football" : "TheSportsDB"), t), 12));
        }
    }
}

/// <summary>Paramètres : apparence, Observatoire, mode jeu, OCR, sources web, à propos.</summary>
public sealed class PageParametres : PageBase
{
    /// <summary>Enregistre la langue ; toute l'interface étant construite en C#, elle s'applique au redémarrage.</summary>
    private static async Task ChangerLangue(string code)
    {
        if (code == L.Code) return;
        Preferences.Ecrire("langue", code);
        string titre = code == "en" ? "Restart ScoutLink?" : L.T("Redémarrer ScoutLink ?");
        string texte = code == "en"
            ? "The new language applies after a restart. Restart now?"
            : L.T("La nouvelle langue s'applique après un redémarrage. Redémarrer maintenant ?");
        if (!await Dialogue.Confirmer(titre, texte, code == "en" ? "Restart" : L.T("Redémarrer"))) return;
        try
        {
            // La nouvelle instance attend que celle-ci libère le verrou d'instance unique (--redemarrage).
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(Environment.ProcessPath!, "--redemarrage") { UseShellExecute = false })?.Dispose();
            FenetrePrincipale.Instance?.Quitter();
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            Notif.Erreur(L.F("Redémarrage impossible : relancez ScoutLink vous-même. {0}", ex.Message));
        }
    }

    public override string Titre => L.T("Paramètres");
    public override string Cle => "parametres";

    public override Task ChargerAsync()
    {
        Border Bloc(string titre, string description, params UIElement?[] controles) => U.Carte(U.Grille("280,*", 24,
            U.Pile(4, U.T(titre, Theme.TailleLg, FontWeights.SemiBold), U.Sous(description)),
            U.Pile(12, controles)));

        var choixLangue = U.Liste(L.Langues.Select(l => new U.Choix(l.Code, l.Nom)), L.Code, v => Tache.Lancer(() => ChangerLangue(v)), 200);
        var apparence = Bloc(L.T("Apparence et langue"), L.T("Thème sombre « Stade » ou clair, langue de l'interface. Les animations suivent le réglage Windows."),
            U.Segments(
                U.Segment(L.T("Sombre (Stade)"), "theme", Theme.Actuelle == Theme.Stade, () => { if (Theme.Actuelle != Theme.Stade) FenetrePrincipale.BasculerTheme(); }),
                U.Segment(L.T("Clair"), "theme", Theme.Actuelle == Theme.Clair, () => { if (Theme.Actuelle != Theme.Clair) FenetrePrincipale.BasculerTheme(); })),
            U.Etiquette(L.T("Langue / Language"), choixLangue),
            U.Bouton(L.T("Revoir la visite guidée"), () => Visite.Demarrer(), "", Ic.Info).Gauche());

        var meta = ServiceMonde.Base.Meta();
        var auto = U.Liste(new U.Choix[] { new("0", L.T("Jamais (manuel)")), new("1", L.T("Chaque jour")), new("7", L.T("Chaque semaine")), new("30", L.T("Chaque mois")) },
            Config.MondeActualisationAutoJours.ToString(CultureInfo.InvariantCulture),
            v => Config.Enregistrer(new ParametresEntree(MondeActualisationAutoJours: int.Parse(v, CultureInfo.InvariantCulture))), 220);
        var observatoire = Bloc(L.T("Observatoire mondial"), L.T("Données ouvertes transfermarkt-datasets (CC0), stockées en local dans une base SQLite."),
            U.Etiquette(L.T("Vérifier les nouvelles données"), auto),
            U.Interrupteur(L.T("Vérifier aussi toutes les 6 h pendant que ScoutLink est ouvert (silencieux)"), Config.MondeVerificationPeriodique,
                v => { Config.Enregistrer(new ParametresEntree(MondeVerificationPeriodique: v)); Shell.Recharger(); }),
            U.Sous(VuesHistorique.TexteProchaineVerification()),
            U.Interrupteur(L.T("Force des clubs ClubElo (indice de forme, pages clubs) — appliquée à la prochaine actualisation"), Config.MondeClubElo,
                v => Config.Enregistrer(new ParametresEntree(MondeClubElo: v))),
            U.Sous(meta.TryGetValue("date_import", out var di) ? L.F("Dernier import : {0} · données au {1} · {2} joueurs", di, meta.GetValueOrDefault("date_reference"), meta.GetValueOrDefault("joueurs")) : L.T("Aucune donnée importée.")),
            U.Ligne(10,
                U.Bouton(L.T("Actualiser maintenant"), () => { if (ServiceMonde.Demarrer(null, Shell.Depot)) { Shell.MajPuces(); Notif.Info(L.T("Actualisation lancée.")); } else Notif.Attention(L.T("Déjà en cours.")); }, "", Ic.Actualiser),
                U.BoutonAsync(L.T("Importer un dossier local"), () => Monde.ChoisirDossierEtImporter(Shell), "", Ic.Dossier)),
            U.T(ServiceMonde.Licence, Theme.TailleXs, null, "Texte2"));

        var exes = U.Champ(L.T("FC26, FC25, eFootball…"), string.Join(", ", Config.JeuxConnus));
        var confiance = U.ChampNombre(Config.JeuConfianceMin, 0, 100, 80);
        var jeu = Bloc(L.T("Mode jeu"), L.T("Détection des jeux par nom de processus (sans injection ni lecture mémoire) et raccourci global de capture."),
            U.Interrupteur(L.T("Détecter automatiquement les jeux"), Config.JeuSurveillanceActive, v => { Config.Enregistrer(new ParametresEntree(JeuSurveillanceActive: v)); Shell.AppliquerSurveillance(); }),
            U.Interrupteur(L.T("Enregistrer automatiquement les captures fiables"), Config.JeuEnregistrementAuto, v => Config.Enregistrer(new ParametresEntree(JeuEnregistrementAuto: v))),
            U.Etiquette(L.T("Exécutables surveillés (sans .exe, séparés par des virgules)"), exes),
            U.Etiquette(L.T("Confiance OCR minimale pour l'enregistrement auto (%)"), confiance),
            U.Etiquette(L.T("Méthode de capture"), U.Liste(CaptureFenetre.Methodes.Select(m => new U.Choix(m.Code, m.Libelle)), Config.JeuMethodeCapture,
                v => Config.Enregistrer(new ParametresEntree(JeuMethodeCapture: v)), 340)
                .Bulle(CaptureGraphique.Disponible ? L.T("Automatique : Windows.Graphics.Capture, puis PrintWindow, puis l'écran si l'image est noire.") : L.T("Windows.Graphics.Capture indisponible sur ce Windows : PrintWindow puis l'écran."))),
            U.Bouton(L.T("Enregistrer"), () =>
            {
                Config.Enregistrer(new ParametresEntree(JeuxConnus: exes.Text.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries),
                    JeuConfianceMin: U.Entier(confiance.Text, 60)));
                Notif.Info(L.T("Réglages du mode jeu enregistrés."));
            }, "BoutonPrimaire").Gauche(),
            U.Sous(L.F("Raccourci global : {0} ({1}).", ServiceJeu.Raccourci, ServiceJeu.RaccourciActif ? L.T("actif") : L.T("indisponible"))));

        var langues = OcrEcran.Langues;
        var langue = U.Liste(langues.Count > 0 ? langues.Select(l => new U.Choix(l, l)) : new[] { new U.Choix(Config.OcrLangue, Config.OcrLangue) },
            Config.OcrLangue, v => Config.Enregistrer(new ParametresEntree(OcrLangue: v)), 200);
        var delai = U.ChampNombre(Config.OcrDelaiSecondes, 0, 15, 80);
        delai.LostFocus += (_, _) => Config.Enregistrer(new ParametresEntree(OcrDelaiSecondes: U.Entier(delai.Text, 5)));
        var ocr = Bloc(L.T("Lecture d'écran (OCR)"), L.T("Moteur OCR intégré à Windows : 100 % local, aucune image envoyée en ligne."),
            U.Pastille(OcrEcran.Disponible ? L.T("OCR Windows disponible") : L.T("OCR indisponible : ajoutez un module de langue Windows"), OcrEcran.Disponible ? "Accent" : "Danger"),
            U.Grille("Auto,Auto", 16, U.Etiquette(L.T("Langue"), langue), U.Etiquette(L.T("Délai avant capture (s)"), delai)),
            U.Sous(OcrEcran.ZoneConfiguree() is System.Drawing.Rectangle z ? L.F("Zone : {0}×{1} px — modifiable dans Mode jeu.", z.Width, z.Height) : L.T("Zone : écran entier — modifiable dans Mode jeu.")));

        var cleFd = new PasswordBox { Width = 280 };
        var competition = U.Champ("PL", Config.FootballDataCompetition, 80);
        var saison = U.ChampNombre(Config.FootballDataSaison, 2000, 2100, 90);
        var timeout = U.ChampNombre(Config.TimeoutWebSecondes, 5, 120, 80);
        var sources = Bloc(L.T("Sources web"), L.T("Enrichissement des fiches suivies. Chaque source respecte un cache et des délais de politesse."),
            U.Interrupteur(L.T("Wikipedia (résumés)"), Config.SourceWikipediaActive, v => Config.Enregistrer(new ParametresEntree(SourceWikipediaActive: v))),
            U.Interrupteur(L.T("Wikidata (âge, club, nationalité)"), Config.SourceWikidataActive, v => Config.Enregistrer(new ParametresEntree(SourceWikidataActive: v))),
            U.Interrupteur(L.T("TheSportsDB (photos, clubs)"), Config.SourceTheSportsDbActive, v => Config.Enregistrer(new ParametresEntree(SourceTheSportsDbActive: v))),
            U.Interrupteur(L.T("Football-Data.org (effectifs, clé gratuite requise)"), Config.SourceFootballDataActive, v => Config.Enregistrer(new ParametresEntree(SourceFootballDataActive: v))),
            U.Flux(12, U.Etiquette(string.IsNullOrWhiteSpace(Config.CleFootballData) ? L.T("Clé Football-Data") : L.T("Clé Football-Data (configurée)"), cleFd),
                U.Etiquette(L.T("Compétition"), competition), U.Etiquette(L.T("Saison"), saison), U.Etiquette(L.T("Délai réseau (s)"), timeout)),
            U.Ligne(10,
                U.Bouton(L.T("Enregistrer"), () =>
                {
                    Config.Enregistrer(new ParametresEntree(TimeoutWebSecondes: U.Entier(timeout.Text, 15),
                        CleFootballData: cleFd.Password.Length > 0 ? cleFd.Password : null,
                        FootballDataCompetition: competition.Text, FootballDataSaison: U.Entier(saison.Text, DateTime.Today.Year)));
                    cleFd.Clear();
                    Notif.Info(L.T("Sources enregistrées."));
                }, "BoutonPrimaire"),
                U.BoutonAsync(L.T("Lancer une mise à jour"), () => PageJoueurs.MajWeb(Shell.Depot), "", Ic.Web)));

        var apropos = Bloc(L.T("À propos"), L.T("ScoutLink — application de bureau Windows (.NET, WPF)."),
            U.T(L.F("Version {0} · données dans {1}", Config.Version, Emplacements.Dossier), Theme.TailleMd),
            U.Ligne(10,
                U.Bouton(L.T("Ouvrir le dossier des données"), () =>
                {
                    try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe", "\"" + Emplacements.Dossier + "\"") { UseShellExecute = true }); }
                    catch (Exception ex) { Notif.Erreur(ex.Message); }
                }, "", Ic.Dossier)),
            U.T(L.T("Attributions : données joueurs transfermarkt-datasets par David Cariboo (CC0), issues de Transfermarkt ; Wikipedia et Wikidata (CC BY-SA / CC0) ; ") +
                L.T("TheSportsDB ; API-Football ; Football-Data.org. EA SPORTS FC, eFootball et les autres jeux cités sont des marques de leurs propriétaires ; ") +
                L.T("ScoutLink n'est affilié à aucun d'eux et n'interagit jamais avec leur mémoire ou leurs fichiers."), Theme.TailleXs, null, "Texte2"),
            U.Sous(L.F("Raccourcis : Ctrl+K palette · Ctrl+1…7 pages · Ctrl+N nouveau joueur · Alt+← retour · F5 recharger · {0} capture en jeu.", ServiceJeu.Raccourci)));

        Contenu(U.Pile(16, apparence.Repere("parametres.apparence"), observatoire.Repere("parametres.observatoire"), jeu.Repere("parametres.jeu"), ocr, sources.Repere("parametres.sources"), apropos));
        return Task.CompletedTask;
    }
}
