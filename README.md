# ScoutLink

ScoutLink est une application Windows de repérage et de suivi de jeunes joueurs de football.  
Elle fonctionne comme une application desktop locale : une fenêtre WinForms héberge une interface WebView2, et la communication UI ↔ logique métier se fait par messages WebView2 (pas de serveur HTTP exposé).

## Ce que le projet fait déjà

### Application desktop
- **Lancement en fenêtre unique** : un mutex `Local\ScoutLink_<version>` empêche plusieurs instances (`Program.cs`). Si l’application est déjà lancée, la fenêtre existante est ramenée au premier plan.
- **Interface WebView2** : la fenêtre charge `wwwroot/index.html` via un hôte virtuel `scoutlink.local` mappé au dossier `wwwroot` (`Fenetre.cs`, `Config.cs`).
- **Zone de notification** : fermer la fenêtre la masque dans le tray ; le menu propose *Afficher*, *À propos*, *Quitter*. Double-clic sur l’icône réaffiche l’application.
- **Raccourcis clavier** : `Ctrl+N` (ajout), `Ctrl+T` (classement), `Ctrl+R` (joueurs réels), `Ctrl+Q` (quitter), `F5` (rechargement), `Ctrl+Shift+O` (capture OCR lorsque la fenêtre a le focus).
- **Position mémorisée** : taille/position/état maximisé sauvegardés dans `%LOCALAPPDATA%\ScoutLink\fenetre.json`.
- **Fallback WebView2** : si WebView2 ne démarre pas, l’application affiche un message et tente d’ouvrir l’URL dans le navigateur par défaut.

### Gestion des joueurs
- **Fiches joueurs locales** avec nom, pays, âge, poste, club, notes (vitesse, technique, passes, placement), suivi, photo/identifiants externes, carrière et commentaires.
- **Données de démonstration** : au premier lancement, un jeu de joueurs fictifs est créé (`Depot.DonneesDeDepart`).
- **Calculs automatiques** :
  - score = moyenne des 4 notes, ou dernière note de carrière si notes absentes ;
  - progression calculée par régression linéaire sur les notes de saison ;
  - niveau/texte : `bon`, `mediocre`, `inconnu`, avec seuil élite configurable.
- **Suivi** : marquer/unmarquer un joueur comme suivi.
- **Carrière** : ajout/suppression de saisons, tri par période, calcul automatique d’une note si `Note=0`.
- **Notes de scout** : ajout de commentaires horodatés.
- **Notes modifiables** : les 4 attributs peuvent être corrigés manuellement dans la fiche.
- **Comparateur** : sélection jusqu’à 3 joueurs pour comparaison visuelle.
- **Suppression avec restauration** : suppression via API + possibilité de restaurer un joueur (`/api/joueurs/restaurer`), utilisée par l’UI pour l’annulation.

### Import de joueurs réels / APIs
- **Recherche TheSportsDB** sans clé API (profil joueur, photo, poste, âge approximatif).
- **Recherche API-Football** avec clé utilisateur, pour profils et import de saisons.
- **Import des saisons** : récupère les saisons récentes, agrège stats par saison, calcule une note à partir du rating moyen pondéré par minutes ou d’une heuristique buts/passes.
- **Cache disque** des réponses API dans `%LOCALAPPDATA%\ScoutLink\cache` avec durée configurable (`DureeCacheHeures`, 24 h par défaut).
- **Quota journalier** API-Football suivi localement (`quota.json`, 100/jour par défaut).
- **Gestion de clé API** : clé stockée chiffrée DPAPI utilisateur (`cle-api.txt`, préfixe `PROTECTED:`), migration automatique depuis un ancien fichier en clair. Variable d’environnement `APIFOOTBALL_KEY` prioritaire.

### Commandes vocales locales
- **100 % local** : `CommandeVocale` utilise `System.Speech.Recognition` (moteur Windows). Aucune requête réseau, aucun modèle entraîné sur des données inventées.
- **Matching déterministe** : `MoteurCommandesVocales` normalise (accents, casse, ponctuation), gère des synonymes, des commandes à paramètre (`rechercher joueur Mbappé`, `comparer Mbappé et Haaland`) et une distance de Levenshtein pour tolérer les petites erreurs.
- **Repli intelligent** : quand la phrase n’est pas reconnue, l’application propose « Vouliez-vous dire… ? » au lieu d’échouer silencieusement.
- **Grammaire + dictée** : une grammaire ferme couvre la navigation/les actions, une dictée de secours aide sur les noms propres.
- **UI** : bouton 🎤 (`/api/voix`), modale d’aide des phrases, retour d’état (écoute, dernier texte, erreur). Les événements arrivent par le canal `voix` du pont WebView2.
- **Prérequis** : au moins un moteur de reconnaissance vocale installé dans Windows (Paramètres → Heure et langue → Langue).

