---
name: admin-portal
description: >-
  Use when creating or changing the Blazor WebAssembly organization admin portal under wasm/
  (Nx.Web, Nx.Web.ViewModels): scope (administration only), project layout, server configuration and key
  pinning, the persistent session vault and cross-tab token rotation, restore/reconnect rules, the
  Content-Security-Policy and cache headers, the service worker (shell-first install, background warm),
  silent update on a new deploy, the first-load splash, and the Playwright browser proof.
---

# Admin portal (`wasm/`)

## Scope

- **Administration only** (accounts, roles and permissions, device sessions, audit log, channel-account setup). Never chat, inbox or message screens.
- A static site. It talks to `Nx.Host` only through `socket/Nx.Socket` over `wss://`. No `HttpClient` to `Nx.Host` or the Sidecar, no new HTTP endpoint anywhere.
- `wasm/` must not reference `ui/Nx.UI.*`, `app/*` or `server/*`. Only `Nx.Socket` references `Nalix.*`.
- The user may type any `wss://` server (domain, `host:port` or address) on the sign-in or trust screen, like the Avalonia choose-server screen. The address goes only through the shared `ServerEndpointNormalizer` (`ServerSelection`); the session vault and trusted key are keyed per server `host:port`, so nothing of server A is ever used for server B. Switching is only possible while signed out.
- Server key trust: a key in `Server:PublicKeyHex` is pinned and wins for the configured server only (no probe, no store read); any typed server takes the confirmation path. When it is absent the portal warns and follows the same TOFU flow as the Avalonia app: probe through `ServerProbeClient` (`AllowTofu = true` + `PersistTofuKey = false`), show the shared fingerprint format, require explicit user confirmation, then connect pinned with `AllowTofu = false`. A confirmed key is kept in browser storage keyed by server; a later change is a hard mismatch, never a new prompt, unless the user explicitly forgets the server. The session factory always uses `AllowTofuProbe = false`. A key is never typed or pasted at runtime.

## Layout

| Path | Holds |
|:--|:--|
| `wasm/Nx.Web.ViewModels` | Session logic and screen state (no Blazor, no JS): `AdminSession`, `ServerTrust`, `ServerTrustState`, `ServerSelection`, `ServerChoiceResult`, `IServerChoiceStore`, `PermissionSet`, `ISessionVault`, `ICrossTabLock`, `IServerKeyStore`, `IServerKeyProbe`, `Screens/*` |
| `wasm/Nx.Web` | `Microsoft.NET.Sdk.BlazorWebAssembly`: `Program.cs`, Razor pages and layout, `Services/*` (JS interop; `BrowserServerKeyStore`, `BrowserServerKeyProbe`, `BrowserServerChoiceStore`), `Layout/ServerTrustForm.razor`, `Layout/ServerChoiceForm.razor`, `Resources/Strings*.resx`, `wwwroot/` |
| `tests/wasm/Nx.Web.Tests` | xUnit tests with in-memory vault and lock and NSubstitute sessions |
| `wasm/Nx.Web/e2e/smoke.mjs` | Playwright proof against a real `Nx.Host` and PostgreSQL (not run in CI) |

The portal loads all ICU data (`BlazorWebAssemblyLoadAllGlobalizationData`) because it switches culture at startup; removing the property crashes startup.

Type names carry no `Nx` prefix. Local build: `-p:EnableSourceLink=false -p:EnableSourceControlManagerQueries=false` is only needed on a clone whose git object format SourceLink cannot read.

## Configuration (`wwwroot/appsettings.json`)

`Server:WebSocketUrl`, `Server:PublicKeyHex` (optional; when set, exactly 64 hex characters), `Server:OrganizationSlug` (empty means the sign-in form asks). The configured server is the default and the prefill of the choose-server form; its key and organization slug apply to that exact server only. `WebSocketUrl` must pass `ServerEndpointNormalizer` (a typed `ws://` to a non-loopback host is rejected).

