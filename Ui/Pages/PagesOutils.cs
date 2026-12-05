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
    public override string Titre => "Recherche en ligne";
    public override string SousTitre => "Trouvez un joueur réel et ajoutez-le à vos suivis";
    public override string Cle => "recherche";

    private readonly StackPanel _resultats = new();
    private TextBox _champ = new();

    public override Task ChargerAsync()
    {
        _champ = U.Champ("Nom du joueur (ex. Lamine Yamal)", _q ?? "", 360);
        _champ.KeyDown += (_, e) => { if (e.Key == System.Windows.Input.Key.Enter) _ = Chercher(); };
        var source = Secrets.EstConfiguree
            ? U.Pastille($"API-Football · {CacheApi.Restantes()} requête(s) restante(s) aujourd'hui", "Accent", Ic.Valider)
            : U.Pastille("TheSportsDB (gratuit) — ajoutez une clé API-Football pour les statistiques par saison", "Info", Ic.Info);

        var cle = new PasswordBox { Width = 300 };
        System.Windows.Automation.AutomationProperties.SetName(cle, "Clé API-Football");
        var carteCle = U.Carte(U.Pile(10,
            U.Section("Clé API-Football (facultative)"),
            U.T("Gratuite sur dashboard.api-football.com (100 requêtes/jour). Elle est chiffrée avec votre compte Windows (DPAPI) et ne quitte jamais ce PC, sauf vers API-Football.", Theme.TailleSm, null, "Texte2"),
            U.Ligne(10, cle, U.Bouton(Secrets.EstConfiguree ? "Remplacer la clé" : "Enregistrer la clé", () =>
            {
                string v = cle.Password.Trim();
                if (v.Length < 10 || v.Length > 200) { Notif.Erreur("Clé invalide."); return; }
                Secrets.Definir(v);
                cle.Clear();
                Notif.Info("Clé enregistrée (chiffrée).");
                Shell.Recharger();
            }, "")),
            Secrets.EstConfiguree ? U.Pastille("Clé configurée", "Accent", Ic.Valider) : null));

        Contenu(U.Pile(16,
            U.Carte(U.Pile(12, U.Ligne(10, _champ, U.BoutonAsync("Rechercher", Chercher, "BoutonPrimaire", Ic.Recherche)), source)).Repere("recherche.champ"),
            _resultats, carteCle));
        if (!string.IsNullOrWhiteSpace(_q)) _ = Chercher();
        else Dispatcher.BeginInvoke(() => _champ.Focus());
        return Task.CompletedTask;
    }

    private async Task Chercher()
    {
        string nom = _champ.Text.Trim();
        if (nom.Length < 2) { Notif.Attention("Tapez au moins deux lettres."); return; }
        _resultats.Children.Clear();
        _resultats.Children.Add(U.Pile(8, new ProgressBar { IsIndeterminate = true, Width = 200 }.Gauche(), U.Sous("Recherche…")));

        // 1) Observatoire local : instantané, hors ligne, avec indice de forme.
        List<LigneMonde> monde = new();
        if (ServiceMonde.Base.Existe)
            monde = await Task.Run(() => ServiceMonde.Base.Classement(new FiltreMonde(Q: nom, Taille: 8, Tri: "valeur")).Lignes);

        // 2) Source en ligne.
        List<Joueur> enLigne = new();
        string? erreur = null;
        try { enLigne = Secrets.EstConfiguree ? await ApiFootball.RechercherAsync(nom) : await TheSportsDb.RechercherAsync(nom); }
        catch (ApiException ex) { erreur = ex.Message; }
        catch (TaskCanceledException) { erreur = "La recherche en ligne met trop de temps à répondre."; }
        catch (Exception ex) when (ex is HttpRequestException or JsonException) { erreur = "Recherche en ligne impossible : vérifiez votre connexion."; }

        _resultats.Children.Clear();
        if (monde.Count > 0)
        {
            var t = new Tableau(new Colonne[] { new("Joueur", "2.4*"), new("Âge", "52", true), new("Poste", "*"), new("Forme", "86", true), new("Valeur", "92", true) });
            foreach (var j in monde)
            {
                long id = j.Id;
                t.Ajouter(() => Shell.Aller(() => new PageFicheMonde(id)),
                    U.Ligne(10, U.Avatar(j.Nom, j.Photo, 30), Tableau.DeuxLignes(j.Nom, $"{j.Club} · {j.Pays}")),
                    Tableau.Txt(j.Age > 0 ? j.Age.ToString(CultureInfo.InvariantCulture) : "—"), Tableau.Txt(j.Poste, "Texte2"),
                    Monde.PuceForme(j.Indice), Tableau.Txt(U.Euros(j.ValeurEur), "Texte", true));
            }
            _resultats.Children.Add(U.Carte(U.Pile(8, U.Section("Dans l'Observatoire (données réelles locales)"), t), 12));
        }

        if (erreur != null) _resultats.Children.Add(U.Carte(U.T(erreur, Theme.TailleMd, null, "Danger")));
        else if (enLigne.Count == 0 && monde.Count == 0)
            _resultats.Children.Add(U.Vide(Ic.Recherche, "Aucun joueur trouvé", "Vérifiez l'orthographe, ou essayez le nom de famille seul."));
        else if (enLigne.Count > 0)
        {
            var t = new Tableau(new Colonne[] { new("Joueur", "2.4*"), new("Âge", "52", true), new("Poste", "*"), new("", "150") });
            foreach (var r in enLigne.Take(20))
            {
                var existant = Shell.Depot.TrouverReel(r.IdExterne, r.IdApi);
                var action = existant != null
                    ? U.Bouton("Ouvrir", () => Shell.Aller(() => new PageFicheJoueur(existant.Id)), "BoutonFantome")
                    : U.Bouton("Suivre", () =>
                    {
                        var j = Shell.Depot.Ajouter(new Joueur
                        {
                            Nom = r.Nom, Pays = r.Pays, Age = r.Age, Poste = string.IsNullOrWhiteSpace(r.Poste) ? "Inconnu" : r.Poste,
                            Club = string.IsNullOrWhiteSpace(r.Club) ? "Sans club" : r.Club, Reel = true, Suivi = true,
                            IdExterne = r.IdExterne, IdApi = r.IdApi, Photo = r.Photo
                        });
                        Notif.Info(j.Nom + " ajouté à vos suivis.", "Ouvrir", () => Shell.Aller(() => new PageFicheJoueur(j.Id)));
                        _ = Chercher();
                    }, "BoutonPrimaire", Ic.Etoile);
                t.Ajouter(null, U.Ligne(10, U.Avatar(r.Nom, r.Photo, 30), Tableau.DeuxLignes(r.Nom, $"{r.Club} · {r.Pays}")),
                    Tableau.Txt(r.Age > 0 ? r.Age.ToString(CultureInfo.InvariantCulture) : "—"), Tableau.Txt(r.Poste, "Texte2"), action);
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
        string titre = code == "en" ? "Restart ScoutLink?" : "Redémarrer ScoutLink ?";
        string texte = code == "en"
            ? "The new language applies after a restart. Restart now?"
            : "La nouvelle langue s'applique après un redémarrage. Redémarrer maintenant ?";
        if (!await Dialogue.Confirmer(titre, texte, code == "en" ? "Restart" : "Redémarrer")) return;
        try
        {
            // La nouvelle instance attend que celle-ci libère le verrou d'instance unique (--redemarrage).
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(Environment.ProcessPath!, "--redemarrage") { UseShellExecute = false })?.Dispose();
            FenetrePrincipale.Instance?.Quitter();
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            Notif.Erreur(L.T("Redémarrage impossible : relancez ScoutLink vous-même. ") + ex.Message);
        }
    }

    public override string Titre => "Paramètres";
    public override string Cle => "parametres";

    public override Task ChargerAsync()
    {
        Border Bloc(string titre, string description, params UIElement?[] controles) => U.Carte(U.Grille("280,*", 24,
            U.Pile(4, U.T(titre, Theme.TailleLg, FontWeights.SemiBold), U.Sous(description)),
            U.Pile(12, controles)));

        var choixLangue = U.Liste(L.Langues.Select(l => new U.Choix(l.Code, l.Nom)), L.Code, v => Tache.Lancer(() => ChangerLangue(v)), 200);
        var apparence = Bloc("Apparence et langue", "Thème sombre « Stade » ou clair, langue de l'interface. Les animations suivent le réglage Windows.",
            U.Segments(
                U.Segment("Sombre (Stade)", "theme", Theme.Actuelle == Theme.Stade, () => { if (Theme.Actuelle != Theme.Stade) FenetrePrincipale.BasculerTheme(); }),
                U.Segment("Clair", "theme", Theme.Actuelle == Theme.Clair, () => { if (Theme.Actuelle != Theme.Clair) FenetrePrincipale.BasculerTheme(); })),
            U.Etiquette("Langue / Language", choixLangue),
            U.Bouton("Revoir la visite guidée", () => Visite.Demarrer(), "", Ic.Info).Gauche());

        var meta = ServiceMonde.Base.Meta();
        var auto = U.Liste(new U.Choix[] { new("0", "Jamais (manuel)"), new("1", "Chaque jour"), new("7", "Chaque semaine"), new("30", "Chaque mois") },
            Config.MondeActualisationAutoJours.ToString(CultureInfo.InvariantCulture),
            v => Config.Enregistrer(new ParametresEntree(MondeActualisationAutoJours: int.Parse(v, CultureInfo.InvariantCulture))), 220);
        var observatoire = Bloc("Observatoire mondial", "Données ouvertes transfermarkt-datasets (CC0), stockées en local dans une base SQLite.",
            U.Etiquette("Vérifier les nouvelles données", auto),
            U.Interrupteur("Vérifier aussi toutes les 6 h pendant que ScoutLink est ouvert (silencieux)", Config.MondeVerificationPeriodique,
                v => { Config.Enregistrer(new ParametresEntree(MondeVerificationPeriodique: v)); Shell.Recharger(); }),
            U.Sous(VuesHistorique.TexteProchaineVerification()),
            U.Interrupteur("Force des clubs ClubElo (indice de forme, pages clubs) — appliquée à la prochaine actualisation", Config.MondeClubElo,
                v => Config.Enregistrer(new ParametresEntree(MondeClubElo: v))),
            U.Sous(meta.TryGetValue("date_import", out var di) ? $"Dernier import : {di} · données au {meta.GetValueOrDefault("date_reference")} · {meta.GetValueOrDefault("joueurs")} joueurs" : "Aucune donnée importée."),
            U.Ligne(10,
                U.Bouton("Actualiser maintenant", () => { if (ServiceMonde.Demarrer(null, Shell.Depot)) { Shell.MajPuces(); Notif.Info("Actualisation lancée."); } else Notif.Attention("Déjà en cours."); }, "", Ic.Actualiser),
                U.BoutonAsync("Importer un dossier local", () => Monde.ChoisirDossierEtImporter(Shell), "", Ic.Dossier)),
            U.T(ServiceMonde.Licence, Theme.TailleXs, null, "Texte2"));

        var exes = U.Champ("FC26, FC25, eFootball…", string.Join(", ", Config.JeuxConnus));
        var confiance = U.ChampNombre(Config.JeuConfianceMin, 0, 100, 80);
        var jeu = Bloc("Mode jeu", "Détection des jeux par nom de processus (sans injection ni lecture mémoire) et raccourci global de capture.",
            U.Interrupteur("Détecter automatiquement les jeux", Config.JeuSurveillanceActive, v => { Config.Enregistrer(new ParametresEntree(JeuSurveillanceActive: v)); Shell.AppliquerSurveillance(); }),
            U.Interrupteur("Enregistrer automatiquement les captures fiables", Config.JeuEnregistrementAuto, v => Config.Enregistrer(new ParametresEntree(JeuEnregistrementAuto: v))),
            U.Etiquette("Exécutables surveillés (sans .exe, séparés par des virgules)", exes),
            U.Etiquette("Confiance OCR minimale pour l'enregistrement auto (%)", confiance),
            U.Etiquette("Méthode de capture", U.Liste(CaptureFenetre.Methodes.Select(m => new U.Choix(m.Code, m.Libelle)), Config.JeuMethodeCapture,
                v => Config.Enregistrer(new ParametresEntree(JeuMethodeCapture: v)), 340)
                .Bulle(CaptureGraphique.Disponible ? "Automatique : Windows.Graphics.Capture, puis PrintWindow, puis l'écran si l'image est noire." : "Windows.Graphics.Capture indisponible sur ce Windows : PrintWindow puis l'écran.")),
            U.Bouton("Enregistrer", () =>
            {
                Config.Enregistrer(new ParametresEntree(JeuxConnus: exes.Text.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries),
                    JeuConfianceMin: U.Entier(confiance.Text, 60)));
                Notif.Info("Réglages du mode jeu enregistrés.");
            }, "BoutonPrimaire").Gauche(),
            U.Sous($"Raccourci global : {ServiceJeu.Raccourci} ({(ServiceJeu.RaccourciActif ? "actif" : "indisponible")})."));

        var langues = OcrEcran.Langues;
        var langue = U.Liste(langues.Count > 0 ? langues.Select(l => new U.Choix(l, l)) : new[] { new U.Choix(Config.OcrLangue, Config.OcrLangue) },
            Config.OcrLangue, v => Config.Enregistrer(new ParametresEntree(OcrLangue: v)), 200);
        var delai = U.ChampNombre(Config.OcrDelaiSecondes, 0, 15, 80);
        delai.LostFocus += (_, _) => Config.Enregistrer(new ParametresEntree(OcrDelaiSecondes: U.Entier(delai.Text, 5)));
        var ocr = Bloc("Lecture d'écran (OCR)", "Moteur OCR intégré à Windows : 100 % local, aucune image envoyée en ligne.",
            U.Pastille(OcrEcran.Disponible ? "OCR Windows disponible" : "OCR indisponible : ajoutez un module de langue Windows", OcrEcran.Disponible ? "Accent" : "Danger"),
            U.Grille("Auto,Auto", 16, U.Etiquette("Langue", langue), U.Etiquette("Délai avant capture (s)", delai)),
            U.Sous(OcrEcran.ZoneConfiguree() is System.Drawing.Rectangle z ? $"Zone : {z.Width}×{z.Height} px — modifiable dans Mode jeu." : "Zone : écran entier — modifiable dans Mode jeu."));

        var cleFd = new PasswordBox { Width = 280 };
        var competition = U.Champ("PL", Config.FootballDataCompetition, 80);
        var saison = U.ChampNombre(Config.FootballDataSaison, 2000, 2100, 90);
        var timeout = U.ChampNombre(Config.TimeoutWebSecondes, 5, 120, 80);
        var sources = Bloc("Sources web", "Enrichissement des fiches suivies. Chaque source respecte un cache et des délais de politesse.",
            U.Interrupteur("Wikipedia (résumés)", Config.SourceWikipediaActive, v => Config.Enregistrer(new ParametresEntree(SourceWikipediaActive: v))),
            U.Interrupteur("Wikidata (âge, club, nationalité)", Config.SourceWikidataActive, v => Config.Enregistrer(new ParametresEntree(SourceWikidataActive: v))),
            U.Interrupteur("TheSportsDB (photos, clubs)", Config.SourceTheSportsDbActive, v => Config.Enregistrer(new ParametresEntree(SourceTheSportsDbActive: v))),
            U.Interrupteur("Football-Data.org (effectifs, clé gratuite requise)", Config.SourceFootballDataActive, v => Config.Enregistrer(new ParametresEntree(SourceFootballDataActive: v))),
            U.Flux(12, U.Etiquette("Clé Football-Data" + (string.IsNullOrWhiteSpace(Config.CleFootballData) ? "" : " (configurée)"), cleFd),
                U.Etiquette("Compétition", competition), U.Etiquette("Saison", saison), U.Etiquette("Délai réseau (s)", timeout)),
            U.Ligne(10,
                U.Bouton("Enregistrer", () =>
                {
                    Config.Enregistrer(new ParametresEntree(TimeoutWebSecondes: U.Entier(timeout.Text, 15),
                        CleFootballData: cleFd.Password.Length > 0 ? cleFd.Password : null,
                        FootballDataCompetition: competition.Text, FootballDataSaison: U.Entier(saison.Text, DateTime.Today.Year)));
                    cleFd.Clear();
                    Notif.Info("Sources enregistrées.");
                }, "BoutonPrimaire"),
                U.BoutonAsync("Lancer une mise à jour", () => PageJoueurs.MajWeb(Shell.Depot), "", Ic.Web)));

        var apropos = Bloc("À propos", "ScoutLink — application de bureau Windows (.NET, WPF).",
            U.T($"Version {Config.Version} · données dans {Emplacements.Dossier}", Theme.TailleMd),
            U.Ligne(10,
                U.Bouton("Ouvrir le dossier des données", () =>
                {
                    try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe", "\"" + Emplacements.Dossier + "\"") { UseShellExecute = true }); }
                    catch (Exception ex) { Notif.Erreur(ex.Message); }
                }, "", Ic.Dossier)),
            U.T("Attributions : données joueurs transfermarkt-datasets par David Cariboo (CC0), issues de Transfermarkt ; Wikipedia et Wikidata (CC BY-SA / CC0) ; " +
                "TheSportsDB ; API-Football ; Football-Data.org. EA SPORTS FC, eFootball et les autres jeux cités sont des marques de leurs propriétaires ; " +
                "ScoutLink n'est affilié à aucun d'eux et n'interagit jamais avec leur mémoire ou leurs fichiers.", Theme.TailleXs, null, "Texte2"),
            U.Sous($"Raccourcis : Ctrl+K palette · Ctrl+1…7 pages · Ctrl+N nouveau joueur · Alt+← retour · F5 recharger · {ServiceJeu.Raccourci} capture en jeu."));

        Contenu(U.Pile(16, apparence.Repere("parametres.apparence"), observatoire.Repere("parametres.observatoire"), jeu.Repere("parametres.jeu"), ocr, sources.Repere("parametres.sources"), apropos));
        return Task.CompletedTask;
    }
}
