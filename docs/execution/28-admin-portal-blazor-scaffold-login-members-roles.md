# 28 — Admin portal (Blazor WebAssembly): scaffold, sign-in, members, roles

> **Type:** feat
> **Scope:** `wasm/admin` new browser admin portal (shared: `Directory.Packages.props`, CI, `ClientPlatform`)
> **Depends on:** 25
> **Declared paths:**
> - `wasm/**`
> - `tests/wasm/Nx.Admin.Tests/**`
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

1. **Projects** (no `Nx` prefix on type names; root namespaces `Nx.Admin` and `Nx.Admin.Core`):
   - `wasm/Nx.Admin.Core/Nx.Admin.Core.csproj` — `Microsoft.NET.Sdk`, `net10.0`. References `client/Nx.Socket`. No Blazor or JS reference. Holds session logic and screen state so it is unit-testable.
   - `wasm/Nx.Admin/Nx.Admin.csproj` — `Microsoft.NET.Sdk.BlazorWebAssembly`, `net10.0`. References `Nx.Admin.Core`. Holds `Program.cs`, `App.razor`, layout, pages, `wwwroot/`.
   - `tests/wasm/Nx.Admin.Tests/Nx.Admin.Tests.csproj` — xUnit, references `Nx.Admin.Core`. Add it to `tests/Nx.Tests.slnx`.
   - `wasm/Nx.Admin.slnx` listing both projects, `client/Nx.Socket` and the contracts.
   - Add package versions to `Directory.Packages.props`: `Microsoft.AspNetCore.Components.WebAssembly`, `Microsoft.AspNetCore.Components.WebAssembly.DevServer` (the newest `10.0.x` on nuget.org; DevServer with `PrivateAssets="all"`), and `Microsoft.Extensions.Localization` if not present.
2. **Build settings** in `Nx.Admin.csproj` (or `wasm/Directory.Build.props` importing the root one): `PublishTrimmed=true`, `TrimMode=partial`, a `TrimmerRootAssembly` for `Nx.Admin`, `Nx.Admin.Core`, `Nx.Socket`, each `Nx.Contracts.*`, and the `Nalix.*` assemblies; `InvariantGlobalization=false` (Vietnamese sorting); no `RunAOTCompilation`; `PublishAot` must not be set. Keep warnings as errors. If a trimming or analyzer warning comes from Blazor-generated code, suppress that exact warning id in this project only and say why in a comment.
3. **`ClientPlatform.Web = 5`** in contracts; update the contracts tests if they enumerate the enum. The portal sends `Platform = ClientPlatform.Web`.
4. **Configuration** `wasm/Nx.Admin/wwwroot/appsettings.json`: `{ "Server": { "WebSocketUrl": "ws://localhost:5080/ws/", "PublicKeyHex": "", "OrganizationSlug": "" } }` (use the real default port from `server/Nx.Host`). Bind to `ServerOptions` in Core. Rules:
   - `PublicKeyHex` must be 64 hex characters. When it is empty or malformed, the app shows a configuration error page and never connects. `AllowTofuProbe` is always `false` in the portal.
   - `ws://` is accepted only when the page itself is served from `localhost` or `127.0.0.1`; otherwise only `wss://`.
   - When `OrganizationSlug` is empty the sign-in form asks for it.
5. **Session** — `Nx.Admin.Core/Session/AdminSession.cs` plus `IBrowserStore` (get/set/remove string; implemented in `Nx.Admin` over `sessionStorage` through `IJSRuntime`):
   - Sign in with `SignInWithPasswordAsync(slug, email, password, deviceId, "Web admin")`. `deviceId` is a `Guid.CreateVersion7()` created once per tab and kept in `sessionStorage` (`nx.admin.device`).
   - Keep the session token only in `sessionStorage` (`nx.admin.session`): it survives a reload and dies with the tab. Never use `localStorage`, cookies or IndexedDB; never store the password. Each tab is its own device session, so the rotating token is never shared between tabs.
   - On start and after every reconnect call `AuthenticateSessionAsync` with the stored token and store the rotated token before any other request. On failure clear the store and go to `/login`.
   - Access gate: after sign-in, if `EffectivePermissions` contains none of `organization.member.read`, `organization.member.create`, `organization.role.read`, `organization.role.manage`, `compliance.audit.read` (or `*`), revoke the session, clear the store and show "Tài khoản này không có quyền quản trị".
   - If `MustChangePassword` is true, show only the change-password form (`ChangeOwnPasswordAsync`) until it succeeds.
   - On a `SessionRevoked` push or sign-out, clear the store and go to `/login`. Sign-out revokes the current device session.
   - Reconnect with backoff (1 s, 2 s, 5 s, then every 10 s) and show a "Mất kết nối" banner while offline.