- Empty key: a warning is logged once and the user confirms the server key (see Server trust). Non-empty but malformed key: the configuration error page, and no WebSocket is ever opened (a typo never falls back to TOFU).
- `ws://` only when the page itself is served from `localhost` or `127.0.0.1`; otherwise `wss://`. The CSP allows `ws://localhost:*` for development only, so local development uses `localhost`.
- Local development keys live in `appsettings.Development.json`, which is git-ignored.
- `appsettings.json` is never cached by the service worker. When the browser is offline the worker answers it with a synthesized `{"Server":{"Unavailable":"true"}}` stub (not stored); the app shows the offline shell and reloads itself when the real file is reachable again.

## Session rules

- `AccessTokenConnectFlow` and `AccessTokenDialog` must never use storage, logging or JS interop (the access token is write-only).
- The only persisted data is the per-server vault entry `nx.admin.session:<host:port>` = `{ token, organizationSlug, memberId, displayName }` (the legacy unscoped `nx.admin.session` is purged on read and clear), the typed server address `nx.admin.server` (normalised URL, not a secret), the per-profile `nx.admin.device` Guid and, for a user-confirmed server key, `nx.admin.server-key:<host:port>` (the 64-hex public key only, `localStorage`, survives sign-out). Never the password, the permission list, a cookie, IndexedDB, the service-worker cache or a URL.
- "Ghi nhớ đăng nhập" on: `localStorage`. Off: `sessionStorage` (ends with the tab).
- The token rotates on every resume: read vault, `AuthenticateSessionAsync`, write vault all run inside the `navigator.locks` lock `nx-admin-session`, re-reading the vault first. Never rotate from a token cached in memory or outside the lock.
- A restore has three outcomes: **Restored** (store the rotated token), **Rejected** (the server answered and rejected: clear the vault, go to `/login`), **Unreachable** (timeout, disconnect, transient status: keep the vault, show the offline state, retry 1 s, 2 s, 5 s, then every 10 s). Never clear the vault on a network failure.
- Another tab removing the entry signs this tab out without a server call. `SessionRevokedEvent` clears both storages. Sign-out revokes the device session, which signs out every tab.
- A resume reply carries `RoleSlugs` and `EffectivePermissions` exactly like sign-in; restore adopts them directly (no derivation from system roles). Permission node strings are never copied into the portal except the access-gate nodes, the two member-command nodes (`organization.member.update`, `organization.member.disable`), `organization.settings.manage` and `omnichannel.channel_account.manage` in `AdminPermissions`; the role editor's checklist is the sorted union of the roles reply grouped by prefix.

## Server trust

`ServerTrust` (`Session/`) resolves the key before `AdminSession` reads the vault or opens any socket; anything but `Pinned` puts `AdminSession` in `AdminState.ServerTrustRequired`.

- `Pinned`: a configured key (no probe, no store read), a stored key the server still presents, or a key just confirmed. A network failure or protocol mismatch with a stored key stays `Pinned` (the connect path reports offline or update-required); a network failure never clears or changes the stored key.
- A typed (non-configured) server never uses the configured key: it takes the stored-key / confirmation path and its key is stored under its own `host:port`.
- `ConfirmationRequired`: no key known; the form shows the host and the fingerprint (`ServerKeyFingerprint.Format`, identical to the app). `ConfirmAsync` is the only code that saves a key. `Declined` stores nothing and connects nothing. `Unreachable` offers retry.
- `Mismatch`: the stored key no longer matches the server. Hard error with no confirm button; only the explicit "Quên máy chủ này" action (behind a confirm step, not available for a configured key) removes the stored key and leads to a fresh prompt.
- `BrowserServerKeyProbe` is the only call site of `ServerProbeClient` in `wasm/`; no file in `wasm/` sets `AllowTofu` or `AllowTofuProbe = true`.

## Screens and permission nodes

