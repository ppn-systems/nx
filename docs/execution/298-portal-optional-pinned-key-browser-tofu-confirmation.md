# 298 — Admin portal: optional pinned key, browser TOFU confirmation with stored key and hard mismatch

> **Type:** feat
> **Scope:** `wasm/` (Nx.Web, Nx.Web.ViewModels), `contracts/Nx.Contracts.Common` (one pure formatter), `ui/Nx.UI.Core` (delegate to it), locked docs (`AGENTS.md`, admin-portal / do-not-do / nalix-core skills)
> **Depends on:** none
> **Declared paths:**
> - `AGENTS.md`
> - `.agents/skills/admin-portal/SKILL.md`
> - `.agents/skills/do-not-do/SKILL.md`
> - `.agents/skills/nalix-core/SKILL.md`
> - `.agents/skills/identity-and-deployment/SKILL.md`
> - `contracts/Nx.Contracts.Common/ServerKeyFingerprint.cs`
> - `ui/Nx.UI.Core/Models/PinnedServerEndpoint.cs`
> - `tests/contracts/Nx.Contracts.Tests/ServerKeyFingerprintTests.cs`
> - `wasm/Nx.Web.ViewModels/Configuration/ServerOptions.cs`
> - `wasm/Nx.Web.ViewModels/Abstractions/IServerKeyStore.cs`
> - `wasm/Nx.Web.ViewModels/Abstractions/IServerKeyProbe.cs`
> - `wasm/Nx.Web.ViewModels/Session/ServerTrust.cs`
> - `wasm/Nx.Web.ViewModels/Session/ServerTrustState.cs`
> - `wasm/Nx.Web.ViewModels/Session/AdminState.cs`
> - `wasm/Nx.Web.ViewModels/Session/AdminSession.cs`
> - `wasm/Nx.Web/Program.cs`
> - `wasm/Nx.Web/Services/SocketSessionFactory.cs`
> - `wasm/Nx.Web/Services/BrowserServerKeyStore.cs`
> - `wasm/Nx.Web/Services/BrowserServerKeyProbe.cs`
> - `wasm/Nx.Web/wwwroot/js/session.js`
> - `wasm/Nx.Web/Layout/MainLayout.razor`
> - `wasm/Nx.Web/Layout/ServerTrustForm.razor`
> - `wasm/Nx.Web/Resources/Strings.resx`
> - `wasm/Nx.Web/Resources/Strings.en.resx`
> - `wasm/Nx.Web/e2e/smoke.mjs`
> - `docs/deploy/admin-portal.md`
> - `tests/wasm/Nx.Web.Tests/ServerOptionsTests.cs`
> - `tests/wasm/Nx.Web.Tests/AdminSessionTests.cs`
> - `tests/wasm/Nx.Web.Tests/PrivacyNoticeGateTests.cs`
> - `tests/wasm/Nx.Web.Tests/AdminSessionReconnectTests.cs`
> - `tests/wasm/Nx.Web.Tests/ServerTrustTests.cs`
> - `tests/wasm/Nx.Web.Tests/InMemoryServerKeyStore.cs`
> - `tests/wasm/Nx.Web.Tests/SessionScriptTests.cs`
> - `tests/wasm/Nx.Web.Tests/LocalizationParityTests.cs`
> - `tests/architecture/Nx.Architecture.Tests/PortalViewModelStructureTests.cs`

## Context

Owner decision (2026-12-20, typed by the owner): the admin portal must not require `Server:PublicKeyHex`. When it is absent the portal shows or logs a warning and then works like the Avalonia app: it shows the server key fingerprint, the user confirms trust, and the portal connects pinned. This replaces the locked sentence in `AGENTS.md` ("server X25519 key pinned in its configuration (no TOFU prompt in the browser)"). A configured key stays supported and wins. A key confirmed in the browser is kept in browser storage (it is a public key, not a password or message text) keyed by server, and a later change of that key is a hard mismatch error, never a new prompt, unless the user explicitly forgets the server. The shared probe (`ServerProbeClient`, `AllowTofu = true` + `PersistTofuKey = false`) and the app's fingerprint format are reused; no duplicate fingerprint logic.

## Findings