6. **Socket client:** add `Task<OpStatus> DeleteCustomRoleAsync(string slug, CancellationToken ct = default)` to `IIdentitySocketClient` and `SocketSession.Identity.cs`, following `SetMemberRolesAsync`. Test: `SocketSessionIdentityTests.DeleteCustomRoleAsync_SendsSlugAndReturnsStatus` (use the existing test style in `tests/client/Nx.Socket.Tests`).
7. **Screens** (state classes in `Nx.Admin.Core/Screens/`, Razor in `Nx.Admin/Pages/`; every command button is hidden when the signed-in permissions lack the node the server requires):
   - `/login` — organization slug (when not configured), email, password. Map `IdentityAuthFailure` values to distinct localized messages; never echo the password.
   - `/members` — table (name, email) from `ListOrganizationMembersAsync`, client-side filter that ignores Vietnamese accents and case, "Thêm thành viên" dialog calling `ProvisionMemberAsync` (name, email, initial password, must-change flag default on, role checkboxes), and "Vai trò" dialog calling `SetMemberRolesAsync`.
   - `/roles` — list from `ListOrganizationRolesAsync` (system roles read-only), create/edit a custom role (slug, display name, priority, permission checkboxes, inherited roles) with `UpsertCustomRoleAsync`, delete with `DeleteCustomRoleAsync` after a confirm dialog. The permission checklist is the sorted union of all permission strings in the returned roles, grouped by the text before the first dot.
   - Layout: left navigation (Thành viên, Vai trò), signed-in name, sign-out. Plain HTML and one `wwwroot/css/app.css`; no CSS framework, no web fonts or scripts from other origins.
8. **Localization:** `wasm/Nx.Admin/Resources/Strings.resx` (vi-VN, default) and `Strings.en.resx`, used through `IStringLocalizer`. Every visible string comes from the resources. Language follows the browser, with a switch stored in `sessionStorage`.
9. **Browser proof** — `wasm/Nx.Admin/e2e/smoke.mjs` (Playwright, Node; not run in CI):
   - Start PostgreSQL and `Nx.Host` locally the way `tests/server/Nx.Host.Tests` does for its PostgreSQL tests, bootstrap one organization and owner, publish the portal, write the host's WebSocket URL and public key into the published `appsettings.json`, serve the publish folder statically.
   - The script opens `/login`, signs in as the owner, waits for `/members` to show the owner's name, opens `/roles`, creates a custom role, reloads the page and checks it is still signed in and the role is listed.
   - Run it and paste its output into the PR body. If the browser cannot complete the Nalix handshake or a formatter is missing after trimming, fix it inside `Declared paths`; if that is impossible, open the `blocked` issue with the browser console output. Do not claim the portal works without this run.
10. **Security headers:** `wasm/Nx.Admin/wwwroot/_headers` (Cloudflare Pages format) with `Content-Security-Policy: default-src 'self'; script-src 'self' 'wasm-unsafe-eval'; style-src 'self'; img-src 'self' data:; connect-src 'self' wss: ws://localhost:*; frame-ancestors 'none'; object-src 'none'; base-uri 'self'`, `X-Content-Type-Options: nosniff`, `Referrer-Policy: no-referrer`; and `wwwroot/_redirects` with the single-page fallback `/* /index.html 200`. `index.html` has no inline script or style.
11. **CI:** in `.github/workflows/ci.yml` add, after the existing test steps, `dotnet build wasm/Nx.Admin/Nx.Admin.csproj -c Release` and `dotnet test tests/wasm/Nx.Admin.Tests/Nx.Admin.Tests.csproj -c Release --verbosity minimal`.
12. **Skill:** create `.agents/skills/admin-portal/SKILL.md` (front matter like the other skills): scope (administration only), project layout, the session rules of Task 5, the configuration rules of Task 4, the CSP, and "no chat or inbox screens, no `localStorage`, no TOFU". Add its row to the Skills Index table in `AGENTS.md`.
13. **Tests** in `Nx.Admin.Tests` (fake `ISocketSession`/`IIdentitySocketClient` and an in-memory `IBrowserStore`):
    - `ServerOptionsTests`: `Validate_EmptyPublicKey_IsInvalid`, `Validate_WsOnNonLocalhostPage_IsInvalid`, `Validate_WssWithPinnedKey_IsValid`.
    - `AdminSessionTests`: `SignIn_Success_StoresTokenInSessionStoreOnly`, `SignIn_WithoutAdminPermission_RevokesAndClears`, `SignIn_MustChangePassword_BlocksUntilChanged`, `Restore_RotatedToken_ReplacesStoredToken`, `Restore_AuthFails_ClearsStore`, `SessionRevokedPush_ClearsStore`.
    - `MembersScreenTests`: `Filter_UnaccentedQuery_MatchesAccentedName`, `Provision_Forbidden_ShowsErrorAndKeepsDialogOpen`.
    - `RolesScreenTests`: `PermissionCatalog_IsSortedUnionGroupedByPrefix`, `SystemRole_IsReadOnly`, `Delete_Ok_RemovesRoleFromList`.

