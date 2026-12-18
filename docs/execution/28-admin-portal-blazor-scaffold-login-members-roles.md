# 28 — Admin portal (Blazor WebAssembly): scaffold, sign-in, members, roles

> **Type:** feat
> **Scope:** `wasm/admin` new browser admin portal (shared: `Directory.Packages.props`, CI, `ClientPlatform`)
> **Depends on:** 25
> **Declared paths:**
> - `wasm/**`
> - `tests/wasm/Nx.Web.Tests/**`
> - `tests/Nx.Tests.slnx`
> - `client/Nx.Socket/Abstractions/IIdentitySocketClient.cs`
> - `client/Nx.Socket/Session/SocketSession.Identity.cs`
> - `tests/client/Nx.Socket.Tests/**`
> - `contracts/Nx.Contracts.Common/ClientPlatform.cs`
> - `tests/contracts/Nx.Contracts.Tests/**`
> - `Directory.Packages.props`
> - `.github/workflows/ci.yml`
> - `.gitignore`
> - `.agents/skills/admin-portal/**`
> - `AGENTS.md`
> - `docs/execution/28-admin-portal-blazor-scaffold-login-members-roles.md`
> - `tests/architecture/Nx.Architecture.Tests/**` (coordinator amendment, issue #50)
> - `contracts/Nx.Contracts.Identity/S2C/AuthenticateSessionReply.cs` (coordinator amendment, issue #49)
> - `server/Nx.Application/Identity/**` (issue #49: `AuthenticateSessionOutcome` and `IdentitySessionService` only)
> - `server/Nx.Handlers/Identity/**` (issue #49: the `AuthenticateSession` handler only)
> - `client/Nx.Socket/Identity/**` (issue #49: `SessionAuthOutcome` only)
> - `tests/server/Nx.Application.Tests/**`, `tests/server/Nx.Host.Tests/**` (issue #49: tests of the two new fields only)

## Context

The owner approved a browser admin portal under `wasm/`, built with Blazor WebAssembly, for organization administration only (never chat or inbox). `AGENTS.md` (after prompt 25) allows it: a static site that talks to `Nx.Host` only through `client/Nx.Socket` over `wss://`, with the server key pinned in configuration. This first slice creates the projects, proves that Nalix.SDK works in the browser, and ships sign-in plus the two screens whose server commands already exist: members (list, provision, set roles) and roles (list, create/edit, delete). Sessions, disable/edit/reset and the audit log come in prompt 29; deployment in prompt 30.

## Findings

- Verified: `Nx.Socket` references only `Nalix.SDK`, logging abstractions and contracts; transport is `new WebSocketSession(transportOptions, wsOptions)` — `client/Nx.Socket/Session/SocketSession.cs:~90` (path after prompt 25).
- Verified: `SocketSessionOptions` has `WebSocketUri`, `ServerPublicKeyHex`, `AllowTofuProbe`, `Platform`, `Build` — `client/Nx.Socket/Session/SocketSessionOptions.cs`.
- Verified: `IIdentitySocketClient` already has `SignInWithPasswordAsync`, `AuthenticateSessionAsync`, `RevokeDeviceSessionAsync`, `ProvisionMemberAsync`, `ChangeOwnPasswordAsync`, `ListOrganizationRolesAsync`, `ListOrganizationMembersAsync`, `UpsertCustomRoleAsync`, `SetMemberRolesAsync`, `GetMemberProfileAsync`. It has no `DeleteCustomRoleAsync` — `client/Nx.Socket/Abstractions/IIdentitySocketClient.cs`.
- Verified: `SignInWithPasswordReply` carries `SessionToken`, `RoleSlugs`, `EffectivePermissions`, `MustChangePassword` — `tests/contracts/Nx.Contracts.Tests/wire-manifest.v1.txt:6`. `AuthenticateSessionReply` carries `RotatedSessionToken` (the token rotates on every resume) — manifest line 2.
- Verified: `ClientPlatform : byte { Unknown, Windows, MacOs, Android, Ios }` has no web value — `contracts/Nx.Contracts.Common/ClientPlatform.cs`.
- Verified: `Directory.Build.props` sets `TreatWarningsAsErrors=true` and `IsAotCompatible=true` for every project — `Directory.Build.props:8,15`.
- Verified: permission node strings live in `server/Nx.Domain/Identity/Permissions.cs`, which a client cannot reference. `ListOrganizationRolesReply.Roles` carries each role's permission strings.
- Suspected: Nalix.SDK 14.4.3 `WebSocketSession` connects, handshakes and resumes inside browser WebAssembly. The same SDK family is known to run in a Blazor WASM app, but it has not been run from this repository. Task 9 proves or refutes it.
- Suspected: trimming on publish removes Nalix source-generated formatters unless the contracts, `Nx.Socket` and `Nalix.*` assemblies are rooted. Task 2 covers it; Task 9 detects it.

## Tasks

1. **Projects** (no `Nx` prefix on type names; root namespaces `Nx.Web` and `Nx.Web.ViewModels`):
   - `wasm/Nx.Web.ViewModels/Nx.Web.ViewModels.csproj` — `Microsoft.NET.Sdk`, `net10.0`. References `client/Nx.Socket`. No Blazor or JS reference. Holds session logic and screen state so it is unit-testable.
   - `wasm/Nx.Web/Nx.Web.csproj` — `Microsoft.NET.Sdk.BlazorWebAssembly`, `net10.0`. References `Nx.Web.ViewModels`. Holds `Program.cs`, `App.razor`, layout, pages, `wwwroot/`.
   - `tests/wasm/Nx.Web.Tests/Nx.Web.Tests.csproj` — xUnit, references `Nx.Web.ViewModels`. Add it to `tests/Nx.Tests.slnx`.
   - `wasm/Nx.Web.slnx` listing both projects, `client/Nx.Socket` and the contracts.
   - Add package versions to `Directory.Packages.props`: `Microsoft.AspNetCore.Components.WebAssembly`, `Microsoft.AspNetCore.Components.WebAssembly.DevServer` (the newest `10.0.x` on nuget.org; DevServer with `PrivateAssets="all"`), and `Microsoft.Extensions.Localization` if not present.
2. **Build settings** in `Nx.Web.csproj` (or `wasm/Directory.Build.props` importing the root one): `PublishTrimmed=true`, `TrimMode=partial`, a `TrimmerRootAssembly` for `Nx.Web`, `Nx.Web.ViewModels`, `Nx.Socket`, each `Nx.Contracts.*`, and the `Nalix.*` assemblies; `InvariantGlobalization=false` (Vietnamese sorting); no `RunAOTCompilation`; `PublishAot` must not be set. Keep warnings as errors. If a trimming or analyzer warning comes from Blazor-generated code, suppress that exact warning id in this project only and say why in a comment.
3. **`ClientPlatform.Web = 5`** in contracts; update the contracts tests if they enumerate the enum. The portal sends `Platform = ClientPlatform.Web`.
4. **Configuration** `wasm/Nx.Web/wwwroot/appsettings.json`: `{ "Server": { "WebSocketUrl": "ws://localhost:5080/ws/", "PublicKeyHex": "", "OrganizationSlug": "" } }` (use the real default port from `server/Nx.Host`). Bind to `ServerOptions` in Core. Rules:
   - `PublicKeyHex` must be 64 hex characters. When it is empty or malformed, the app shows a configuration error page and never connects. `AllowTofuProbe` is always `false` in the portal.
   - `ws://` is accepted only when the page itself is served from `localhost` or `127.0.0.1`; otherwise only `wss://`.
   - When `OrganizationSlug` is empty the sign-in form asks for it.
5. **Session (persistent, restored on the next visit)** — `Nx.Web.ViewModels/Session/AdminSession.cs`, `ISessionVault` and `ICrossTabLock` (implemented in `Nx.Web` through `IJSRuntime` calling `wwwroot/js/session.js`):
   - Sign in with `SignInWithPasswordAsync(slug, email, password, deviceId, "Web admin")`. `deviceId` is a `Guid.CreateVersion7()` created once per browser profile and kept in `localStorage` (`nx.admin.device`), so every tab of the browser shares one device session.
   - The sign-in form has "Ghi nhớ đăng nhập trên trình duyệt này" (default on). On: the vault entry lives in `localStorage` and the next visit restores it. Off: it lives in `sessionStorage` and ends with the tab. Vault entry key `nx.admin.session`, JSON `{ "token", "organizationSlug", "memberId", "displayName" }`. Never store the password, the permission list or anything else.
   - **Restore:** on start, when a vault entry exists, connect and call `AuthenticateSessionAsync(token, deviceId)`. The reply rotates the token, so the whole read-vault → authenticate → write-vault sequence runs inside one cross-tab lock: `navigator.locks.request("nx-admin-session")` held until the rotated token is written. Inside the lock always re-read the vault first; never use a token a tab remembered from before the lock. When the Web Locks API is missing, run the same sequence unlocked.
   - **Three outcomes of a restore attempt**, modelled as an enum and tested:
     - reply `Ok` → store the rotated token, continue;
     - the server answered and rejected the token → clear the vault, go to `/login`;
     - not sent, or sent with no reply (timeout, disconnect) → keep the vault untouched, stay on the splash/"Mất kết nối" state and retry with backoff. Never clear the vault on a network failure. A retry with the same token is safe because the server accepts the previous token during its rotation grace window (`IdentitySessionService.cs:213-214`).
   - **Other tabs:** listen to the `storage` event for `nx.admin.session`. Entry removed → this tab signs out to `/login` without calling the server. Entry changed → remember nothing; the next reconnect reads the vault under the lock.
   - After a restore the portal has no permission list (the `AuthenticateSessionReply` does not carry one). Load the member's effective permissions the way the merged client code can (`GetMemberProfileAsync` plus `ListOrganizationRolesAsync`, or the reply fields if present); if that is impossible within `Declared paths`, open a `blocked` issue instead of persisting permissions in the vault.
   - Access gate: if the effective permissions contain none of `organization.member.read`, `organization.member.create`, `organization.role.read`, `organization.role.manage`, `compliance.audit.read` (or `*`), revoke the session, clear the vault and show "Tài khoản này không có quyền quản trị".
   - If `MustChangePassword` is true, show only the change-password form (`ChangeOwnPasswordAsync`) until it succeeds.
   - On a `SessionRevoked` push or sign-out, clear the vault (both storages) and go to `/login`. Sign-out revokes the device session, which signs out every tab.
   - Reconnect with backoff (1 s, 2 s, 5 s, then every 10 s) and show a "Mất kết nối" banner while offline. Each reconnect runs the locked restore sequence.
6. **Socket client:** add `Task<OpStatus> DeleteCustomRoleAsync(string slug, CancellationToken ct = default)` to `IIdentitySocketClient` and `SocketSession.Identity.cs`, following `SetMemberRolesAsync`. Test: `SocketSessionIdentityTests.DeleteCustomRoleAsync_SendsSlugAndReturnsStatus` (use the existing test style in `tests/client/Nx.Socket.Tests`).
7. **Screens** (state classes in `Nx.Web.ViewModels/Screens/`, Razor in `Nx.Web/Pages/`; every command button is hidden when the signed-in permissions lack the node the server requires):
   - `/login` — organization slug (when not configured), email, password. Map `IdentityAuthFailure` values to distinct localized messages; never echo the password.
   - `/members` — table (name, email) from `ListOrganizationMembersAsync`, client-side filter that ignores Vietnamese accents and case, "Thêm thành viên" dialog calling `ProvisionMemberAsync` (name, email, initial password, must-change flag default on, role checkboxes), and "Vai trò" dialog calling `SetMemberRolesAsync`.
   - `/roles` — list from `ListOrganizationRolesAsync` (system roles read-only), create/edit a custom role (slug, display name, priority, permission checkboxes, inherited roles) with `UpsertCustomRoleAsync`, delete with `DeleteCustomRoleAsync` after a confirm dialog. The permission checklist is the sorted union of all permission strings in the returned roles, grouped by the text before the first dot.
   - Layout: left navigation (Thành viên, Vai trò), signed-in name, sign-out. Plain HTML and one `wwwroot/css/app.css`; no CSS framework, no web fonts or scripts from other origins.
8. **Localization:** `wasm/Nx.Web/Resources/Strings.resx` (vi-VN, default) and `Strings.en.resx`, used through `IStringLocalizer`. Every visible string comes from the resources. Language follows the browser, with a switch stored in `localStorage` (`nx.admin.lang`).
9. **Browser proof** — `wasm/Nx.Web/e2e/smoke.mjs` (Playwright, Node; not run in CI):
   - Start PostgreSQL and `Nx.Host` locally the way `tests/server/Nx.Host.Tests` does for its PostgreSQL tests, bootstrap one organization and owner, publish the portal, write the host's WebSocket URL and public key into the published `appsettings.json`, serve the publish folder statically.
   - The script opens `/login`, signs in as the owner, waits for `/members` to show the owner's name, opens `/roles`, creates a custom role, reloads the page and checks it is still signed in and the role is listed.
   - Then, in the same browser context: (a) close the page, open a new one at `/` and check it lands on `/members` without the sign-in form (restore); (b) check `localStorage` has `nx.admin.session` and `nx.admin.device`, holds no password, and no cookie is set; (c) wait for the service worker to be active and its warm to finish, reload, and check every `_framework/` response has `fromServiceWorker() === true`; (d) set the context offline, reload, and check the shell renders with the "Mất kết nối" banner; (e) back online, open a second tab, sign out in the first and check the second shows `/login` within 5 s; (f) with a non-`dev` build id, rewrite the served `version.json` to another id and check the page reloads exactly once; (g) throttle the network on a fresh context and check the splash text shows a percentage that increases before the app appears.
   - Run it and paste its output into the PR body. If the browser cannot complete the Nalix handshake or a formatter is missing after trimming, fix it inside `Declared paths`; if that is impossible, open the `blocked` issue with the browser console output. Do not claim the portal works without this run.
10. **Security headers:** `wasm/Nx.Web/wwwroot/_headers` (Cloudflare Pages format) with `Content-Security-Policy: default-src 'self'; script-src 'self' 'wasm-unsafe-eval'; style-src 'self'; img-src 'self' data:; connect-src 'self' wss: ws://localhost:*; frame-ancestors 'none'; object-src 'none'; base-uri 'self'`, `X-Content-Type-Options: nosniff`, `Referrer-Policy: no-referrer`. Cache rules in the same file: `Cache-Control: no-cache` for `/`, `/index.html`, `/service-worker.js`, `/service-worker-assets.js`, `/version.json` and `/appsettings.json`; `Cache-Control: public, max-age=31536000, immutable` for `/_framework/*` only if every file name the publish output puts there carries a content fingerprint (list the publish folder to check; any stable-named file there gets `no-cache` instead, because an immutable copy of a stable name can never be replaced). Add `worker-src 'self'` and `manifest-src 'self'` to the CSP. And `wwwroot/_redirects` with the single-page fallback `/* /index.html 200`. `index.html` has no inline script or style.
10a. **First-load progress** — the splash lives in `index.html` inside `#app`, styled by `wwwroot/css/boot.css`, driven by `wwwroot/js/boot.js` (no inline script or style):
   - Logo, a progress bar and the line "Đang tải… 42%" (English "Loading… 42%" when `navigator.language` does not start with `vi`). The bar width and the number come from the CSS custom properties Blazor writes on `<html>` while it downloads the runtime: `--blazor-load-percentage` and `--blazor-load-percentage-text`.
   - Reveal the splash only after 300 ms, so a boot served from cache never flashes it.
   - At 100 % switch to an indeterminate bar with "Đang khởi động…". The Blazor app renders the same markup (one shared component) while it restores the session, so the user sees one continuous screen and never a flash of the sign-in form before a successful restore.
   - Respect `prefers-reduced-motion` (no animation, static bar).
   - If the Blazor start promise rejects, replace the splash with "Không tải được ứng dụng" and a "Tải lại" button.
10b. **Service worker: no re-download when nothing changed** — use the Blazor SDK's service-worker support (`<ServiceWorkerAssetsManifest>service-worker-assets.js</ServiceWorkerAssetsManifest>` and `<ServiceWorker Include="wwwroot\service-worker.js" PublishedContent="wwwroot\service-worker.published.js" />`). `service-worker.js` (development) is a no-op. `service-worker.published.js`:
   - Cache name `nx-admin-<manifest version>-<revision>`; bump the revision constant when the fetch routing changes.
   - `install`: cache only the shell (`index.html`) with its integrity hash, then `skipWaiting()`. If the response was redirected (Cloudflare Pages answers `/index.html` with a redirect to `/`), store a rebuilt non-redirected copy. Install must not wait for the whole bundle.
   - `activate`: `clients.claim()`. Then warm the rest of the manifest in the background, 4 requests at a time: an asset whose URL and hash already exist in the previous deploy's cache is copied from it instead of downloaded; every other asset is fetched with `integrity` and `cache: "no-cache"`. A failed asset is skipped and logged, never fatal. Delete older `nx-admin-*` caches after the warm.
   - The page asks for the warm with a `WARM` message from `requestIdleCallback` (fallback `setTimeout` 3 s); the worker also starts it itself after 30 s. Start at most once.
   - `fetch`: handle only same-origin `GET`. Navigations → the cached shell. Manifest assets → cache first, then network with write-through. Never cached and always network: `appsettings*.json`, `version.json`, `service-worker.js`, `service-worker-assets.js`.
   - Do not precache ICU data shards or satellite `*.resources.wasm`; they are cached the first time a session requests one.
   - Register from `boot.js` with `navigator.serviceWorker.register("service-worker.js", { updateViaCache: "none" })`, wrapped so a browser without service workers still runs the app.
10c. **Silent update when a new build is deployed** — `wwwroot/js/update.js` plus `wwwroot/version.json`:
   - The publish writes the build id (MSBuild property `AdminBuildId`, default `dev`) into `version.json` as `{ "build": "…" }` and into `index.html` as `<meta name="nx-build" content="…">`. Build id `dev` disables every check.
   - Check `version.json` (`cache: "no-store"`, 10 s timeout, one request in flight) at start, 3 s after the tab becomes visible or the browser comes online, and every 10 minutes while visible.
   - When the remote build differs: call `registration.update()`; reload when `controllerchange` fires for a replaced controller; if no new worker takes over within 15 s, unregister the worker, delete the `nx-admin-*` caches and reload once.
   - At most one forced reload per build id per tab (guard in `sessionStorage`), so a bad deploy cannot loop. Defer the reload while the app reports busy (an open dialog with typed input, a request in flight); C# sets the flag through `window.nxUpdate.setBusy(key, bool)`.
   - A `WireHello` protocol-version mismatch triggers the same update path immediately.
   - A failed check means "unknown" and is retried at the next trigger; it never reloads.
11. **CI:** in `.github/workflows/ci.yml` add, after the existing test steps, `dotnet build wasm/Nx.Web/Nx.Web.csproj -c Release` and `dotnet test tests/wasm/Nx.Web.Tests/Nx.Web.Tests.csproj -c Release --verbosity minimal`.
12. **Skill:** create `.agents/skills/admin-portal/SKILL.md` (front matter like the other skills): scope (administration only), project layout, the session rules of Task 5, the configuration rules of Task 4, the CSP, the service worker and update rules of Tasks 10b–10c, and "no chat or inbox screens, no TOFU, token only in the vault entry". Add its row to the Skills Index table in `AGENTS.md`.
13. **Tests** in `Nx.Web.Tests` (fake `ISocketSession`/`IIdentitySocketClient` and in-memory `ISessionVault` and `ICrossTabLock`):
    - `ServerOptionsTests`: `Validate_EmptyPublicKey_IsInvalid`, `Validate_WsOnNonLocalhostPage_IsInvalid`, `Validate_WssWithPinnedKey_IsValid`.
    - `AdminSessionTests`: `SignIn_Remember_StoresVaultInLocalStore`, `SignIn_NoRemember_StoresVaultInSessionStoreOnly`, `Restore_RunsInsideCrossTabLockAndRereadsVault`, `Restore_NetworkFailure_KeepsVault`, `Restore_ServerRejects_ClearsVault`, `VaultRemovedByOtherTab_SignsOutWithoutServerCall`, `SignIn_WithoutAdminPermission_RevokesAndClears`, `SignIn_MustChangePassword_BlocksUntilChanged`, `Restore_RotatedToken_ReplacesStoredToken`, `Restore_AuthFails_ClearsStore`, `SessionRevokedPush_ClearsStore`.
    - `MembersScreenTests`: `Filter_UnaccentedQuery_MatchesAccentedName`, `Provision_Forbidden_ShowsErrorAndKeepsDialogOpen`.
    - `RolesScreenTests`: `PermissionCatalog_IsSortedUnionGroupedByPrefix`, `SystemRole_IsReadOnly`, `Delete_Ok_RemovesRoleFromList`.
14. **Coordinator amendment (issue #49) — restore must return the real permission set.** Append `string[] RoleSlugs` (`SerializeOrder(9)`) and `string[] EffectivePermissions` (`SerializeOrder(10)`) to `AuthenticateSessionReply`, with the same declarations and defaults (`= []`) as the fields of the same names on `SignInWithPasswordReply`. Fill them in `IdentitySessionService` from the `EffectivePermissionSet` it already resolves on resume (both success branches), carry them through `AuthenticateSessionOutcome`, the `AuthenticateSession` handler, and `SessionAuthOutcome` / `SocketSession.AuthenticateSessionAsync` (null-safe like sign-in). Then delete the system-role derivation in `AdminSession.AdoptRestoredAsync` / `PermissionSet`: a restore uses the reply's `EffectivePermissions` exactly as sign-in does. Failure replies leave both arrays empty. Update `wire-manifest.v1.txt`: only the `AuthenticateSessionReply` line changes, by two appended fields; `WireProtocol.Version` stays 1 (`review-gates`: appended field with a higher `SerializeOrder` is additive). Existing Avalonia callers must keep compiling and may ignore the new fields. Tests: `AuthenticateSession_Success_ReturnsRoleSlugsAndEffectivePermissions` (server, member whose only admin permission comes from a custom role), `AuthenticateSession_Failure_ReturnsEmptyPermissionArrays`, and in `AdminSessionTests` `Restore_CustomRoleAdmin_KeepsAdminAccess`.
15. **Coordinator amendment (issue #50) — `wasm` architecture layer.** In `tests/architecture/Nx.Architecture.Tests`: add `wasm` to `RepositoryLayout.Layers`; allow `["wasm"] = ["contracts", "client", "wasm"]`; register `Nx.Web.ViewModels -> Nx.Socket` and `Nx.Web -> Nx.Web.ViewModels` in the client reference table and include layer `wasm` in the unregistered-client-project check; add the two `ProjectReference`s the csproj check requires; make the "only `Nx.Socket` may reference `Nalix.*`", the no-`Nx`-type-prefix and the license-header rules cover `wasm/`. No existing rule is loosened.
16. **Coordinator amendment (user decision) — project names.** The projects are named `wasm/Nx.Web` (Blazor WebAssembly head, platform-named like `app/Nx.Desktop`), `wasm/Nx.Web.ViewModels` (session, options and screen logic; was `Nx.Admin.Core`) and `tests/wasm/Nx.Web.Tests`. No project, folder, assembly or root namespace may be named `Nx.Admin*` or end in `.Core`. Rename with `git mv`, then update namespaces, `ProjectReference`s, `tests/Nx.Tests.slnx`, `.github/workflows/ci.yml`, the architecture-test tables of Task 15, `e2e/smoke.mjs` paths, the `admin-portal` skill and `AGENTS.md`. Unchanged: type names such as `AdminSession`, storage keys `nx.admin.session` / `nx.admin.device`, the lock name, the `AdminBuildId` property and the skill name `admin-portal`. DOD addition: `git ls-files | grep -E "Nx\.Admin"` prints nothing and `git grep -n -E "Nx\.Admin(\.|\b)" -- . ':!docs/execution'` prints nothing.

## Constraints

- Administration only. No chat, inbox or message screens; no reference to `ui/Nx.UI.*`, `app/*` or `server/*` from `wasm/` (`admin-portal`, `do-not-do`).
- All server traffic goes through `client/Nx.Socket`. No `HttpClient` call to `Nx.Host` or the Sidecar, and no new HTTP endpoint anywhere (`AGENTS.md` Sidecar rule).
- Only `Nx.Socket` may reference `Nalix.*`; `Nx.Web` and `Nx.Web.ViewModels` use its interfaces (`nalix-core`).
- Passwords live only in the bound form field until the request is sent; clear the field after the call. The session token lives only in the vault entry described in Task 5 (never in a cookie, IndexedDB, the service-worker cache or a URL). Nothing sensitive in logs or the browser console. The compensating control for keeping a token in `localStorage` is the strict CSP: no inline script, no script from another origin.
- Wrong fix: enabling TOFU or accepting an empty public key "for development". Local development sets the key in `appsettings.Development.json`, which is git-ignored (add it to `.gitignore`).
- Wrong fix: clearing the vault when a restore fails for a network reason; that signs the admin out on every weak connection. Only a server rejection clears it.
- Wrong fix: rotating the token outside the cross-tab lock, or from a token cached in memory; two tabs then present a retired token and the server revokes the session as token reuse.
- Wrong fix: letting the service worker cache `appsettings.json` or `version.json`, or precaching the whole bundle inside `install`.
- Wrong fix: copying permission node strings into the portal. Derive them from the roles reply.
- 2-line PPN Systems Apache-2.0 header on `.cs` files, explicit types (no `var`), no `Nx` type prefix (`csharp-aot`).
- Stay strictly inside `Declared paths`; any required edit outside them is a blocker issue, not an ad-hoc change.

## Definition of done

- [ ] `dotnet publish wasm/Nx.Web/Nx.Web.csproj -c Release` exits `0` with `0 Warning(s)` and produces `wwwroot/index.html`, `_headers` and `_redirects` in the publish output.
- [ ] `node wasm/Nx.Web/e2e/smoke.mjs` against a local `Nx.Host` prints `SMOKE PASSED` (sign-in, members list shows the owner, role created, still signed in after reload); its output is in the PR body.
- [ ] With `PublicKeyHex` empty the published app shows the configuration error page and opens no WebSocket (checked in the smoke script or by a unit test of `ServerOptions`).
- [ ] Smoke steps (a)–(g) of Task 9 all pass: restore without sign-in on a new page; vault in `localStorage` with no password and no cookie; second load serves every `_framework/` file from the service worker; offline reload renders the shell; sign-out in one tab signs out the other; a changed `version.json` reloads exactly once; the splash shows an increasing percentage on a slow first load.
- [ ] With "Ghi nhớ đăng nhập" unticked, `localStorage` has no `nx.admin.session` and a new browser context starts at `/login`.
- [ ] `git grep -n -E "AllowTofuProbe\s*=\s*true" -- wasm` prints nothing, and `git grep -n "<script>" -- wasm/Nx.Web/wwwroot/index.html` prints nothing (no inline script).
- [ ] All tests named in Tasks 6 and 13 pass, and all `Verification` commands exit `0` with `0 Warning(s), 0 Error(s)`.

## Verification

```pwsh
dotnet build client/Nx.Socket/Nx.Socket.csproj -c Release
dotnet build wasm/Nx.Web/Nx.Web.csproj -c Release
dotnet publish wasm/Nx.Web/Nx.Web.csproj -c Release -o artifacts/admin
dotnet test tests/wasm/Nx.Web.Tests/Nx.Web.Tests.csproj -c Release --verbosity minimal
dotnet test tests/client/Nx.Socket.Tests/Nx.Socket.Tests.csproj -c Release --verbosity minimal
dotnet test tests/contracts/Nx.Contracts.Tests/Nx.Contracts.Tests.csproj -c Release --verbosity minimal
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
node wasm/Nx.Web/e2e/smoke.mjs
```

## Out of scope

- Disable/enable, admin edit, password reset, device sessions, audit log screens (prompt 29).
- Deployment workflow and Cloudflare Pages (prompt 30).
- Channel-account and Zalo QR administration, organization settings.
- Any server change.