- Verified: the portal rejects an empty key: `ServerOptions.Validate` returns `InvalidPublicKey` when `IsValidPublicKeyHex` fails — `wasm/Nx.Web.ViewModels/Configuration/ServerOptions.cs:47-50`; the class comment says "no TOFU" (`:10`).
- Verified: `AdminSession.StartAsync` goes to `AdminState.ConfigurationError` for any status other than `Valid` and opens no socket — `wasm/Nx.Web.ViewModels/Session/AdminSession.cs:156-161`; `ConfigStatus` is computed in the constructor (`:98`, `options.Validate(_pageHost)` at the end of the ctor).
- Verified: the key reaches the socket only through `SocketSessionFactory.Create()` (`ServerPublicKeyHex = server.PublicKeyHex.Trim()`, `AllowTofuProbe = false`) — `wasm/Nx.Web/Services/SocketSessionFactory.cs:102-110`; `SessionConnector` calls `factory.Create()` for every connection (`wasm/Nx.Web.ViewModels/Session/SessionConnector.cs:16`), so the factory is the single place that must read the effective key.
- Verified: `ServerOptions` is built in `wasm/Nx.Web/Program.cs:27-33`; services are wired at `:36-49`; `ConfigError.razor` maps `InvalidPublicKey` to `Config_InvalidPublicKey` (`wasm/Nx.Web/Layout/ConfigError.razor:20`); `MainLayout.razor:11-16` switches on `AdminState`.
- Verified: the app's probe is `ServerProbeClient.ProbeAsync(url, pinnedKeyHex?, platform, build, ct)`: with a valid pinned key it uses `AllowTofuProbe = false` and returns `TrustedPinned` or `HostKeyMismatch`; without one it uses `AllowTofuProbe = true` and returns `TofuConfirmationRequired` with `ServerPublicKeyHex` — `client/Nx.Socket/Trust/ServerProbeClient.cs:39-47,78-97`. It lives in `Nx.Socket`, which `Nx.Web.ViewModels` already references (`wasm/Nx.Web.ViewModels/Nx.Web.ViewModels.csproj`).
- Verified: the app's confirmation flow (`ChooseServerViewModel`): probe -> `PendingTofuServer`; accept -> `TrustAndPinHostAsync` saves a `KnownHostRecord`; reject -> nothing saved; a known host with a changed key yields `HostKeyMismatch`, shown via `ErrorHostKeyChangedTitle` / `ErrorHostKeyChangedMessageFormat` — `ui/Nx.UI.ViewModels/Onboarding/ChooseServerViewModel.cs:164-232`, `app/Nx.Shell/Services/ServerConnectionGateway.cs:84-135,138-152`, `ui/Nx.UI.Core/Resources/Strings.resx:219-224`. The key store is keyed by `host:port` (`ui/Nx.UI.Core/Abstractions/IKnownHostStore.cs`).
- Verified: the fingerprint format the app shows is `PinnedServerEndpoint.VerificationCode` = first 24 hex characters upper-cased in six dash-separated groups of four (`A1B2-C3D4-E5F6-0718-293A-4B5C`), plus the clean host (`DisplayHost`) — `ui/Nx.UI.Core/Models/PinnedServerEndpoint.cs:464-481`, locked by `tests/app/Nx.UI.Tests/ChooseServerViewModelTests.cs:53`. `Nx.UI.Core` references only contracts (`ui/Nx.UI.Core/Nx.UI.Core.csproj:8-12`), and `wasm/` must not reference `ui/`, so the shared place for a pure formatter is `contracts/Nx.Contracts.Common` (already holds static helpers: `WireBounds.cs`, `RoomSettingsAccess.cs`).
- Verified: the only portal storage today is `nxSession.read/write/clear` for `nx.admin.session` and `nxSession.getDevice/setDeviceIfAbsent` — `wasm/Nx.Web/wwwroot/js/session.js:36-62`; `clear` removes only the entry key, so a stored server key survives sign-out. Script rules are text-checked in `tests/wasm/Nx.Web.Tests/SessionScriptTests.cs`.
- Verified: the assertion to replace is `BrowserNeverProbesTofu` (forbids `AllowTofuProbe = true` anywhere under `wasm/` and `AllowTofu = true` in the ViewModels) — `tests/architecture/Nx.Architecture.Tests/PortalViewModelStructureTests.cs:125-138,174-175`. The smoke script asserts that an empty key shows the configuration error page and opens no socket — `wasm/Nx.Web/e2e/smoke.mjs:466-478`; it configures the key at `:441`. Existing tests that build `ServerOptions` with an empty key expecting `InvalidPublicKey` / `ConfigurationError`: `tests/wasm/Nx.Web.Tests/ServerOptionsTests.cs:14-19`, `tests/wasm/Nx.Web.Tests/AdminSessionTests.cs:305-320`.
- Verified: the locked wording to change: `AGENTS.md:22`; `.agents/skills/admin-portal/SKILL.md` ("No TOFU in the browser. `AllowTofuProbe` is always `false`..." in Scope; the Configuration section "Empty or malformed key: the configuration error page"; the session-rules line "The only persisted data is the vault entry ... plus `nx.admin.device`"); `.agents/skills/nalix-core/SKILL.md:119` ("never typed or pasted" — the configured key is deployer-typed config, so it needs a portal note); `.agents/skills/do-not-do/SKILL.md:24` (silent pin row; extend, do not weaken); `.agents/skills/identity-and-deployment/SKILL.md:20-23` (trust-chain diagram). `review-gates` has no browser-TOFU prohibition (its only portal mention is line 36 about AOT), so it is not declared.
- Suspected: none. In-flight prompts (`inflight.txt`) touch no declared path.

