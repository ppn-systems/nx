# 300 — Admin portal: choose any server by typing a domain, any-`wss:` CSP, per-server session and key

> **Type:** feat
> **Scope:** `wasm/` (Nx.Web, Nx.Web.ViewModels), portal CSP (`_headers`, README, `deploy-admin.yml`), locked docs (`AGENTS.md`, admin-portal / do-not-do skills, deploy doc)
> **Depends on:** 298 (merge it first; this prompt edits the files 298 declares and builds on its types `ServerTrust`, `ServerTrustState`, `IServerKeyStore`, `IServerKeyProbe`, `ServerKeyProbeResult`, `ServerTrustForm.razor`, `BrowserServerKeyStore`, `BrowserServerKeyProbe`, `AdminState.ServerTrustRequired`, `ServerOptions.HasConfiguredKey`, localStorage `nx.admin.server-key:<host:port>`). If any of those names differs on master, follow master and say so in the PR.
> **Declared paths:**
> - `AGENTS.md`
> - `.agents/skills/admin-portal/SKILL.md`
> - `.agents/skills/do-not-do/SKILL.md`
> - `docs/deploy/admin-portal.md`
> - `.github/workflows/deploy-admin.yml`
> - `wasm/Nx.Web/README.md`
> - `wasm/Nx.Web/wwwroot/_headers`
> - `wasm/Nx.Web/wwwroot/js/session.js`
> - `wasm/Nx.Web/e2e/smoke.mjs`
> - `wasm/Nx.Web.ViewModels/Configuration/ServerOptions.cs`
> - `wasm/Nx.Web.ViewModels/Configuration/ServerSelection.cs`
> - `wasm/Nx.Web.ViewModels/Configuration/ServerChoiceResult.cs`
> - `wasm/Nx.Web.ViewModels/Abstractions/IServerChoiceStore.cs`
> - `wasm/Nx.Web.ViewModels/Session/ServerTrust.cs`
> - `wasm/Nx.Web.ViewModels/Session/AdminState.cs`
> - `wasm/Nx.Web.ViewModels/Session/AdminSession.cs`
> - `wasm/Nx.Web/Program.cs`
> - `wasm/Nx.Web/Services/SocketSessionFactory.cs`
> - `wasm/Nx.Web/Services/BrowserSessionVault.cs`
> - `wasm/Nx.Web/Services/BrowserServerChoiceStore.cs`
> - `wasm/Nx.Web/Layout/MainLayout.razor`
> - `wasm/Nx.Web/Layout/LoginForm.razor`
> - `wasm/Nx.Web/Layout/ServerTrustForm.razor`
> - `wasm/Nx.Web/Layout/ServerChoiceForm.razor`
> - `wasm/Nx.Web/Resources/Strings.resx`
> - `wasm/Nx.Web/Resources/Strings.en.resx`
> - `tests/wasm/Nx.Web.Tests/ServerSelectionTests.cs`
> - `tests/wasm/Nx.Web.Tests/ChangeServerTests.cs`
> - `tests/wasm/Nx.Web.Tests/ServerSelectionFixture.cs`
> - `tests/wasm/Nx.Web.Tests/InMemoryServerChoiceStore.cs`
> - `tests/wasm/Nx.Web.Tests/ScopedInMemoryVault.cs`
> - `tests/wasm/Nx.Web.Tests/ServerOptionsTests.cs`
> - `tests/wasm/Nx.Web.Tests/ServerTrustTests.cs`
> - `tests/wasm/Nx.Web.Tests/AdminSessionTests.cs`
> - `tests/wasm/Nx.Web.Tests/AdminSessionReconnectTests.cs`
> - `tests/wasm/Nx.Web.Tests/PrivacyNoticeGateTests.cs`
> - `tests/wasm/Nx.Web.Tests/SessionScriptTests.cs`
> - `tests/wasm/Nx.Web.Tests/CspGuardTests.cs`
> - `tests/wasm/Nx.Web.Tests/LocalizationParityTests.cs`
> - `tests/architecture/Nx.Architecture.Tests/PortalViewModelStructureTests.cs`
>
> In-flight note: 298 owns `AGENTS.md`, the admin-portal / do-not-do skills, `docs/deploy/admin-portal.md`, `wasm/Nx.Web(.ViewModels)` trust files, the wasm tests and `PortalViewModelStructureTests`. 300 edits them only because it depends on 298 and is dispatched after 298 merges. No other in-flight prompt (291, 293, 296) touches these paths.

