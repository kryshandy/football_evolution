# ScoutLink 2.0

ScoutLink est une **application de bureau Windows 100 % C#** (.NET 10, WPF) pour suivre l'évolution des
footballeurs professionnels réels du monde entier, repérer qui est en forme, observer des talents, et
transformer les statistiques de fin de match d'EA SPORTS FC, eFootball… en profil de style de jeu.

L'interface est entièrement construite en C# (aucun HTML, CSS, JavaScript ni WebView) : fenêtre WPF native,
pages générées par code, graphiques dessinés avec `OnRender`, thèmes définis par des jetons de couleur C#.

---

## 1. Observatoire mondial : les vrais joueurs, suivis réellement

### Source de données
- **[transfermarkt-datasets](https://github.com/dcaribou/transfermarkt-datasets)** (David Cariboo, licence **CC0**) :
  ~50 000 joueurs professionnels, ~1,9 million de feuilles de match (minutes, buts, passes décisives, cartons),
  ~650 000 valeurs marchandes historiques, ~30 championnats nationaux majeurs + coupes européennes et sélections.
- Téléchargement direct depuis le miroir public du projet (`MondeUrlBase`), avec **requêtes conditionnelles
  ETag / Last-Modified** : rien n'est retéléchargé si les données n'ont pas changé.
- Alternative hors ligne : *Importer un dossier* accepte les mêmes fichiers (`.csv` ou `.csv.gz`, ex. export Kaggle).
- **Couverture honnête** : ce sont les joueurs des premières divisions majeures et compétitions internationales,
  pas « tous les licenciés FIFA » (aucune base ouverte ne couvre les divisions amateurs ; la FIFA ne publie pas
  son registre). L'interface l'indique explicitement.

### Stockage local
- Base **SQLite** `%LOCALAPPDATA%\ScoutLink\monde\monde.db`, construite dans un fichier temporaire puis
  **échangée atomiquement** (la précédente est conservée en `.bak`). Tout fonctionne ensuite hors ligne.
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
Chaque joueur reçoit aussi un **rang centile** parmi les joueurs ayant joué récemment. La fiche explique
chaque composante avec des jauges.

### Pages
- **Tableau de bord** : chiffres clés, alertes de vos joueurs suivis, palmarès (grande forme, pépites U21,
  valeurs en hausse, plus décisifs sur 6 mois).
- **Classement mondial** : recherche par nom, filtres nationalité / compétition / poste / âge / temps de jeu,
  7 tris, pagination côté base, colonnes triables.
- **Fiche joueur réel** : profil, sélections, contrat, indice de forme expliqué, courbe de valeur marchande,
  saisons (graphique + tableau), derniers matchs, bouton **Suivre**.

### Suivi réel
*Suivre* crée une fiche locale liée (`IdExterne = tm:<id>`). À chaque actualisation des données, toutes les fiches
suivies sont **synchronisées** : club, âge, poste, photo, forme, valeur et saisons (note de saison calculée à partir
des faits). Une variation de forme de 10 points ou plus ajoute un commentaire daté ; une forme < 30 ou ≥ 80
déclenche une alerte sur le tableau de bord.

---

## 2. Mode jeu (PC, consoles, mobile)

| Plateforme | Comment |
|---|---|
| **PC** | ScoutLink détecte le jeu (`FC26`, `FC25`, `eFootball`, `fm`, `UFL`… configurable) par **nom de processus** toutes les 3 s. À la fin du match, **Ctrl+Maj+S** (raccourci global) capture la fenêtre du jeu, lance l'OCR et enregistre la session si la confiance dépasse le seuil réglé. |
| **Consoles** (PS5, Xbox, Switch) | Capture de l'écran de stats via le partage de la console, Remote Play, une carte d'acquisition, ou une **photo de la TV**, puis *Importer une image*. |
| **Mobile** | Capture d'écran du jeu mobile transférée sur le PC, puis *Importer une image*. |

- **Aucune interaction avec le jeu** : pas de lecture mémoire, pas d'injection, pas de hook DirectX — compatible
  avec les anti-triche (EA Javelin…). La fenêtre est capturée comme le ferait l'outil Capture d'écran Windows.
- Capture : `PrintWindow(PW_RENDERFULLCONTENT)` puis repli sur la zone d'écran ; une capture noire (plein écran
  exclusif) est détectée et l'utilisateur est invité à passer en *fenêtré sans bordure*.
- Zone de capture définissable à la souris (conversion DPI), délai réglable, côté de son équipe (gauche/droite).
- **OCR Windows local** (`Windows.Media.Ocr`) + `ParseurStatsFifa` déterministe → 7 indicateurs (construction,
  pression, possession, transition, finition, créativité, discipline), résumé, forces/faiblesses.
- Captures à valider, sessions associables à un joueur, historique exportable/importable.
- Icône dans la zone de notification avec *Capturer les stats du jeu*, notification à chaque capture.

---

## 3. Mes joueurs (talents et joueurs suivis)
- Liste filtrable (tous / suivis / réels / talents), tri par score, forme réelle, progression, valeur.
- Fiche : notes d'observation (radar éditable), score, courbe d'évolution avec **projection**, buts/passes par
  saison, saisons éditables, commentaires, style de jeu agrégé, import API-Football, synchronisation réelle,
  suppression **annulable**.