## Tasks

1. **Shared formatter.** Add `contracts/Nx.Contracts.Common/ServerKeyFingerprint.cs` (`public static class ServerKeyFingerprint`, `public static string Format(string? publicKeyHex)`): move the logic of `PinnedServerEndpoint.VerificationCode` unchanged (blank -> empty; trim, upper-case; fewer than 24 chars -> the upper-cased text; else six groups of four joined by `-`). Make `PinnedServerEndpoint.VerificationCode` return `ServerKeyFingerprint.Format(this.ServerPublicKeyHex)` (delete the inline body and unused usings). Add `tests/contracts/Nx.Contracts.Tests/ServerKeyFingerprintTests.cs`: `Format_FullKey_ReturnsSixGroups` (use the key from `ChooseServerViewModelTests` -> `A1B2-C3D4-E5F6-0718-293A-4B5C`), `Format_BlankOrShort_ReturnsEmptyOrUpper`. The existing `ChooseServerViewModelTests` line 53 must keep passing unchanged.
2. **Configuration.** In `ServerOptions`: an empty or whitespace `PublicKeyHex` is now valid. Add `public bool HasConfiguredKey` (true when the trimmed value is 64 hex characters). A non-empty but malformed key still returns `InvalidPublicKey` (a typo must not silently fall back to TOFU). Update the class comment and the `PublicKeyHex` summary (optional; takes precedence when present). Update `ServerOptionsTests`: the empty-key test now expects `Valid`, add `Validate_MalformedKey_StillInvalid` (existing `zzzz` case) and `HasConfiguredKey_*`.
3. **Ports.** `Abstractions/IServerKeyStore.cs`: `ValueTask<string?> GetAsync(string serverKey)`, `ValueTask<bool> SaveAsync(string serverKey, string publicKeyHex)`, `ValueTask ForgetAsync(string serverKey)`; `serverKey` is the lower-cased `host:port` of the WebSocket URL. `Abstractions/IServerKeyProbe.cs`: `Task<ServerKeyProbeResult> ProbeAsync(Uri webSocketUri, string? pinnedPublicKeyHex, CancellationToken ct)` returning the existing `Nx.Contracts.Common.ServerProbeStatus` plus `ServerPublicKeyHex` and `HostKey` (declare `ServerKeyProbeResult` as a record in the same file). Keep both files free of Blazor and JS types.
4. **`Session/ServerTrust.cs` + `ServerTrustState.cs`** (no `Nx` prefix, no partial classes). `ServerTrustState` enum: `Pinned` (key known, connect), `ConfirmationRequired`, `Declined`, `Mismatch`, `Unreachable`. `ServerTrust(ServerOptions, IServerKeyStore, IServerKeyProbe, TimeProvider)` exposes `State`, `EffectiveKeyHex` (empty until `Pinned`), `PendingKeyHex`, `Fingerprint` (`ServerKeyFingerprint.Format(PendingKeyHex)`), `DisplayHost`, `UsesConfiguredKey`, `WarnsAboutMissingKey` and the methods:
   - `ResolveAsync(ct)`: if `options.HasConfiguredKey` -> `Pinned` with the configured key, no store read, no probe (configuration takes precedence; `UsesConfiguredKey = true`). Else `WarnsAboutMissingKey = true`; read the store: stored key -> probe with that key: `TrustedPinned` -> `Pinned` (stored key), `HostKeyMismatch` -> `Mismatch` (never prompts, never overwrites the stored key), `NetworkError` and any other non-definitive status -> `Pinned` with the stored key (the normal connect path then reports the offline state; never clear the stored key on a network failure), `ProtocolVersionMismatch` -> `Pinned` (the connect path already raises `UpdateRequired`). No stored key -> probe with `null`: `TofuConfirmationRequired` -> `ConfirmationRequired` with `PendingKeyHex`; `NetworkError`/other -> `Unreachable`.
   - `ConfirmAsync(ct)`: only from `ConfirmationRequired`; `SaveAsync(serverKey, PendingKeyHex)`; on success -> `Pinned` with that key; if storage refuses, still `Pinned` for this page load and set `NotRemembered = true` (the banner text is a resource string). It never re-probes with `AllowTofu`; the next connect uses the pinned key only.
   - `Decline()`: -> `Declined`, clears `PendingKeyHex`; no connect, nothing stored.
   - `ForgetAsync(ct)`: only from `Mismatch` or `Pinned` with a stored key (not when `UsesConfiguredKey`): `ForgetAsync` on the store then `ResolveAsync` again (so the next state is a fresh `ConfirmationRequired`). This is the only path from `Mismatch` to a prompt.
   - Log nothing secret; the warning is exposed as state for the UI and written once with `ILogger` in `Program.cs` (task 6).
