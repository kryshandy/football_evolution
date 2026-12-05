# ScoutLink 2.1

ScoutLink est un **observatoire du football mondial** pour Windows (application de bureau 100 % C#, .NET 10, WPF) :

- **de vrais joueurs** : environ 50 000 professionnels issus de [transfermarkt-datasets](https://github.com/dcaribou/transfermarkt-datasets)
  (licence **CC0**), stockés dans une base **SQLite locale** : tout fonctionne **hors ligne** après l'import ;
- **du scouting personnel** : vos fiches, notes, comparaisons, alertes et rapports PDF ;
- **un mode jeu** : les statistiques de fin de match d'EA SPORTS FC, eFootball… lues par OCR et transformées en
  profil de style de jeu.

L'interface est entièrement construite en C# (aucun HTML, CSS, JavaScript ni WebView) : fenêtre WPF native,
pages générées par code, graphiques dessinés avec `OnRender`, thèmes définis par des jetons de couleur C#.

Un guide d'utilisation pas à pas est disponible dans [docs/GUIDE.md](docs/GUIDE.md) ; les choix techniques sont
détaillés dans [docs/RECHERCHES.md](docs/RECHERCHES.md).

---

## Nouveautés de la version 2.1

- **Historique de forme et alertes** (`Monde/HistoriqueForme.cs`, `Monde/AlertesMonde.cs`, `Monde/ServiceAlertes.cs`,
  `Ui/Pages/PageAlertes.cs`) : à chaque import, un instantané de la forme et de la valeur de chaque joueur est
  enregistré dans `historique.db`, ce qui trace une courbe de forme dans le temps sur la fiche. Les alertes
  (seuil de forme, variation de forme, variation de valeur, transfert, entrée dans un top) sont des règles
  personnalisables (un joueur précis, vos joueurs suivis ou un filtre poste / pays / championnat), évaluées après
  chaque import ; une notification Windows vous prévient. Les blessures ne sont pas suivies (aucune source ouverte
  fiable).
- **Clubs & championnats et classement ClubElo** (`Monde/ClubElo.cs`, `Monde/RequetesClubs.cs`,
  `Ui/Pages/PagesClubs.cs`) : recherche d'un club (effectif, forme de chaque joueur, valeur totale, âge moyen,
  force Elo) et comparaison des championnats. L'Elo est lu sur clubelo.com ; il affine l'indice de forme (force de
  l'adversaire) et peut être **désactivé** dans les Paramètres (sans Elo, l'indice est celui de la 2.0).
- **Détecteur de pépites** (`Ui/Pages/PagePepites.cs`) : jeunes joueurs dont la forme est élevée par rapport à
  leur âge et à leur valeur, avec un temps de jeu en hausse ; filtres âge, poste, pays, championnat, valeur maximale.
- **Compagnon mobile** (`Jeu/ServeurCompagnon.cs`) : petit serveur HTTP local, démarré **uniquement sur demande**,
  qui n'accepte que les appareils du **même sous-réseau local** (VPN et cartes virtuelles écartés, 4 connexions au plus par appareil). Un **QR code** (QRCoder) donne l'adresse, qui contient un
  **jeton aléatoire** généré à chaque démarrage ; le téléphone envoie la photo de l'écran de stats (taille et débit
  limités, dimensions lues dans l'en-tête avant décodage : 24 Mpx au plus). Le serveur s'arrête seul après **15 minutes d'inactivité** ou **60 minutes** au total, et
  le lien est alors invalidé.
- **Rapports PDF** (`Rapports/`, PDFsharp, licence MIT) : fiche de recrutement d'un joueur, comparaison
  multi-joueurs, analyse des sessions de jeu.
- **Analyse des sessions de jeu et note jeu vs réel** (`Jeu/AnalyseSessions.cs`, `Jeu/NoteJeuVsReel.cs`) :
  tendances, points forts et faibles, conseils, comparaison de la période récente à la précédente ; la note d'un
  joueur dans le jeu est comparée à sa forme réelle (sous-noté, cohérent, sur-noté).
- **Lecture OCR fiabilisée et Windows.Graphics.Capture** (`Jeu/LectureStatsRobuste.cs`, `Jeu/PretraitementImage.cs`,
  `Jeu/CaptureGraphique.cs`) : l'OCR est tenté sur plusieurs variantes de l'image (brute, contraste, binarisation
  d'Otsu, polarité inverse) et la lecture la plus cohérente est retenue ; les valeurs incohérentes sont signalées.
  La capture suit l'ordre Windows.Graphics.Capture → PrintWindow → copie d'écran (méthode réglable). La **bordure
  jaune de capture** affichée par Windows est **volontairement conservée** : l'utilisateur voit toujours qu'une
  capture a lieu.
- **Visite guidée** (`Ui/Visite.cs`, `Ui/VisiteEtapes.cs`) : 7 chapitres (Bienvenue, Observatoire mondial, Historique
  & alertes, Clubs & pépites, Mon scouting, Mode jeu, Réglages & aide) sur les vrais écrans. Proposée au premier
  lancement ; **F1 = Aide** ; relançable depuis l'Aide, les Paramètres ou le menu Démarrer (**« Guide de
  ScoutLink »**) ; navigation aux flèches, **Échap** pour quitter.
- **Langue français / anglais** : *Paramètres › Apparence et langue*, appliquée au **redémarrage** (l'interface est
  construite en C#). Par défaut : la langue de Windows si elle est disponible.
- **Palette de commandes Ctrl+K** et raccourcis **Ctrl+1 … Ctrl+7** pour les pages principales.
- **Installateur et distribution** : installation par utilisateur sans droits administrateur, publication en dossier,
  intégration continue (voir ci-dessous).

---

## Installation

Télécharger `ScoutLink-Setup-<version>.exe` (page *Releases* du dépôt) et le lancer. L'installateur (Inno Setup 6) :

- s'installe **par utilisateur, sans droits administrateur**, dans le dossier fixe
  `%LOCALAPPDATA%\Programs\ScoutLink` (dossier dédié : la désinstallation peut le supprimer sans risque) ;
- propose des **options** : raccourci sur le Bureau, **démarrage avec Windows** (facultatif, décoché par défaut) et
  **visite guidée** au premier lancement (cochée par défaut) ;
- crée les raccourcis du menu Démarrer : ScoutLink, **Guide de ScoutLink** (`--visite`) et Désinstaller ;
- pour le démarrage avec Windows, ajoute un simple **raccourci dans le dossier Démarrage** de l'utilisateur, avec le
  paramètre `--reduit` (ScoutLink démarre dans la zone de notification). **Jamais de clé de registre Run** ; le
  raccourci est visible et désactivable dans le Gestionnaire des tâches ;
- ferme proprement une instance en cours lors d'une mise à jour.

Les **données** sont rangées à part, dans `%LOCALAPPDATA%\ScoutLink` : elles sont **conservées à la désinstallation**,
sauf si vous répondez explicitement « Oui » à la question posée à la fin.

Prérequis : Windows 10 1809 ou plus récent (x64). L'application publiée embarque .NET (rien à installer).
Facultatif : un pack de langue OCR et une langue de reconnaissance vocale Windows.

## Antivirus et SmartScreen

ScoutLink est conçu pour se comporter comme une application ordinaire et inoffensive. Ce que l'application **ne fait pas** :

- **aucun droit administrateur** (manifeste `asInvoker`, aucune élévation UAC) ;
- **aucun service Windows**, **aucune tâche planifiée**, **aucune clé de registre Run** ;
- **aucune lecture de la mémoire** et **aucune injection** dans les jeux, aucun hook, aucun pilote : compatible avec
  les anti-triche. Le jeu est repéré par son nom de processus et sa fenêtre est capturée avec les API officielles
  de Windows ;
- **aucun message de diffusion global** : l'instance unique repose sur un mutex et des événements nommés ;
- l'énumération des processus (détection d'un jeu) n'a lieu que **toutes les 10 secondes** et **seulement si vous
  activez la détection des jeux** (désactivée par défaut) ;
- le **réseau** n'est utilisé que vers les **sources de données connues** (jeu de données ouvert, ClubElo, Wikipedia,
  Wikidata, TheSportsDB, et API-Football / Football-Data.org si vous les configurez) et, **seulement quand vous le
  démarrez**, vers le serveur local du compagnon mobile (réseau privé, jeton) ;
