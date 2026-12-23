# Development guide

This guide covers building, testing and checking the project locally, and how the CI workflow and dependency updates work. To run the API or its container, see [Getting started](getting-started.md). For production settings, see [Deployment](deployment.md).

Run all commands from the repository root.

## Prerequisites

You need the .NET 10 SDK, version 10.0.405 or a later 10.0 release. [`global.json`](../global.json) sets this policy (`rollForward: latestFeature`), so older 10.0 SDKs and other major versions are not used.

Check which SDK the repository will use:

```bash
dotnet --version
```

### SDK not on `PATH`

If you installed the SDK for your user only, for example with the [`dotnet-install` script](https://learn.microsoft.com/dotnet/core/tools/dotnet-install-script) on Linux or macOS, the `dotnet` command may not be on your `PATH`. The script installs to `~/.dotnet` by default. Add it for the current shell:

```bash
export DOTNET_ROOT="$HOME/.dotnet"
export PATH="$DOTNET_ROOT:$PATH"
```

To make this permanent, add the same lines to your shell profile, such as `~/.bashrc`. The Windows and macOS installers add `dotnet` to `PATH` for you.

On Windows Subsystem for Linux (WSL), install the SDK inside the Linux distribution. The Windows SDK is reachable from WSL as `dotnet.exe`, but it is a separate installation and must also meet the version in `global.json`.

## Build and test

```bash
dotnet restore
dotnet build --configuration Release --no-restore
dotnet test --configuration Release --no-build
```

`dotnet test` with no options builds in Debug and runs all tests.

### Test runner

The tests use xUnit v3 on [Microsoft.Testing.Platform](https://aka.ms/dotnet-test), which `global.json` turns on for `dotnet test`. This affects which options you can use:

- Use Microsoft.Testing.Platform options such as `--report-xunit-trx` and `--coverage`. VSTest options such as `--logger trx` or `--collect "XPlat Code Coverage"` are not supported.
- The project does not need `Microsoft.NET.Test.Sdk` or `xunit.runner.visualstudio`.
- Run `dotnet test --help` to list every option, including those added by xUnit and the coverage extension.

The tests host the API in memory with `WebApplicationFactory`, so they use no network ports and no external services. `HelloApiFactory` ignores environment variables on your machine. For example, setting `Greeting__DefaultMessage` does not change test results.

### Test reports

xUnit can write reports in several formats. For example, to write TRX and Markdown reports to `TestResults/`:

```bash
dotnet test --configuration Release --no-build --results-directory TestResults \
  --report-xunit-trx --report-xunit-trx-filename test-results.trx \
  --report-xunit-markdown --report-xunit-markdown-filename test-results.md
```

## Formatting

```bash
dotnet format --verify-no-changes
```

This fails if any file does not match [`.editorconfig`](../.editorconfig). Run `dotnet format` without the option to fix the files.

## Code coverage

Coverage uses [Microsoft.Testing.Extensions.CodeCoverage](https://learn.microsoft.com/dotnet/core/testing/microsoft-testing-platform-extensions-code-coverage):

```bash
dotnet test --configuration Release --results-directory TestResults \
  --coverage --coverage-output-format cobertura --coverage-output coverage.cobertura.xml \
  --coverage-settings tests/HelloApi.Tests/CodeCoverage.xml
```

This writes `TestResults/coverage.cobertura.xml`. [`CodeCoverage.xml`](../tests/HelloApi.Tests/CodeCoverage.xml) limits coverage to `HelloApi.dll` and excludes code that source generators write to `obj/` during the build. Without that exclusion, generated OpenAPI support code would make up most of the measured lines.

The `line-rate` and `branch-rate` attributes at the top of the file give the overall results. To browse coverage line by line, you can create an HTML report with [ReportGenerator](https://github.com/danielpalme/ReportGenerator). `dnx` downloads and runs it without adding it to the project:

```bash
dnx dotnet-reportgenerator-globaltool -- \
  -reports:TestResults/coverage.cobertura.xml \
  -targetdir:TestResults/coverage-report -reporttypes:Html
```

Then open `TestResults/coverage-report/index.html`. The project sets no minimum coverage threshold.

## Container verification

The [`Dockerfile`](../Dockerfile) builds a production image. [`tests/container/smoke-test.sh`](../tests/container/smoke-test.sh) runs that image and checks it from outside. You need Docker, Bash, `curl`, `jq`, `awk` and `tar`. If one is missing, the script exits with code `2` and names it:

```bash
docker build --tag hello-api .
tests/container/smoke-test.sh hello-api
```

The script starts containers with a read-only file system, all Linux capabilities dropped and `no-new-privileges`. It publishes them on a random local port, so it does not conflict with anything already using port 8080. It checks that:

- the process runs as a non-root user;
- each endpoint returns the documented status, media type and body, including the Problem Details fields, and a `traceresponse` header that matches the body's `traceId`. A JSON body must be exactly one JSON value;
- Swagger UI and the OpenAPI document are not served in Production;
- every log line is JSON, request logs are written, and a name sent in the query string never appears in the logs;
- the container stops cleanly with `docker stop`: exit code `0`, a shutdown log and nothing on standard error;
- `Greeting__DefaultMessage` changes the greeting;
- each start-up failure ends with exit code `1` and a diagnostic on standard error: an invalid greeting (which also writes a JSON error log), a port already in use, an invalid greeting with logging turned down to `Critical`, an unsupported log level, and a malformed `appsettings.json`;
- the diagnostic for an unsupported log level does not repeat the configured value.

It removes every container it starts, including when a check fails. When a check fails, it prints the container's logs.

To use a different Docker or curl executable, set `DOCKER` or `CURL`. For example, on WSL without Docker Desktop's WSL integration:

```bash
DOCKER="/mnt/c/Program Files/Docker/Docker/resources/bin/docker.exe" \
CURL=/mnt/c/Windows/System32/curl.exe \
  tests/container/smoke-test.sh hello-api
```

The smoke test does not replace the automated tests. It checks what only a real container shows: the image, the runtime user, Production configuration and the log output.

## Container scanning

[`tests/container/scan-image.sh`](../tests/container/scan-image.sh) scans a built image with [Trivy](https://trivy.dev/) and writes an SBOM. It needs Docker, Bash, `tar` and `jq`, but not a local Trivy installation:

```bash
docker build --tag hello-api .
tests/container/scan-image.sh hello-api container-reports
```

It writes four files to `container-reports/`, which Git ignores:

- `sbom.cdx.json`: a CycloneDX SBOM of the image.
- `vulnerabilities.json`: every finding, with its severity and fix status.
- `vulnerabilities.txt`: the same findings as a table.
- `summary.md`: finding counts by severity and fix availability.

Before applying the policy, [`tests/container/check-scan-reports.sh`](../tests/container/check-scan-reports.sh) checks that the reports are usable: the findings must include the Ubuntu packages and the .NET packages, every finding must have an ID, package, installed version, known severity and known status, and the SBOM must be CycloneDX, with a specification version and with Debian and NuGet components. Optional fields may be missing, but a field of the wrong type, such as `false` in place of a list or a fixed version, makes the report unusable. A finding counts as fixable if its status is `fixed` or it has a fixed version, whatever its status says.

| Exit code | Meaning |
| --- | --- |
| `0` | The scan ran, and no High or Critical vulnerability has a fix available. |
| `1` | The scan ran and found High or Critical vulnerabilities with a fix. The script lists them. |
| `2` | The scan could not run or its result cannot be trusted: a tool is missing, the vulnerability database could not be downloaded, or the reports are incomplete or inconsistent. |

Trivy runs from its official image, pinned by digest. The script copies the image under test into the Trivy container with `docker save`, so it mounts no Docker socket or host directory. Each run downloads Trivy's vulnerability database, so it needs internet access. The download is retried up to three times; the scan itself is never retried. In the SBOM, the image is named after the path it was copied to inside the Trivy container (`/scan/image`), and the CI summary records the image ID. `DOCKER` works as it does for the smoke test.

### Updating Trivy

Dependabot does not update the Trivy image, because it is referenced in a script. The script uses `ghcr.io/aquasecurity/trivy`. To update it, choose a release from the [Trivy releases](https://github.com/aquasecurity/trivy/releases) page, then check that image's signature with [cosign](https://docs.sigstore.dev/cosign/verifying/verify/) 3 before you pin its digest. Trivy's GHCR signatures are stored as OCI 1.1 referrers, so cosign needs `--experimental-oci11`; without it, cosign reports that no signatures were found:

```bash
docker buildx imagetools inspect ghcr.io/aquasecurity/trivy:0.77.0 --format '{{json .Manifest.Digest}}'
cosign verify --experimental-oci11 ghcr.io/aquasecurity/trivy@sha256:<digest> \
  --certificate-identity-regexp '^https://github\.com/aquasecurity/trivy/\.github/workflows/reusable-release\.yaml@refs/tags/v0\.77\.0$' \
  --certificate-oidc-issuer https://token.actions.githubusercontent.com
```

Replace `0.77.0` with the release you chose, in both commands.

Update `trivy_image` in the script with the version and digest. Use the official image or a verified release binary only. In March 2026, attackers published malicious Trivy releases and moved the tags of Trivy's GitHub Actions ([GHSA-69fq-xp46-6x23](https://github.com/aquasecurity/trivy/security/advisories/GHSA-69fq-xp46-6x23)). This project does not use those actions, and images referenced by digest were not affected.

## Dependency security

[`Directory.Build.props`](../Directory.Build.props) enables NuGet audit for direct and transitive packages, and treats warnings as errors. If a package with a known vulnerability is in the dependency graph, `dotnet restore` fails with an error such as `NU1903`.

To list known vulnerable packages:

```bash
dotnet package list --vulnerable --include-transitive
```

Advisories are published all the time. A restore or CI run that passed yesterday can fail today without any change to the repository. This is intentional: the build stops until the affected package is updated. If the vulnerable package is transitive, update the package that brings it in, or add a direct reference to a fixed version.

A clean audit only means that no known advisories match the packages in use. It does not prove that the code or its dependencies have no vulnerabilities.

In CI, the vulnerable package audit writes a JSON report, and [`tests/ci/check-nuget-audit.sh`](../tests/ci/check-nuget-audit.sh) checks it. The job fails if any direct or transitive package is vulnerable (exit code `1`), or if the report is not usable: wrong format version, a project list that is not exactly this repository's two projects, a field of the wrong type, or problems reported by NuGet (exit code `2`).

## Verification script tests

The scan and audit checks and the smoke test decide whether CI passes, so they have their own regression tests. [`tests/scripts/run-tests.sh`](../tests/scripts/run-tests.sh) runs them without Docker or network access. It needs Bash, `jq` and `tar`:

```bash
tests/scripts/run-tests.sh
```

- The scan cases change trimmed copies of real Trivy and SBOM reports, for example by removing a field or adding a fixable High finding, and check the exit code of `check-scan-reports.sh`.
- The NuGet cases run `check-nuget-audit.sh` on clean, vulnerable and problem reports, and on reports with missing structure.
- The smoke test cases run `smoke-test.sh` against fake `docker` and `curl` commands in [`tests/scripts/fakes`](../tests/scripts/fakes). Each case injects one fault, such as a wrong status or a missing standard error diagnostic, and expects the smoke test to fail on the check meant to catch that fault, and on no other check.

The script prints one line per case and exits with code `1` if any case fails. When you change one of the checked scripts, add a case that fails without your change.

## Continuous integration

The [CI workflow](../.github/workflows/ci.yml) runs on pull requests to `main`, on pushes to `main`, and manually from the Actions tab. It has three jobs, which run in parallel. Two build and test the code:

| Step | Linux (`ubuntu-24.04`) | Windows (`windows-2025`) |
| --- | --- | --- |
| Set up the SDK from `global.json` | Yes | Yes |
| Restore, including NuGet audit | Yes | Yes |
| Release build | Yes | Yes |
| Formatting check | Yes | No |
| Vulnerable package audit | Yes | No |
| Tests | Yes | Yes |
| Code coverage | Yes | No |

The formatting check, package audit and coverage give the same results on any operating system, so they run on Linux only.

Any failing step fails the job. No step is allowed to fail silently.

Each job writes a test summary to the run's summary page, and the Linux job adds overall coverage. Each job also uploads an artifact named `test-results-Linux` or `test-results-Windows`, which is kept for 14 days:

- `test-results.trx` and `test-results.md`: test results.
- `coverage.cobertura.xml`: coverage (Linux only).
- `vulnerability-audit.json`: the package audit (Linux only).

The third job, `Container smoke test`, runs on `ubuntu-24.04`. It first runs the regression tests for the verification scripts (see [Verification script tests](#verification-script-tests)). It then builds the image once with `docker build`, and:

1. Adds the image size and runtime user to the run's summary page.
2. Runs [`tests/container/smoke-test.sh`](../tests/container/smoke-test.sh).
3. Runs [`tests/container/scan-image.sh`](../tests/container/scan-image.sh), adds the scan results to the summary page, and uploads the `container-reports` artifact (SBOM and findings), which is kept for 14 days.

The job keeps its original name, which the ruleset requires, although it now also scans the image. It does not push the image to any registry.

A repository ruleset protects `main`:

- Changes must go through a pull request. No approval is required, so the owner can merge their own pull requests.
- The `Build and test (Linux)`, `Build and test (Windows)` and `Container smoke test` checks must pass before merging.
- Force pushes and branch deletion are blocked.

If you rename a workflow job or a matrix entry, update the required check names in the ruleset as well. Otherwise pull requests will wait for a check that never runs.

The workflow has read-only repository access. Third-party actions are pinned to full commit SHAs, with the release version in a comment. A new push to a pull request cancels that pull request's earlier run. A run on `main` that has started is never cancelled. If several pushes to `main` arrive while one run is in progress, GitHub keeps only the newest waiting run and cancels the older waiting ones, so the latest commit is always checked.

## Dependency updates

[Dependabot](../.github/dependabot.yml) checks for updates every Monday:

- **NuGet packages** in `src/HelloApi` and `tests/HelloApi.Tests`. Minor and patch updates are grouped into a single pull request. Major updates arrive as separate pull requests. Major ASP.NET Core updates are ignored, because they belong to a new .NET release and should be a planned upgrade.
- **GitHub Actions** used by the workflow, grouped into a single pull request.
- **Docker base images** in the `Dockerfile`, grouped into a single pull request. The images are pinned by tag and digest, and Dependabot updates both. Major updates are ignored for the same reason as ASP.NET Core.

Dependabot pull requests are not merged automatically. Each one runs CI and needs review before merging.

Dependabot does not update the SDK version in `global.json`, or the Trivy image used by the container scan. Update them by hand. For Trivy, see [Updating Trivy](#updating-trivy).

## Troubleshooting

| Problem | Cause and fix |
| --- | --- |
| `A compatible .NET SDK was not found` | The installed SDKs do not meet `global.json`. Run `dotnet --list-sdks` and install SDK 10.0.405 or a later 10.0 release. |
| `dotnet: command not found` | The SDK is not on `PATH`. See [SDK not on `PATH`](#sdk-not-on-path). |
| `dotnet test` rejects `--logger` or `--collect` | These are VSTest options. This repository uses Microsoft.Testing.Platform. See [Test runner](#test-runner). |
| `Zero tests ran` with exit code 5 | A test option was invalid, for example a `--coverage-settings` path that does not exist. The message above the summary names the option. |
| Restore fails with `NU1901` to `NU1904` | A package has a known vulnerability. See [Dependency security](#dependency-security). |
| Formatting check fails | Run `dotnet format`, review the changes and commit them. |
| `docker: command not found` on WSL | Docker Desktop's WSL integration is turned off. Turn it on in Docker Desktop's settings, or set `DOCKER` as shown in [Container verification](#container-verification). |
| `docker run` fails with `port is already allocated` | Another program uses port 8080 on your machine. Publish a different host port, for example `--publish 8081:8080`. |
