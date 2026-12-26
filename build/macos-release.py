#!/usr/bin/env python3
"""Paquets macOS d'une release (travail publish-macos du workflow « Paquets »).

    python3 build/macos-release.py present ARTIFACTS.json
        ARTIFACTS.json : réponse de .../actions/runs/{id}/artifacts. Écrit « osx-arm64=true|false » et
        « osx-x64=true|false » (pour GITHUB_OUTPUT) : quels paquets macOS ont été construits et déposés.

    python3 build/macos-release.py check DOSSIER ASSETS.json VERSION
        DOSSIER : chaque paquet téléchargé dans son propre sous-dossier DOSSIER/Cinedex-<rid> ;
        ASSETS.json : « gh release view --json assets ». Compare ce qui a été construit à ce qui est
        réellement sur la release.
        - Un paquet construit dont un fichier manque sur la release : code 1, avec la liste des fichiers.
          Il n'est jamais annoncé comme absent.
        - Un paquet non construit : la note à ajouter aux notes de la release est écrite sur la sortie.
        - Tout est envoyé : code 0, sortie vide.

Chaque paquet est téléchargé par son nom, dans son propre dossier. Avec un motif (pattern), l'action
download-artifact dépose le contenu directement dans « path » quand un seul artifact correspond
(src/download-artifact.ts, « artifacts.length === 1 ») : c'est ce qui a privé la 0.20.0 de son paquet osx-arm64.
"""

import json
import sys
from pathlib import Path

RIDS = ["osx-arm64", "osx-x64"]
PORTABLE = ("Cinedex-*.zip", "Cinedex-*.zip.sha256", "Cinedex-*.tar.gz", "Cinedex-*.tar.gz.sha256")
FEED = "releases.osx.json"


def present(artifacts):
    names = {a["name"] for a in artifacts.get("artifacts", []) if not a.get("expired")}
    return {rid: f"Cinedex-{rid}" in names for rid in RIDS}


def expected_files(folder, version):
    """Fichiers d'un paquet construit qui doivent figurer sur la release."""
    # À tous les niveaux : package-macos dépose plusieurs chemins (publish/ et releases/), si bien que
    # l'artifact garde ces dossiers et que l'archive est dans Cinedex-<rid>/publish/, pas à la racine.
    files = set()
    for pattern in PORTABLE:
        files.update(p.name for p in folder.rglob(pattern) if p.is_file())
    for feed in folder.rglob(FEED):
        files.add(FEED)
        assets = json.loads(feed.read_text(encoding="utf-8-sig")).get("Assets", [])
        files.update(a["FileName"] for a in assets if a.get("Version") == version and a.get("FileName"))
    return files


def has_archive(folder, rid):
    """Le paquet contient-il son archive portable (Cinedex-<version>-<rid>.zip), à quelque niveau que ce soit ?"""
    return any(p.is_file() for p in folder.rglob(f"Cinedex-*-{rid}.zip"))


def check(root, release_assets, version):
    """Renvoie (fichiers construits mais absents de la release, paquets non construits)."""
    on_release = {a["name"] for a in release_assets.get("assets", [])}
    unsent, missing = {}, []
    stray = sorted(p.name for p in root.glob("*") if p.is_file() or p.name == "releases")
    if stray:
        # Fichiers hors d'un dossier de paquet : on ne sait plus à quel paquet ils appartiennent.
        unsent["?"] = [f"hors d'un dossier Cinedex-<rid> : {', '.join(stray)}"]
    for rid in RIDS:
        folder = root / f"Cinedex-{rid}"
        if not folder.is_dir() or not any(p.is_file() for p in folder.rglob("*")):
            missing.append(rid)
            continue
        expected = expected_files(folder, version)
        if not has_archive(folder, rid):
            # package-macos produit toujours l'archive : son absence signale un chemin qui a changé.
            unsent[rid] = ["(aucune archive Cinedex-<version>-" + rid + ".zip dans le paquet)"]
            continue
        lost = sorted(expected - on_release)
        if lost:
            unsent[rid] = lost
    return unsent, missing


def note(missing):
    if not missing:
        return ""
    return (f"**macOS : pas de paquet {' '.join(missing)} dans cette version** : GitHub n'a attribué aucune machine "
            "macOS à la construction, ou elle a échoué. Un Mac déjà installé garde sa version et ne voit pas de mise "
            "à jour ; la version précédente reste disponible.")


def main(argv):
    if len(argv) == 3 and argv[1] == "present":
        for rid, built in present(json.loads(Path(argv[2]).read_text(encoding="utf-8"))).items():
            print(f"{rid}={'true' if built else 'false'}")
        return 0
    if len(argv) == 5 and argv[1] == "check":
        unsent, missing = check(Path(argv[2]), json.loads(Path(argv[3]).read_text(encoding="utf-8")), argv[4])
        if unsent:
            detail = "; ".join(f"{rid} : {', '.join(files)}" for rid, files in unsent.items())
            print(f"::error title=Paquet macOS non envoyé::construit mais absent de la release — {detail}",
                  file=sys.stderr)
            return 1
        text = note(missing)
        if text:
            print(text)
        return 0
    print(__doc__, file=sys.stderr)
    return 2


if __name__ == "__main__":
    sys.exit(main(sys.argv))
