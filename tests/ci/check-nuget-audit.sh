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
# script requires the report to list exactly the projects of this repository.
#
# Optional fields may be missing (null) but must otherwise have the right type.
# jq's // operator also replaces false, so the structure is checked with
# optional_array first, and missing values are then replaced with or_empty.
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

defs='
  def text: type == "string" and length > 0;
  def optional_array: . == null or type == "array";
  def or_empty: if . == null then [] else . end;
  def package: type == "object" and (.id | text) and (.vulnerabilities | optional_array)
    and all(.vulnerabilities | or_empty | .[]; type == "object");
'

jq -e "$defs"'
  type == "object" and .version == 1 and (.problems | optional_array)
  and (.projects | type == "array" and length > 0)
  and all(.projects[];
    type == "object" and (.path | text) and (.problems | optional_array)
    and (.frameworks | optional_array)
    and all(.frameworks | or_empty | .[];
      type == "object" and (.framework | text)
      and (.topLevelPackages | optional_array) and all(.topLevelPackages | or_empty | .[]; package)
      and (.transitivePackages | optional_array) and all(.transitivePackages | or_empty | .[]; package)))' "$report" > /dev/null \
  || invalid "unexpected structure (expected version 1 with a list of projects, and lists where lists are expected)"

# Each listed project must be one of ours, and each of ours must be listed once.
# Paths are compared with forward slashes, so Windows reports work too.
inventory="$(jq -r --argjson expected "$expected_projects" '
  [.projects[].path | gsub("\\\\"; "/")] as $paths
  | ($paths[] | select(. as $path | $expected | any(. as $project | $path | endswith("/" + $project)) | not) | "  unexpected: \(.)"),
    ($expected[] | . as $project | [$paths[] | select(endswith("/" + $project))] | length
      | select(. != 1) | "  \($project) listed \(.) times")' "$report")"
[ -z "$inventory" ] || invalid "the projects do not match this repository's projects:"$'\n'"$inventory"

problems="$(jq -r "$defs"'[(.problems | or_empty | .[]), (.projects[].problems | or_empty | .[])] | .[] | "  \(.level // "problem"): \(.text // .)"' "$report")"
[ -z "$problems" ] || invalid "the report lists problems:"$'\n'"$problems"

vulnerable="$(jq -r "$defs"'
  .projects[] | .path as $project | .frameworks | or_empty | .[] | .framework as $framework
  | (.topLevelPackages | or_empty | map(. + {kind: "direct"})) + (.transitivePackages | or_empty | map(. + {kind: "transitive"}))
  | .[] | select(.vulnerabilities | or_empty | length > 0)
  | "  \(.id) \(.resolvedVersion) (\(.kind), \($framework), \($project | split("/") | last)): \([.vulnerabilities[] | "\(.severity) \(.advisoryurl)"] | join(", "))"' "$report")"
if [ -n "$vulnerable" ]; then
  echo "Vulnerable packages:" >&2
  echo "$vulnerable" >&2
  exit 1
fi

echo "NuGet audit: no vulnerable packages in $(jq '.projects | length' "$report") projects."
