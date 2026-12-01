#!/usr/bin/env bash
set -euo pipefail

directory=$(mktemp -d)
report=$(mktemp)
trap 'rm -rf "$directory"; rm -f "$report"' EXIT

# Do not print ignored paths or secret matches into a public CI log.
git check-ignore implementation-plan.md .local/ >/dev/null
if git ls-files -z | git check-ignore --no-index -z --stdin > "$report"; then
  echo 'Tracked files match private-input or generated-file ignore rules. Review the index privately.'
  exit 1
else
  status=$?
  if [ "$status" -ne 1 ]; then exit "$status"; fi
fi

# Scan only the published revision, never the operator's working directory,
# ignored planning file, or locally configured credentials.
git archive HEAD | tar -x -C "$directory"
if ! docker run --rm --network none --user "$(id -u):$(id -g)" --cap-drop ALL \
    -v "$directory:/scan:ro" -e TRIVY_CACHE_DIR=/tmp/trivy-cache \
    aquasec/trivy:0.76.2@sha256:8f6bb947dbc528902e11f2f5be52f7b519f6a39d5d148f41166f2040499768fb \
    fs --scanners secret --format json --quiet --exit-code 1 /scan > "$report"; then
  echo 'Public-source secret scan failed. Investigate privately before publishing.'
  exit 1
fi
echo 'Tracked-source disclosure checks passed.'