- les **secrets** (clés d'API) sont chiffrés avec **DPAPI** (liés à votre compte Windows) et aucune copie de
  sauvegarde en clair n'est conservée.

Choix de publication favorables aux antivirus : publication en **dossier classique** (pas d'exécutable
auto-extractible qui décompresse du code dans `%TEMP%`), **manifeste `asInvoker`**, **métadonnées de version
complètes** (produit, éditeur, description, copyright). `build-setup.ps1` vérifie en outre que la publication ne
contient aucun script ni exécutable inattendu, lance une **analyse Microsoft Defender** de l'installateur et écrit
son empreinte **SHA-256** dans un fichier `.sha256` à côté du setup (à comparer avant installation).

**SmartScreen.** Tant que l'installateur n'est pas signé, Windows peut afficher « Windows a protégé votre
ordinateur » (éditeur inconnu) : cliquez sur **« Informations complémentaires »** puis **« Exécuter quand même »**.
Certaines suites de sécurité strictes, qui bloquent les programmes non signés lancés depuis *Téléchargements* ou
`%TEMP%`, peuvent exiger de lancer l'installateur de façon interactive depuis un autre dossier ou de l'ajouter à leurs
exceptions. Un **certificat de signature de code** supprime ce problème : `build-setup.ps1` signe l'exécutable, la
bibliothèque principale, l'installateur et le désinstallateur avec `signtool` quand l'empreinte (thumbprint) du
certificat est fournie par la variable d'environnement **`SCOUTLINK_CERT_EMPREINTE`** (ou le paramètre
`-CertificatEmpreinte`).

