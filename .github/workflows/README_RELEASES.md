# Building and releasing StyloBot

## Release approval

GitHub Actions is disabled in this public repository. The owner reviews the PR and dispatches the workflow from the private CI repository's `main` with the pull request number and full reviewed commit SHA. The dispatch records the owner's approval. Every new commit requires a fresh dispatch.

```bash
gh workflow run reviewed-pr.yml --repo scottgal/stylobot-ci --ref main \
  -f pull_request=123 -f approved_head=FULL_SHA
```

The workflow verifies the approved SHA before checking out PR code and reports the required `reviewed-ci` status for that commit.

Publication requires an approved source commit on protected `main` and a release execution path authorized under the repository Actions policy. A version tag identifies an immutable release. Pushing a tag does not start a release under the current policy.

## Version and release contents

The next release is `9.0.0` (`allbot-v9.0.0`). It requires deployment configuration changes for trusted proxies, dashboard operators, and automation keys. The executable hosts use .NET 11. The NuGet libraries retain .NET 10 compatibility.

Update the [changelog](../../CHANGELOG.md), [NuGet release notes](../../src/Mostlylucid.BotDetection/ReleaseNotes.txt), and [upgrade guide](../../docs/security-hardening.md) together. Keep the release marked unreleased until publication. The release tooling supplies the version from its release input or tag to package and artifact builds. Use the same version for each coordinated artifact.

| Artifact | Build definition |
| --- | --- |
| NuGet packages, CLI archives and coordinated release | [publish-all.yml](publish-all.yml) |
| Gateway, all-in-one, dashboard and sidecar container images | [gateway](publish-gateway.yml), [all-in-one](publish-stylobot-all.yml), [dashboard](publish-stylobot-ui.yml), [sidecar](publish-sidecar.yml) |
| Extension bundles | [publish-extensions.yml](publish-extensions.yml) |

## Verify release artifacts

Build the reviewed source with the .NET SDK pinned by [global.json](../../global.json). Run the solution tests, including the dashboard browser checks, and exercise packed libraries in fresh .NET 10 consumer apps. Test the native archives and container images for every published platform. Confirm the archives include their native dependencies, start successfully, and contain the intended version. Compare distributed checksums with the build outputs before promotion.

The [runtime and packaging notes](../../docs/dotnet-11-and-packaging.md) record the SDK/runtime split and DotnetPackaging evaluation. This release uses the existing archive and installer pipeline.
