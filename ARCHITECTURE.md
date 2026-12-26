# Architecture

```
 Navigateur (bienici.com, ... )                         Machine locale (Docker)
┌──────────────────────────────────┐   POST /api/sync   ┌───────────────────────────────────┐
│ plugin/ (Tampermonkey)           │  Bearer <token>    │ server/ (ASP.NET Core 10)          │
│  adaptateur de site -> cartes    │ ─────────────────▶ │  ApiTokenMiddleware                │
│  SyncEngine : file + cache       │ ◀───────────────── │  Catalog (métier, en mémoire)      │
│  barre d'actions, masquage       │   ListingView      │   ├ DedupScorer (doublons)         │
└──────────────────────────────────┘                    │   └ IPersistence -> SQLite (/data) │
                                                        │  Pages Blazor (tableau de bord...) │
                                                        └───────────────────────────────────┘
```

Termes : voir le glossaire au début de [`README.md`](./README.md). Dans ce document, « serveur »
signifie toujours le serveur local, et « site » signifie toujours un site d'annonces.

## Principes

- **Le serveur est la source de vérité.** Il garde les annonces, les biens, les doublons, les
  statuts et l'historique.
- **Le plugin reste léger et autonome.** Il observe, il envoie, il affiche. Hors ligne, il garde
  une file d'actions et un cache d'états (stockage Tampermonkey). Il continue ainsi de masquer les
  annonces.
- **La décision s'applique au bien, pas à l'annonce.** Exemple : « pas intéressé » sur Bien'ici
  masque aussi l'annonce SeLoger que le serveur reconnaît comme le même bien.
- **Code générique au centre, code spécifique aux bords.** Seul `plugin/src/sites/<site>/` connaît
  un site.

## Arborescence

```
plugin/
  userscripts/            Script installable. Un fichier par instance (template v2).
    recherche-logement.mjs  { headers, config } -> dist/recherche-logement.user.js + .meta.js
    types.d.ts              Type UserscriptInstance (refuse apiToken dans config)
  scripts/build.mjs       Bundle esbuild. Génère les userscripts : @version, @require épinglé
                          sur plugin-vX.Y.Z, @updateURL/@downloadURL sur releases/latest.
  src/index.ts            init({ serverUrl }) : adaptateur + SyncEngine + Tracker + UI. VERSION.
  src/core/connection.ts  URL et token du serveur. Saisis dans le panneau, stockés dans Tampermonkey.
  src/core/types.ts       Types et contrat d'API (copie de server/.../Contracts)
  src/core/api.ts         Client HTTP (GM_xmlhttpRequest, en-tête Authorization)
  src/core/sync.ts        SyncEngine : file d'observations et d'actions, envoi par lots,
                          cache des ListingView, application optimiste, backoff hors ligne
  src/core/storage.ts     Wrapper GM_getValue / GM_setValue
  src/sites/              Adaptateurs : bienici/, seloger/ (cartes, page d'une annonce, JSON du site,
                          emplacements de pub vides à masquer)
  src/app/tracker.ts      Cartes de la page -> observations. État -> attributs data-tmrl-*.
  src/ui/                 Barre par carte, modales, bouton 🏠, CSS injecté
  tests/                  node:test (lecture de fixtures réelles, SyncEngine hors ligne)

server/
  src/RechercheLogement.Core/      Métier pur, sans dépendance NuGet
    Model/                Listing, Property, DuplicateLink, PropertyEvent, statuts, libellés
    Dedup/DedupScorer.cs  Score de doublon avec ses raisons
    Contracts/            DTO de /api/sync
    Services/Catalog.cs   Toutes les opérations (sync, statuts, fusion, requêtes des pages)
    Services/Persistence.cs  IPersistence + ChangeSet + InMemoryPersistence
  src/RechercheLogement.Server/    Hôte web
    Program.cs, ServerSettings.cs
    Api/                  /api/ping, /api/sync, /api/listings/{key}, /api/export + token
    Storage/SqlitePersistence.cs   Schéma, écriture en transaction
    Storage/SqliteMigrator.cs      Migrations (PRAGMA user_version, SQL + données JSON), sauvegarde, refus d'une base trop récente
    Components/           Pages Blazor (interactive server) : tableau de bord, à contacter,
                          biens, fiche, doublons, paramètres
  tests/RechercheLogement.Tests/   xUnit, sans réseau : DedupScorer, Catalog, API (WebApplicationFactory), parsers
  tests/RechercheLogement.LiveTests/ xUnit sur les vrais sites (Bien'ici, État, API géographiques), CI quotidienne
  Dockerfile
docker-compose.yml        Build local depuis les sources (développement)
deploy/                   docker-compose.yml (image GHCR :latest) + update.sh / update.ps1
.github/workflows/        voir « Intégration continue »
```

