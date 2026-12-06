# Cinedex

Catalogue de films et de séries, multiplateforme (Windows, macOS, Linux). Cinedex reprend les fonctionnalités d'un gestionnaire de collection vidéo de bureau : fiches enrichies depuis TMDb, scan des dossiers de fichiers vidéo, suivi des visionnages et des prêts, export HTML et CSV.

Nom de code provisoire. L'inventaire fonctionnel et l'architecture sont décrits dans le document de conception du projet.

## Prérequis

- SDK .NET 10 (version fixée dans `global.json`).

## Commandes

```bash
dotnet build
```

```bash
dotnet test --project tests/Cinedex.Tests
```

```bash
dotnet run --project src/Cinedex.App
```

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
- Chaque catalogue est une base SQLite (`catalogs/<nom>/cinedex.db`) avec ses images. Une sauvegarde est faite automatiquement avant chaque migration de schéma.

## Licence et signature

Cinedex est publié sous licence [MIT](LICENSE).

La signature Authenticode des paquets Windows par la
[SignPath Foundation](https://signpath.org/) est préparée mais pas encore en service :
la chaîne de publication est prête et la demande d'adhésion reste à déposer. Jusque-là,
Windows affiche son avertissement SmartScreen, et chaque archive publiée porte son
empreinte SHA-256. Voir [CODE_SIGNING_POLICY.md](CODE_SIGNING_POLICY.md) et
[docs/signature-windows.md](docs/signature-windows.md).

## Sources de données

Cinedex utilise l'API TMDb. This product uses the TMDB API but is not endorsed or certified by TMDB.
IMDb n'est utilisé que pour les identifiants, les liens et, en option, ses jeux de données officiels non commerciaux ; aucun site n'est scrapé.

## Structure

| Dossier | Rôle |
| --- | --- |
| `src/Cinedex.Core` | Modèle métier, chemins, règles sans dépendance |
| `src/Cinedex.Data` | SQLite : schéma, migrations, dépôts |
| `src/Cinedex.App` | Interface Avalonia (MVVM) |
| `tests/Cinedex.Tests` | Tests xUnit |
