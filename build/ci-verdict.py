#!/usr/bin/env python3
"""Verdict sur les travaux d'une exécution GitHub Actions (réponse JSON de .../runs/{id}/jobs).

Règle (décidée par le propriétaire du dépôt, le 25 décembre 2026) : tous les travaux attendus doivent avoir
réussi. Seule exception : un travail macOS annulé SANS avoir démarré, faute de machine disponible chez GitHub
(aucun runner attribué, aucune étape exécutée). macOS en échec, ou annulé après son démarrage, bloque comme le
reste ; un travail attendu absent bloque aussi.

    python3 build/ci-verdict.py ci JOBS.json        # exécution du workflow CI
    python3 build/ci-verdict.py paquets JOBS.json   # travaux « package » du workflow Paquets en cours

Code de sortie : 0 accepté ; 1 refusé. Sur la sortie standard, la dernière ligne vaut « macos=present » ou
« macos=absent » (pour GITHUB_OUTPUT) ; une annotation ::warning:: signale l'exception quand elle sert.
"""

import json
import sys

EXPECTED = {
    "ci": ["build (windows-latest)", "build (ubuntu-latest)", "build (macos-latest)", "android"],
    "paquets": [f"package ({rid})" for rid in ("win-x64", "win-arm64", "linux-x64", "linux-arm64", "osx-arm64", "osx-x64")],
}


def is_macos(job):
    return any(str(label).startswith("macos") for label in job.get("labels") or [])


def never_started(job):
    return (
        job.get("status") == "completed"
        and job.get("conclusion") == "cancelled"
        and not job.get("runner_id")
        and not job.get("runner_name")
        and not job.get("steps")
    )


def short_name(job):
    """« package (macos-latest, osx-arm64, true, osx) » → « package (osx-arm64) » : les clés de la matrice."""
    name = job["name"]
    if name.startswith("package (") and name.endswith(")"):
        parts = [p.strip() for p in name[len("package ("):-1].split(",")]
        if len(parts) >= 2:
            return f"package ({parts[1]})"
    return name


def verdict(kind, jobs):
    if kind == "paquets":
        jobs = [j for j in jobs if j["name"].startswith("package (")]
    by_name = {}
    for job in jobs:
        by_name.setdefault(short_name(job), []).append(job)

    problems, skipped = [], []
    for name in EXPECTED[kind]:
        if name not in by_name:
            problems.append(f"{name} : absent")
    for name, group in by_name.items():
        for job in group:
            if job.get("status") != "completed":
                problems.append(f"{name} : pas terminé ({job.get('status')})")
            elif job.get("conclusion") == "success":
                continue
            elif is_macos(job) and never_started(job):
                skipped.append(name)
            else:
                started = "après démarrage" if not never_started(job) else "sans démarrer"
                problems.append(f"{name} : {job.get('conclusion')} ({started})")
    return problems, skipped


def main():
    kind, path = sys.argv[1], sys.argv[2]
    with open(path, encoding="utf-8") as f:
        jobs = json.load(f)["jobs"]
    problems, skipped = verdict(kind, jobs)
    if problems:
        for p in problems:
            print(f"refusé : {p}")
        print("macos=absent" if skipped else "macos=present")
        return 1
    if skipped:
        print(
            f"::warning title=macOS sans machine::{', '.join(skipped)} annulé sans avoir démarré (aucune machine macOS "
            "attribuée par GitHub) : accepté par exception ; tout le reste a réussi."
        )
        print("macos=absent")
    else:
        print("macos=present")
    return 0


if __name__ == "__main__":
    sys.exit(main())