5. **`AdminSession` wiring.** Add `AdminState.ServerTrustRequired = 6` (covers `ConfirmationRequired`, `Declined`, `Mismatch`, `Unreachable`; the UI reads `ServerTrust.State`). Inject `ServerTrust` into the `AdminSession` constructor (new last parameter; update the test constructors). In `StartAsync`, after the existing `Unavailable` / `ConfigurationError` checks and before `SubscribeChanges` and any vault read or socket: `await trust.ResolveAsync(ct)`; if `State != Pinned` set `AdminState.ServerTrustRequired`, raise `Changed` and return (no vault read, no connection). Add public `ConfirmServerKeyAsync`, `DeclineServerKey`, `ForgetServerAsync`, `RetryServerProbeAsync`: after a transition to `Pinned` they continue with the existing start path (extract the code after the gate into a private `ContinueStartAsync`; do not duplicate it). Expose `ServerTrust Trust`. Do not change the restore, rotation, lock or reconnect rules.
6. **Factory and composition.** `SocketSessionFactory` reads the key from `ServerTrust.EffectiveKeyHex` (not `server.PublicKeyHex`); it keeps `AllowTofuProbe = false` and throws `InvalidOperationException` if the key is empty (the gate guarantees it never is). `BrowserServerKeyProbe` (in `Nx.Web/Services`) calls `ServerProbeClient.ProbeAsync(uri.ToString(), pinnedKeyHex, ClientPlatform.Web, build.Id, ct)` and maps the outcome to `ServerKeyProbeResult`; this is the only place in `wasm/` allowed to reach the TOFU probe, and it must not contain the literal `AllowTofuProbe = true` (the probe client owns that). `BrowserServerKeyStore` uses `IJSRuntime` -> `nxSession.getServerKey/setServerKey/removeServerKey`, storing JSON-free text (the 64-hex key only). In `Program.cs` register the store, probe and `ServerTrust`, pass `ServerTrust` into `AdminSession`, and log one `LogWarning` (via `ILoggerFactory`/`ILogger<Program>`, text from a constant, no key material) when `HasConfiguredKey` is false.
7. **`session.js`.** Add `getServerKey(serverKey)`, `setServerKey(serverKey, hex)` (returns the read-back boolean through the existing `set` helper; only accepts `/^[0-9a-fA-F]{64}$/`), `removeServerKey(serverKey)`. Storage key `nx.admin.server-key:` + lower-cased `serverKey`, `localStorage` only. `clear()` must keep not touching it. Extend `SessionScriptTests`: `ServerKey_UsesLocalStorageOnlyAndValidatesHex`, `Clear_DoesNotRemoveServerKey`.
8. **UI.** New `Layout/ServerTrustForm.razor` (same `main.auth` / `section.card` markup as `ConfigError.razor`, existing CSS classes only; no CSS file change) rendered by `MainLayout.razor` for `AdminState.ServerTrustRequired`. Show: the localized warning "no pinned key in configuration" (`Trust_NoPinnedKeyWarning`); host (`DisplayHost`); the fingerprint from `ServerTrust.Fingerprint` in a monospace `<code id="trust-fingerprint">`; buttons `#trust-confirm` ("Tin cậy & Tiếp tục", same wording as the app's `TofuTrustAndPinButton`) and `#trust-decline`. `Declined`: neutral text plus a retry button (`#trust-retry`). `Unreachable`: network error text plus retry. `Mismatch`: an alert (`role="alert"`) with the wording of the app's `ErrorHostKeyChangedTitle/MessageFormat`, no confirm button, and only a `#trust-forget` button behind a confirm step ("Quên máy chủ này") that calls `ForgetServerAsync`. All strings come from `Strings.resx` and `Strings.en.resx` under `Trust_*` keys (parity is enforced by `LocalizationParityTests`; add the new keys to whatever list that test needs). Strings must never contain the key. Change the `Config_InvalidPublicKey` text to say the key is optional but, when set, must be exactly 64 hex characters. While `Trust.NotRemembered` is true, `MainLayout.razor` shows a `div.banner` with id `server-key-not-saved-banner` (same pattern as `#session-not-saved-banner`).
9. **Tests (all in `tests/wasm/Nx.Web.Tests`, using NSubstitute for `IServerKeyProbe`, a new `InMemoryServerKeyStore`, `FakeTimeProvider`, `SessionFactoryFake`).** New `ServerTrustTests`:
   - `ConfiguredKey_Pinned_NoPromptNoProbeNoStoreRead`
   - `MissingKey_WarnsAndRequiresConfirmation` (state `ConfirmationRequired`, `WarnsAboutMissingKey`, fingerprint equals `ServerKeyFingerprint.Format(key)`, probe called once with `pinnedPublicKeyHex == null`, zero sockets from the factory)
   - `Confirm_StoresKeyAndConnectsPinned` (store holds the key, `AdminSession` state moves past `ServerTrustRequired`, `SessionFactoryFake.Created == 1` only after confirm, factory key == confirmed key)
   - `Decline_NeverConnectsAndStoresNothing`
   - `StoredKey_ReusedWithoutPrompt` (probe called with the stored key, state `Pinned`)
   - `StoredKey_ChangedOnServer_IsMismatchNotPrompt` (probe returns `HostKeyMismatch`: state `Mismatch`, store unchanged, `Created == 0`, no `ConfirmationRequired` ever reported)
   - `StoredKey_NetworkError_KeepsStoredKeyAndPins`
   - `Forget_FromMismatch_ThenPromptsAgain`
   - `Forget_NotAllowedWhenKeyIsConfigured`
   - `ConfigureKeyWins_OverStoredKey` (store has a different key; configured key used; store untouched)
   - `SignOut_DoesNotClearStoredServerKey` (vault `ClearAsync` leaves the store intact)
   - `StorageRefused_PinsForThisLoadAndFlagsNotRemembered`
   Update `AdminSessionTests.InvalidConfiguration_NeverConnects` to use a malformed key (still `ConfigurationError`) and add `MissingKey_StartsInServerTrustRequired_AndOpensNoSocket`. Fix every other `new AdminSession(` call (`PrivacyNoticeGateTests`, `AdminSessionReconnectTests`, `AdminSessionTests`) to pass a configured-key `ServerTrust`; they must keep passing unchanged otherwise.
10. **Architecture test.** In `PortalViewModelStructureTests` replace `BrowserNeverProbesTofu` with `BrowserTofuIsConfirmedAndNeverPersistsSilently`: (a) no file under `wasm/` contains `AllowTofuProbe = true`; (b) `AllowTofu = true` appears nowhere under `wasm/`; (c) `ServerProbeClient` is referenced only from `wasm/Nx.Web/Services/BrowserServerKeyProbe.cs`; (d) `IServerKeyStore.SaveAsync(` is called only from `ServerTrust.cs`, and inside it only in `ConfirmAsync` (assert the text of `ServerTrust.cs` has exactly one `SaveAsync(` call); (e) `SocketSessionFactory.cs` contains `AllowTofuProbe = false`; (f) `session.js` has no `nx.admin.server-key` write outside `setServerKey`. Do not add file-size checks.
11. **Smoke script (`wasm/Nx.Web/e2e/smoke.mjs`).** Replace the "empty key shows configuration error / no WebSocket" block (`:466-478`) with: a malformed key (`'zz'`) still shows the configuration error and opens no WebSocket; and an empty key shows `#trust-fingerprint` (non-empty) and no sign-in form, `#trust-confirm` leads to the sign-in form, the key is in `localStorage` under `nx.admin.server-key:<host:port>`, a reload goes straight to sign-in without a prompt, and then rewriting `localStorage` with a different 64-hex key and reloading shows `[role=alert]` with no `#trust-confirm`. The executor cannot run the script (no Docker/Playwright host); keep it syntactically valid (`node --check wasm/Nx.Web/e2e/smoke.mjs`) and say in the PR that it was not run.
12. **Docs and locked rules (exact edits).**
    - `AGENTS.md:22` Admin portal bullet: replace "with the server X25519 key pinned in its configuration (no TOFU prompt in the browser)" by: "with the server X25519 key either pinned in its configuration (`Server:PublicKeyHex`, optional, takes precedence) or, when that is absent, confirmed by the user through the same TOFU flow as the Avalonia app (warning, probe with `AllowTofu = true` + `PersistTofuKey = false` through `ServerProbeClient`, the same fingerprint format, user confirmation, then pinned `AllowTofu = false`); a confirmed key is kept in browser storage keyed by server and a later change is a hard mismatch error, never a new prompt unless the user explicitly forgets the server". Keep the rest of the bullet (no chat screens, no HTTP endpoint, no password or message text in browser storage).
    - `.agents/skills/admin-portal/SKILL.md`: Scope bullet "No TOFU in the browser..." -> the rule above; Configuration: `Server:PublicKeyHex` optional (empty = warning + TOFU confirmation; non-empty malformed = configuration error page, no WebSocket); Session rules: persisted data now also `nx.admin.server-key:<host:port>` (public key hex only, `localStorage`, survives sign-out); add a "Server trust" subsection describing `ServerTrust` states, the mismatch rule, the Forget action and the `BrowserServerKeyProbe` as the only probe call site; Layout table gains the new files; the Proof section mentions the new smoke block.
    - `.agents/skills/nalix-core/SKILL.md:119`: add that the admin portal may read `ServerPublicKeyHex` from its deployer-written configuration, and otherwise follows the TOFU flow; a user never types or pastes a key at runtime.
    - `.agents/skills/do-not-do/SKILL.md:24`: add "(browser portal included: warning, fingerprint, explicit confirm, stored key, hard mismatch)" to the "Do" column; do not weaken the row.
    - `.agents/skills/identity-and-deployment/SKILL.md:20-24`: add one line that the browser admin portal follows the same chain, with an optional configured key taking precedence.
    - `docs/deploy/admin-portal.md` section "Khóa công khai của máy chủ" (line 18): state that `ADMIN_SERVER_PUBLIC_KEY` is now optional (recommended for production; when empty, the first visit on each browser shows the fingerprint to confirm, and a changed key later blocks until the user forgets the server).

## Constraints

- Skills: `admin-portal`, `nalix-core`, `identity-and-deployment`, `do-not-do`, `csharp-aot`, `testing`, `review-gates`. 2-line PPN Systems Apache-2.0 header, explicit types (no `var`), `this.` on instance members (wasm ViewModels follow the existing file style), no `Nx`/`Core`-prefixed new type names, no `System.Security.Cryptography`.
- The plausible wrong fix: silently pinning on first sight, or letting a mismatch fall through to a new prompt. Both defeat the point of TOFU. The key is pinned only after `ConfirmAsync`, a stored key is never overwritten except through `ForgetAsync` -> a fresh confirmation, and a network failure never clears the stored key. Never accept a key typed or pasted at runtime.
- Do not duplicate the fingerprint format (task 1 is the single implementation) or the probe logic (use `ServerProbeClient`; no new `SocketSession` handshake code in `wasm/`).
- Browser storage rules unchanged: no password, no message text, no permission list. The only new item is the 64-hex public key. `FacebookPageConnectFlow` and `FacebookPageDialog` still never touch storage.
- CSP, `_headers`, the service worker and `index.html` are unchanged (wss and `connect-src wss: ws://localhost:*` already cover the probe); add no HTTP endpoint and no `HttpClient`; `ws://` stays loopback-only.
- No wire contract changes, no migration, `WireProtocol.Version` stays 1; the only contracts edit is the pure static formatter (no packet, no manifest change).
- No new partial files on `WorkspaceViewModel` / `SocketWorkspaceSession`; no per-file line-count tests.
- Stay strictly inside `Declared paths`; any other required edit is a blocker issue.

## Definition of done

- [ ] `ServerKeyFingerprint.Format` returns `A1B2-C3D4-E5F6-0718-293A-4B5C` for the sample key and `PinnedServerEndpoint.VerificationCode` delegates to it; `ChooseServerViewModelTests` still passes.
- [ ] `ServerOptions.Validate` returns `Valid` for an empty key on a `wss://` URL, `InvalidPublicKey` for a malformed non-empty key.
- [ ] `ServerTrustTests` (all methods listed in task 9) pass, in particular: configured key -> zero probe calls; missing key -> `ConfirmationRequired` and `SessionFactoryFake.Created == 0`; confirm -> store holds the key and exactly one socket is created with that key; decline -> no socket, empty store; stored key -> probe called with it and no prompt; `HostKeyMismatch` -> `Mismatch`, store unchanged, no prompt.
- [ ] `AdminSessionTests.MissingKey_StartsInServerTrustRequired_AndOpensNoSocket` and the updated `InvalidConfiguration_NeverConnects` (malformed key) pass; all other `Nx.Web.Tests` pass.
- [ ] The architecture test `BrowserTofuIsConfirmedAndNeverPersistsSilently` passes and `BrowserNeverProbesTofu` no longer exists.
- [ ] `session.js` defines `getServerKey`, `setServerKey`, `removeServerKey`; `clear` does not touch `nx.admin.server-key`; `SessionScriptTests` cover both.
- [ ] `Strings.resx` and `Strings.en.resx` have identical `Trust_*` keys (`LocalizationParityTests` passes).
- [ ] `AGENTS.md` admin-portal bullet and the five skills / deploy doc edits of task 12 contain the new rule; `grep -n "no TOFU prompt in the browser" AGENTS.md` and `grep -n "No TOFU in the browser" .agents/skills/admin-portal/SKILL.md` print nothing.
- [ ] All Verification commands exit `0` with `0 Warning(s), 0 Error(s)`; `node --check wasm/Nx.Web/e2e/smoke.mjs` exits `0`.

## Verification

```pwsh
# Run sequentially — never run dotnet build/test in parallel, and target .csproj directly:
dotnet build contracts/Nx.Contracts.Common/Nx.Contracts.Common.csproj -c Release
dotnet build ui/Nx.UI.Core/Nx.UI.Core.csproj -c Release
dotnet build wasm/Nx.Web.ViewModels/Nx.Web.ViewModels.csproj -c Release
dotnet build wasm/Nx.Web/Nx.Web.csproj -c Release
dotnet test tests/contracts/Nx.Contracts.Tests/Nx.Contracts.Tests.csproj -c Release --verbosity minimal
dotnet test tests/wasm/Nx.Web.Tests/Nx.Web.Tests.csproj -c Release --verbosity minimal
dotnet test tests/app/Nx.UI.Tests/Nx.UI.Tests.csproj -c Release --filter "FullyQualifiedName~ChooseServerViewModelTests" --verbosity minimal
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
node --check wasm/Nx.Web/e2e/smoke.mjs
```

## Out of scope

- Any change to the Avalonia app's TOFU flow, `IKnownHostStore`, or `ServerProbeClient` behaviour (only the formatter delegation in `PinnedServerEndpoint`).
- Typing or pasting a key at runtime, SHA256/base64 fingerprints, multi-server management, a settings screen to list or remove trusted servers beyond the mismatch "forget" action.
- CSP, service-worker, `_headers`, `index.html`, CSS, deploy workflows and `appsettings.json` contents (the file already ships an empty key); the CI variable plumbing for `ADMIN_SERVER_PUBLIC_KEY`.
- Running the Playwright smoke script, Docker or Testcontainers; any server-side change (origin allow-list, `NX_WS_ALLOWED_ORIGINS`).
