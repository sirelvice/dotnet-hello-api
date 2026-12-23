#!/usr/bin/env bash
# Regression tests for the verification scripts that CI relies on:
#
# - tests/container/check-scan-reports.sh, with Trivy and SBOM fixtures
# - tests/ci/check-nuget-audit.sh, with NuGet audit report fixtures
# - tests/container/smoke-test.sh, against fake docker and curl commands
#
# Each case checks the exact exit code. Needs Bash, jq and tar, but not Docker.
#
# Usage: tests/scripts/run-tests.sh
set -euo pipefail

here="$(cd "$(dirname "$0")" && pwd)"
root="$(cd "$here/../.." && pwd)"
fixtures="$here/fixtures"
work="$(mktemp -d)"
trap 'rm -rf "$work"' EXIT

total=0
failures=0

# expect DESCRIPTION EXPECTED_EXIT_CODE COMMAND...
expect() {
  local description="$1" expected="$2" actual=0
  shift 2
  total=$((total + 1))
  "$@" > "$work/output" 2>&1 || actual=$?
  if [ "$actual" = "$expected" ]; then
    echo "PASS: $description (exit $actual)"
  else
    failures=$((failures + 1))
    echo "FAIL: $description (expected exit $expected, got $actual)" >&2
    sed 's/^/    /' "$work/output" | tail -n 15 >&2
  fi
}

# --- Container scan reports ---------------------------------------------------

# scan_case DESCRIPTION EXPECTED REPORT_FILTER [SBOM_FILTER]
# Applies jq filters to the fixture reports, then checks the result.
scan_case() {
  local description="$1" expected="$2" report_filter="$3" sbom_filter="${4:-.}"
  local dir="$work/scan-$total"
  mkdir -p "$dir"
  jq "$report_filter" "$fixtures/scan/vulnerabilities.json" > "$dir/vulnerabilities.json"
  jq "$sbom_filter" "$fixtures/scan/sbom.cdx.json" > "$dir/sbom.cdx.json"
  expect "scan: $description" "$expected" "$root/tests/container/check-scan-reports.sh" "$dir"
}

finding() { # finding SEVERITY STATUS [FIXED_VERSION]
  local fixed=""
  if [ -n "${3:-}" ]; then fixed=", \"FixedVersion\": \"$3\""; fi
  local status=""
  if [ -n "$2" ]; then status=", \"Status\": \"$2\""; fi
  echo ".Results[0].Vulnerabilities += [{\"VulnerabilityID\": \"CVE-2026-0001\", \"PkgName\": \"openssl\", \"InstalledVersion\": \"3.0.13\", \"Severity\": \"$1\"$status$fixed}]"
}

scan_case "clean, complete reports" 0 '.'
scan_case "High with a fix" 1 "$(finding HIGH fixed 3.0.14)"
scan_case "Critical with a fix" 1 "$(finding CRITICAL fixed 3.0.14)"
scan_case "High and Critical without a fix" 0 "$(finding HIGH affected) | $(finding CRITICAL will_not_fix)"
scan_case "Medium with a fix" 0 "$(finding MEDIUM fixed 3.0.14)"
scan_case "High with a fixed version but status affected" 1 "$(finding HIGH affected 3.0.14)"
scan_case "Critical with a fixed version but no status" 2 "$(finding CRITICAL "" 3.0.14)"
scan_case "High marked fixed without a fixed version" 2 "$(finding HIGH fixed)"
scan_case "finding without a severity" 2 "$(finding HIGH affected) | del(.Results[0].Vulnerabilities[-1].Severity)"
scan_case "finding with an unknown severity" 2 "$(finding SEVERE affected)"
scan_case "empty finding" 2 '.Results[0].Vulnerabilities += [{}]'
scan_case "null finding" 2 '.Results[0].Vulnerabilities += [null]'
scan_case "findings that are not a list" 2 '.Results[0].Vulnerabilities = {}'
scan_case "empty OS package inventory" 2 '.Results[0].Packages = []'
scan_case "no .NET results" 2 'del(.Results[] | select(.Class == "lang-pkgs"))'
scan_case "language results that are not .NET" 2 '(.Results[] | select(.Class == "lang-pkgs") | .Type) = "npm"'
scan_case "package without a version" 2 'del(.Results[1].Packages[0].Version)'
scan_case "empty report object" 2 '{}'
scan_case "SBOM components that are not a list" 2 '.' '.components = {}'
scan_case "SBOM without components" 2 '.' '.components = []'
scan_case "SBOM without NuGet packages" 2 '.' 'del(.components[] | select((.purl // "") | startswith("pkg:nuget/")))'
scan_case "SBOM component without a name" 2 '.' 'del(.components[0].name)'
scan_case "SBOM in another format" 2 '.' '.bomFormat = "SPDX"'
# A Boolean false must not be read as a missing optional field.
scan_case "findings set to false" 2 '.Results[0].Vulnerabilities = false'
scan_case "packages set to false" 2 '.Results[0].Packages = false'
scan_case "Critical with a fixed version of false" 2 "$(finding CRITICAL affected) | .Results[0].Vulnerabilities[-1].FixedVersion = false"
scan_case "Critical with an empty fixed version" 0 "$(finding CRITICAL affected) | .Results[0].Vulnerabilities[-1].FixedVersion = \"\""
scan_case "SBOM with an empty specification version" 2 '.' '.specVersion = ""'
scan_case "SBOM component purl set to false" 2 '.' '.components[0].purl = false'