| Route | Screen (`Nx.Web.ViewModels/Screens`) | Shown with | Notes |
|:--|:--|:--|:--|
| `/members` | `MembersScreen` | `organization.member.read` (nav) | With `member.read` it loads `ListMembersForAdmin` (status, roles, last seen, devices, status filter); any refusal falls back to the basic `ListOrganizationMembers` list. Row actions, never on the signed-in member's own row: lock/unlock `organization.member.disable`, edit and reset password `organization.member.update`, devices `member.read`. Lock and reset dialogs say all devices are signed out. `Conflict` maps to "Email đã được dùng" (edit) and the last-owner message (lock). Reset clears both password fields after the call. |
| `/members/{id}/sessions`, `/sessions` | `SessionsScreen` | `/sessions` always; the member page via the Devices action | `ListMemberDeviceSessions`; "Đăng xuất thiết bị" calls `RevokeDeviceSession`; revoking the row flagged `IsCurrent` signs the portal out. |
| `/settings` | `OrganizationSettingsScreen` | `organization.settings.manage` (nav item `NavItem.For`; the layout redirects `/settings` without it; not an access-gate node) | One switch (`#settings-chat-receipts`) governing typing indicators and read receipts for the whole organization. `GetOrganizationChatSettings` (`0x1050`) on attach and on reconnect, `SetChatReceiptsEnabled` (`0x1052`) on change, one request in flight, the old value is restored with an error key on failure. Audited as `Audit_Name_42`/`Audit_Name_43` (no target). |
| `/audit` | `AuditLogScreen` | `compliance.audit.read` (nav item `NavItem.For`; the layout redirects `/audit` without it) | Filters actor, action, target, from/to day in the browser time zone (default last 7 days, "to" is the exclusive end of day). Page size 50, one page per "Tải thêm" with `BeforeId` = last row id. Sentence per action from `Audit_Sentence_{N}` (`{0}` target in `<strong>`, unknown action: `Audit_Sentence_Unknown`). `Detail` is parsed with `JsonDocument` (`AuditDetail`): only `slug`, `priority`, `permissions`, `inherits`, `roles`, `fields` are labelled lists, anything else is escaped plain text. Never `MarkupString` or `innerHTML`. |
| `/channels`, `/channels/{id}/routing` | `ChannelAccountsScreen` (one app-wide instance, owns `QrLoginFlow`), `RoutingScreen` | `omnichannel.channel_account.manage` (also an access-gate node; nav item `NavItem.For`; the layout redirects both routes without it) | Administration only: no conversation, message or contact data. `ListChannelAccounts` on attach, `ChannelAccountStatusChangedEvent` live, **plus a 60 s poll** because a manager without `omnichannel.conversation.read` never receives the event. The shell shows `#relogin-notice` above every page and a count badge on the nav item while an account is in `NeedsRelogin`. Also connects an account of a platform linked by access token (a Facebook Page) by pasting the token (`ConnectAccessTokenAccountAsync`, `0x400C`), replaces the token of such an account, and disconnects it (`DisconnectChannelAccountAsync`); the token lives only in the dialog's password field until submit, is cleared before the request is awaited, and is never kept in a view model, vault, storage, log or echo; token-linked rows never offer 'reconnect'. Row commands: re-login (QR flow; `StartQrLogin` carries the platform `Kind`, `ChannelAccountId` targets the account and the server answers `AccountMismatch` when the scanned account differs), reconnect (only `Degraded`, the connector rejects it otherwise), disconnect (confirm dialog); `Ok` only means queued, so the state always comes from the server. `StateReason` is mapped through `Channels_Reason_*`, never printed. One "add account" button per `ChannelPresentationTable.All` row (`#channels-add-<Kind>`), and `ChannelCapabilitiesTable.For(kind).Linking` picks the dialog; the row holds the resource keys of the dialog texts that name a platform. **QR rules:** the image lives only in `QrLoginFlow.QrDataUri` in memory and only in the `Pending` phase, is rendered as `<img src="data:image/png;base64,…">` (no canvas, no JS interop), is never written to storage, a URL, the console or a logger, and a reload starts a new login; events of another `LoginId` are ignored; closing the dialog cancels the running login. Routing: `GetRoutingSettings`/`SetRoutingSettings` for mode, online policy, pool and weights; fields the form does not show go back unchanged; a change by someone else shows a reload notice and never overwrites the form. **Manager:** each account row carries a `.manager-chip` (avatar initials and name, "Chưa có người quản lý" when none, `Channels_Manager_Unknown` when the id is not an active member) and a "Chỉ định"/"Đổi" button opening `ChannelManagerDialog` (radio-row picker over `ChannelManagerPicker`, accent-insensitive search, remove button); it sends `SetChannelAccountManager` (member list = `ListOrganizationMembers`, active members, capped at 200); audit actions 17/18 have their own sentences and the `channelAccountId` detail key is hidden. |

