# Development guide

This guide covers building, testing and checking the project locally, and how the CI workflow and dependency updates work. For setup and API usage, see the [README](../README.md).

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

## Dependency security

[`Directory.Build.props`](../Directory.Build.props) enables NuGet audit for direct and transitive packages, and treats warnings as errors. If a package with a known vulnerability is in the dependency graph, `dotnet restore` fails with an error such as `NU1903`.

To list known vulnerable packages:

```bash
dotnet package list --vulnerable --include-transitive
```

Advisories are published all the time. A restore or CI run that passed yesterday can fail today without any change to the repository. This is intentional: the build stops until the affected package is updated. If the vulnerable package is transitive, update the package that brings it in, or add a direct reference to a fixed version.

A clean audit only means that no known advisories match the packages in use. It does not prove that the code or its dependencies have no vulnerabilities.

## Continuous integration

The [CI workflow](../.github/workflows/ci.yml) runs on pull requests to `main`, on pushes to `main`, and manually from the Actions tab. It has two jobs, which run in parallel:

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

A repository ruleset protects `main`:

- Changes must go through a pull request. No approval is required, so the owner can merge their own pull requests.
- The `Build and test (Linux)` and `Build and test (Windows)` checks must pass before merging.
- Force pushes and branch deletion are blocked.

If you rename the workflow job or a matrix entry, update the required check names in the ruleset as well. Otherwise pull requests will wait for a check that never runs.

The workflow has read-only repository access. Third-party actions are pinned to full commit SHAs, with the release version in a comment. A new push to a pull request cancels that pull request's earlier run. Runs on `main` are never cancelled.

## Dependency updates

[Dependabot](../.github/dependabot.yml) checks for updates every Monday:

- **NuGet packages** in `src/HelloApi` and `tests/HelloApi.Tests`. Minor and patch updates are grouped into a single pull request. Major updates arrive as separate pull requests. Major ASP.NET Core updates are ignored, because they belong to a new .NET release and should be a planned upgrade.
- **GitHub Actions** used by the workflow, grouped into a single pull request.

Dependabot pull requests are not merged automatically. Each one runs CI and needs review before merging.

Dependabot does not update the SDK version in `global.json`. Update it by hand when you adopt a new SDK release.

## Troubleshooting

| Problem | Cause and fix |
| --- | --- |
| `A compatible .NET SDK was not found` | The installed SDKs do not meet `global.json`. Run `dotnet --list-sdks` and install SDK 10.0.405 or a later 10.0 release. |
| `dotnet: command not found` | The SDK is not on `PATH`. See [SDK not on `PATH`](#sdk-not-on-path). |
| `dotnet test` rejects `--logger` or `--collect` | These are VSTest options. This repository uses Microsoft.Testing.Platform. See [Test runner](#test-runner). |
| `Zero tests ran` with exit code 5 | A test option was invalid, for example a `--coverage-settings` path that does not exist. The message above the summary names the option. |
| Restore fails with `NU1901` to `NU1904` | A package has a known vulnerability. See [Dependency security](#dependency-security). |
| Formatting check fails | Run `dotnet format`, review the changes and commit them. |
