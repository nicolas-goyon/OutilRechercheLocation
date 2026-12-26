# Recherche logement — plugin + serveur local

Outil personnel pour suivre une recherche de logement sur plusieurs sites d'annonces.

Termes utilisés dans ce dépôt :

- **Site d'annonces** : un site externe qui publie des annonces (par exemple Bien'ici).
- **Serveur local** : l'application web de ce dépôt (`server/`). Elle tourne sur votre machine.
- **Plugin** : le script Tampermonkey de ce dépôt (`plugin/`). Il tourne sur les sites d'annonces.
- **Annonce** : une publication sur un site d'annonces.
- **Bien** : un logement réel. Un bien peut avoir plusieurs annonces (doublons).

| Partie | Rôle | Techno |
| --- | --- | --- |
| [`plugin/`](./plugin) | Script Tampermonkey sur les sites d'annonces. Il ajoute des boutons à chaque annonce : 👁 vue, ✕ pas intéressé (masquée), 📞 me plaît / à contacter, note. Il masque des annonces automatiquement. Il affiche des badges de doublons. | TypeScript → bundle esbuild → `@require` jsDelivr |
| [`server/`](./server) | Serveur local. Il stocke toutes les annonces. Il regroupe les doublons en « biens ». Il suit les contacts (un tableau par étape). Il garde l'historique. Il sauvegarde les données. | ASP.NET Core 10 (API + Blazor) + SQLite, Docker |

Le plugin envoie au serveur local les annonces affichées et vos actions (`POST /api/sync`, protégé
par un token). Le serveur local répond avec l'état de chaque annonce.

Si le serveur local est arrêté, le plugin continue de masquer et d'étiqueter les annonces avec son
cache. Il garde les actions en attente. Il les envoie quand le serveur local redémarre.