## Intégration continue

Une tâche par vérification, pour voir d'un coup d'œil ce qui échoue dans une PR :

| Workflow | Tâches | Quand |
| --- | --- | --- |
| `server.yml` | Format (`dotnet format`), Build et analyse (avertissements = erreurs, `AnalysisMode Recommended`, règles dans `server/.editorconfig`), Tests unitaires + couverture, Audit des dépendances (faille élevée = échec), Image Docker (construite, démarrée, pages interrogées). Puis publication de l'image et de `server-latest`. | PR et push touchant `server/`, `deploy/` ; chaque mercredi (correctifs de sécurité de l'image .NET) |
| `plugin.yml` | Lint (ESLint + typescript-eslint), Types, Tests unitaires + couverture, Build (+ `npm audit`). Puis publication du tag `plugin-v*`. | PR et push touchant `plugin/` |
| `live-sites.yml` | Tests sur les vrais sites : serveur (`RechercheLogement.LiveTests`) et parsers du plugin (`npm run test:live`). Échec planifié : une issue est ouverte ou commentée. Refus anti-robot de Figaro ou SeLoger : signalé, sans échec. | Chaque jour, PR touchant un connecteur |
| `repo-checks.yml` | actionlint, shellcheck, PSScriptAnalyzer, dependency-review (PR) | Toujours |
| `codeql.yml` | Analyse de sécurité et de qualité C# et TypeScript (onglet Security) | PR, push, chaque lundi |

Les publications attendent toutes les vérifications. Dependabot (`.github/dependabot.yml`) propose chaque semaine
une PR groupée par écosystème (NuGet, npm, Actions, image Docker).

Lancer les vérifications en local : `dotnet format --verify-no-changes`, `dotnet build -c Release`,
`dotnet test tests/RechercheLogement.Tests` (serveur) ; `npm run lint`, `npm run typecheck`, `npm test`,
`npm run test:live` (plugin). Tests sur les vrais sites : `dotnet test tests/RechercheLogement.LiveTests`.

## Modèle de données

| Entité | Rôle | Champs clés |
| --- | --- | --- |
| **Listing** | Une annonce sur un site. Clé `site:siteId`. | `PropertyId`, `Data` (prix, surface, pièces, CP, GPS, réf. agence, `OtherRefs`, agence + `AgencySiren`, `PhotoKeys`, extrait de description…), `FirstSeenAt`, `LastSeenAt`, `PriceHistory`, `Sources` (`card`/`api`) |
| **Property** | Le bien réel | `Status` (`None`, `Seen`, `Rejected`, `ToContact`), `ContactStage` (`Pending` → `Contacted` → `VisitScheduled` → `Visited` → `ApplicationSent` → `Accepted`/`Declined`), `Note`, `StatusChangedAt` |
| **DuplicateLink** | Paire candidate de doublons | `Score`, `Reasons`, `State` (`Suggested`, `Confirmed`, `Dismissed`), `DecidedBy` (`auto`/`user`) |
| **SavedSearch** | Recherche favorite : lien de recherche d'un site d'annonces (critères dans l'URL). Doublons permis. | `Name`, `Url`, `Site` (déduit de l'URL), `Note`, `Order`, `LastOpenedAt` |
| **PropertyEvent** | Historique d'un bien | changement de statut ou d'étape, note, fusion, dissociation, commentaire |

