# Contributing to StyloBot

Thanks for your interest in contributing to StyloBot! This document covers the basics.

## Getting Started

1. Fork and clone the repo
2. Install [.NET SDK 10.0](https://dotnet.microsoft.com/download)
3. Build: `dotnet build mostlylucid.stylobot.sln`
4. Run tests: `dotnet test`
5. Run the demo: `dotnet run --project src/Mostlylucid.BotDetection.Demo` -- visit `http://localhost:5080/` for the demo, `http://localhost:5080/dashboard/` for the operator dashboard.

## Development Guidelines

- **No hard-coded site-specific exceptions.** StyloBot is a detection product - the fix is always to make detection *correct*, not to add workarounds or allowlists.
- **All detection improvements must be generic** - based on protocol specs (W3C, RFCs), not site-specific paths or domains.
- **No magic numbers in detectors** - all confidence, weight, and threshold values come from YAML manifest `defaults.parameters` via `GetParam<T>()`.
- **Zero PII** - raw IP addresses and user agents must never be persisted. Use HMAC-SHA256 signatures.

## Adding a Detector

Every new detector touches exactly 5 files. See `CLAUDE.md` for the full checklist, or use `Http3FingerprintContributor` as a reference implementation:

1. C# class in `src/Mostlylucid.BotDetection/Orchestration/ContributingDetectors/`
2. YAML manifest in `src/Mostlylucid.BotDetection/Orchestration/Manifests/detectors/`
3. Signal keys in `src/Mostlylucid.BotDetection/Models/DetectionContext.cs`
4. DI registration in `src/Mostlylucid.BotDetection/Extensions/ServiceCollectionExtensions.cs`
5. Narrative builder entries in `src/Mostlylucid.BotDetection.UI/Services/DetectionNarrativeBuilder.cs`

## Adding an Action Policy

Action policies define HOW to respond (block / throttle / rate-limit / challenge / pass) and are separate from detection policies (which define WHAT to detect). The grammar landed in 6.8 -- see [`src/Mostlylucid.BotDetection/docs/policy-defaults.md`](src/Mostlylucid.BotDetection/docs/policy-defaults.md) for the per-`BotType` defaults and [`docs/action-policies.md`](src/Mostlylucid.BotDetection/docs/action-policies.md) for the full grammar.

To add a new action policy class:

1. Implement `IActionPolicy` in `src/Mostlylucid.BotDetection/Actions/`. Declare both `ActionType` (the closest existing enum value) and `Intent` (the new `PolicyIntent` -- `Block` / `RateLimit` / `Throttle` / `Challenge` / `Pass`). Reference: `RateLimitActionPolicy.cs`.
2. Add an options class in the same folder if your policy is configurable -- include static presets so registrations stay one-line. Reference: `RateLimitActionOptions.cs`.
3. Register one or more named instances in `ActionPolicyRegistry.RegisterBuiltInPolicies()` (`src/Mostlylucid.BotDetection/Actions/ActionPolicyRegistry.cs`).
4. If your policy holds runtime state that's worth surfacing on the dashboard policy tab, extend `RegistryPolicyStateProvider.ToState()` to populate `EffectiveParams` for your policy class.
5. Tests in `src/Mostlylucid.BotDetection.Test/Actions/` -- pin the intent, the per-method behaviour, and (for policies that compose with others) the fallback path.

## Pull Requests

- Keep PRs focused - one feature or fix per PR
- Include tests for new detection logic
- Run `dotnet test` before submitting
- Update detector YAML manifests if you change default weights or thresholds
- Update `CHANGELOG.md` under the `[Unreleased]` section (add one if none exists)
- For changes that touch action policies or the per-`BotType` default mapping, also update [`src/Mostlylucid.BotDetection/docs/policy-defaults.md`](src/Mostlylucid.BotDetection/docs/policy-defaults.md) -- it's the canonical "what stylobot does out of the box" reference

## Running Tests

```bash
# All tests
dotnet test

# Specific project
dotnet test src/Mostlylucid.BotDetection.Test/
dotnet test src/Mostlylucid.BotDetection.Orchestration.Tests/

# Single test class
dotnet test --filter "FullyQualifiedName~UserAgentDetectorTests"

# BDF replay campaign (against a running demo at localhost:5080)
bash test-suites/run-tests.sh

# Startup wiring, SQLite schemas, and real watchdog process exit statuses
python3 scripts/test-lifecycle.py
# CI / already-built Release tests
python3 scripts/test-lifecycle.py --configuration Release --no-build
```

The lifecycle harness runs scheduling, storage, registration, and waveform persistence tests,
then boots isolated child hosts using the production DI registrations. It checks
all five startup-managed SQLite schemas, exit status 1 for silent cadences and
subscriber fault storms, and exit status 0 for normal shutdown and disabled cadences. It uses temporary
databases to verify waveform persistence across child-process restarts. It excludes
unrelated downloads and background services. Registered
`IStoreInitializer` implementations must have a matching `StoreInitService<T>`;
the coverage test discovers them without maintaining a list of store names.
Hosts with an integer entry point must return `Environment.ExitCode` after their
run loop so hosted-service failures survive graceful shutdown. CI runs the harness
before the full unit suite.
The scheduling regressions cover synchronous subscriber blocking under both
bounded and unbounded fan-out, single-flight dispatch, disabled cadence monitoring,
and normal shutdown; the storage regressions verify startup cancellation propagation.

The default unit suite also runs `NuGetDependencyIntegrityTests`: it builds and packs
the publish closure at a fresh test version, restores and publishes three separate
ASP.NET Core consumers (core, API, and dashboard), then runs HTTP, startup-failure,
static-asset, and shutdown checks against their published output. These consumers
use package references and exercise the installed artifacts without project references.

The extension release also runs `python3 scripts/smoke-sidecar.py <archive>` on
each platform, against its freshly packed native sidecar archive. It starts real
SQLite persistence in a temporary directory, checks health, REST/gRPC authentication,
summary reads and REST/gRPC detection, and rejects Error/Fatal logs. Its small .NET
HTTP/2 client requires the .NET 11 SDK and .NET 10 runtime on the test host. Unix runs
also require a graceful zero-status shutdown; Windows terminates the test child
after its HTTP checks. Keep native libraries in the archive even for Native AOT.
Every `[YamlObject]` model needs a static formatter registration in
`VYamlBootstrap.Init`; JIT tests alone cannot detect a trimmed formatter.

## Reporting Issues

Open an issue on [GitHub](https://github.com/scottgal/stylobot/issues). Include:

- What you expected vs what happened
- Steps to reproduce
- Relevant log output or detection signals
- .NET version and OS

## License

By contributing, you agree that your contributions will be released under the [GNU AGPLv3](LICENSE).
