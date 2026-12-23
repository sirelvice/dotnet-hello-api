#!/usr/bin/env bash
# Checks the JSON report from:
#   dotnet package list --vulnerable --include-transitive --format json
#
# Usage: tests/ci/check-nuget-audit.sh REPORT
#
# Exit codes:
#   0  the report is complete and lists no vulnerable packages
#   1  the report lists vulnerable direct or transitive packages
#   2  the report is missing, malformed or incomplete, or reports problems
#
# A clean report lists the projects without any package details, so the
# script requires both projects of this repository to be present.
set -euo pipefail

if [ $# -ne 1 ]; then
  echo "Usage: $0 REPORT" >&2
  exit 2
fi
report="$1"

expected_projects='["src/HelloApi/HelloApi.csproj", "tests/HelloApi.Tests/HelloApi.Tests.csproj"]'

invalid() {
  echo "NuGet audit report is unusable: $*" >&2
  exit 2
}

[ -s "$report" ] || invalid "$report is missing or empty"
jq -e . "$report" > /dev/null 2>&1 || invalid "$report is not valid JSON"

jq -e '
  type == "object" and .version == 1
  and (.projects | type == "array" and length > 0)
  and all(.projects[];
    type == "object" and (.path | type == "string")
    and ((.frameworks // []) | type == "array")
    and all((.frameworks // [])[];
      type == "object" and (.framework | type == "string")
      and ((.topLevelPackages // []) | type == "array")
      and ((.transitivePackages // []) | type == "array")))' "$report" > /dev/null \
  || invalid "unexpected structure (expected version 1 with a list of projects)"

missing="$(jq -r --argjson expected "$expected_projects" '
  [.projects[].path | gsub("\\\\"; "/")] as $paths
  | $expected[] | select(. as $project | $paths | any(endswith("/" + $project)) | not)' "$report")"
[ -z "$missing" ] || invalid "projects missing from the report: $(echo "$missing" | tr '\n' ' ')"

problems="$(jq -r '[(.problems // [])[], (.projects[].problems // [])[]] | .[] | "  \(.level // "problem"): \(.text // .)"' "$report")"
[ -z "$problems" ] || invalid "the report lists problems:"$'\n'"$problems"

vulnerable="$(jq -r '
  .projects[] | .path as $project | (.frameworks // [])[] | .framework as $framework
  | ((.topLevelPackages // []) | map(. + {kind: "direct"})) + ((.transitivePackages // []) | map(. + {kind: "transitive"}))
  | .[] | select((.vulnerabilities // []) | length > 0)
  | "  \(.id) \(.resolvedVersion) (\(.kind), \($framework), \($project | split("/") | last)): \([.vulnerabilities[] | "\(.severity) \(.advisoryurl)"] | join(", "))"' "$report")"
if [ -n "$vulnerable" ]; then
  echo "Vulnerable packages:" >&2
  echo "$vulnerable" >&2
  exit 1
fi

echo "NuGet audit: no vulnerable packages in $(jq '.projects | length' "$report") projects."