Règles :

- Chaque annonce a exactement un bien. Une nouvelle annonce crée un bien de statut `None`.
- Confirmer un doublon fusionne les deux biens. Le serveur garde **le bien le plus ancien** (son URL
  et son historique ne changent pas). Le serveur garde le statut de la décision la plus récente.
- Dissocier une annonce la place dans un nouveau bien. Le serveur marque ses liens `Dismissed` et ne
  les propose plus jamais.
- Le serveur ignore un statut du plugin si l'horodatage du statut est **antérieur** au dernier
  changement fait sur le serveur. Ce cas arrive quand une action reste en file pendant une coupure.
- Les données d'une carte HTML ne remplacent pas les données du JSON du site, qui sont plus
  précises.

## Synchronisation (`POST /api/sync`)

Détail dans [`docs/api.md`](./docs/api.md). Le plugin envoie un seul appel par lot. Cet appel
contient :

- `observations` : les annonces vues (données de la carte ou de l'API du site).
- `actions` : `setStatus`, `setNote`, `confirmDuplicate`, `dismissDuplicate`, `detach`. Chaque
  action a un `id` unique et un horodatage `at`.

La réponse contient :

- `appliedActionIds` et `rejectedActionIds`.
- Une `ListingView` par annonce concernée (statut, étape, note, annonces sœurs, suggestions, lien
  vers la fiche).

Les actions sont **idempotentes**. Le serveur garde leurs `id` pendant 90 jours. Si le plugin
renvoie une action après une coupure réseau, le serveur ne l'applique pas une deuxième fois.

## Sécurité

- Le script du plugin est public (GitHub Release). Il ne contient donc jamais le token. Vous saisissez
  le token dans le panneau 🏠. Tampermonkey le stocke hors du script (`GM_setValue`).
- Toutes les routes `/api/*` exigent `Authorization: Bearer <token>`. Le serveur compare le token en
  temps constant.
- Origine du token :
  1. `RechercheLogement__ApiToken`, si cette variable est définie.
  2. Sinon, le serveur génère un token au premier démarrage (32 octets aléatoires) et le stocke en
     base.

  La page Paramètres permet de régénérer le token.
- Le plugin appelle le serveur avec `GM_xmlhttpRequest` (`@connect localhost`). Le serveur n'ouvre
  donc pas d'en-têtes CORS. Aucune autre page web ne peut lire l'API depuis le navigateur.
- Les pages web du serveur n'ont pas d'authentification. Docker lie donc le serveur à `127.0.0.1`
  uniquement.
- Le serveur ne répond qu'aux noms `localhost`, `127.0.0.1` et `[::1]` (`AllowedHosts` dans
  `appsettings.json`). Un site malveillant dont le nom de domaine pointe vers `127.0.0.1` (DNS rebinding)
  reçoit une erreur 400. Pour utiliser un autre nom : variable d'environnement `AllowedHosts`.

## Détection de doublons (`DedupScorer`)

1. **Blocage** : le serveur compare uniquement les annonces du même code postal (75116 ≡ 75016).
2. **Rejets durs**. Chacune de ces différences exclut le même bien :
   - transaction différente ou type de bien différent.
   - codes postaux différents (sauf si les points GPS sont à moins de 300 m).
   - distance supérieure à 1,5 km (plus la marge de précision du GPS).
   - écart de surface supérieur à 10 %.
   - écart de 2 pièces ou plus.
   - SIREN d'agence différent (mentions légales RCS / SIRET : agences différentes).
