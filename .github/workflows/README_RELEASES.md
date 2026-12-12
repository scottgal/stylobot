# Building and releasing StyloBot

## Release approval

GitHub Actions is paused while the administrator-reviewed CI workflow is installed on protected `main`. The repository remains public. The Actions policies block push-triggered workflows and currently permit only an administrator to dispatch [reviewed CI](ci.yml).

The CI workflow verifies an eligible administrator approval for the current PR head before any job checks out PR code. A new commit requires a fresh approval. After a qualifying approval, the administrator dispatches the workflow from `main` with the PR number.

```bash
gh workflow run ci.yml --repo scottgal/stylobot --ref main -f pull_request=123
```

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
