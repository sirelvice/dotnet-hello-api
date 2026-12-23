#!/usr/bin/env bash
# Scans a built image with Trivy and writes a vulnerability report and an SBOM.
#
# Usage: tests/container/scan-image.sh IMAGE OUTPUT_DIRECTORY
#
# Writes to OUTPUT_DIRECTORY:
#   sbom.cdx.json              CycloneDX SBOM of the image
#   vulnerabilities.json       Trivy JSON report, every severity, fixed and unfixed
#   vulnerabilities.txt        the same findings as a table
#   summary.md                 findings by severity and fix availability
#
# Exit codes (see check-scan-reports.sh for the report checks):
#   0  the scan ran, its reports are complete, and no High or Critical
#      vulnerability has a fix available
#   1  the scan ran and found High or Critical vulnerabilities that have a fix
#   2  the scan could not run, or its reports are incomplete or inconsistent
#
# Trivy runs from its official image, pinned by digest. The image under test is
# streamed into the Trivy container with `docker save`, so no Docker socket or
# host directory is mounted. Set DOCKER to use a different Docker CLI.
set -euo pipefail

if [ $# -ne 2 ]; then
  echo "Usage: $0 IMAGE OUTPUT_DIRECTORY" >&2
  exit 2
fi

image="$1"
output="$2"
docker="${DOCKER:-docker}"

for tool in "$docker" jq tar mktemp; do
  if ! command -v "$tool" > /dev/null 2>&1; then
    echo "Missing required tool: $tool" >&2
    exit 2
  fi
done

# Trivy 0.77.0. Its signature was verified with cosign before pinning; see
# docs/development.md for how to verify and update it.
trivy_image="${TRIVY_IMAGE:-ghcr.io/aquasecurity/trivy:0.77.0@sha256:6c905f47039ccead7e05e9c452b9a880e02d5a410d7eb6b70fa71fd9f7f54a36}"

scanner="hello-api-scan-$$"
workdir="$(mktemp -d)"
cleanup() {
  "$docker" rm --force "$scanner" > /dev/null 2>&1 || true
  rm -rf "$workdir"
}
trap cleanup EXIT

error() {
  echo "Scan error: $*" >&2
  exit 2
}

mkdir -p "$output"
rm -f "$output/sbom.cdx.json" "$output/vulnerabilities.json" "$output/vulnerabilities.txt" "$output/summary.md"

# Download the vulnerability database, retrying up to three times because a
# dropped connection is not retried by Trivy. Then generate the SBOM and scan
# for vulnerabilities in every severity; both read the same saved image. Only
# the download is retried. A non-zero exit from Trivy means the scan failed.
# shellcheck disable=SC2016 # The script runs in the Trivy container's shell.
"$docker" create --name "$scanner" --entrypoint sh "$trivy_image" -c '
  set -e
  for attempt in 1 2 3; do
    trivy image --quiet --download-db-only && break
    if [ "$attempt" = 3 ]; then echo "Could not download the vulnerability database." >&2; exit 1; fi
    echo "Vulnerability database download failed; retrying." >&2
    sleep 10
  done
  trivy image --quiet --input /scan/image --format cyclonedx --output /scan/out/sbom.cdx.json
  trivy image --quiet --input /scan/image --scanners vuln --list-all-pkgs --skip-db-update \
    --format json --output /scan/out/vulnerabilities.json
  trivy convert --quiet --format table --output /scan/out/vulnerabilities.txt /scan/out/vulnerabilities.json
' > /dev/null || error "could not create the Trivy container"

mkdir -p "$workdir/scan/image" "$workdir/scan/out"
tar -C "$workdir" -cf - scan | "$docker" cp - "$scanner:/" || error "could not prepare the Trivy container"
# docker save writes an OCI image layout. Unpack it into the scanner as a directory.
"$docker" save "$image" | "$docker" cp - "$scanner:/scan/image" || error "could not copy image $image"

"$docker" start --attach "$scanner" || error "Trivy failed; see its output above"
"$docker" cp "$scanner:/scan/out/." - | tar -x -C "$output" || error "could not copy the reports"

cleanup
trap - EXIT

# Validate the reports and apply the vulnerability policy. The exit code of
# check-scan-reports.sh (0, 1 or 2) is the exit code of this script.
"$(dirname "$0")/check-scan-reports.sh" "$output"