New audited actions need an `Audit_Name_{N}` and `Audit_Sentence_{N}` string in both resx files and an entry in `AuditText.KnownActions`.

Dialogs with typed input (and requests in flight) report `HasOpenDialog` / `IsBusy` to `UpdateBridge.SetBusyAsync` so a silent update never discards them.

## Legal pages

- Static `/privacy/` and `/data-deletion/` pages (English only, no Blazor runtime, no script) are rendered at deploy by `wasm/Nx.Web/deploy/render-legal-pages.sh` from `ADMIN_LEGAL_*`, excluded from the service worker (`NOT_ASSETS` plus the navigate bypass), and linked from `LegalLinks` in a new tab.
- The pages need counsel sign-off before they are given to Meta; there is no data-deletion callback.

## Security headers and caching (`wwwroot/_headers`)

CSP: `default-src 'self'; script-src 'self' 'wasm-unsafe-eval'; style-src 'self'; img-src 'self' data:; connect-src 'self' wss: ws://localhost:*; worker-src 'self'; manifest-src 'self'; frame-ancestors 'none'; object-src 'none'; base-uri 'self'`. No inline script or style, no script, font or style from another origin. This CSP is the compensating control for keeping the token in `localStorage`. `connect-src` allows any `wss:` host by owner decision (2026-12-20); the compensating controls are wss-only, the `Nx.Host` origin allow-list, key confirmation with hard mismatch, and no password or message text in storage. Production (`deploy-admin.yml`) sends `connect-src 'self' wss:` (the dev loopback token is removed).

`no-cache` for `/`, `/index.html`, `/service-worker.js`, `/service-worker-assets.js`, `/version.json`, `/appsettings.json`. `/_framework/*` is `no-cache` too because `blazor.webassembly.js` and `dotnet.js` keep stable names; an immutable copy of a stable name can never be replaced. `_redirects` is the single-page fallback.

## Service worker and silent update

- `service-worker.published.js`: `install` caches only `index.html` (rebuilt without a redirect when the host redirects), then `skipWaiting`. `activate` claims clients; the worker warms the rest of the manifest 4 at a time when the page sends `WARM` (idle) or after 30 s, copying unchanged assets from the previous deploy's cache. Navigations get the cached shell; manifest assets are cache first with write-through. `appsettings*.json`, `version.json`, `service-worker*.js` are never cached. ICU shards and satellite `*.resources.wasm` are cached on first use. Bump `REVISION` when the fetch routing changes.
- `update.js`: build id `dev` disables every check. `version.json` is polled (`no-store`, 10 s timeout, one in flight) at start, 3 s after visible/online, every 10 minutes. A different build triggers `registration.update()`, reload on `controllerchange`, or after 15 s unregister the worker, delete `nx-admin-*` caches and reload. One forced reload per build id per tab (`sessionStorage` guard); deferred while `nxUpdate.setBusy` reports an open dialog or request. A `WireHello` version mismatch takes the same path. A failed check never reloads.
- The build id is stamped at publish: `dotnet publish wasm/Nx.Web -p:AdminBuildId=<id>`. The stamp target rewrites the tracked `wwwroot/index.html` and `wwwroot/version.json` in place, so restore them afterwards (the smoke script does).

## Splash

`index.html` ships the splash (no inline script or style), styled by `css/boot.css` and driven by `js/boot.js` from `--blazor-load-percentage`. Revealed after 300 ms, indeterminate at 100 %, static under `prefers-reduced-motion`, a "Tải lại" button if `Blazor.start()` rejects. `Layout/Splash.razor` renders the same markup while the session restores.

- Origin allow-list: `Nx.Host` accepts browser upgrades only from origins listed in `NX_WS_ALLOWED_ORIGINS` (exact `scheme://host[:port]`, no wildcard); set it to the portal's exact Pages origin on every `Nx.Host` the portal may reach (`docs/deploy/admin-portal.md`).

## Proof

`node wasm/Nx.Web/e2e/smoke.mjs` must print `SMOKE PASSED` before a portal change is reported done. It covers a malformed key (configuration error, no WebSocket) and an empty key (fingerprint, confirm, stored key, reload without prompt, hard mismatch after the stored key is replaced).
