# Upgrade to StyloBot 9.0

Before upgrading an 8.x deployment, back up the configuration and dashboard database. Install the patched .NET 11 runtime for framework-dependent executables or use the corresponding native binary or container. The NuGet libraries still support .NET 10. [Runtime and packaging details](dotnet-11-and-packaging.md)

Apply the proxy allowlists, dashboard operator grants and automation-key changes below before switching the image or executable. Verify an operator login, a public dashboard read if enabled, and any automation that writes dashboard state or manages LLM nodes against staging. Keep the previous image or binary and its matching configuration available for rollback.

## Dashboard operators

Built-in Identity mode closes public registration. The dashboard and its SignalR hub require the same operator policy. Additional configured dashboard authorization checks still apply. A signed-in account can manage its own Identity credentials.

Before upgrading an existing Identity-mode install, review the verified operator accounts in the local `dashboard.db`. Configure their stable user IDs in `StyloBot:Dashboard:IdentityOperatorUserIds`. Existing accounts receive no operator permissions automatically. The IDs are in the `id` column of `dashboard_users`.

For first-time setup, set `StyloBot__Dashboard__IdentitySetupKey` to a random secret of 32 to 256 characters, then open the dashboard's `/setup` page and enter the key. Setup creates the account and its operator grant in one SQLite transaction. Remove the secret from configuration after setup succeeds. Configure SMTP or a custom Identity email sender for production password recovery. The default sender only logs links and codes in Development.

The config-credential `Auth:Mode=Login` option remains available. Browser mutations validate the request origin. The dashboard requires a signed-in user or a validated key with `AllowDashboardWrites=true` for direct approval and label changes, endpoint pins, and on-demand identity verification and AI runs. Scope an automation key's `AllowedPaths` to the routes it needs. Approval links continue to use a one-time token.

## Reverse proxies and sidecars

Set `Network:KnownProxies` to the comma-separated IPs of the immediate proxies. Use `Network:KnownNetworks` for narrowly scoped proxy subnets. The `KNOWN_PROXIES` and `KNOWN_NETWORKS` environment variables are equivalent. The default forward limit is one hop. Set `Network:ForwardLimit` when multiple explicitly trusted hops need to be processed.

Remove `TrustAllForwardedProxies`, `TRUST_ALL_FORWARDED_PROXIES`, and `ASPNETCORE_FORWARDEDHEADERS_ENABLED` from these hosts. Invalid proxy addresses, unrestricted networks, and the retired settings cause startup to fail. The Console still trusts its loopback peer when its local tunnel is enabled. Without a trusted proxy configuration, the hosts use the socket address and scheme. [ASP.NET Core proxy guidance](https://learn.microsoft.com/en-us/aspnet/core/host-and-deploy/proxy-load-balancer?view=aspnetcore-10.0)

Caddy uses its resolved client address. Configure Caddy's `trusted_proxies` and strict chain parsing when it sits behind a proxy. TLS version and cipher come from the connection. A trusted server-side module can set `stylobot.ja3` and `stylobot.ja4` request variables. The Node SDK uses framework-resolved IP and scheme when supplied, then falls back to the socket. [Caddy proxy configuration](https://caddyserver.com/docs/caddyfile/options#trusted-proxies)

The sidecar Compose example requires `STYLOBOT_API_KEY` during configuration. Rotate the deployed key if you used the former shared example value.

## LLM nodes

Set `AllowLlmNodeManagement=true` on a dedicated API key and scope it to `/api/v1/llm-nodes/**`. API imports require an exact hostname or IP address in `StyloBot:Api:LlmNodeAllowedHosts`. This applies to API-imported keys. Connection keys configured directly by the host operator retain their existing configuration path.

The tunnel client and health probe disable redirects and validate the IP addresses resolved at connection time. Explicitly configured LAN and loopback nodes are supported.

## Public GitHub repository

The repository remains public. The default branch requires an approved PR, a passing `reviewed-ci` status from GitHub Actions, and resolved review conversations. Force pushes and deletion are blocked for the default branch. Published tags cannot be moved or deleted. The production environment accepts `main` and `allbot-v*` tags.

Repository Actions policies block push events and limit manual dispatch to the current administrator and `.github/workflows/ci.yml`. The workflow must be dispatched from `main` after an administrator approves the PR in GitHub. It verifies the approval is for the current head SHA before any job checks out PR code. Build jobs have read-only tokens and do not share a dependency cache. A separate job rechecks the approval and SHA before publishing the required status.

Once the workflow is installed and Actions is enabled, an administrator can dispatch an approved PR with `gh workflow run ci.yml --repo scottgal/stylobot --ref main -f pull_request=123`.

Actions is paused on GitHub until the reviewed CI workflow is installed on protected `main`. This also pauses the existing release workflows. The repository currently has one administrator, and GitHub prevents authors from approving their own PRs.

## Dependencies

The .NET 11 solution builds locally. The Go SDK, Caddy module and both npm lockfiles pass their advisory scans. Caddy pins the upstream Smallstep certificates commit `a4f00d0ba02b` to use the merged `go-jose/v4` migration before it ships in a tagged Smallstep release. A local Caddy 2.11.9 build loaded the Stylobot module and passed the binary advisory scan. Published images need their own rebuild and verification. [Smallstep migration](https://github.com/smallstep/certificates/pull/2848)