Sites d'annonces compatibles : **Bien'ici**, **SeLoger**, **Leboncoin** et **PAP** (pages de résultats et
page d'une annonce). Pour ajouter un site d'annonces, lire
[`ARCHITECTURE.md`](./ARCHITECTURE.md).

## Démarrage

### 1. Le serveur local (Docker)

**Image publiée par la CI (recommandé, sans le code source).** Dans un dossier vide :

```bash
curl -LO https://github.com/nicolas-goyon/OutilRechercheLocation/releases/download/server-latest/docker-compose.yml
docker compose up -d
```

Windows (PowerShell) : `Invoke-WebRequest <même URL> -OutFile docker-compose.yml`, puis
`docker compose up -d`. Le fichier est aussi dans le dépôt :
[`deploy/docker-compose.yml`](./deploy/docker-compose.yml).

Ce compose prend l'image `ghcr.io/nicolas-goyon/outilrecherchelocation-server:latest`.

- **Mettre à jour** : `docker compose up -d --pull always`, ou les scripts `update.sh` / `update.ps1`
  (release `server-latest`, ou dossier `deploy/`). Les données sont conservées, la base est migrée au
  démarrage après sauvegarde. Les scripts vérifient que le serveur répond, et affichent le journal et la
  commande de retour arrière sinon. La page **Paramètres** affiche la version installée.
  Depuis les sources : `./update-local.sh`.
- **Revenir à une version** : `RL_TAG=0.2.42 docker compose up -d` (tags : `latest`, `<version>`,
  `sha-<commit>`).
  Une image plus ancienne refuse de démarrer sur une base plus récente, pour ne pas l'abîmer :
  restaurer d'abord une sauvegarde.
- **Autre port** : `RL_PORT=5090 docker compose up -d`.
- **Autre nom que `localhost`** (proxy local…) : ajouter `AllowedHosts: "localhost;127.0.0.1;mon-nom"` sous
  `environment`. Le serveur refuse les autres noms (erreur 400).

#### Sauvegardes et restauration

Avant de migrer une base existante, le serveur en écrit une copie dans le dossier `backups/` du volume
(`recherche-logement.v<version>.<date>.db`, `projets.v<version>.<date>.db`). Les 5 dernières copies de
chaque base sont gardées. Pour restaurer :

```sh
docker compose stop server
docker compose run --rm --no-deps --entrypoint bash server -c 'ls /data/backups'
docker compose run --rm --no-deps --entrypoint bash server -c '
  rm -f /data/recherche-logement.db-wal /data/recherche-logement.db-shm
  cp /data/backups/recherche-logement.v2.<date>.db /data/recherche-logement.db'
RL_TAG=<version compatible> docker compose up -d
```
- **Reprendre les données d'une installation en build local** : `docker volume ls`, puis
  `RL_VOLUME=<nom du volume> docker compose up -d`.

**Build local depuis les sources** (développement), à la racine du dépôt :

```bash
docker compose up -d --build
```

Ensuite :

1. Ouvrir <http://localhost:5080>.
2. Ouvrir la page **Paramètres**. Elle affiche le token du plugin et le lien d'installation.

La commande `docker compose logs server` affiche aussi le token.

Les données sont dans un volume Docker (fichier SQLite) : `recherche-logement-data` avec l'image
publiée. Le port est lié à
`127.0.0.1`. Le réseau n'a donc pas accès au serveur local.

Sans Docker : `cd server && dotnet run --project src/RechercheLogement.Server`. La base est alors
dans `src/RechercheLogement.Server/data/`.

### 2. Le plugin (Tampermonkey, mise à jour automatique)

1. Installer Tampermonkey.
2. Ouvrir
   <https://github.com/nicolas-goyon/OutilRechercheLocation/releases/latest/download/recherche-logement.user.js>.
   La page **Paramètres** du serveur local donne aussi ce lien.
3. Cliquer sur **Installer**.
4. Ouvrir une recherche sur bienici.com ou seloger.com. Au premier lancement, le panneau 🏠 s'ouvre sur
   **Connexion au serveur local**.
5. Coller le token (page **Paramètres** du serveur local).
6. Cliquer sur **Tester**, puis sur **Enregistrer**.

La barre d'actions apparaît alors sur chaque annonce. Le bouton 🏠 (en bas à droite) affiche l'état
de la connexion :

- badge `!` : le token est absent ou le serveur local refuse le token.
- badge `⚠` : le serveur local est arrêté.

**Mise à jour automatique** (mécanisme du template v2) :

1. Le script installé contient un `@updateURL` vers
   `releases/latest/download/recherche-logement.meta.js`.
2. Tampermonkey lit ce fichier à intervalles réguliers. Par défaut, il le lit une fois par jour
   (*Paramètres → Mise à jour des scripts*). Le bouton « Rechercher des mises à jour » du tableau de
   bord force une lecture.
3. Si le `@version` de ce fichier est plus élevé, Tampermonkey télécharge le nouveau script.
4. Le `@require` du nouveau script pointe vers le bundle du même tag sur jsDelivr.

Ne pas modifier le script dans l'éditeur Tampermonkey. La mise à jour suivante écrase les
modifications.

**Le script ne contient jamais le token**, car GitHub publie ce script. Vous saisissez le token dans
le panneau 🏠. Le plugin le garde dans le stockage Tampermonkey. Les mises à jour du script ne
changent pas ce stockage. Le build et la CI refusent un `apiToken` dans `plugin/userscripts/*.mjs`.

**Un seul script pour tous les sites d'annonces.** Pour ajouter un site d'annonces, ajouter une
ligne `@match` dans
[`plugin/userscripts/recherche-logement.mjs`](./plugin/userscripts/recherche-logement.mjs). Les
lignes `@connect localhost` et `@connect 127.0.0.1` autorisent le plugin à contacter le serveur
local.

En développement, `cd plugin && npm run build` produit aussi `dist/recherche-logement.user.js`
(avec la version de `package.json`). Pour tester un bundle local :

1. Remplacer le `@require` du script par `file:///…/plugin/dist/recherche-logement.js`.
2. Activer « Autoriser l'accès aux URL de fichiers » dans l'extension.

## Utilisation

Dans le plugin, sur chaque annonce :

| Bouton | Effet |
| --- | --- |
| 👁 | Vue : l'annonce reste visible, mais atténuée. |
| ✕ | Pas intéressé : l'annonce est masquée. Si le serveur local reconnaît un doublon, ses doublons sont masqués sur tous les sites d'annonces. |
| 📞 | Me plaît, à contacter : contour vert et étiquette d'étape (« À contacter », « Visite prévue »…). |
| ⋯ / 📝 | Note, annonces associées, lien vers la fiche du bien sur le serveur local. |
| 🔗 n | Le même bien a n autres annonces. |
| ≈ déjà vue ? 60 % | Doublon probable à confirmer. Cliquer sur « Même bien » ou « Pas le même ». |

Sur la page d'une annonce, le plugin affiche un bandeau **🏠 Suivi** au-dessus du titre, avec les
mêmes boutons (en clair) et le statut actuel. La page d'une annonce n'est jamais masquée.

Le plugin masque aussi les emplacements de pub des listes. Avec un bloqueur de pub, ces blocs
restent vides et laissent des trous (liste à côté de la carte sur Bien'ici, liste SeLoger).

Panneau 🏠, section **Affichage** : « Masquer les annonces vues 👁 » et « Masquer les annonces à
contacter 📞 ». Les deux cases cochées (ou le bouton « Nouvelles annonces seulement », aussi dans le
menu Tampermonkey) : seules les annonces jamais classées restent visibles. Le réglage vaut pour tous
les sites et tous les onglets. Les annonces « pas intéressé » restent toujours masquées.

Panneau 🏠, section **⭐ Recherches favorites** : sur une page de résultats, le bouton
« Enregistrer cette recherche » envoie l'URL (avec tous les critères) au serveur local. La section
liste aussi les recherches déjà enregistrées pour ce site.

Pages du serveur local :

- **Tableau de bord** : compteurs, biens à contacter, biens vus récemment.
- **📞 À contacter** : un tableau par étape. Les étapes sont : à contacter → agence contactée →
  visite prévue → visitée → dossier envoyé → dossier accepté / refusé. Les flèches font passer un
  bien à l'étape précédente ou suivante.
- **Tous les biens** : filtres (statut, texte, code postal, prix max, surface min) et tri.
- **Fiche d'un bien** : toutes ses annonces (tous sites d'annonces), historique de prix, note,
  commentaires datés (appels, visites…). Un bouton dissocie une annonce liée par erreur.
- **Doublons à vérifier** : comparaison côte à côte.
- **⭐ Recherches** : liens de recherche favoris (Bien'ici, SeLoger…), avec vos critères dans l'URL.
  Plusieurs recherches par site, même URL possible (doublons permis). Ajouter, modifier, dupliquer
  (pour une variante avec d'autres critères), réordonner, ouvrir une ou toutes les recherches d'un
  site. Le tableau de bord affiche des raccourcis.
- **🔎 Mes projets** : recherches complètes que le serveur lance lui-même (voir ci-dessous).

Dans **Tous les biens**, on choisit la vue en grille ou en liste, et on peut afficher la carte à côté. Elle suit les
filtres. Un bien sans GPS (SeLoger, tant que l'annonce n'a pas été ouverte) est placé au centre de sa commune,
avec un marqueur en pointillés.

Le sélecteur **Projet**, en haut de la barre latérale, limite le tableau de bord, À contacter, Tous les biens,
Doublons et Recherches à un projet. Un bien en fait partie s'il a été trouvé par le projet, ou si une de ses
annonces, vue avec le plugin, respecte les critères et la zone du projet. Les statuts sont communs à tous les
projets : un bien rejeté l'est partout.
- **Paramètres** : token (copier / régénérer), lien d'installation du plugin, export JSON.

### Mes projets

Un projet regroupe des critères, une zone et des sites. Le serveur interroge les sites, garde les
annonces conformes, regroupe celles du même bien et suit leur vie (changements, retraits). Ces données
sont **séparées** du suivi fait avec le plugin : autre base (`projets.db`, à côté de la base
principale), autres pages.

- **Zone**, trois modes, avec une carte (OpenStreetMap) pour pointer directement :
  - *Villes, codes postaux, départements* : le champ propose des suggestions dès la saisie (« rod »
    → Rodez, Rodelle… ; « 12850 » → le code postal et ses communes ; « avey » → Aveyron). Entrée (ou
    un clic dans la liste) ajoute le lieu reconnu comme une étiquette ; × ou Retour arrière le retire.
    Un clic sur la carte ajoute la commune cliquée. Le nom et le code postal de la commune sont transmis
    à chaque site (les homonymes sont départagés par le code postal).
  - *Rayon autour d'un point* : par exemple 15 km autour du travail. Le point se choisit dans les
    suggestions d'adresses (IGN) ou d'un clic sur la carte ; le marqueur se déplace à la souris. Le
    cercle s'affiche sur la carte.
  - *Temps de trajet autour d'un point* : par exemple 30 min en voiture (aussi à vélo ou à pied). La
    zone atteignable est calculée et affichée sur la carte dès que le point est choisi.

  Les sites ne cherchent ni dans un cercle ni par temps de trajet. Le serveur calcule la zone exacte
  (isochrone OpenStreetMap pour le temps de trajet), demande à chaque site les codes postaux qui la
  couvrent (ou les départements si la zone est très grande), puis garde seulement les annonces situées
  dans la zone exacte : position GPS de l'annonce, sinon centre de sa commune.
- **Critères** : location / achat, appartement / maison, prix, surface, pièces, chambres, meublé,
  mots-clés souhaités (au moins un) et exclus.
- **Sites**, par catégorie, activables un par un : *sites d'annonces immobilières* (**Bien'ici**, **SeLoger**, **Notaires de France**, **Figaro Immobilier**, **Green-Acres**, **ParuVendu**) ; PAP, Logic-Immo , *sites généralistes*, *sites d'agences*
- **Suivi de chaque annonce** : nouvelle, prix ou surface modifiés, retirée du site, de nouveau en
  ligne (avec la durée d'absence). Les annonces du même bien, sur le même site (republiée) ou sur des
  sites différents, sont regroupées : une carte par bien, avec l'historique de toutes ses annonces.
  Un bouton « Séparer » annule un regroupement erroné.
- **Lancement** : à la demande (« ▶ Lancer ») ou automatique (toutes les 1, 3, 6, 12 ou 24 h). Une
  recherche à la fois, avec une pause entre les pages. Au plus 300 annonces par site (1 000 en mode
  rayon / temps de trajet), les plus récentes d'abord. Un retrait n'est détecté que si la recherche du
  site était complète.
- `RechercheLogement__ProjectsAutoRun=false` coupe les lancements automatiques.
  `RechercheLogement__ProjectsDatabasePath` change l'emplacement de `projets.db`.
- **Cache des photos** : les 5 premières photos des biens (10 dès qu'on fait défiler un carrousel) sont
  téléchargées en tâche de fond et gardées en WebP (vignette 480 px et grande photo 1 600 px, environ 75 Ko
  par photo), dans `/data/photos`. Ordre : le bien ouvert, les biens affichés à l'écran, la liste de la page,
  puis les biens non notés du projet ouvert, du mieux au moins recommandé. Une photo à la fois, au plus une
  toutes les 2 s par site en tâche de fond (0,3 s pour ce que l'on regarde). 5 Go au plus
  (`RechercheLogement__PhotoCacheMaxGb`) : au-delà, les photos des biens disparus, refusés, puis vus ou à
  contacter partent en premier. `RechercheLogement__PhotoCache=false` le désactive.

## Développement

```bash
# Plugin
cd plugin && npm install && npm test && npm run build      # -> plugin/dist/recherche-logement.js + .user.js / .meta.js

# Serveur local
cd server && dotnet test                                    # tests xUnit (métier + API)
dotnet run --project src/RechercheLogement.Server           # http://localhost:5080
```

## CI/CD (GitHub Actions)

- [`plugin.yml`](./.github/workflows/plugin.yml) lance les tests et le build. Sur `main`, il publie :
  - le bundle sur un tag `plugin-vX.Y.Z`, que jsDelivr sert.
  - une GitHub Release avec `recherche-logement.user.js` et `.meta.js`.

  Cette Release déclenche la mise à jour automatique des plugins installés. Pour monter la version,
  écrire `[minor]` ou `[major]` dans un message de commit. Seul ce workflow crée des GitHub
  Releases. La Release « latest » est donc toujours la dernière version du plugin.
- [`server.yml`](./.github/workflows/server.yml) lance le build et les tests .NET, et valide
  `deploy/docker-compose.yml`. Sur `main`, il publie :
  - l'image `ghcr.io/nicolas-goyon/outilrecherchelocation-server` (tags `latest`, `0.2.<n° de run>`,
    `sha-<commit>`).
  - `docker-compose.yml`, `update.sh` et `update.ps1` en artefact du run (`server-deploy`) et sur la
    release `server-latest` (adresse fixe). Cette release est une *pre-release* : elle ne devient
    jamais « latest », qui reste réservé au plugin.

  Au premier envoi, GitHub crée le paquet GHCR en **privé**. Le rendre public (GitHub > Packages >
  outilrecherchelocation-server > Package settings > Change visibility), sinon `docker login ghcr.io`
  est nécessaire avant `docker compose up`.

## Limites connues

- Bien'ici : le plugin relit le JSON de la liste. Cela fait une requête de plus par page. Les deux
  annonces « mises en avant » n'ont souvent que les données de la carte.
- Mes projets, Cessions de l'État : les biens vendus par l'État sur
  [cessions.immobilier-etat.gouv.fr](https://cessions.immobilier-etat.gouv.fr/recherche-biens), en achat seulement.
  Le site n'affiche pas de prix (il dépend de la procédure : enchères, appel d'offres) : un prix maximum ne les
  écarte donc pas. Le serveur lit la liste (5 pages environ), puis les fiches des départements du projet, une page
  par seconde.
- Mes projets, SeLoger, Leboncoin et PAP : ces sites refusent les appels hors navigateur. La recherche est donc
  faite par le plugin, dans un onglet du site ouvert (seloger.com, leboncoin.fr, pap.fr), à raison d'une requête toutes les 2 secondes au moins
  (`RechercheLogement__SiteRelayDelayMs`). Sans onglet, le projet affiche « En attente d'un onglet… » et la
  recherche repart à l'ouverture d'un onglet. Si le site demande une vérification, la recherche s'arrête :
  la passer dans l'onglet, puis relancer le projet. Rien n'est contourné automatiquement. Vérifiez que cet
  usage personnel respecte les conditions d'utilisation du site.
- Notaires de France : le site demande 10 s entre deux requêtes (robots.txt), et une fiche est lue par annonce :
  une recherche sur un département prend plusieurs minutes. Pas de position GPS.
- Figaro Immobilier : par le serveur MCP public du site (son API web est interdite aux robots). 20 annonces par
  appel, sans page suivante : quand une zone en a plus, la fourchette de prix est découpée en tranches (60 appels
  au plus par recherche). Pas de recherche par code postal ; le code postal est retrouvé d'après la commune.
- Green-Acres : achat seulement ; une fiche est lue par annonce (code postal, DPE, position approximative).
- ParuVendu : pas de date de publication ni de GPS (centre de la commune) ; le code postal est retrouvé d'après
  la commune.
- Leboncoin : 35 annonces par page ; la position est celle de la commune, sauf si le vendeur a donné l'adresse.
  Équipements obligatoires : un seul par groupe est envoyé au site (« piscine » ou « jardin »), l'outil vérifie
  les autres.
- PAP : un type de bien par recherche (le site ne les combine pas) ; la fiche de chaque annonce est lue (code
  postal, terrain, DPE, date). Les annonces « à proximité », ajoutées par PAP quand la zone en a peu, sont
  ignorées.
- SeLoger : le JSON de la liste ne contient ni position GPS ni photos d'origine (les photos sont
  renommées). La position GPS et les charges viennent de la page de l'annonce, une fois ouverte.
- Le serveur local n'a pas de connexion utilisateur. Il doit tourner sur votre machine, lié à
  `127.0.0.1`.
