#!/usr/bin/env bash
set -euo pipefail

image="${1:?Usage: scan-image.sh IMAGE}"
scan_dir=$(mktemp -d)
trap 'rm -rf "$scan_dir"' EXIT
docker image save "$image" -o "$scan_dir/image.tar"
docker run --rm --user "$(id -u):$(id -g)" --cap-drop ALL \
  -v "$scan_dir:/scan:ro" -e TRIVY_CACHE_DIR=/tmp/trivy-cache \
  aquasec/trivy:0.76.2@sha256:8f6bb947dbc528902e11f2f5be52f7b519f6a39d5d148f41166f2040499768fb \
  image --input /scan/image.tar --scanners vuln,secret --severity HIGH,CRITICAL --exit-code 1 --no-progress