3. **Points**. Score = points / 10, avec un maximum de 1.

   | Critère | Points |
   | --- | --- |
   | Même réf. agence | +6 (réf. compatible : +4). Toutes les références comptent : champ dédié du site, et « Réf. : … » / « Mandat n° … » trouvés dans la description ou un encadré |
   | Même agence | +1 (même SIREN, ou un mot commun dans le nom, hors mots génériques et ville) |
   | Agences différentes (noms) | −3 |
   | Même agence, références différentes | −3 |
   | Photos d'origine identiques | ≥ 2 photos : +6 (1 photo : +4) |
   | Description | quasi identique : +5 (proche : +3) |
   | Surface | écart ≤ 1 m² ou ≤ 2 % : +2 (≤ 5 % : +1) |
   | Prix | écart ≤ 2 % : +2 (≤ 8 % : +1) |
   | Position | GPS ≤ 150 m : +2 (≤ 400 m : +1), plus la marge de précision du GPS. Sans GPS, même CP : +1 |
   | Pièces identiques | +1 |
   | Étage identique | +1 |
   | Chambres identiques | +0,5 |
   | Meublé différent | −1 |

4. **Plafond** : un même bien est rarement confié à deux agences. Score plafonné à 0,6 (jamais de
   fusion automatique, au mieux une suggestion) si les noms d'agence diffèrent (sauf même
   référence) ou si la même agence donne deux références différentes. Un nom réduit à un sigle
   court (« YFR ») ne permet pas de conclure.
5. **Seuils** :
   - score ≥ 0,8 : fusion automatique (réversible).
   - score ≥ 0,5 : suggestion.

Un critère absent d'une des deux annonces ne compte ni pour ni contre.

## Ajouter un site

1. Créer `plugin/src/sites/<site>/parse.ts`. Ce fichier contient des fonctions pures. Ajouter une
   fixture HTML réelle et un test.