mkdir -p "$work/malformed-report" "$work/missing-sbom"
printf '{"SchemaVersion": 2, "Results": [' > "$work/malformed-report/vulnerabilities.json"
cp "$fixtures/scan/sbom.cdx.json" "$work/malformed-report/"
expect "scan: malformed report JSON" 2 "$root/tests/container/check-scan-reports.sh" "$work/malformed-report"
cp "$fixtures/scan/vulnerabilities.json" "$work/missing-sbom/"
expect "scan: missing SBOM" 2 "$root/tests/container/check-scan-reports.sh" "$work/missing-sbom"

# The summary must classify findings the same way as the policy.
scan_case "summary counts a fixed version as a fix" 1 "$(finding HIGH affected 3.0.14)"
expect "scan: summary shows the High finding as fixable" 0 grep -qF "| HIGH | Yes | 1 |" "$work/scan-$((total - 1))/summary.md"

# --- NuGet audit reports --------------------------------------------------------

nuget() { expect "nuget: $1" "$2" "$root/tests/ci/check-nuget-audit.sh" "$3"; }
nuget_from() { jq "$3" "$fixtures/nuget/clean.json" > "$work/nuget-$total.json"; nuget "$1" "$2" "$work/nuget-$total.json"; }

nuget "clean report" 0 "$fixtures/nuget/clean.json"
nuget "vulnerable direct package" 1 "$fixtures/nuget/vulnerable-direct.json"
nuget "vulnerable transitive package" 1 "$fixtures/nuget/vulnerable-transitive.json"
nuget "report with problems" 2 "$fixtures/nuget/problems.json"
nuget_from "empty object" 2 '{}'
nuget_from "no projects" 2 '.projects = []'
nuget_from "missing test project" 2 '.projects |= map(select(.path | endswith("HelloApi.Tests.csproj") | not))'
nuget_from "unknown report version" 2 '.version = 2'
nuget_from "Windows paths" 0 '.projects |= map(.path |= gsub("/"; "\\"))'
nuget_from "unexpected extra project" 2 '.projects += [{"path": "/work/dotnet-hello-api/tools/Extra/Extra.csproj"}]'
nuget_from "duplicated project" 2 '.projects += [.projects[0]]'
nuget_from "frameworks set to false" 2 '.projects[0].frameworks = false'
nuget_from "packages set to false" 2 '.projects[0].frameworks = [{"framework": "net10.0", "topLevelPackages": false}]'
nuget_from "vulnerabilities set to false" 2 '.projects[0].frameworks = [{"framework": "net10.0", "topLevelPackages": [{"id": "Example", "resolvedVersion": "1.0.0", "vulnerabilities": false}]}]'
nuget_from "frameworks listed without packages" 0 '.projects[0].frameworks = [{"framework": "net10.0"}]'
printf '{"version": 1, "projects": [' > "$work/nuget-malformed.json"
nuget "malformed JSON" 2 "$work/nuget-malformed.json"
nuget "missing report" 2 "$work/does-not-exist.json"

# --- Container smoke test ---------------------------------------------------------

# smoke DESCRIPTION EXPECTED_EXIT_CODE FAULT [FAILED_CHECK]
# With FAILED_CHECK, also requires that exactly one check failed and that its
# description starts with FAILED_CHECK, so the fault is caught by the intended
# check and not by an unrelated one.
smoke() {
  local description="$1" expected="$2" fault="$3" failed_check="${4:-}"
  rm -rf "$work/state" && mkdir -p "$work/state"
  expect "smoke: $description" "$expected" env DOCKER="$here/fakes/docker" CURL="$here/fakes/curl" \
    FAKE_STATE="$work/state" FAKE_FAULT="$fault" "$root/tests/container/smoke-test.sh" hello-api:fake
  if [ -n "$failed_check" ]; then
    cp "$work/output" "$work/smoke-output"
    expect "smoke: $description fails only the check \"$failed_check\"" 0 \
      only_failure "$work/smoke-output" "$failed_check"
  fi
}

only_failure() {
  local failed
  failed="$(grep '^FAIL: ' "$1" || true)"
  [ "$(grep -c . <<< "$failed")" = 1 ] && [[ "$failed" == "FAIL: $2"* ]]
}

smoke "healthy container" 0 ""
smoke "configured greeting returns 500" 1 override-status "Greeting__DefaultMessage overrides"
smoke "greeting is not JSON content" 1 greeting-content-type "GET /api/hello returns the default greeting"
smoke "greeting media type only starts with application/json" 1 greeting-jsonp "GET /api/hello returns the default greeting"
smoke "unknown route body is not JSON" 1 not-found-body "unknown route returns 404"
smoke "unknown route body has two JSON values" 1 not-found-two-values "unknown route returns 404"
smoke "unknown route Problem Details has the wrong status" 1 not-found-status-field "unknown route returns 404"
smoke "Problem Details trace ID differs from traceresponse" 1 trace-mismatch "invalid name returns 400"
smoke "traceresponse header is missing" 1 no-traceresponse "GET / returns the status contract"
smoke "invalid configuration exits with code 0" 1 invalid-exit-0 "invalid configuration stops the app"
smoke "port in use exits with code 0" 1 clash-exit-0 "a port in use stops the app"
smoke "suppressed logging leaves standard error empty" 1 quiet-no-stderr "invalid configuration with Error logs suppressed is reported"
smoke "malformed settings exit with code 139" 1 malformed-exit-139 "malformed appsettings.json stops the app"
smoke "configuration value is echoed on standard error" 1 marker-on-stderr "a rejected configuration value is not echoed"
expect "smoke: missing curl is reported as a missing tool" 2 \
  env DOCKER="$here/fakes/docker" CURL=curl-is-not-installed FAKE_STATE="$work" \
  "$root/tests/container/smoke-test.sh" hello-api:fake

echo
if [ "$failures" -gt 0 ]; then
  echo "$failures of $total script tests failed." >&2
  exit 1
fi
echo "All $total script tests passed."