## Context

Owner decisions (2026-12-20, typed by the owner): (1) the portal must also let the user type a domain, like the Avalonia app's choose-server screen; (2) when asked about the CSP trade-off the owner chose to open `connect-src` to any `wss:` host, accepting that an XSS bug could open a socket to a foreign host. Key confirmation (298's TOFU) and wss-only stay. The portal's `appsettings.json` server stays the default and prefill; when it has a configured key, that key still wins, for that exact server only. A typed server goes through 298's confirmation, and nothing of server A (session token, trusted key) is ever used for server B.

## Findings

- Verified: the app normalises typed addresses with the public static `ServerEndpointNormalizer.TryNormalize(string?, out NormalizedServerEndpoint)` in `client/Nx.Socket/Trust/ServerEndpointNormalizer.cs:15-86`: bare host -> `wss://` (loopback hosts -> `ws://`, default port 57300), `https://`->`wss://`, `http://`->`ws://`, `ws://` to a non-loopback host -> false, empty path -> `/ws/`, path gets a trailing `/`, `0.0.0.0` -> `127.0.0.1`; `NormalizedServerEndpoint.HostKey` is lower-case `host:port` (`NormalizedServerEndpoint.cs:14`). The app calls it in `app/Nx.Shell/Services/ServerConnectionGateway.cs:72` and `ServerProbeClient.cs:28`. Its table is locked by `tests/client/Nx.Socket.Tests/ServerEndpointNormalizerTests.cs:14-60`.
- Verified: `wasm/Nx.Web.ViewModels` already references `client/Nx.Socket` (`wasm/Nx.Web.ViewModels/Nx.Web.ViewModels.csproj:8`), so the portal reuses that normaliser directly. Nothing is copied or ported.
- Verified (at 298's base): the portal has one server from configuration: `ServerOptions.GetWebSocketUri()` (`ServerOptions.cs:57`), read by `SocketSessionFactory.Create` (`SocketSessionFactory.cs:15-24`). 298 moves the key to `ServerTrust.EffectiveKeyHex` and keys the stored key by `host:port` (298 task 3/7).
- Verified: the session vault is NOT per server today: one fixed storage key `nx.admin.session` for `read/write/clear` (`wasm/Nx.Web/wwwroot/js/session.js:6,38-55`), the storage listener filters on that same key (`session.js:78-86`), and `BrowserSessionVault` passes no server (`wasm/Nx.Web/Services/BrowserSessionVault.cs:17-62`). A server switch would send server A's token to server B. This must be fixed here. The device id `nx.admin.device` is a per-browser random Guid, not a secret; it stays shared.
- Verified: current CSP is `connect-src 'self' ws://localhost:*` in `wasm/Nx.Web/wwwroot/_headers:2` and `wasm/Nx.Web/README.md:50`; `deploy-admin.yml:103-107` rewrites `ws://localhost:*` to the exact origin of `ADMIN_WEBSOCKET_URL`, and `deploy-admin.yml:132-138` fails the build unless connect-src is exactly `'self'` plus that origin and rejects `wss:`. `CspGuardTests.Headers_ConnectSrc_AllowsOnlySelfAndLoopbackWebSocket` pins `["'self'", "ws://localhost:*"]` (`tests/wasm/Nx.Web.Tests/CspGuardTests.cs:70-81,126`). `.agents/skills/admin-portal/SKILL.md:66` already prints `connect-src 'self' wss: ws://localhost:*` (it disagrees with `_headers`; this prompt makes the files agree). 298's Constraints say "`connect-src wss: ws://localhost:*` already cover the probe": that is wrong for `_headers`; this prompt is what opens it.
- Verified: no line in `do-not-do/SKILL.md` or `review-gates/SKILL.md` requires a single exact origin (grep for `connect-src`, `exact origin` finds only the admin-portal skill and README), so `review-gates` is not declared. `docs/deploy/admin-portal.md` documents `NX_WS_ALLOWED_ORIGINS` (the portal's own origin must be allowed on every `Nx.Host` the portal may reach); that sentence needs a note, not a rewrite.
- Verified: `AdminSession` computes `ConfigStatus` in its constructor and exposes `ConfiguredOrganizationSlug => _options.OrganizationSlug` (`AdminSession.cs:96-98,121`); `MainLayout.razor:11-24` switches on `AdminState`. `LoginForm.razor` is the sign-in screen. `tests/wasm/Nx.Web.Tests/InMemoryVault.cs` is a single-slot vault (no scope).
- Suspected: none.

## Tasks

1. **Selection model (`ViewModels/Configuration`).**
   - `ServerChoiceResult.cs`: `enum ServerChoiceResult { Accepted, Invalid, InsecureTransport }`.
   - `Abstractions/IServerChoiceStore.cs`: `ValueTask<string?> GetAsync()`, `ValueTask<bool> SaveAsync(string webSocketUrl)`, `ValueTask ClearAsync()`. It holds only the normalised server URL (not a secret).
   - `ServerSelection.cs` (`public sealed class ServerSelection`, ctor `(ServerOptions options, IServerChoiceStore store, string pageHost)`). Members: `Uri WebSocketUri`, `string HostKey` (the normaliser's lower-case `host:port`), `string DisplayHost` (= `HostKey`), `bool IsConfiguredServer` (true when `HostKey` equals, case-insensitively, the HostKey of the configured URL after the same normalisation), `string InputText` (prefill for the form = `WebSocketUri.ToString()`), `Task InitializeAsync(CancellationToken)` (idempotent: starts from the configured URL; if the store holds a URL that passes `TryChoose` rules, use it; a stored URL that no longer passes is removed with `ClearAsync` and ignored), `Task<ServerChoiceResult> TryChooseAsync(string? input, CancellationToken)`, `Task ResetToConfiguredAsync(CancellationToken)` (clears the store, selects the configured server).
   - `TryChooseAsync` rules, in order: input null/blank or longer than 256 chars -> `Invalid`; `ServerEndpointNormalizer.TryNormalize` false -> `Invalid` (this is also where `ws://` to a non-loopback host, `ftp://`, and malformed ports are rejected); the result scheme is `ws` and `pageHost` is not `localhost`/`127.0.0.1` -> `InsecureTransport` (same loopback rule as `ServerOptions.IsLoopbackHost`; the CSP only allows `ws://localhost:*`); otherwise save `endpoint.WebSocketUri.ToString()` to the store and make it current -> `Accepted`. If the store refuses the write the choice still applies for this page load (no error). The class must not call `Uri.TryCreate` itself and must contain no copy of the normalisation logic.
   - `ServerOptions.Validate`: the configured `WebSocketUrl` must also pass `ServerEndpointNormalizer.TryNormalize` (else `InvalidUrl`), so the configured default is always a valid selection. Add `string ConfiguredHostKey` (empty when it does not normalise).
2. **Per-server session vault.** `session.js`: replace the fixed `ENTRY_KEY` with `ENTRY_PREFIX = 'nx.admin.session:'`; `read(scope)`, `write(json, persistent, scope)`, `clear(scope)` and `subscribe(ref, scope)` use `ENTRY_PREFIX + scope` where `scope` must match `/^[a-z0-9.\-\[\]:]+$/` (anything else: `read` returns null, `write` returns false, `clear` is a no-op, `subscribe` does nothing). `read` and `clear` also remove the old unscoped `nx.admin.session` from both storages (a pre-300 token must not linger or be reused). `nx.admin.device`, `nx.admin.lang` and 298's `nx.admin.server-key:*` are untouched by `clear`. Add `getServer()`, `setServer(url)` (accepts only `/^wss?:\/\/[^\s]{1,512}$/`, `localStorage`, key `nx.admin.server`, returns the read-back boolean) and `removeServer()`. `BrowserSessionVault` receives the `ServerSelection` and passes `selection.HostKey` as `scope` on every call (read it at call time, not at construction). `BrowserServerChoiceStore` implements `IServerChoiceStore` over `getServer/setServer/removeServer`. The server-key store from 298 is already keyed by host:port; `ServerTrust` must pass `selection.HostKey` as its `serverKey`.
3. **Trust follows the selection.** Change `ServerTrust` to take the `ServerSelection` (new ctor parameter after `ServerOptions`), call `await selection.InitializeAsync(ct)` first inside `ResolveAsync`, use `selection.WebSocketUri` for the probe and `selection.HostKey` as store key and `DisplayHost`. `UsesConfiguredKey = options.HasConfiguredKey && selection.IsConfiguredServer`: a configured key wins only for the configured server; any other server takes the stored-key / confirmation path (never reuse the configured key for a typed host). Add `ServerTrust.Selection` and `Task ResetAsync()` (state back to unresolved, clears `PendingKeyHex`, `NotRemembered`, `EffectiveKeyHex`). `SocketSessionFactory` reads `selection.WebSocketUri` (not `server.GetWebSocketUri()`).
4. **`AdminSession` flow.** Add `AdminState.ChoosingServer = 7`. `AdminSession` exposes `ServerSelection Selection => trust.Selection` and: `BeginChooseServer()` (allowed only from `SignedOut` or `ServerTrustRequired`; remembers the previous state; otherwise throws `InvalidOperationException`), `CancelChooseServer()` (restores the previous state), `Task<ServerChoiceResult> ChooseServerAsync(string? input, CancellationToken ct)` and `Task UseConfiguredServerAsync(CancellationToken ct)`. On `Accepted` (including the same server again): dispose the vault subscription, clear any pending sign-in, `await trust.ResetAsync()`, then re-enter the same private start path `StartAsync` uses after its configuration checks (trust gate -> vault subscribe -> vault read for the new scope -> restore or `SignedOut`); extract that tail into one private method instead of duplicating it. On `Invalid` / `InsecureTransport` stay in `ChoosingServer` and return the result. A server switch is impossible while signed in (no state other than the two above may begin it); signing out first is the only way. `ConfiguredOrganizationSlug` returns `options.OrganizationSlug` only when `Selection.IsConfiguredServer`, otherwise empty (the form asks). Do not change restore, rotation, lock or reconnect rules.
5. **UI.** New `Layout/ServerChoiceForm.razor` (`main.auth` / `section.card` markup like `ConfigError.razor`, existing CSS classes only): text input `#server-input` (`maxlength="256"`, prefilled `Selection.InputText`, `autocomplete="off"`), `#server-submit`, `#server-cancel`, `#server-reset` ("dùng máy chủ cấu hình", shown only when `!Selection.IsConfiguredServer`), and a `role="alert"` error `<p id="server-error">` mapped from `ServerChoiceResult` (`Server_Error_Invalid`, `Server_Error_Insecure`). `MainLayout.razor` renders it for `AdminState.ChoosingServer`. `LoginForm.razor` shows the current host in `<p id="login-server">` and a link-style button `#login-change-server` calling `BeginChooseServer`. 298's `ServerTrustForm.razor` gets the same `#trust-change-server` button in every state except while a confirm is in flight. New strings in both resx files with identical keys (add them to the `LocalizationParityTests` list if it keeps one): `Server_Current_Format`, `Server_Change`, `Server_Choose_Title`, `Server_Choose_Hint` (accepts a domain, `host:port` or a `wss://` address; `ws://` only on localhost), `Server_Input_Label`, `Server_Submit`, `Server_Cancel`, `Server_UseConfigured`, `Server_Error_Invalid`, `Server_Error_Insecure`. Strings never contain a key or token.
6. **Composition (`Program.cs`).** Register `IServerChoiceStore` -> `BrowserServerChoiceStore`, `ServerSelection` (page host from `NavigationManager`), pass the selection to `BrowserSessionVault`, `SocketSessionFactory` and `ServerTrust`. No `HttpClient`, no new endpoint.
7. **CSP.** Final policy string (every other directive unchanged and in the same order): `default-src 'self'; script-src 'self' 'wasm-unsafe-eval'; style-src 'self'; img-src 'self' data:; connect-src 'self' wss: ws://localhost:*; worker-src 'self'; manifest-src 'self'; frame-ancestors 'none'; object-src 'none'; base-uri 'self'; form-action 'self'`.
   - `_headers` and `README.md` (lines 50 and 53): the repository policy is the string above; `deploy-admin.yml` produces the production policy `connect-src 'self' wss:` by deleting the dev-only ` ws://localhost:*` token (keep the check that exactly one such token exists before deleting; delete the `origin` rewrite and its `sed`).
   - `deploy-admin.yml` "Validate output": require exactly `connect-src 'self' wss:` for the whole directive (compare the extracted directive text, not a substring), fail on any `ws:`, `localhost`, `*`, `http:` or `https:` token, keep the `wasm-unsafe-eval`, `frame-ancestors 'none'` and `form-action 'self'` checks, keep the `ADMIN_WEBSOCKET_URL` `wss://` check (it is only the default server). The summary line that prints connect-src stays.
   - Docs: `AGENTS.md` admin-portal bullet gets one added sentence after 298's text: the user may type any `wss://` domain; the address goes through the shared `ServerEndpointNormalizer`, the CSP allows `connect-src 'self' wss:` (production) with `ws://localhost:*` only in development, and the session vault and trusted key are keyed per server. `.agents/skills/admin-portal/SKILL.md`: the Scope bullet, the Configuration section (configured server = default and prefill; key wins only for it; line 36 sentence), Session rules (new storage keys `nx.admin.server`, `nx.admin.session:<host:port>`; legacy unscoped key is purged), the "Server trust" subsection (typed servers use the confirmation path), the Layout table (new files), and line 66 / the CSP paragraph: state the accepted trade-off in one sentence: "`connect-src` allows any `wss:` host by owner decision (2026-12-20); the compensating controls are wss-only, the `Nx.Host` origin allow-list, key confirmation with hard mismatch, and no password or message text in storage". `.agents/skills/do-not-do/SKILL.md`: add one row: Don't add any non-`wss:` remote source (`ws://` beyond loopback, `https:`, `*`, a third-party host) to the portal `connect-src`, nor an HTTP endpoint; Do: keep it `'self' wss:` (+ dev loopback) and let the user pick servers only through the shared normaliser and confirmation (`admin-portal`). `docs/deploy/admin-portal.md`: add a short Vietnamese paragraph that the portal now lets the user type another server, that every `Nx.Host` the portal may reach must list the portal origin in `NX_WS_ALLOWED_ORIGINS`, and that `ADMIN_WEBSOCKET_URL` is now only the default.
8. **Smoke script.** `smoke.mjs` (executor cannot run it; `node --check` only; say so in the PR): add a block that, on the sign-in screen, clicks `#login-change-server`, submits the same host without a path and sees `#login-server` unchanged and `nx.admin.server` in `localStorage`; submits `ws://example.com` and sees `#server-error`; and asserts that a session stored under the first host's key is not read after switching to a second typed host (keys `nx.admin.session:<host:port>`).

## Tests (all in `tests/wasm/Nx.Web.Tests` unless noted)

New helpers: `InMemoryServerChoiceStore` (settable value, `Refuse` flag, save count), `ScopedInMemoryVault : ISessionVault` (dictionary of `VaultEntry` per `selection.HostKey` read at call time, mirroring `BrowserSessionVault`), `ServerSelectionFixture.Create(ServerOptions, string pageHost = "localhost", string? stored = null)` (initialised selection, completes synchronously).

- `ServerSelectionTests`:
  - `Normalisation_MatchesSharedNormalizer` (theory, decision table, page host `localhost`): `chat.example.com` -> `wss://chat.example.com/ws/` host key `chat.example.com:443`; `chat.congty.vn/` -> `wss://chat.congty.vn/ws/`; `https://chat.example.com`; `wss://CHAT.EXAMPLE.COM:8443/custom` -> `wss://chat.example.com:8443/custom/` key `chat.example.com:8443`; `localhost` -> `ws://localhost:57300/ws/`; `127.0.0.1:7100`; `[::1]`. Each row also asserts `WebSocketUri`/`HostKey` equal the direct `ServerEndpointNormalizer.TryNormalize` result (proof of identical normalisation with the app).
  - `Rejects_*` (theory): `null`, empty, spaces, a 257-char string, `ws://chat.example.com:8080/ws/`, `http://chat.example.com`, `ftp://chat.example.com`, `chat.example.com:abc` -> `Invalid`, store unchanged.
  - `LoopbackWs_OnNonLoopbackPage_IsInsecureTransport` (page host `admin.example.com`, input `localhost`), and the same input accepted on `localhost` and `127.0.0.1` pages.
  - `Accepted_Persists_NormalisedUrlOnly`; `StoreRefuses_StillSelectsForThisLoad`; `Initialize_UsesStoredServer`; `Initialize_DropsInvalidStoredServerAndFallsBackToConfigured` (store cleared); `ResetToConfigured_ClearsStore`; `IsConfiguredServer_TrueOnlyForConfiguredHostKey` (also true for the configured URL typed with different case or a missing `/ws/`).
- `ServerOptionsTests`: add `Validate_UrlRejectedByNormalizer_IsInvalidUrl` (`ws://chat.example.com/ws/` on page host `localhost`) and `ConfiguredHostKey_*`.
- `ServerTrustTests` (extend 298's): `ConfiguredKey_AppliesOnlyToConfiguredServer` (typed other host with a configured key -> probe is called with `null`, state `ConfirmationRequired`, configured key never used); `ConfiguredKey_StillWins_AfterReturningToConfiguredServer`; `StoredKeys_AreKeyedPerHostKey` (server A confirmed, server B needs its own prompt, A's key untouched); `Reset_ClearsPendingAndEffectiveKey`. Fix every `new ServerTrust(` call with the selection fixture.
- `ChangeServerTests` (with `ScopedInMemoryVault`, `SessionFactoryFake`, `InMemoryServerKeyStore`, `FakeTimeProvider`):
  - `ChangeServer_FromSignedOut_ReResolvesTrustForNewServer` (state goes `ChoosingServer` -> `ServerTrustRequired`, factory `Created == 0` until confirm, probe called with the new `Uri`).
  - `SessionOfServerA_IsNeverReadOrSentForServerB` (vault holds an entry for A only; after switching to B the vault read returns null, `AuthenticateSession`/restore is not attempted, state `SignedOut`; switching back to A restores/reads A's entry).
  - `SwitchWhileSignedIn_Throws`; `Cancel_RestoresPreviousState`; `InvalidInput_StaysInChoosingServer`; `UseConfiguredServer_RestoresDefaultAndClearsStore`; `ConfiguredOrganizationSlug_EmptyForTypedServer`.
- `SessionScriptTests` (text checks like the existing ones): `SessionKeys_AreScopedPerServer` (`ENTRY_PREFIX`, scope regex, `read(scope)`, `write(json, persistent, scope)`), `Clear_PurgesLegacyUnscopedKey_ButKeepsDeviceLanguageAndServerKeys`, `ChosenServer_UsesLocalStorageAndValidatesUrl`.
- `CspGuardTests`: rename the test to `Headers_ConnectSrc_AllowsSelfAnyWssAndLoopbackWebSocket`; `s_allowedConnectSources` = `["'self'", "wss:", "ws://localhost:*"]`; add `Headers_ConnectSrc_IsExactlyTheDecidedString` (the full directive text equals `connect-src 'self' wss: ws://localhost:*`, and none of `http:`, `https:`, ` * `, a bare `ws:` appears) and `Headers_OtherDirectivesUnchanged` (assert the whole CSP line equals the final string of task 7).
- `LocalizationParityTests`: new `Server_*` keys exist in both resx files.
- `tests/architecture/Nx.Architecture.Tests/PortalViewModelStructureTests.cs` (structural, no size checks): `ServerAddressUsesSharedNormalizer` (`ServerEndpointNormalizer` is referenced only from `ServerSelection.cs` and `ServerOptions.cs` under `wasm/`; `ServerSelection.cs` has no `Uri.TryCreate(`); `FactoryAndVaultFollowSelection` (`SocketSessionFactory.cs` contains `selection.WebSocketUri` and not `GetWebSocketUri(`; `BrowserSessionVault.cs` contains `selection.HostKey`; `ServerTrust.cs` passes `selection.HostKey`/`Selection.HostKey` to the store); `DeployWorkflowOpensConnectSrcToWssOnly` (read `.github/workflows/deploy-admin.yml`: contains `connect-src 'self' wss:`, does not contain `sed -i "s|ws://localhost:\*|${origin}|"`); keep 298's `BrowserTofuIsConfirmedAndNeverPersistsSilently` passing unchanged.

## Constraints

- Skills: `admin-portal`, `do-not-do`, `identity-and-deployment`, `csharp-aot`, `testing`, `review-gates`. 2-line PPN Systems Apache-2.0 header, explicit types (no `var`), `this.` on instance members (follow the existing wasm file style), no `Nx`/`Core`/`Org`-prefixed or abbreviated names (write `Organization`), no `System.Security.Cryptography`.
- The plausible wrong fixes: (a) re-implementing or "simplifying" address parsing in the portal (use `ServerEndpointNormalizer`; the parity test fails otherwise); (b) leaving the vault key unscoped, which sends server A's token to server B; (c) applying the configured key to every host; (d) letting a typed server skip 298's confirmation or silently pinning it; (e) widening CSP beyond `wss:` (no `https:`, `*`, `ws:`).
- No HTTP endpoint, no `HttpClient`; no password, message text or permission list in storage; the only new stored items are the chosen server URL (`nx.admin.server`) and the per-server scope on the existing session entry. `ws://` stays loopback-only and only when the page itself is on loopback.
- No wire contract change, no migration, `WireProtocol.Version` stays 1; no changes under `contracts/`, `client/Nx.Socket`, `ui/`, `app/`. No new partial files on `WorkspaceViewModel` / `SocketWorkspaceSession`; no per-file line-count tests.
- Service worker, `index.html` and CSS are unchanged (no new CSS classes; reuse existing ones).
- Stay strictly inside `Declared paths`; any other required edit is a blocker issue.

## Definition of done

- [ ] `ServerSelection.TryChooseAsync("chat.example.com")` yields `Accepted`, `WebSocketUri == wss://chat.example.com/ws/`, `HostKey == "chat.example.com:443"`, and the store holds exactly `wss://chat.example.com/ws/`; `ws://chat.example.com:8080/ws/` yields `Invalid` with the store unchanged; `localhost` on page host `admin.example.com` yields `InsecureTransport`.
- [ ] `ServerSelectionTests.Normalisation_MatchesSharedNormalizer` passes for every row (same `WebSocketUri` and `HostKey` as `ServerEndpointNormalizer`).
- [ ] After switching A -> B the vault read for B is null and no restore is attempted; switching back to A reads A's entry (`ChangeServerTests.SessionOfServerA_IsNeverReadOrSentForServerB`). `session.js` has no unscoped `nx.admin.session` read or write except the legacy purge.
- [ ] A configured key is used only for the configured server (`ServerTrustTests.ConfiguredKey_AppliesOnlyToConfiguredServer`); stored keys are per `host:port`.
- [ ] `_headers` CSP equals the final string of task 7; `CspGuardTests` pass with the new exact string; `deploy-admin.yml` rewrites to `connect-src 'self' wss:` and fails on any other connect-src; `DeployWorkflowOpensConnectSrcToWssOnly` passes.
- [ ] `AdminState.ChoosingServer` renders `ServerChoiceForm` with `#server-input`; `LoginForm` shows `#login-server` and `#login-change-server`; `Server_*` keys have vi-VN and en-US values (`LocalizationParityTests`).
- [ ] `AGENTS.md`, admin-portal and do-not-do skills, README and deploy doc carry the new rules; `grep -n "exact configured origin" wasm/Nx.Web/README.md .github/workflows/deploy-admin.yml` prints nothing.
- [ ] All Verification commands exit `0` with `0 Warning(s), 0 Error(s)`; `node --check wasm/Nx.Web/e2e/smoke.mjs` exits `0`.

## Verification

```pwsh
# Run sequentially — never run dotnet build/test in parallel, and target .csproj directly:
dotnet build wasm/Nx.Web.ViewModels/Nx.Web.ViewModels.csproj -c Release
dotnet build wasm/Nx.Web/Nx.Web.csproj -c Release
dotnet test tests/wasm/Nx.Web.Tests/Nx.Web.Tests.csproj -c Release --verbosity minimal
dotnet test tests/client/Nx.Socket.Tests/Nx.Socket.Tests.csproj -c Release --filter "FullyQualifiedName~ServerEndpointNormalizerTests" --verbosity minimal
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
node --check wasm/Nx.Web/e2e/smoke.mjs
```

## Out of scope

- Any change to `ServerEndpointNormalizer`, `ServerProbeClient`, `Nx.Socket`, the Avalonia app or its known-host store.
- A saved list of servers, server nicknames, switching servers while signed in, a "forget all servers" screen, SHA256/base64 fingerprints.
- Service worker, `index.html`, CSS, `appsettings.json` contents, `NX_WS_ALLOWED_ORIGINS` server code, the Playwright run itself, Docker or Testcontainers.
- A CSP report endpoint or any other compensating control (owner accepted the any-`wss:` trade-off).
