#!/usr/bin/env bash
# Validates the reports written by scan-image.sh and applies the vulnerability
# policy. Also writes DIRECTORY/summary.md, the table shown on the CI summary.
#
# Usage: tests/container/check-scan-reports.sh DIRECTORY
#
# DIRECTORY must contain vulnerabilities.json (Trivy JSON, with --list-all-pkgs)
# and sbom.cdx.json (CycloneDX).
#
# Exit codes:
#   0  the reports are complete, and no High or Critical vulnerability has a fix
#   1  the reports are complete, and High or Critical vulnerabilities have a fix
#   2  a report is missing, malformed, incomplete or inconsistent
set -euo pipefail

if [ $# -ne 1 ]; then
  echo "Usage: $0 DIRECTORY" >&2
  exit 2
fi

report="$1/vulnerabilities.json"
sbom="$1/sbom.cdx.json"
summary="$1/summary.md"

invalid() {
  echo "Scan error: $*" >&2
  exit 2
}

# Shared definitions, so that validation, the policy and the summary all
# classify findings the same way. A fix is available when Trivy reports the
# status "fixed" or gives a fixed version, whatever the status says.
#
# Optional fields may be missing (null) but must otherwise have the right type.
# jq's // operator also replaces false, so the reports are checked with
# optional_array and optional_string first, and missing values are then
# replaced with or_empty, never with //.
defs='
  def text: type == "string" and length > 0;
  def optional_array: . == null or type == "array";
  def optional_string: . == null or type == "string";
  def or_empty: if . == null then [] else . end;
  def severities: ["UNKNOWN", "LOW", "MEDIUM", "HIGH", "CRITICAL"];
  def statuses: ["unknown", "not_affected", "affected", "fixed", "under_investigation",
                 "will_not_fix", "fix_deferred", "end_of_life"];
  def fix_available: .Status == "fixed" or (.FixedVersion | text);
  def actionable: (.Severity == "HIGH" or .Severity == "CRITICAL") and fix_available;
  def findings: [.Results[].Vulnerabilities | or_empty | .[]];
'

for file in "$report" "$sbom"; do
  [ -s "$file" ] || invalid "$file is missing or empty"
  jq -e . "$file" > /dev/null 2>&1 || invalid "$file is not valid JSON"
done

jq -e "$defs"'
  type == "object" and .SchemaVersion == 2 and (.ArtifactName | text)
  and (.Results | type == "array")
  and all(.Results[];
    type == "object" and (.Target | text) and (.Class | text)
    and (.Packages | optional_array) and (.Vulnerabilities | optional_array))' "$report" > /dev/null \
  || invalid "the vulnerability report does not have the expected structure"

jq -e "$defs"'all(.Results[].Packages | or_empty | .[]; type == "object" and (.Name | text) and (.Version | text))' "$report" > /dev/null \
  || invalid "the vulnerability report has packages without a name or version"

jq -e "$defs"'any(.Results[]; .Class == "os-pkgs" and (.Packages | or_empty | length > 0))' "$report" > /dev/null \
  || invalid "the vulnerability report has no operating system packages"

jq -e "$defs"'any(.Results[]; .Class == "lang-pkgs" and .Type == "dotnet-core" and (.Packages | or_empty | length > 0))' "$report" > /dev/null \
  || invalid "the vulnerability report has no .NET packages"

bad_findings="$(jq "$defs"'
  [findings[] | select(
    (type == "object"
     and (.VulnerabilityID | text) and (.PkgName | text) and (.InstalledVersion | text)
     and (.Severity | IN(severities[]))
     and (.Status | IN(statuses[]))
     and (.FixedVersion | optional_string)
     and (.Status != "fixed" or (.FixedVersion | text))) | not)] | length' "$report")"
[ "$bad_findings" -eq 0 ] \
  || invalid "$bad_findings findings are missing an ID, package, version, valid severity or valid status, have a fixed version that is not text, or are marked fixed without a fixed version"

jq -e "$defs"'
  type == "object" and .bomFormat == "CycloneDX" and (.specVersion | text)
  and (.components | type == "array" and length > 0)
  and all(.components[]; type == "object" and (.type | text) and (.name | text) and (.purl | optional_string))
  and any(.components[]; .purl | text and startswith("pkg:deb/"))
  and any(.components[]; .purl | text and startswith("pkg:nuget/"))' "$sbom" > /dev/null \
  || invalid "the SBOM is malformed or does not list both OS packages and NuGet packages"

# Summary, using the same classification as the policy below.
{
  echo "| Severity | Fix available | Findings |"
  echo "| --- | --- | --- |"
  jq -r "$defs"'
    findings
    | if length == 0 then "| None | - | 0 |"
      else map({Severity, fix: (if fix_available then "Yes" else "No" end)})
        | group_by(.Severity, .fix) | map("| \(.[0].Severity) | \(.[0].fix) | \(length) |") | .[]
      end' "$report"
} > "$summary"

echo "SBOM: $(jq '.components | length' "$sbom") components (CycloneDX $(jq -r '.specVersion' "$sbom"))"
echo "Findings by severity and fix availability:"
cat "$summary"

actionable="$(jq "$defs"'[findings[] | select(actionable)] | length' "$report")"
if [ "$actionable" -gt 0 ]; then
  echo "$actionable High or Critical vulnerabilities have a fix available:" >&2
  jq -r "$defs"'.Results[] | .Target as $target | .Vulnerabilities | or_empty | .[] | select(actionable)
    | "  \(.VulnerabilityID) \(.Severity) \(.PkgName) \(.InstalledVersion) -> \(.FixedVersion // "fixed") (\($target))"' "$report" >&2
  exit 1
fi
echo "No High or Critical vulnerabilities with an available fix."