## Constraints

- Administration only. No chat, inbox or message screens; no reference to `ui/Nx.UI.*`, `app/*` or `server/*` from `wasm/` (`admin-portal`, `do-not-do`).
- All server traffic goes through `client/Nx.Socket`. No `HttpClient` call to `Nx.Host` or the Sidecar, and no new HTTP endpoint anywhere (`AGENTS.md` Sidecar rule).
- Only `Nx.Socket` may reference `Nalix.*`; `Nx.Admin` and `Nx.Admin.Core` use its interfaces (`nalix-core`).
- Passwords live only in the bound form field until the request is sent; clear the field after the call. Tokens only in `sessionStorage`. Nothing sensitive in logs or the browser console.
- Wrong fix: enabling TOFU or accepting an empty public key "for development". Local development sets the key in `appsettings.Development.json`, which is git-ignored (add it to `.gitignore`).
- Wrong fix: copying permission node strings into the portal. Derive them from the roles reply.
- 2-line PPN Systems Apache-2.0 header on `.cs` files, explicit types (no `var`), no `Nx` type prefix (`csharp-aot`).
- Stay strictly inside `Declared paths`; any required edit outside them is a blocker issue, not an ad-hoc change.

## Definition of done

- [ ] `dotnet publish wasm/Nx.Admin/Nx.Admin.csproj -c Release` exits `0` with `0 Warning(s)` and produces `wwwroot/index.html`, `_headers` and `_redirects` in the publish output.
- [ ] `node wasm/Nx.Admin/e2e/smoke.mjs` against a local `Nx.Host` prints `SMOKE PASSED` (sign-in, members list shows the owner, role created, still signed in after reload); its output is in the PR body.
- [ ] With `PublicKeyHex` empty the published app shows the configuration error page and opens no WebSocket (checked in the smoke script or by a unit test of `ServerOptions`).
- [ ] After sign-in, `sessionStorage` has `nx.admin.session` and `nx.admin.device`; `localStorage` is empty; no cookie is set (asserted by the smoke script).
- [ ] `git grep -n -E "localStorage|AllowTofuProbe\s*=\s*true" -- wasm` prints nothing.
- [ ] All tests named in Tasks 6 and 13 pass, and all `Verification` commands exit `0` with `0 Warning(s), 0 Error(s)`.

## Verification

```pwsh
dotnet build client/Nx.Socket/Nx.Socket.csproj -c Release
dotnet build wasm/Nx.Admin/Nx.Admin.csproj -c Release
dotnet publish wasm/Nx.Admin/Nx.Admin.csproj -c Release -o artifacts/admin
dotnet test tests/wasm/Nx.Admin.Tests/Nx.Admin.Tests.csproj -c Release --verbosity minimal
dotnet test tests/client/Nx.Socket.Tests/Nx.Socket.Tests.csproj -c Release --verbosity minimal
dotnet test tests/contracts/Nx.Contracts.Tests/Nx.Contracts.Tests.csproj -c Release --verbosity minimal
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
node wasm/Nx.Admin/e2e/smoke.mjs
```

## Out of scope

- Disable/enable, admin edit, password reset, device sessions, audit log screens (prompt 29).
- Deployment workflow and Cloudflare Pages (prompt 30).
- Channel-account and Zalo QR administration, organization settings.
- Any server change.