- **Comparer** jusqu'à 3 joueurs (radars superposés + tableau, meilleur critère mis en évidence).
- **Recherche en ligne** : Observatoire local d'abord, puis TheSportsDB (gratuit) ou API-Football (clé facultative,
  chiffrée DPAPI) ; ajout et suivi en un clic.
- Sources web d'enrichissement : Wikipedia, **Wikidata** (jeunes joueurs reliés à l'Observatoire par leur
  identifiant Transfermarkt P2446), TheSportsDB, Football-Data.org (clé chiffrée DPAPI).
- Export **CSV pour Excel** (protégé contre l'injection de formules), sauvegarde/restauration JSON validée.

---

## 4. Expérience utilisateur
- Thèmes **Stade** (sombre) et **Clair**, barre de titre Windows assortie, contrastes vérifiés.
- **Palette de commandes Ctrl+K** : pages, actions, vos joueurs et les 50 000 joueurs réels.
- Raccourcis : Ctrl+1…7 (pages), Ctrl+N (nouveau joueur), Alt+← (retour), F5 (recharger), Ctrl+Q (quitter),
  Ctrl+Maj+S (capture en jeu, global).
- Dialogues intégrés (Échap, focus piégé), notifications non bloquantes annoncées aux lecteurs d'écran,
  boutons anti double-clic, états vides avec action, animations désactivées si Windows le demande.
- Commande vocale locale (`System.Speech`) pour naviguer et lancer les actions.
- Instance unique ; fermer la fenêtre la réduit dans la zone de notification ; position mémorisée.

---

## Structure du projet

| Dossier / fichier | Rôle |
|---|---|
| `Program.cs` | Point d'entrée WPF, instance unique, thème, gestion globale des erreurs. |
| `Ui/FenetrePrincipale.cs` | Fenêtre : navigation, barre latérale, raccourcis, zone de notification, raccourci global, voix. |
| `Ui/Pages/` | Pages construites en C# : `PagesMonde.cs`, `PagesJoueurs.cs`, `PageJeu.cs`, `PagesOutils.cs`. |
| `Ui/Ui.cs`, `Ui/Tableau.cs`, `Ui/Graphiques.cs`, `Ui/Infra.cs`, `Ui/Palette.cs` | Fabrique de contrôles, tableau dense, graphiques (anneau, courbe, barres, radar, sparkline, jauge), dialogues, notifications, palette Ctrl+K. |
| `Ui/Theme.cs` + `Ui/Theme.xaml` | Palettes (jetons C#) et styles des contrôles. |
| `Monde/` | Observatoire : `LecteurCsv`, `ImportMonde`, `BaseMonde` (SQLite), `IndiceForme`, `ServiceMonde`. |
| `Jeu/` | Mode jeu : `SurveillanceJeux`, `CaptureFenetre`, `RaccourciGlobal`, `ServiceJeu`. |
| `Depot.cs` / `IDepot.cs` / `Modeles.cs` | Fiches locales : JSON versionné, écriture atomique, audit, alertes, synchronisation. |
| `Serveur.cs` | API JSON interne (`/api/...`) conservée pour les tests et un futur compagnon mobile. |
| `ApiSources.cs`, `Source*.cs`, `SourcesWeb.cs` | Connecteurs web. |
| `OcrEcran.cs`, `ParseurStatsFifa.cs`, `StyleJeu*.cs` | OCR et style de jeu. |
| `ScoutLink.Tests/` | 119 tests xUnit. |
| `docs/` | Recherches (sources de données, intégration jeu, UX, qualité) et feuille de route. |

## Données utilisateur (`%LOCALAPPDATA%\ScoutLink\`)

```text
joueurs.json(.bak)      fiches locales (schéma versionné, identifiants jamais réutilisés)
style-jeu.json(.bak)    sessions de style de jeu
monde\monde.db(.bak)    Observatoire mondial (SQLite)
monde\sources\          fichiers téléchargés + métadonnées ETag
config.json             réglages modifiés dans l'application (clé Football-Data chiffrée DPAPI)
cle-api.txt             clé API-Football chiffrée DPAPI
interface.json          thème · fenetre.json : position de la fenêtre
audit.jsonl             audit des modifications · logs\ : journal technique · cache\ : cache API
```

La variable d'environnement `SCOUTLINK_DONNEES` (chemin absolu) remplace ce dossier ; les tests l'utilisent pour ne
jamais toucher aux données réelles.

## Lancer, tester, publier

Prérequis : Windows 10 1809+ ; SDK .NET 10 pour compiler. Facultatif : un pack de langue OCR et une langue de
reconnaissance vocale Windows.

```powershell
dotnet run --project ScoutLink.csproj
```

```powershell
dotnet test ScoutLink.Tests\ScoutLink.Tests.csproj
```

```powershell
.\publish.ps1
```

`publish.ps1` produit `publish\ScoutLink\ScoutLink.exe` (fichier unique ; self-contained si possible).

## Attributions
Données joueurs : transfermarkt-datasets (CC0), issues de Transfermarkt. Wikipedia / Wikidata, TheSportsDB,
API-Football, Football-Data.org selon leurs conditions. EA SPORTS FC, eFootball, Football Manager et UFL sont des
marques de leurs propriétaires ; ScoutLink n'est affilié à aucun d'eux.

Voir [docs/RECHERCHES.md](docs/RECHERCHES.md) pour les choix techniques détaillés et la feuille de route.
