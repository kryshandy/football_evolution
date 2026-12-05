# ScoutLink 2.0 — recherches, choix techniques et feuille de route

Ce document résume les recherches ciblées menées pour la version 2.0 (sources de données ouvertes,
intégration aux jeux, audit d'interface, contrôle qualité) et ce qui reste à faire.

---

## 1. Données réelles de joueurs : quelle base ouverte ?

| Source | Couverture | Licence / accès | Verdict |
|---|---|---|---|
| **transfermarkt-datasets** (dcaribou) | ~50 k joueurs, ~1,9 M apparitions, valeurs marchandes historiques, ~30 championnats + coupes UEFA + sélections ; mise à jour hebdomadaire | **CC0**, CSV.gz sur un miroir public (R2) + Kaggle | **Retenu** : seule base ouverte avec historique match par match ET valeurs, téléchargeable sans clé |
| Wikidata (SPARQL) | des centaines de milliers de footballeurs, identité, clubs (P54), sélections, **P2446 = ID Transfermarkt** (~220 k entités) | CC0 | Retenu en complément : identité, photos, liaison à l'Observatoire via P2446 |
| Football-Data.org | 12 compétitions en gratuit, 10 requêtes/min | clé gratuite | Conservé (effectifs), clé chiffrée DPAPI |
| API-Football | stats détaillées par saison | 100 requêtes/jour en gratuit | Conservé pour l'import ciblé de saisons |
| FBref / StatsBomb | stats avancées | FBref a perdu les données Opta avancées (01/2026) ; StatsBomb Open Data = compétitions limitées | Non retenu |
| ClubElo | force des clubs | API publique | Piste future (coefficient de niveau plus fin) |
| Registre FIFA | — | non public | **Impossible** : aucune base ne couvre « tous les joueurs enregistrés à la FIFA » |

Points vérifiés : colonnes réelles des CSV (`players.csv` contient `international_caps`, `international_goals`,
`current_national_team_id` ; `competitions.csv` n'a **pas** de colonne `is_major_national_league` — le code la
traite comme facultative), URL du miroir, ETag servi par le miroir.

## 2. Indice de forme : pourquoi ce calcul
- **Récence** (demi-vie 45 jours) : la « forme » est un état récent, pas une moyenne de saison.
- **Référence = dernier match des données** : si le jeu de données s'arrête fin juin, la forme reste calculable
  en décembre (sinon tout le monde aurait 0).
- **Lissage bayésien** (+270 minutes neutres) : évite qu'un but en 10 minutes donne un « génie ».
- **Normalisation par poste** (attaquant 0,85, milieu 0,5, défenseur 0,22 contribution/90 = 80 points) et
  **coefficient de compétition** : un défenseur n'est pas pénalisé de ne pas marquer ; un but en C1 pèse plus.
- **Valeur marchande** en log-ratio : ×2 et ÷2 sont symétriques.
- Limites assumées : pas de stats défensives ni d'xG dans les données ouvertes ; l'indice mesure
  *temps de jeu + efficacité décisive + dynamique*, ce qu'affiche la fiche.

## 3. Intégration aux jeux
- **EA SPORTS FC 26** (`FC26.exe`) démarre suspendu sous l'anti-triche **Javelin** avant de créer sa fenêtre :
  la détection attend `MainWindowHandle ≠ 0`. Aucune lecture mémoire, injection ou hook : seule une capture
  d'écran, comme l'outil Capture Windows.
- EA ne publie aucune API de statistiques de match. Football Manager 26 a retiré l'export natif (un plugin
  communautaire existe ; non automatisé).
- Détection par WMI `Win32_ProcessStartTrace` = droits administrateur → remplacée par un sondage toutes les 3 s.
- Windows.Graphics.Capture permettrait de capturer sans bordure jaune mais exige une application empaquetée
  (MSIX) → piste future ; `PrintWindow(PW_RENDERFULLCONTENT)` + repli sur l'écran suffisent en fenêtré sans bordure.
- Consoles : PS5/Xbox ne permettent aucune intégration logicielle ; les voies réalistes sont la carte
  d'acquisition (désactiver HDCP sur PS5), Remote Play, ou la photo de l'écran → import d'image.

## 4. Audit d'interface (ancienne interface web)
L'audit a relevé 20 défauts dans l'ancienne interface HTML/JS (contrastes, modales non accessibles, état perdu au
rechargement, polices externes, focus…). Plutôt que de les corriger, l'interface a été **réécrite en WPF natif C#**
en reprenant les principes : tableaux denses, jetons de couleur contrastés, vrais dialogues avec focus piégé,
état de filtres conservé pendant la session, navigation clavier complète, aucune ressource externe.

## 5. Contrôle qualité — corrections appliquées
| Constat | Correction |
|---|---|
| Restauration d'une sauvegarde : entrées nulles acceptées, identifiants renumérotés | Validation complète *avant* remplacement, bornage des valeurs, identifiants conservés |
| Identifiants réutilisés après suppression (une session de style pouvait passer à un autre joueur) | Compteur `ProchainId` persistant |
| Fusion web par nom entre deux homonymes ayant chacun un identifiant | Fusion par nom seulement si les identités ne se contredisent pas |
| Réponses d'erreur API-Football (HTTP 200 + `errors`) mises en cache 24 h | Jamais mises en cache |
| Wikidata : `ORDER BY` croissant → joueurs du XIXᵉ siècle | Filtre nés ≥ 2004, tri décroissant, dédoublonnage, club actuel, P2446 |
| Football-Data : `id` numérique lu comme texte → aucune équipe | Lecteur d'identifiant numérique ; clé de cache par compétition + saison |
| Wikipedia : âge inventé (18) | Âge inconnu = 0 |
| Clé Football-Data en clair dans `config.json` | Chiffrée DPAPI |
| URL de mise à jour acceptée en http | HTTPS uniquement |
| Import de sessions de style non validé, fichier corrompu écrasé | Validation + copie `.corrompu-*` |
| Format de saison libre | `2025-26` ou `2025` |
| Arrondi bancaire (2,5 → 2) | `MidpointRounding.AwayFromZero` |
| Tests écrivant dans le vrai `%LOCALAPPDATA%` | `SCOUTLINK_DONNEES` + initialiseur de module |
| Export CSV vulnérable à l'injection de formules | Préfixe `'` sur `= + - @` |

## 6. Feuille de route
1. **Compagnon mobile LAN** : petit serveur Kestrel local + QR code avec jeton éphémère ; le téléphone envoie la
   photo de l'écran de stats directement (l'API `POST /api/style-jeu/ocr-image` existe déjà).
2. **Prétraitement OCR** : agrandissement ×2, niveaux de gris, seuillage d'Otsu, inversion pour les thèmes sombres ;
   contrôle de cohérence (possession gauche + droite = 100 %).
3. **Windows.Graphics.Capture** via empaquetage MSIX (capture fiable des jeux en plein écran sans bordure).
4. **ClubElo** pour un coefficient de niveau par club plutôt que par compétition.
5. **Liaison Wikidata ↔ Observatoire** étendue (P2446) : photos libres, sélections, prix individuels.
6. Historique de l'indice de forme (instantané à chaque import) pour tracer une courbe de forme dans le temps.
7. Signature de l'exécutable et intégration continue (build + tests à chaque push).