### Sources web multiples
- **Orchestration** (`SourcesWeb`) : lance une ou toutes les sources actives, applique un délai maximal par connecteur, agrège les compteurs et n’interrompt pas les autres sources en cas d’échec.
- **Connecteurs** :
  - `SourceTheSportsDb` — profils, photos, postes, âge ;
  - `SourceWikipedia` — liste Golden Boy par année (analyse HTML via AngleSharp) ;
  - `SourceWikidata` — requêtes SPARQL (joueurs, clubs, dates de naissance, photos) ;
  - `SourceFootballData` — effectifs et profils via Football-Data.org ;
  - `ApiFootball` (existant) — recherche et import de saisons.
- **Identité et fusion** (`IdentiteJoueur`) : comparaison insensible aux accents/casse/ponctuation ; `Depot.Fusionner` complète les champs manquants **sans écraser** les notes, saisons, commentaires, suivi et identifiants déjà saisis.
- **Traçabilité** : commentaire de provenance unique par jour et par source ; audit `fusion-web`.
- **API** : `POST /api/web/mettreajour`, `GET /api/web/sources`, `GET /api/web/statut` (dernier résultat, durée, erreurs par source).
- **Configuration** : activation par source, `CleFootballData`, `FootballDataCompetition`, `FootballDataSaison`, cache et timeout.

### Style de jeu FIFA / EA FC (OCR local)
- **Capture d’écran + OCR pré-entraîné** : `OcrEcran` capture l’écran principal après un délai configurable, puis utilise `Windows.Media.Ocr` (moteur et langues fournis par Windows). ScoutLink n’entraîne aucun modèle et ne fabrique aucun jeu de données.
- **Analyse déterministe** : `ParseurStatsFifa` lit les libellés FR/EN (possession, tirs, passes, duels, xG, fautes…) et les colonnes gauche/droite, puis calcule 7 indicateurs 0–100 (construction, pression, possession, transition, finition, créativité, discipline), un score global et un résumé.
- **Fiche d’évaluation** : saisie manuelle possible, sessions horodatées, boutons Exporter/Importer JSON dans l’onglet, profils de référence (`tiki-taka`, `contre-attaque`, `pressing-haut`, etc.).
- **Persistance** : les sessions sont enregistrées dans `%LOCALAPPDATA%\ScoutLink\style-jeu.json` (écriture atomique + `.bak`).
- **API** : `GET/POST /api/style-jeu`, `DELETE /api/style-jeu/{id}`, `GET /api/style-jeu/ocr` (disponibilité/langues), `POST /api/style-jeu/ocr`.
- **Limites assumées** : pas de lecture mémoire du jeu, pas d’injection de code, pas de contournement d’anti-triche. L’OCR dépend de la qualité de l’écran et du pack de langue installé. L’analyse vidéo reste simulée et indépendante de ce volet.

### Analyse vidéo
- **Analyse simulée** : `AnalyseurVideo` génère des notes déterministes à partir du nom/pays/fichier/taille. L’UI et l’API exposent explicitement `simulation = true`.

