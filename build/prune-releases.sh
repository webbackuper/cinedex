#!/usr/bin/env bash
# Ne garde sur GitHub que les KEEP dernières releases publiées (brouillons exclus), triées par date de
# publication. Les plus anciennes sont supprimées avec leur étiquette git : une étiquette sans release ne
# sert plus à rien. La release désignée par PROTECT (celle qui vient d'être publiée) n'est jamais supprimée.
# Usage : GH_TOKEN=... build/prune-releases.sh <owner/depot> [KEEP=5] [PROTECT=v1.2.3]
set -euo pipefail
repo="$1"
keep="${2:-5}"
protect="${3:-}"

mapfile -t tags < <(gh release list --repo "$repo" --exclude-drafts --limit 500 --json tagName,publishedAt \
  --jq 'sort_by(.publishedAt) | reverse | .[].tagName')
echo "${#tags[@]} release(s) publiée(s) ; on garde les $keep plus récentes."

rank=0
for tag in "${tags[@]}"; do
  rank=$((rank + 1))
  if [ "$rank" -le "$keep" ] || [ "$tag" = "$protect" ]; then
    echo "Gardée    : $tag"
    continue
  fi
  echo "Supprimée : $tag (release et étiquette)"
  gh release delete "$tag" --repo "$repo" --cleanup-tag --yes
done
