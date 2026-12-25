# Cinedex

Catalogue de films et de séries pour Windows, macOS et Linux, avec une application de consultation pour Android.
Les fiches sont enrichies depuis TMDb ; Cinedex analyse les dossiers de fichiers vidéo et suit les visionnages et les prêts. Il exporte la liste en CSV, TSV ou Excel.

## Fonctionnalités

- **Catalogue** : fiches TMDb (films, séries, collections, acteurs et réalisateurs), notes IMDb, Rotten Tomatoes et Metacritic, recherche par pertinence (titres, générique, sans accents), recherche multicritère, galeries, doublons et leur fusion.
- **Fichiers** : analyse des dossiers et des disques USB (MediaID), caractéristiques techniques (MediaInfo), fichiers `.nfo` (Kodi), renommage des fichiers d'après la fiche.
- **Suivi** : vus, favoris, notes, prêts, suivi des séries, recommandations, listes de référence.
- **Partage** :
  - affichage web en lecture seule sur le réseau de la maison (code PIN ou QR code) ;
  - disque cadeau : un coffret autonome, avec la page du catalogue et VLC, sur un disque à offrir ;
  - export CSV, TSV ou Excel.
- **Sécurité des données** : sauvegardes et restauration vérifiée, copie automatique avant chaque migration de schéma, plusieurs catalogues.
- **Confort** : 10 langues (dont l'arabe, de droite à gauche), thèmes et jeux d'icônes, économiseur d'écran, mises à jour automatiques, accessibilité au clavier et aux lecteurs d'écran.

L'aide intégrée (F1) décrit chaque fonction en détail : [français](src/Cinedex.App/Help/help-fr.md), [anglais](src/Cinedex.App/Help/help-en.md).

## Prérequis

- SDK .NET 10 (version fixée dans `global.json`).
- Pour l'application Android seulement : la charge de travail .NET Android, puis le JDK et le SDK Android (voir `build/android.ps1`).

## Commandes

```bash
dotnet build
```

```bash
dotnet test --project tests/Cinedex.Tests      # tests unitaires et d'intégration (SQLite réel)
dotnet test --project tests/Cinedex.UiTests    # tests d'interface : vraies fenêtres rendues sans écran (Avalonia Headless)
```

```bash
dotnet run --project src/Cinedex.App
```

La CI (`.github/workflows/ci.yml`) lance les deux suites de tests sur Windows, Linux et macOS, et compile l'application Android. Une étiquette `v*` publie une version (`release.yml`) une fois la CI verte sur le même commit.

## Linux : installation de l'archive portable

```bash
sudo tar -xzf Cinedex-<version>-linux-x64.tar.gz -C /opt   # → /opt/cinedex
bash /opt/cinedex/install.sh                               # lanceur + icônes (utilisateur courant)
```

`install.sh` pose `cinedex.desktop` (`StartupWMClass=Cinedex`, égal au WM_CLASS de la fenêtre) et les icônes
hicolor de 16 à 512 px : c'est ce qui donne à Cinedex son icône dans le dock GNOME. Lancé avec `sudo`, il installe
pour tous les utilisateurs (`/usr/local/share`) ; `--uninstall` retire le tout. L'application se lance en
utilisateur normal.

## Données

- Par défaut : `%APPDATA%\Cinedex` (Windows), `~/Library/Application Support/Cinedex` (macOS), `$XDG_DATA_HOME/cinedex` (Linux).
- Mode portable : créer un fichier vide `portable.flag` à côté de l'exécutable ; les données vont alors dans `./data`.
- Chaque catalogue est une base SQLite (`catalogs/<nom>/cinedex.db`) avec ses images. Une sauvegarde est faite automatiquement avant chaque migration de schéma ; une base migrée ne s'ouvre plus avec une version plus ancienne de Cinedex.

## Licence et signature

Cinedex est publié sous licence [MIT](LICENSE).

La signature Authenticode des paquets Windows par la
[SignPath Foundation](https://signpath.org/) est préparée mais pas encore en service :
la chaîne de publication est prête et la demande d'adhésion reste à déposer. Jusque-là,
Windows affiche son avertissement SmartScreen, et chaque archive publiée porte son
empreinte SHA-256. Voir [CODE_SIGNING_POLICY.md](CODE_SIGNING_POLICY.md) et
[docs/signature-windows.md](docs/signature-windows.md).

## Sources de données

- **TMDb** : fiches, images, génériques, collections. This product uses the TMDB API but is not endorsed or certified by TMDB.
- **OMDb** (facultatif, avec votre clé) : notes IMDb, Rotten Tomatoes et Metacritic.
- **IMDb** : identifiants, liens et, en option, ses jeux de données officiels non commerciaux (`datasets.imdbws.com`). Aucun site n'est scrapé.

Les clés d'API sont gardées dans le magasin de secrets du système, jamais dans la base ni dans les journaux.

## Structure

| Dossier | Rôle |
| --- | --- |
| `src/Cinedex.Core` | Modèle métier, chemins, langues, règles sans dépendance |
| `src/Cinedex.Data` | SQLite : schéma, migrations, dépôts, export |
| `src/Cinedex.Media` | Analyse des dossiers, noms de fichiers, MediaInfo, `.nfo` |
| `src/Cinedex.Metadata` | Clients TMDb, OMDb et jeux de données IMDb |
| `src/Cinedex.Web` | Affichage web (serveur local en lecture seule) |
| `src/Cinedex.App` | Application de bureau Avalonia (MVVM), aide F1 |
| `src/Cinedex.Android` | Application Android de consultation, hors de `Cinedex.slnx` |
| `src/Cinedex.Icons` | Jeux d'icônes d'origine (ressources) |
| `tests/Cinedex.Tests` | Tests xUnit (unitaires et intégration) |
| `tests/Cinedex.UiTests` | Tests d'interface Avalonia Headless |
| `build/` | Paquets, installateur, Android, VLC et MediaInfo, extraction des textes à traduire |
