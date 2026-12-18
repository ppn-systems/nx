# 31 — Nx.Host: configurable WebSocket origin allow-list (`NX_WS_ALLOWED_ORIGINS`)

> **Type:** feat
> **Scope:** `server/host` WebSocket listener configuration (shared: deploy env example, deploy docs)
> **Depends on:** 28, 30 (merge `origin/master` before the final push; prompts 17–19 also edit `server/Nx.Host/Startup.cs`)
> **Declared paths:**
> - `server/Nx.Host/Configuration/HostOptions.cs`
> - `server/Nx.Host/Startup.cs`
> - `tests/server/Nx.Host.Tests/HostOptionsAllowedOriginsTests.cs`
> - `tests/server/Nx.Host.Tests/WebSocketOriginIntegrationTests.cs`
> - `deploy/.env.example`
> - `deploy/docker-compose.yml`
> - `docs/deploy/admin-portal.md`
> - `docs/deploy/secrets-and-variables.md`
> - `.agents/skills/identity-and-deployment/**`
> - `.agents/skills/admin-portal/**`
> - `docs/execution/31-host-websocket-allowed-origins.md`
> - `server/Nx.Host/Internal/Logging.cs` (coordinator amendment, issue #57: the startup warning is a `[LoggerMessage]` method here, not a `LoggerMessage.Define` delegate in `Startup.cs`)

## Context

The admin portal (`wasm/Nx.Web`) is a browser client. A browser sends an `Origin` header on the WebSocket upgrade, and any web page can open a WebSocket to `Nx.Host`. The host must accept browser connections only from the portal's own origin. Native clients (Avalonia desktop/mobile) send no `Origin` header and must keep working.

## Findings

- Verified: `server/Nx.Host/Startup.cs:137-141` configures Nalix `NetworkWebSocketOptions` with `Host`, `Port` and `Path` only.
- Verified: `server/Nx.Host/Configuration/HostOptions.cs:66-74` reads `NX_WS_HOST`, `NX_WS_PORT`, `NX_WS_PATH`; nothing reads an origin list. `HostOptions` is `internal sealed`.
- Verified (issue #54, prompt 30): no `AllowedOrigin` reference exists in `server/`, `deploy/` or `wasm/`.
- Reported by prompt 28's executor, not verified here: `NetworkWebSocketOptions.AllowedOrigins` exists in `Nalix.Network` and is empty on `Nx.Host`; the prompt 28 browser smoke connected with it empty, so an empty list appears to accept any origin.
- Unknown — the executor must establish these from the Nalix package (decompiled metadata / XML docs in the restored package, not memory) and write what it found in the PR body: the exact type of `AllowedOrigins`; how an empty list behaves; how a request **without** an `Origin` header is treated when the list is non-empty; whether matching is exact and case-sensitive.

## Tasks

1. **Option.** Add `IReadOnlyList<string> WebSocketAllowedOrigins` to `HostOptions`, read from `NX_WS_ALLOWED_ORIGINS`: a comma-separated list of exact origins (`scheme://host[:port]`).
   - Trim entries, drop empty ones, lower-case scheme and host, strip a single trailing `/`, de-duplicate.
   - Reject at startup (throw the same kind of configuration exception the other invalid `NX_*` values throw, naming the variable but not echoing unrelated values) when an entry: is `*` or contains `*`; has a path, query or fragment; is not `http` or `https`; or is `http` with a host other than `localhost` / `127.0.0.1` / `[::1]`.
   - Unset or blank means an empty list.
2. **Wire it.** In `Startup.cs`, set `NetworkWebSocketOptions.AllowedOrigins` from the option inside the existing `Configure<NetworkWebSocketOptions>` call.
3. **Production guard.** When `EnvironmentName` is `Production` or `Staging` and the list is empty, log one warning at startup (source-generated `[LoggerMessage]`) saying browser clients from any origin are accepted until `NX_WS_ALLOWED_ORIGINS` is set. Do not fail startup: self-host installs without the portal are valid.
4. **Native clients.** A connection without an `Origin` header must still be accepted when the list is non-empty. If Nalix rejects such connections when the list is non-empty, do not work around it with a wildcard or by leaving the list empty: open a `blocked` issue with the evidence and stop that item.
5. **Tests.**
   - `HostOptionsAllowedOriginsTests` (unit; add `InternalsVisibleTo` only if the test project does not already see `HostOptions` — check how existing tests reach it first): `Parse_Unset_IsEmpty`, `Parse_TrimsLowercasesAndDeduplicates`, `Parse_Wildcard_Throws`, `Parse_OriginWithPath_Throws`, `Parse_HttpNonLocalhost_Throws`, `Parse_HttpLocalhost_IsAccepted`.
   - `WebSocketOriginIntegrationTests` (in-process host, same fixture style as `IdentityWebSocketIntegrationTests`; use `ClientWebSocket` with `SetRequestHeader("Origin", …)` for the raw upgrade): `Upgrade_AllowedOrigin_Succeeds`, `Upgrade_OtherOrigin_IsRejected`, `Upgrade_NoOriginHeader_Succeeds`, `Upgrade_EmptyAllowList_AcceptsAnyOrigin`.
6. **Deploy files and docs.** Add `NX_WS_ALLOWED_ORIGINS=` (empty, with a one-line comment) to `deploy/.env.example` and pass it through to the host service in `deploy/docker-compose.yml` the same way `NX_WS_PORT` is passed. In `docs/deploy/admin-portal.md` replace the "gap" text left by prompt 30 with a section "Cho phép origin của cổng quản trị" (Vietnamese): the variable name, that it is a **variable, not a secret**, example values for staging and production (placeholder domains such as `https://admin.example.com`), that the value must be the exact origin of the Cloudflare Pages site, and that a wildcard is refused. Add the row to `docs/deploy/secrets-and-variables.md`. Add one line to the `identity-and-deployment` and `admin-portal` skills.

## Constraints

- No wildcard support, no "allow all" flag, no regex/suffix matching. Exact origins only.
- No new HTTP endpoint and no new package. `server/` must not use `System.Security.Cryptography` (`AGENTS.md`).
- Native AOT and trimming-safe; warnings are errors; explicit types (no `var`); 2-line PPN Systems Apache-2.0 header on new `.cs` files (`csharp-aot`).
- The origin list is not a secret, but do not log the full environment; the startup warning names only the variable.
- Wrong fix: adding the portal origin as a hard-coded default.
- Wrong fix: rejecting connections that carry no `Origin` header (breaks every native client).
- Stay strictly inside `Declared paths`; any required edit outside them is a blocker issue, not an ad-hoc change.

## Definition of done

- [ ] With `NX_WS_ALLOWED_ORIGINS=https://admin.example.com`, an upgrade with `Origin: https://admin.example.com` succeeds, one with `Origin: https://evil.example` is rejected, and one with no `Origin` header succeeds (the three integration tests pass).
- [ ] `NX_WS_ALLOWED_ORIGINS=*` and `NX_WS_ALLOWED_ORIGINS=https://a.example/path` both fail startup with a message naming the variable.
- [ ] All tests named in Task 5 pass; the existing `Nx.Host.Tests` suite still passes.
- [ ] `docs/deploy/admin-portal.md` no longer says the setting is missing, and `git grep -n "NX_WS_ALLOWED_ORIGINS" -- deploy docs/deploy` shows the env example, the compose file and both docs.
- [ ] The PR body states what the Nalix package says about the four unknowns in `Findings`.
- [ ] All `Verification` commands exit `0` with `0 Warning(s), 0 Error(s)`.

## Verification

```bash
dotnet build server/Nx.Host/Nx.Host.csproj -c Release
dotnet test tests/server/Nx.Host.Tests/Nx.Host.Tests.csproj -c Release --verbosity minimal
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
git grep -n "NX_WS_ALLOWED_ORIGINS" -- deploy docs/deploy
```

## Out of scope

- Any change to `wasm/` code, the portal's CSP, or the deploy workflow.
- Origin checks on the Sidecar HTTP surface.
- Rate limiting or per-origin connection limits.
