# .NET 11 and release packaging

The executable hosts and the tests that reference them target `net11.0`. `global.json` selects SDK `11.0.101` or a later installed .NET 11 feature band. The container build and runtime images use the .NET 11 family. CI installs .NET 10 alongside .NET 11 for the test projects and harnesses that still run on .NET 10. The published library target frameworks are preserved. The BotDetection NuGet package built with SDK 11 still contains `lib/net10.0`.

The full Release solution build passed on macOS ARM64 using SDK `11.0.101` and runtime `11.0.1`. The current `Grpc.Tools` package supplies an Intel macOS generator. On Apple silicon without Rosetta, use compatible native `protoc` and `grpc_csharp_plugin` binaries by setting the existing `PROTOBUF_PROTOC` and `GRPC_PROTOC_PLUGIN` environment variables. The SDK and runtime support windows currently both end on 14 November 2028 for .NET 10 and .NET 11. Keep running .NET 10 hosts on a current servicing patch, even if the application build has moved to SDK 11. [Microsoft support policy](https://dotnet.microsoft.com/en-us/platform/support/policy/dotnet-core) · [ASP.NET Core migration guidance](https://learn.microsoft.com/en-us/aspnet/core/migration/100-to-110)

## DotnetPackaging evaluation

I ran the published `DotnetPackaging.Tool` 11.0.1 from a temporary directory and generated amd64 and arm64 `.deb` packages from staged ELF fixtures. `dpkg-deb` could read both packages and reported the correct architecture. The tool itself targets `net10.0` despite its package version. To run it on a .NET 11-only builder, the evaluation set `DOTNET_ROLL_FORWARD=Major` for the tool process. The conservative CI option is to provision a patched .NET 10 runtime for the pinned tool.

| Release responsibility | Evaluation |
| --- | --- |
| Restore, compile and publish | Keep the SDK and existing RID-specific publish jobs. Having the packager publish again would create a second build of a binary the pipeline has already tested and prepared. |
| Debian package assembly | `deb from-directory` can assemble a package from the prepared publish output, including both tested architectures. It changes the existing `/usr/local` layout, launcher and native-library handling. |
| systemd | The generated unit can use `Type=notify` and a configured service user. The package starts and enables the unit at installation. Its generated command and hardening differ from `scripts/stylobot.service`. |
| Signing, attestation and distribution | Keep the current Windows Authenticode, macOS signing, checksums, release provenance, signed APT index and Cloudsmith upload steps. DotnetPackaging can help generate several installer formats. Each replacement still needs to match the distribution and upgrade contract. |

The Debian pilot should package existing build artifacts and compare its payload and maintainer scripts with the current package. Preserve command discovery, native library loading, user-managed configuration and install/upgrade behavior on both architectures before switching the release job. Service auto-start should be a deliberate package decision. The production packaging path still uses the existing builder. [DotnetPackaging project](https://github.com/SuperJMN/DotnetPackaging) · [Current Debian assembly](../.github/workflows/publish-stylobot.yml#L542)

## Dashboard rendering

The default dashboard resolves its data during the HTTP request and renders a complete page. A short shared cache reuses recent chart and summary data. **Refresh** works as a normal link. The optional one-minute browser timer pauses in a hidden tab or while the user is interacting with an input or dialog. Hosts that need the former push behavior can explicitly enable `StyloBot:Dashboard:EnablePushUpdates`.