## Options de ligne de commande

| Option | Effet |
|---|---|
| `--visite` | Lance la visite guidée (si ScoutLink est déjà ouvert, l'instance en cours la démarre). |
| `--reduit` | Démarre réduit dans la zone de notification (utilisé par le raccourci de démarrage avec Windows). |
| `--redemarrage` | Usage interne : la nouvelle instance attend que l'ancienne se ferme (changement de langue). |

---

## 1. Observatoire mondial : les vrais joueurs, suivis réellement

### Source de données
- **[transfermarkt-datasets](https://github.com/dcaribou/transfermarkt-datasets)** (David Cariboo, licence **CC0**) :
  ~50 000 joueurs professionnels, ~1,9 million de feuilles de match (minutes, buts, passes décisives, cartons),
  ~650 000 valeurs marchandes historiques, ~30 championnats nationaux majeurs + coupes européennes et sélections.
- Téléchargement direct depuis le miroir public du projet (`MondeUrlBase`), avec **requêtes conditionnelles
  ETag / Last-Modified** : rien n'est retéléchargé si les données n'ont pas changé. ScoutLink vérifie lui-même les
  nouvelles données (chaque semaine par défaut ; contrôle toutes les 6 h tant que l'application est ouverte).
- Alternative hors ligne : *Importer un dossier* accepte les mêmes fichiers (`.csv` ou `.csv.gz`, ex. export Kaggle).
- **Couverture honnête** : ce sont les joueurs des premières divisions majeures et compétitions internationales,
  pas « tous les licenciés FIFA » (aucune base ouverte ne couvre les divisions amateurs ; la FIFA ne publie pas
  son registre). L'interface l'indique explicitement.

### Stockage local
- Base **SQLite** `%LOCALAPPDATA%\ScoutLink\monde\monde.db`, construite dans un fichier temporaire puis
  **échangée atomiquement** (la précédente est conservée en `.bak`). Tout fonctionne ensuite hors ligne.
- L'historique de forme vit dans une base **séparée** (`monde\historique.db`), car `monde.db` est remplacée à chaque import.
- Requêtes 100 % paramétrées (testées contre l'injection SQL), index sur les colonnes de tri et de filtre.
- Import complet (~57 Mo compressés) : environ une minute.

### Indice de forme ScoutLink (0-100)
Calculé pour chaque joueur à partir de ses matchs des 12 derniers mois **des données** (date de référence =
dernier match présent dans le jeu de données, pas la date du jour) :

| Composante | Poids | Calcul |
|---|---|---|
| Temps de jeu | 35 % | minutes pondérées par récence (demi-vie 45 jours) / un match complet par semaine |
| Production décisive | 35 % | (buts + passes décisives) / 90 min, lissage bayésien (+270 min), coefficient de compétition (C1 ×1,1 … championnats mineurs ×0,65), normalisé par poste |
| Dynamique de valeur | 20 % | log₂ du rapport valeur actuelle / valeur il y a 12 mois (×4 → 100, ÷4 → 0) |
| Discipline | 10 % | cartons pondérés (rouge = 3 jaunes) par 90 min |

Gardiens : temps de jeu 60 %, valeur 30 %, discipline 10 %. Sans minute récente, l'indice est plafonné à 25.
Avec ClubElo activé, la production décisive est aussi pondérée par la force de l'adversaire (coefficient borné entre
0,85 et 1,20). Chaque joueur reçoit aussi un **rang centile** parmi les joueurs ayant joué récemment. La fiche
explique chaque composante avec des jauges.

### Pages
- **Tableau de bord** : chiffres clés, alertes de vos joueurs suivis, palmarès (grande forme, pépites U21,
  valeurs en hausse, plus décisifs sur 6 mois).
- **Classement mondial** : recherche par nom, filtres nationalité / compétition / poste / âge / temps de jeu,
  7 tris, pagination côté base, colonnes triables.
- **Fiche joueur réel** : profil, sélections, contrat, indice de forme expliqué, **courbe de forme dans le temps**,
  courbe de valeur marchande, saisons (graphique + tableau), derniers matchs, boutons **Suivre**, **créer une
  alerte** et **export PDF**.
- **Alertes** : alertes déclenchées (lues / non lues) et règles personnalisées.
- **Clubs & championnats** et **Pépites** (voir Nouveautés).

### Suivi réel
*Suivre* crée une fiche locale liée (`IdExterne = tm:<id>`). À chaque actualisation des données, toutes les fiches
suivies sont **synchronisées** : club, âge, poste, photo, forme, valeur et saisons (note de saison calculée à partir
des faits). Une variation de forme de 10 points ou plus ajoute un commentaire daté ; une forme < 30 ou ≥ 80
déclenche une alerte sur le tableau de bord.

---

## 2. Mode jeu (PC, consoles, mobile)

| Plateforme | Comment |
|---|---|
| **PC** | Si vous activez la détection des jeux (Paramètres), ScoutLink repère le jeu (`FC26`, `FC25`, `eFootball`, `fm`, `UFL`… configurable) par **nom de processus** toutes les 10 s. À la fin du match, **Ctrl+Maj+S** (raccourci global) capture la fenêtre du jeu, lance l'OCR et enregistre la session si la confiance dépasse le seuil réglé. |
| **Consoles** (PS5, Xbox, Switch) | Compagnon mobile : photographier l'écran de stats de la télé avec le téléphone (QR code, réseau local), ou capture via le partage de la console / Remote Play / carte d'acquisition, puis *Importer une image*. |
| **Mobile** | Capture d'écran du jeu mobile transférée sur le PC, puis *Importer une image*, ou envoi direct par le compagnon mobile. |

- **Aucune interaction avec le jeu** : pas de lecture mémoire, pas d'injection, pas de hook DirectX — compatible
  avec les anti-triche (EA Javelin…).
- Capture : **Windows.Graphics.Capture**, puis `PrintWindow(PW_RENDERFULLCONTENT)`, puis copie de la zone d'écran
  (la première image non noire gagne ; méthode réglable dans les Paramètres). Une capture noire (plein écran
  exclusif) est détectée et l'utilisateur est invité à passer en *fenêtré sans bordure*.
- Zone de capture définissable à la souris (conversion DPI), délai réglable, côté de son équipe (gauche/droite).
- **OCR Windows local** (`Windows.Media.Ocr`) avec prétraitement multi-variantes + `ParseurStatsFifa` déterministe →
  7 indicateurs (construction, pression, possession, transition, finition, créativité, discipline), résumé,
  forces/faiblesses. Les valeurs incohérentes sont signalées et corrigeables.
- Captures à valider, saisie manuelle possible, sessions associables à un joueur, historique exportable/importable,
  analyse des tendances exportable en PDF.
- Icône dans la zone de notification avec *Capturer les stats du jeu*, notification à chaque capture.

---

## 3. Mes joueurs (talents et joueurs suivis)
- Liste filtrable (tous / suivis / réels / talents), tri par score, forme réelle, progression, valeur, écart note
  jeu / réalité.
- Fiche : notes d'observation (radar éditable), score, courbe d'évolution avec **projection**, buts/passes par
  saison, saisons éditables, commentaires, style de jeu agrégé, note en jeu comparée à la réalité, import
  API-Football, synchronisation réelle, export PDF, suppression **annulable**.
- **Comparer** jusqu'à 3 joueurs (radars superposés + tableau, meilleur critère mis en évidence), export PDF.
- **Recherche en ligne** : Observatoire local d'abord, puis TheSportsDB (gratuit) ou API-Football (clé facultative,
  chiffrée DPAPI) ; ajout et suivi en un clic.
- Sources web d'enrichissement : Wikipedia, **Wikidata** (jeunes joueurs reliés à l'Observatoire par leur
  identifiant Transfermarkt P2446), TheSportsDB, Football-Data.org (clé chiffrée DPAPI).
- Export **CSV pour Excel** (protégé contre l'injection de formules), sauvegarde/restauration JSON validée.

---

## 4. Expérience utilisateur
- Thèmes **Stade** (sombre) et **Clair**, barre de titre Windows assortie, contrastes vérifiés ; langue français / anglais.
- **Palette de commandes Ctrl+K** : pages, actions, vos joueurs et les 50 000 joueurs réels.
- Raccourcis : Ctrl+1…7 (pages), Ctrl+N (nouveau joueur), F1 (aide et visite guidée), Alt+← (retour), F5 (recharger),
  Ctrl+Q (quitter), Ctrl+Maj+S (capture en jeu, global).
- Dialogues intégrés (Échap, focus piégé), notifications non bloquantes annoncées aux lecteurs d'écran,
  boutons anti double-clic, états vides avec action, animations désactivées si Windows le demande.
- Commande vocale locale (`System.Speech`) pour naviguer et lancer les actions.
- Instance unique ; fermer la fenêtre la réduit dans la zone de notification ; position mémorisée.

---

## Structure du projet

| Dossier / fichier | Rôle |
|---|---|
| `Program.cs` | Point d'entrée WPF, instance unique, options de ligne de commande, thème, gestion globale des erreurs. |
| `Ui/FenetrePrincipale.cs` | Fenêtre : navigation, barre latérale, raccourcis, zone de notification, raccourci global, voix. |
| `Ui/Pages/` | Pages construites en C# : `PagesMonde.cs`, `PagesClubs.cs`, `PageAlertes.cs`, `PagePepites.cs`, `PagesJoueurs.cs`, `PageJeu.cs`, `PagesOutils.cs`, `PageAide.cs`, cartes du mode jeu. |
| `Ui/Visite.cs`, `Ui/VisiteEtapes.cs`, `Ui/Langue.cs` | Visite guidée (7 chapitres) et traductions (`Ui/Traductions/*.json`). |
| `Ui/Ui.cs`, `Ui/Tableau.cs`, `Ui/Graphiques.cs`, `Ui/Infra.cs`, `Ui/Palette.cs` | Fabrique de contrôles, tableau dense, graphiques (anneau, courbe, barres, radar, sparkline, jauge), dialogues, notifications, palette Ctrl+K. |
| `Ui/Theme.cs` + `Ui/Theme.xaml` | Palettes (jetons C#) et styles des contrôles. |
| `Monde/` | Observatoire : `LecteurCsv`, `ImportMonde`, `BaseMonde` (SQLite), `IndiceForme`, `ClubElo`, `HistoriqueForme`, `AlertesMonde`, `ServiceAlertes`, `RequetesClubs`, `PlanificateurMonde`, `ServiceMonde`. |
| `Jeu/` | Mode jeu : `SurveillanceJeux`, `CaptureFenetre`, `CaptureGraphique` (WGC), `RaccourciGlobal`, `ServiceJeu`, `LectureStatsRobuste`, `PretraitementImage`, `AnalyseSessions`, `NoteJeuVsReel`, compagnon mobile (`ServeurCompagnon`, `CompagnonMobile`, `PageMobile`). |
| `Rapports/` | Rapports PDF (PDFsharp) : `RapportPdf`, `DonneesRapport`, `MisePageur`, `PolicesPdf`. |
| `Depot.cs` / `IDepot.cs` / `Modeles.cs` | Fiches locales : JSON versionné, écriture atomique, audit, alertes, synchronisation. |
| `Serveur.cs` | Routage interne (`/api/...`) sans serveur HTTP, conservé pour l'interface et les tests. |
| `ApiSources.cs`, `Source*.cs`, `SourcesWeb.cs` | Connecteurs web. |
| `OcrEcran.cs`, `ParseurStatsFifa.cs`, `StyleJeu*.cs` | OCR et style de jeu. |
| `installer/` | Script Inno Setup (`ScoutLink.iss`) et textes d'accueil. |
| `build-setup.ps1`, `publish.ps1` | Construction de l'installateur ; publication simple. |
| `.github/workflows/` | Intégration continue (`ci.yml`) et publication (`release.yml`). |
| `ScoutLink.Tests/` | 284 tests xUnit (5 manuels ignorés en intégration continue). |
| `docs/` | Guide d'utilisation (`GUIDE.md`), recherches et choix techniques (`RECHERCHES.md`) ; livrés avec l'installateur. |

## Données utilisateur (`%LOCALAPPDATA%\ScoutLink\`)

| Fichier / dossier | Contenu |
|---|---|
| `joueurs.json` (+ `.bak`) | Fiches locales (schéma versionné, identifiants jamais réutilisés). |
| `style-jeu.json` (+ `.bak`) | Sessions de style de jeu. |
| `monde\monde.db` (+ `.bak`) | Observatoire mondial (SQLite), remplacé atomiquement à chaque import. |
| `monde\historique.db` | Historique de forme et de valeur (un instantané par import), base séparée. |
| `monde\alertes-regles.json` | Règles d'alerte personnalisées. |
| `monde\alertes.json` | Alertes déclenchées (lues / non lues, 500 maximum). |
| `monde\sources\` | Fichiers téléchargés, métadonnées ETag, cache ClubElo (`clubelo.csv`). |
| `config.json` | Réglages modifiés dans l'application (clé Football-Data chiffrée DPAPI, sans copie `.bak`). |
| `cle-api.txt` | Clé API-Football chiffrée DPAPI (sans copie `.bak`). |
| `interface.json` | Préférences d'interface : thème, langue, visite guidée déjà vue. |
| `fenetre.json` | Position de la fenêtre. |
| `audit.jsonl` | Audit des modifications. |
| `logs\scoutlink.log` | Journal technique. |
| `cache\`, `quota.json` | Cache des API web et suivi du quota. |

La variable d'environnement `SCOUTLINK_DONNEES` (chemin absolu) remplace ce dossier ; les tests l'utilisent pour ne
jamais toucher aux données réelles.

## Lancer, tester, publier

Prérequis : Windows 10 1809+ ; SDK .NET 10 pour compiler ; Inno Setup 6 pour l'installateur.

```powershell
dotnet run --project ScoutLink.csproj
dotnet test ScoutLink.Tests\ScoutLink.Tests.csproj
```

```powershell
.\build-setup.ps1
```

`build-setup.ps1` enchaîne : **tests**, **publication en dossier** (win-x64, self-contained, sans exécutable
auto-extractible) dans `publish\ScoutLink`, signature facultative, compilation **Inno Setup 6**
(`dist\ScoutLink-Setup-<version>.exe`), **analyse Microsoft Defender** (si disponible) et **empreinte SHA-256**
(`.sha256`). Option `-SansTests` déconseillée. `publish.ps1` reste disponible pour une publication simple.

Intégration continue (GitHub Actions) :
- `.github/workflows/ci.yml` : compilation (avertissements = erreurs), tests et publication en dossier à chaque
  push sur `main`/`master` et chaque pull request ;
- `.github/workflows/release.yml` : sur une étiquette `v*`, construit l'installateur (tests compris) et publie une
  Release GitHub avec le setup et son SHA-256 ; la signature s'active en définissant le secret
  `SCOUTLINK_CERT_EMPREINTE` et en important le certificat au préalable.

## Sources et licences

| Composant | Usage | Licence |
|---|---|---|
| [transfermarkt-datasets](https://github.com/dcaribou/transfermarkt-datasets) (issu de Transfermarkt) | Joueurs, matchs, valeurs marchandes | CC0 |
| [ClubElo](https://clubelo.com) | Force des clubs (désactivable) | selon les conditions du site |
| Wikipedia, Wikidata, TheSportsDB, API-Football, Football-Data.org | Enrichissement facultatif | selon leurs conditions ; Wikidata est en CC0 |
| [PDFsharp](https://github.com/empira/PDFsharp) 6.2.4 | Rapports PDF | MIT |
| [QRCoder](https://github.com/codebude/QRCoder) 1.6.0 | QR code du compagnon mobile | MIT |
| [AngleSharp](https://github.com/AngleSharp/AngleSharp) 1.5.1 | Lecture de pages HTML (source Wikipedia) | MIT |
| [Microsoft.Data.Sqlite](https://learn.microsoft.com/dotnet/standard/data/sqlite/) 11.0.0 | Base locale SQLite | MIT |
| System.Security.Cryptography.ProtectedData / Pkcs, System.Speech | DPAPI, dépendance de PDFsharp, commande vocale | MIT (.NET) |

Les licences des paquets sont celles publiées par leurs auteurs ; vérifiez-les dans `ScoutLink.csproj` et sur NuGet.
EA SPORTS FC, eFootball, Football Manager et UFL sont des marques de leurs propriétaires ; ScoutLink n'est affilié
à aucun d'eux.