2. Créer `plugin/src/sites/<site>/adapter.ts`. Ce fichier contient les sélecteurs. Il peut aussi
   enrichir les données avec le JSON du site.
   Optionnel : `findDetail` / `parseDetail` (page d'une annonce : bandeau de suivi),
   `hideSelectors` (emplacements de pub vides à masquer), `isSearchPage` (bouton « Enregistrer
   cette recherche » du panneau 🏠).
3. Enregistrer l'adaptateur dans `plugin/src/sites/index.ts`.
4. Ajouter la ligne `@match` du site dans `plugin/userscripts/recherche-logement.mjs`. La mise à
   jour automatique déploie ce changement.
5. Ajouter le libellé du site dans `server/.../Model/Labels.cs`, et son domaine dans
   `SavedSearch.SiteOf` (`Model.cs`) pour regrouper ses recherches favorites.

## Mes projets (recherche faite par le serveur)

Partie séparée du catalogue : autres données (`projets.db`), autres services, autres pages.

```
Core/Projects/ProjectModel.cs     SearchProject (critères, mode de zone, AreaPlan, cache des lieux par site),
                                  ProjectResult (+ historique, groupe), ProjectMatcher, AreaFilter
Core/Projects/ProjectStore.cs     Projets, résultats, passages ; suivi (changements, retraits, réapparitions)
                                  et regroupement des annonces du même bien (DedupScorer)
Core/Geo/GeoShape.cs              Cercle ou polygones (isochrone) : appartenance, bord, distances
Core/Text/RefExtractor.cs         Références et SIREN écrits en clair (mêmes règles que le plugin)

Server/Sites/                     UN DOSSIER PAR SITE, chaque dossier regroupe les fonctionnalités du site
  SiteModule.cs                   Contrats : ISiteModule, IListingParser, ISearchAdapter, PlaceKinds...
  SiteRegistry.cs                 Modules enregistrés + sites "à venir" (PAP, Logic-Immo, Leboncoin, agences)
  SitesRegistration.cs            Client HTTP commun + enregistrement des modules
  Common/                         SiteHttp (erreurs lisibles), JsonRead (lecture tolérante)
  Bienici/  BieniciSite.cs            module (identité + fonctionnalités)
            BieniciListingParser.cs   1. parser d'annonces : JSON de l'API -> ListingData
            BieniciSearchAdapter.cs   2. adaptateur de recherche : lieux (suggest.json) + recherche
  Seloger/  SelogerSite.cs, SelogerListingParser.cs, SelogerSearchAdapter.cs (même découpage)
Server/Geo/GeoServices.cs         Géocodage (IGN), communes (geo.api.gouv.fr), isochrones (Valhalla/OSM),
                                  suggestions de saisie (lieux, adresses) et point -> commune / adresse
Server/Projects/AreaPlanner.cs    Zone d'un projet : point, forme exacte, départements, communes
Server/Projects/ProjectRunner.cs  Lancement + ProjectScheduler (BackgroundService, chaque minute)
Components/Pages/Projets.razor, ProjetEdit.razor, Projet.razor
Components/Shared/SuggestInput.razor   Champ avec suggestions (flèches, Entrée, « ; » ou « , » valide)
Components/Shared/ZoneMap.razor        Carte Leaflet (wwwroot/app.js : rl.zoneMap) : clic, marqueur
                                       déplaçable, cercle, isochrone, lieux choisis
```

Saisie de la zone (`ProjetEdit`) : en mode lieux, chaque suggestion choisie devient un
`ProjectLocation` typé (commune avec code INSEE, codes postaux et centre ; code postal ; département),
affiché en étiquette. Les projets plus anciens gardent des lieux « libres » (texte transmis tel quel).
En modes rayon et temps de trajet, le point choisi (suggestion ou carte) est enregistré dans
`SearchProject.Center` : il n'est plus géocodé au lancement, et l'empreinte de la zone suit ses
coordonnées. Un texte non validé reste géocodé au lancement. Leaflet 1.9.4 est chargé depuis unpkg
(avec contrôle d'intégrité) et le fond de carte vient des tuiles OpenStreetMap.

Déroulement d'un lancement :

1. **Zone** (modes rayon / temps de trajet) : point choisi (sinon géocodage du texte), cercle ou isochrone (cercle estimé
   si l'isochrone échoue), départements touchés (centre + 24 points du bord), communes de ces
   départements avec leur centre (« dans la zone » si le centre y est, marge 1,5 km). Gardée dans le
   projet, recalculée si la zone change ou tous les 30 jours.
2. **Lieux par site** : ce que chaque site sait chercher (`ISearchAdapter.SupportedPlaces`) décide.
   Mode lieux : commune (nom + code postal pour départager les homonymes), code postal ou département
   choisis. Zone : codes postaux de la zone (≤ 80), sinon départements.
   Les lieux reconnus sont gardés dans `SearchProject.PlaceCache`.
3. **Recherche** avec les filtres du site, plus récentes d'abord (Bien'ici : 100 par page ; SeLoger :
   30 par page puis `classifiedList`), jusqu'à 300 (lieux) ou 1 000 (zone) annonces.
4. **Filtre local** : critères (`ProjectMatcher`) et forme exacte de la zone (`AreaFilter` : GPS de
   l'annonce, sinon centre de sa commune, marge 500 m + flou GPS).
5. **Suivi** (`ProjectStore.ApplyResults`) : nouvelle annonce (regroupée avec un bien connu si le score
   de doublon ≥ 0,8), changements (prix, charges, surface, pièces, meublé, agence, titre, texte),
   retrait (absente d'une recherche **complète**), réapparition. Un `ProjectRun` par site.

Ajouter un site : un dossier `Server/Sites/<Site>/` avec `<Site>Site.cs` (module) et ses
fonctionnalités, une ligne dans `SitesRegistration.AddSites`, des tests de conversion sans réseau
(`ProjectTests`). Ajouter une fonctionnalité à tous les sites : une interface dans `SiteModule.cs`,
une propriété dans `ISiteModule`, une classe par dossier.

## Interface

`wwwroot/app.css` porte les couleurs (variables `:root`, thèmes clair et sombre). Le vert sert aux actions, le bleu
aux biens à contacter. Tout est embarqué dans l'image, sans CDN : police Hanken Grotesk (OFL), icônes Lucide
(`wwwroot/icons.svg`, composant `Icon`), Leaflet et Leaflet.markercluster (`wwwroot/lib`). Seul le fond de carte vient d'Internet. Les
émojis restent dans les textes qui citent un bouton du plugin.

## Projets et catalogue

Les résultats d'un lancement partent aussi dans `Catalog.Sync` (observations `api`) : mêmes doublons, mêmes
statuts que le plugin. Le catalogue ne connaît pas les projets. Une page passe un filtre (`PropertyQuery.Scope`) :
`ProjectSelection.Scope` garde les résultats du projet et les annonces qui respectent ses critères et sa zone
(`ProjectScope`). Ce périmètre n'est pas stocké : il suit les modifications du projet, et les anciennes annonces
y entrent sans migration. Les recherches favorites, elles, ont un `ProjectId` optionnel.

## Cessions de l'État

`Sites/Etat/` lit des pages HTML (Drupal), pas une API : `EtatListingParser` repose sur des classes relevées en
novembre 2026 (`fr-card__link`, `property-title`, `data-lat`/`data-lon`, `Procédure de vente`). Les tests
utilisent des extraits réels (`Fixtures/etat-*.html`). Si le site change, ce sont eux qu'il faut mettre à jour.
Les lieux du projet deviennent des départements ; le code postal d'un bien vient de son code INSEE (geo.api.gouv.fr).

## Relais navigateur (SeLoger)

SeLoger refuse les appels du serveur. `SelogerSearchAdapter` passe donc par `Sites/Common/BrowserRelay.cs` :

1. l'adaptateur dépose une requête et attend sa réponse ;
2. le plugin (`plugin/src/core/relay.ts`), dans un onglet du site, la récupère par attente longue
   (`GET /api/relay/next`), vérifie l'adresse (`relayPaths` de l'adaptateur), l'exécute avec `fetch` ;
3. il renvoie la réponse brute (`POST /api/relay/{id}/result`), et le serveur la lit comme un appel direct.

Choix retenu (issue #4) : pas d'image Docker de collecte, ni de copie de cookies vers le serveur. Le navigateur
de l'utilisateur fait déjà foi, les sessions restent chez lui, et une image dédiée serait lourde sans garantie de
passer. En contrepartie, il faut un onglet ouvert. Une requête à la fois, délai réglable, arrêt dès qu'une
vérification apparaît.

Pour un nouveau site bloqué : `relayPaths` dans son adaptateur de plugin, et `BrowserRelay` dans son
adaptateur de recherche.

## Contours des lieux

`GET /geo/contours/{type}/{code}` (`Geo/GeoContours.cs`) renvoie un GeoJSON au navigateur, qui l'affiche dans `ZoneMap` :

- départements et régions de métropole : fichiers simplifiés embarqués (`Geo/Data/`, issus de
  [france-geojson](https://github.com/gregoiredavid/france-geojson), données Admin Express de l'IGN, Licence
  ouverte). Le serveur reste utilisable pour ces contours sans Internet ;
- communes : `geo.api.gouv.fr` ;
- codes postaux : pas de découpage officiel, donc les contours des communes du code postal. Une commune
  à plusieurs codes postaux apparaît entière ;
- départements d'outre-mer : contours de leurs communes.

La modale de sélection (`ZonePicker`) travaille sur une copie des lieux du projet. `GeoServices.PlaceLevelsAtAsync`
renvoie les lieux sous un point, du code postal à la région, et `PostalCodesAroundAsync` les codes postaux dont une
commune a son centre dans un rayon. Le pinceau envoie les points de chaque trait ; `CommunesUnderStrokeAsync`
garde les communes dont le centre est à moins d'une taille de pinceau d'un point. Une région est demandée aux sites département par département (`ProjectRunner.ToQueries`).

Les réponses de `geo.api.gouv.fr` sont gardées en mémoire. Si un contour manque, le lieu reste utilisé pour la
recherche, et la carte l'indique.

## Pistes

- Hash perceptuel des photos, pour les sites qui hébergent une nouvelle copie des images.
