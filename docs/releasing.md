# Releasing

This guide describes how to prepare a release. No version has been released yet. Version 1.0.0 is prepared on `main`. It will be tagged and published only after a final independent verification and the owner's authorisation.

## Versioning

Releases use [Semantic Versioning](https://semver.org/spec/v2.0.0.html) and Git tags in the form `v1.0.0`. The tag is the version of record.

The project does not set a version in its build files. The .NET SDK defaults to `1.0.0`, so the assembly and the SBOM already report `HelloApi` 1.0.0, and no change is needed for the first release. Before any later release, set `<Version>` in [`HelloApi.csproj`](../src/HelloApi/HelloApi.csproj) to match the tag. The API does not return its version in any response.

## Release checklist

### Before the release

- [ ] The independent repository review is complete, and every blocking finding is fixed and merged.
- [ ] The owner has chosen a licence, and a `LICENSE` file is on `main`. Without a licence, others have no clear right to reuse the code.
- [ ] `dotnet package list --vulnerable --include-transitive` reports no vulnerable packages, and the latest CI run's NuGet audit passed.
- [ ] Open Dependabot pull requests have been reviewed. Security updates are merged.
- [ ] The latest `main` run of the [CI workflow](../.github/workflows/ci.yml) passed all three jobs. Rerun it if it is more than a few days old, so the image scan uses current advisories.
- [ ] The `container-reports` artifact from that run has been reviewed. It has no High or Critical vulnerability with a fix, and the SBOM lists the expected .NET runtime and packages.
- [ ] The documentation matches the code: endpoints, configuration, container behaviour and commands.
- [ ] For a release after 1.0.0, `<Version>` in `HelloApi.csproj` matches the new version.
- [ ] In [`CHANGELOG.md`](../CHANGELOG.md), the version's heading has the actual release date in place of `Unreleased`, with a new empty `Unreleased` section above it. This is merged to `main` through a pull request.

### Release

- [ ] Create an annotated tag on the merge commit that `main` points to, and push it:

  ```bash
  git switch main
  git pull --ff-only
  git tag --annotate v1.0.0 --message "v1.0.0"
  git push origin v1.0.0
  ```

- [ ] Publish a GitHub release from the tag. Use the changelog entry as the release notes, and attach the SBOM from the release commit's CI run.

### Optional: publish a container image

The project does not publish images yet. If the owner decides to, the publishing workflow should also:

- [ ] Build the image from the release tag, and run the smoke test and scan on that exact image before pushing it.
- [ ] Push to the chosen registry with a version tag such as `1.0.0`, and reference the image by digest in release notes.
- [ ] Add OCI labels such as `org.opencontainers.image.version` and `org.opencontainers.image.source`.
- [ ] Sign the image, and attach the SBOM and build provenance as attestations.
- [ ] Grant registry write permission to that workflow only.

## Owner decisions

Decided for 1.0.0:

- **Licence.** The owner approved the [MIT licence](../LICENSE), with the copyright notice `Copyright (c) 2026 Elvis Oduor`.
- **Container publication.** Deferred. Version 1.0.0 publishes no container image, so the optional checklist above does not apply. A later release can revisit the registry and signing approach.

Still open:

- **Release date.** Set when the owner authorises publication, after the final verification.