### Persistance, export et sécurité des données
- **Stockage local** dans `%LOCALAPPDATA%\ScoutLink\`.
- **Format versionné** : `joueurs.json` avec `schemaVersion` (actuel : 2), compatibilité de lecture avec l’ancien format liste.
- **Écritures atomiques** : écriture `.tmp`, sauvegarde `.bak`, puis remplacement.
- **Récupération sur corruption** : si le JSON est illisible, copie `.corrompu-<timestamp>` conservée et message d’erreur exposé à l’UI.
- **Audit** : actions métier journalisées dans `audit.jsonl`.
- **Journal technique** : `logs\scoutlink.log`.
- **Export/import** : export JSON complet, export CSV côté UI, import d’une sauvegarde JSON.
- **Validation** : DataAnnotations sur les entrées API (`NouveauJoueur`, `NouvelleSaison`, notes, commentaires, etc.).

### Interface utilisateur
- **Pages** : Talents, Carrière, Ajouter un joueur, Joueurs réels, Comparer, Style de jeu.
- **Tableaux de bord** : KPI, filtres, tri, recherche, liste de joueurs.
- **Visualisations SVG** : anneau score, sparkline, courbe d’évolution/projection, barres buts/passes, radar des attributs.
- **Thèmes** : Stade, Blanc, Nuit.
- **Langue** : FR/EN côté UI.
- **Aide / À propos** : modales intégrées, informations de version/système/données.
- **Accessibilité/UX** : labels ARIA sur certains contrôles, focus visible, toasts, squelette de chargement, impression/PDF via styles print.
- **Mise à jour optionnelle** : si `UrlMiseAJour` est renseigné, appel d’un JSON distant `{"version":"...","url":"..."}` et notification si version plus récente.

### Tests et publication
- **Tests xUnit** : 80 tests couvrant le domaine, la voix (`MoteurCommandesVocales`), les sources web (identité, fusion non destructive, agrégation, erreurs), l’OCR (`ParseurStatsFifa`, disponibilité du moteur), la persistance/export/import des fiches de style, la liaison à un joueur, la synthèse multi-matchs, les profils, la configuration et le routeur (`IntegrationTests.cs`).
- **Script de publication** : `publish.ps1` publie en single-file win-x64, tente self-contained puis replie en framework-dependent ; crée un raccourci Bureau en best effort.

## Structure du projet

| Fichier / dossier | Rôle |
|---|---|
| `Program.cs` | Point d’entrée WinForms, instance unique, démarrage de la fenêtre. |
| `Fenetre.cs` | Fenêtre WebView2, tray, raccourcis, pont JS↔C#, persistance position. |
| `Serveur.cs` | Routeur API interne (`/api/...`), validation, sérialisation, gestion erreurs. |
| `Modeles.cs` | Modèles domaine et DTO d’entrée, calcul score/niveau/progression. |
| `IDepot.cs` / `Depot.cs` | Contrat et stockage JSON local, audit, import/export, CRUD, alertes. |
| `ApiSources.cs` | Intégrations TheSportsDB et API-Football, normalisation, mapping saisons. |
| `ISourceDonneesWeb.cs` / `SourcesWeb.cs` | Contrat des connecteurs web et orchestration (filtrage, délais, agrégation, statuts). |
| `SourceTheSportsDb.cs` / `SourceWikipedia.cs` / `SourceWikidata.cs` / `SourceFootballData.cs` | Connecteurs de données web (API + scraping). |
| `IdentiteJoueur.cs` | Normalisation d’identité et fusion non destructive des fiches. |
| `CommandeVocale.cs` / `MoteurCommandesVocales.cs` | Moteur vocal Windows local et matching déterministe des commandes. |
| `OcrEcran.cs` / `ParseurStatsFifa.cs` | Capture d’écran, OCR Windows pré-entraîné et analyse des stats FIFA/EA FC. |
| `StyleJeuEvaluator.cs` / `StyleJeuService.cs` | Calcul des indicateurs/style et persistance des fiches d’évaluation. |
| `CacheApi.cs` | Cache disque des réponses API + quota journalier. |
| `Secrets.cs` | Stockage chiffré DPAPI de la clé API-Football. |
| `AnalyseurVideo.cs` | Analyse vidéo simulée/déterministe. |
| `Config.cs` | Lecture de `appsettings.json` avec valeurs par défaut. |
| `Emplacements.cs` | Dossiers `%LOCALAPPDATA%\ScoutLink`, migration anciens fichiers, écriture atomique. |
| `Journal.cs` | Journal technique fichier. |
| `wwwroot/` | UI statique : `index.html`, `app.js`, `style.css`. |
| `ScoutLink.Tests/` | Tests unitaires et intégration routeur. |
| `publish.ps1` | Script de publication Windows. |
| `appsettings.json` | Configuration applicative. |

## Configuration (`appsettings.json`)

```json
{
  "Version": "1.2.0",
  "HoteVirtuel": "scoutlink.local",
  "SeuilBonneProgression": 3,
  "SeuilElite": 90,
  "DureeCacheHeures": 24,
  "QuotaJournalier": 100,
  "CleTheSportsDb": "123",
  "UrlMiseAJour": "",
  "TimeoutWebSecondes": 15,
  "NbTentativesWeb": 3,
  "SourceWikipediaActive": true,
  "SourceTheSportsDbActive": true,
  "SourceWikidataActive": true,
  "SourceFootballDataActive": false,
  "CleFootballData": "",
  "FootballDataCompetition": "PL",
  "FootballDataSaison": 2026,
  "OcrDelaiSecondes": 5,
  "OcrLangue": "fr-FR"
}
```

## Données utilisateur

Par défaut dans `%LOCALAPPDATA%\ScoutLink\` :

```text
joueurs.json          # données versionnées
joueurs.json.bak      # sauvegarde automatique
style-jeu.json        # fiches d'évaluation de style de jeu
style-jeu.json.bak    # sauvegarde automatique
cle-api.txt           # clé API chiffrée DPAPI
audit.jsonl           # audit des modifications
fenetre.json          # position/taille fenêtre
quota.json            # quota API journalier
logs\scoutlink.log    # journal technique
cache\                # cache réponses API
```

## Lancer, tester, publier

### Prérequis
- Windows 10 version 1809 ou plus récente (cible `net10.0-windows10.0.17763.0`).
- SDK .NET 10 pour compiler/tester.
- Runtime WebView2 Microsoft Edge recommandé. L’application prévoit un fallback navigateur si WebView2 est indisponible.
- **Voix** : une langue de reconnaissance vocale installée dans Windows.
- **OCR FIFA/EA FC** : un pack de langue OCR installé dans Windows (ex. `fr-FR`, `en-US`). L’onglet Style de jeu indique la disponibilité réelle et les langues détectées.

### Exécution en développement

```powershell
dotnet run --project ScoutLink.csproj
```

### Build

```powershell
dotnet build ScoutLink.csproj
```

### Tests

```powershell
dotnet test ScoutLink.Tests\ScoutLink.Tests.csproj
```

### Publication

```powershell
.\publish.ps1
```

Le script génère `publish\ScoutLink\ScoutLink.exe` et tente de créer un raccourci Bureau.

## Ce qui pourrait être amélioré

- **Architecture front/back** : `wwwroot/app.js` concentre beaucoup de responsabilités (état, rendu, routing, appels API, export, comparateur, formulaires, OCR). Un découpage en modules/composants faciliterait la maintenance.
- **API interne typée** : le contrat JS↔C# repose sur des chaînes de routes et JSON ad hoc. Un schéma partagé (OpenAPI-like interne, DTO TS/C# générés, ou constantes centralisées) réduirait les régressions.
- **Tests des connecteurs** : l’agrégation, la fusion et le parseur OCR sont couverts ; ajouter des tests HTTP mockés pour le parsing réel de TheSportsDB, Wikipedia, Wikidata et Football-Data.org.
- **Sélection de fenêtre OCR** : la zone rectangulaire mémorisée est disponible ; proposer directement la fenêtre du jeu (plutôt qu’une zone de l’écran principal) simplifierait encore la capture.
- **Liaison de style** : l’autocomplétion et le champ `JoueurId` sont en place ; une détection automatique par similarité de nom (au-delà de l’égalité normalisée) réduirait les fiches non liées.
- **Voix** : ajouter une confirmation orale des actions destructrices, un réglage de seuil de confiance et la sélection manuelle du moteur audio.
- **Accessibilité et i18n** : certaines chaînes restent en français dans la logique/UI, l’i18n est partielle, et quelques icônes/boutons pourraient avoir des libellés plus explicites.
- **Observabilité** : le journal technique est simple. Ajouter niveaux, rotation de logs et corrélation par action API aiderait au diagnostic.
- **Configuration** : les sources, la clé Football-Data, le timeout web et les réglages OCR sont modifiables dans l’interface ; exposer aussi les seuils, le cache, le quota et les tentatives, puis valider `appsettings.json`.
- **Sécurité/résilience** : valider davantage les URLs de photos/distantes côté affichage, limiter la taille des corps importés et prévoir une migration de schéma explicite.
- **Packaging** : ajouter versioning produit/assemblage, CI, signature de l’exe et nettoyage des artefacts `bin/obj/publish` du dossier source.
- **Analyse vidéo** : toujours simulée. Si le produit vise une vraie analyse, il faudra un pipeline média clair, des dépendances explicites et une communication honnête sur les limites.

## Bugs / points d’attention identifiés

- **État global du routeur dans les tests** : `Serveur.DefinirDepot` et `StyleJeuService.ConfigurerStockage` remplacent des états statiques globaux. Les tests sont isolés par classe, mais ce modèle resterait fragile si l’exécution devenait réellement parallèle.
- **OCR dépendant de l’environnement** : sans pack de langue OCR, l’onglet Style de jeu est indisponible (message explicite). La capture lit l’écran principal après un délai : toute fenêtre au premier plan à cet instant peut être lue.
- **Voix dépendante de l’environnement** : sans moteur de reconnaissance vocale Windows, le bouton 🎤 renvoie une erreur claire ; les noms propres restent la partie la plus fragile.
- **Fiches de style non liées automatiquement** : une évaluation manuelle crée une fiche par nom saisi ; le lien avec un joueur existant n’est fait que si le nom correspond exactement (insensible à la casse).
- **Artefacts de build présents dans le dossier** : `.gitignore` a été ajouté, mais `bin/`, `obj/` et `publish/` peuvent encore contenir des sorties générées localement.
- **Dépendance Windows** : WebView2, DPAPI, `System.Speech` et `Windows.Media.Ocr` rendent l’application volontairement Windows-only. C’est une contrainte à documenter pour toute évolution multiplateforme.
