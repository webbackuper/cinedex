#!/usr/bin/env python3
"""Verdict sur les travaux d'une exécution GitHub Actions (réponse JSON de .../runs/{id}/jobs).

Règle (décidée par le propriétaire du dépôt, le 25 décembre 2026) : tous les travaux attendus doivent avoir
réussi, avec une seule tolérance pour macOS, dont GitHub n'attribue souvent aucune machine :
- un travail macOS annulé SANS avoir démarré (aucun runner attribué, aucune étape exécutée) est toléré ;
- un travail macOS encore en file, sans machine, n'est plus attendu une fois les autres travaux verts depuis
  PATIENCE secondes (5 minutes par défaut) ;
- un travail macOS qui a démarré est attendu jusqu'à son résultat, et un vrai échec bloque, comme partout.
Un travail attendu absent bloque aussi.

    python3 build/ci-verdict.py ci JOBS.json [--now ISO-8601] [--patience 300]   # workflow CI
    python3 build/ci-verdict.py macos JOBS.json                                   # paquets macOS (Paquets)

Code de sortie : 0 accepté ; 1 refusé ; 2 pas encore décidable (attendre et redemander). La dernière ligne de la
sortie vaut « macos=present » ou « macos=absent » (pour GITHUB_OUTPUT). Une annotation ::warning:: signale la
tolérance quand elle sert.
"""

import json
import sys
from datetime import datetime, timezone

ACCEPT, REJECT, WAIT = 0, 1, 2

EXPECTED = {
    "ci": ["build (windows-latest)", "build (ubuntu-latest)", "build (macos-latest)", "android"],
    "macos": ["package-macos (osx-arm64)", "package-macos (osx-x64)"],
}


def is_macos(job):
    return any(str(label).startswith("macos") for label in job.get("labels") or [])


def no_machine(job):
    """Aucune machine attribuée et aucune étape exécutée : le travail n'a jamais démarré."""
    return not job.get("runner_id") and not job.get("runner_name") and not job.get("steps")


def short_name(job):
    """« package-macos (macos-latest, osx-arm64, true, osx) » → « package-macos (osx-arm64) » (clé de matrice)."""
    name = job["name"]
    head, sep, rest = name.partition(" (")
    if sep and rest.endswith(")") and head.startswith("package"):
        parts = [p.strip() for p in rest[:-1].split(",")]
        if len(parts) >= 2:
            return f"{head} ({parts[1]})"
    return name


def parse_time(value):
    return datetime.fromisoformat(value.replace("Z", "+00:00")) if value else None


def verdict(kind, jobs, now=None, patience=300):
    """Renvoie (décision, raisons, macOS tolérés)."""
    expected = EXPECTED[kind]
    jobs = [j for j in jobs if short_name(j) in expected or kind == "ci"]
    by_name = {}
    for job in jobs:
        by_name.setdefault(short_name(job), []).append(job)

    rejects, waits, tolerated, queued_macos = [], [], [], []
    for name in expected:
        if name not in by_name:
            rejects.append(f"{name} : absent")
    for name, group in by_name.items():
        for job in group:
            status, conclusion = job.get("status"), job.get("conclusion")
            if status == "completed":
                if conclusion == "success":
                    continue
                if is_macos(job) and conclusion == "cancelled" and no_machine(job):
                    tolerated.append(f"{name} (annulé sans machine)")
                    continue
                started = "sans démarrer" if no_machine(job) else "après démarrage"
                rejects.append(f"{name} : {conclusion} ({started})")
            elif is_macos(job) and no_machine(job):
                queued_macos.append(name)
            else:
                waits.append(f"{name} : {status}")

    if rejects:
        return REJECT, rejects, tolerated
    if waits:
        return WAIT, waits, tolerated
    if queued_macos:
        others = [j for j in jobs if not is_macos(j)]
        last = max((parse_time(j.get("completed_at")) for j in others if j.get("completed_at")), default=None)
        now = now or datetime.now(timezone.utc)
        if kind == "ci" and last is not None and (now - last).total_seconds() >= patience:
            tolerated += [f"{n} (toujours en file sans machine, {int((now - last).total_seconds())} s après les autres)" for n in queued_macos]
            return ACCEPT, [], tolerated
        return WAIT, [f"{n} : en file sans machine" for n in queued_macos], tolerated
    return ACCEPT, [], tolerated


def main(argv):
    kind, path = argv[1], argv[2]
    now, patience = None, 300
    if "--now" in argv:
        now = parse_time(argv[argv.index("--now") + 1])
    if "--patience" in argv:
        patience = int(argv[argv.index("--patience") + 1])
    with open(path, encoding="utf-8") as f:
        jobs = json.load(f)["jobs"]
    decision, reasons, tolerated = verdict(kind, jobs, now, patience)
    for reason in reasons:
        print(("refusé : " if decision == REJECT else "attente : ") + reason)
    if decision == ACCEPT and tolerated:
        print(
            f"::warning title=macOS sans machine::{', '.join(tolerated)} : toléré (aucune machine macOS attribuée "
            "par GitHub) ; tout le reste a réussi."
        )
    print("macos=absent" if tolerated else "macos=present")
    return decision


if __name__ == "__main__":
    sys.exit(main(sys.argv))
