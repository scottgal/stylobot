# Security

## cel-go advisory (GHSA-gcjh-h69q-9w9g)

**Status: not exploitable.** Resolved by Caddy master (cel-go ≥ v0.29.2).

### What the advisory says

`github.com/google/cel-go` versions ≤ v0.28.1 allow reading struct fields tagged `json:"-"` through CEL expressions, when `NativeTypes` is called with `ParseStructTag("json")`. An attacker who can submit CEL expressions can read fields the developer marked as excluded from serialisation.

### Why it does not affect stylobot-caddy

1. **This module does not use CEL.** The only Caddy interfaces imported are `Module`, `Provisioner`, `Validator`, `CleanerUpper`, `MiddlewareHandler`, and `Unmarshaler`. No code in this module calls `cel.NewEnv`, `ParseStructTag`, `NativeTypes`, or any CEL function.
2. **CEL expressions are Caddyfile-authored configuration, not user input.** The advisory requires an attacker who can submit arbitrary CEL expressions. Caddy's CEL matchers are defined in the Caddyfile by the operator who controls the server configuration. An operator writing their own Caddyfile is not an attacker.
3. **cel-go is an indirect transitive dependency** of `caddyserver/caddy/v2` (specifically `modules/caddyhttp/celmatcher.go`). It is not imported or called by this plugin.

### Revisit trigger

When Caddy releases a version that includes the cel-go bump (≥ v0.29.0), this advisory resolves by updating the Caddy dependency.

Caddy master (post v2.11.4) already includes the fix:
- `b2693fb`: bumps cel-go from v0.28.1 to v0.29.2
- Two-line mechanical fix in `celmatcher.go`: `Interpretable` → `InterpretableV2`

This module will update to the next Caddy release containing these changes.

### Version history

| cel-go | Caddy | Status |
|--------|-------|--------|
| v0.28.1 | v2.11.4 (released June 2026) | Advisory open, not exploitable in this module |
| v0.29.2 | master (post v2.11.4) | Advisory resolved |
