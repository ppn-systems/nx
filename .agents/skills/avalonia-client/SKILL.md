---
name: avalonia-client
description: >-
  Use when designing, writing, or reviewing any Nx client code: the Avalonia 12 app
  for Windows, macOS, Android, and iOS. Load it for client project layout, ViewModels
  (CommunityToolkit.Mvvm), XAML or compiled bindings, AOT or trimming problems in client
  heads, the message list (virtualization, history paging, scroll anchor, markdown, emoji,
  image previews), the composer and Vietnamese IME (Telex/VNI), the "choose server" flow
  (discovery, Tenant Registry verification, key pinning, sign-in), multi-server or multi-account local
  storage, unread badges, the offline cache or sync engine, push handoff (FCM/APNs/desktop),
  mobile lifecycle, accessibility, or theming.
---

# Nx Avalonia Client

One shared codebase, three heads for four platforms: Windows and macOS (`app/Nx.Desktop`), Android
(`app/Nx.Android`), and iOS (`app/Nx.iOS`). Linux and Browser (WASM) are not targets.
Avalonia **12.1.x**, .NET 10, CommunityToolkit.Mvvm **8.4.x**, Nalix.SDK (`WebSocketSession` wrapped in `app/Nx.Socket`; `wss://` in production, `ws://` allowed only in local development) for all app traffic. Server-side message/room semantics belong to the `chat-domain` skill.
Packets, `WireHello`/`WireHelloReply` (`WireProtocol.Version ==`), and opcodes belong to the
`nalix-core` skill and `contracts/Nx.Contracts.*`. This skill covers only how the client consumes
them.

## Non-negotiables

- **All app commands go over Nalix packets.** HTTP is allowed only for: (1) the discovery
  document from the sidecar (which provides `webSocketUrl`), (2) presigned upload/download URLs, (3) the Tenant Registry registry check and
  the IdP OAuth flow. Never add a client REST call for chat features.
- **Trimming-safe and AOT-safe everywhere.** Desktop heads publish Native AOT. Every head must
  build with zero `IL2xxx`/`IL3xxx` warnings. Do not blanket-suppress them in `NoWarn`. Fix the
  cause or isolate it behind a `[DynamicDependency]` with a written justification.
- **No reflection-based UI plumbing.** Compiled bindings only (default in Avalonia 12). Every
  view and `DataTemplate` declares `x:DataType`. No `ReflectionBinding`, no `Type.GetType`
  view locator, no `ObservableValidator`/DataAnnotations validation (not trim-safe), and no
  reflection-based JSON. Use `System.Text.Json` source-generated contexts.
- **ViewModels never reference Avalonia controls.** No `Control`, no `TopLevel`, no
  `Dispatcher.UIThread` in `ui/Nx.UI.ViewModels`. Platform services go behind interfaces
  (`IUIDispatcher`, `ISecureStore`, `ILauncherService`, `IPushRegistrar`, `INotifier`, ...)
  that each head implements.
- **Keep servers and accounts apart.** Every server+account pair gets its own scope: its own
  Nalix session, SQLite file (`scopes/<scopeKey>/workspace.db`), media cache
  (`media/<scopeKey>/<objectId>`), secure-store entries, and messenger. No static caches, no
  `WeakReferenceMessenger.Default` for scoped events, and no ViewModel shared across servers.
- **Signing out keeps local data.** Sign-out disposes the scope and revokes its session/token, but
  keeps that scope's `workspace.db`, media cache, and DB key so the same account signs back in to an
  instant, offline-capable workspace. Local data is protected at rest instead (encrypted DB, owner-only
  files). Only an explicit "remove account data from this device", server removal, org admin remote
  wipe, or account disable deletes the scope folder.
- **Cache-first, delta sync.** Rooms, messages, members, labels, drafts, and saved attachments render
  from `workspace.db` first (target < 10 ms on open, also offline). Online, each room syncs only
  `SyncRoomAsync(roomId, sinceModSeq: localHighestModSeq)`, never from 0 once a cursor exists.
- **Media is fetched once per device.** Image messages and avatars (`AvatarObjectId` of rooms,
  members, friends) are read from the disk cache in the background (0 network requests, status
  "Đã có trên máy"); only a missing object is downloaded, once (single-flight), then cached.
- **Only verified servers.** A server is added only after its discovery document passes Tenant Registry
  verification. Its X25519 key is pinned in `TransportOptions.ServerPublicKey` with
  `AllowTofu = false`. The SDK default is `AllowTofu = true`, so always override it. A key
  mismatch is a hard stop. There is never an "accept anyway" button.
- **Never break Vietnamese IME.** Do not rewrite, trim, or reformat composer text while a
  preedit (composition) is active. Do not handle `Enter`/`Backspace` in `KeyDown` without first
  checking composition state. Run the IME matrix (`reference/message-list-and-composer.md`) on
  every head before any composer change merges.
- **Push payloads contain no message text.** Clients render push from opaque IDs only. Show a
  generic or locally resolved title.
- **The UI thread only renders.** Nalix callbacks arrive on SDK threads. Leave
  `TransportOptions.Dispatcher` unset. Write to the local store, then post batched UI updates
  through `IUIDispatcher`, coalesced per frame (~16–50 ms). Never run SQLite, decoding, or
  markdown parsing on the UI thread.
- **No secrets in plain files.** Tokens and per-scope DB encryption keys go only in the OS secure
  store (DPAPI/Credential Manager, Keychain, Android Keystore).

## Decisions (with rationale)

| Decision | Why |
| :--- | :--- |
| Layered projects: `Nx.UI.Core` → `Nx.UI.ViewModels` → `Nx.UI.Components` → `Nx.Shell` (bridging `Nx.Socket`) → heads | Heads stay thin. UI stays decoupled from transport. Desktop and mobile reuse 100% of logic. |
| CommunityToolkit.Mvvm source generators (`[ObservableProperty]` on partial properties, `[RelayCommand]`) | Zero reflection. Generated INPC is trim/AOT-safe. |
| `ListBox`/`ItemsControl` + `VirtualizingStackPanel`, chronological order, explicit anchor management | Built into Avalonia 12 core. `ItemsRepeater` is not in core; verify package status before using it. |
| Messages carry `width/height` (+ TBD blurhash) for media | Reserved sizes keep the virtualizer from jumping during scroll and history paging. |
| One SQLite DB per (server, org, account): `scopes/<scopeKey>/workspace.db` via `Microsoft.Data.Sqlite` (AOT-safe, hand-written SQL) | Mirrors Mattermost/Rocket.Chat mobile. No cross-tenant joins are possible. Kept across sign-out (encrypted at rest); explicit removal = delete a folder. |
| Server identity = Tenant Registry `serverId`, not URL | URLs change (domain migration). Identity and pinning must not. |
| Per-room sync cursors + outbox with client message id | Idempotent resend after reconnect or resume. Dedupe optimistic echoes (`chat-domain`). |
| Sign-in via system browser + PKCE (never an embedded WebView) | Google blocks embedded WebViews (RFC 8252). It also keeps IdP cookies out of the app. |
| Embed Inter (`Avalonia.Fonts.Inter`) in `Nx.Shell`; rely on OS color emoji fallback | Consistent Vietnamese typography across desktop/mobile; system fonts handle color emoji natively. |
| Fluent theme + token resource dictionaries; Light/Dark/System via `ThemeVariant` | Matches existing team conventions. Theme changes need no restyle. |
| Code-first `App` class in `Nx.Shell`, central package management, no root `.slnx` (target `.csproj` directly), layered `Directory.Build.props` | Existing repo conventions. |

## Layout

Root namespace `Nx`. There is no root `.slnx` file; build and test target `.csproj` files
directly. Shared packet contracts come from `contracts/Nx.Contracts.*`. Details are in
`reference/solution-layout-and-mvvm.md`.

```
contracts/Nx.Contracts.*   Common (WireProtocol.Version, SharedOpCode), Identity, Chat, Omnichannel, Storage
app/Nx.Socket              Nalix.SDK wrapper, WireHello/WireHelloReply handshake, typed request APIs, reconnect/resume (no UI)
ui/Nx.UI.Core              local store (SQLite), media cache, server registry, discovery+Tenant Registry verify, platform interfaces (no Avalonia)
ui/Nx.UI.ViewModels        CommunityToolkit.Mvvm VMs; depends on Nx.UI.Core only (no Avalonia controls)
ui/Nx.UI.Components        AXAML views, controls, themes, converters, DataTemplates (Avalonia)
app/Nx.Shell               shared Avalonia Application, composition root, FluentTheme, Inter font
app/Nx.Desktop             Windows + macOS head (Native AOT)
app/Nx.Android / app/Nx.iOS   thin mobile heads: lifetime, push, secure store, deep links
tests/app/Nx.Socket.Tests  Nx.Socket unit and protocol tests
tests/app/Nx.UI.Tests      xunit 2.9.x + Avalonia.Headless + Avalonia.Skia view and ViewModel tests
```

## UX shape

- **Wide layout:** server rail | room list | conversation | optional details pane (no separate
  Slack-style thread side pane; replies are inline quote-replies via `ReplyToMessageId` in the
  main timeline, Zalo/Telegram style). This is a 3-pane inbox plus a server rail, at parity with
  the existing Tenant Registry chat.
- **Narrow/mobile:** stack navigation using the same ViewModels.
- **Per-room drafts** are persisted locally and survive restarts.
- **Read-only "oversee" mode:** show a persistent banner that says reads are audited, and hide
  the composer.
- **Omnichannel agent inbox:**
  - Internal-note mode must look strongly different from reply mode, using both color and a
    label. A note must never be sent to a customer by accident.
  - Quick replies open with a `/` trigger.
  - Channel identity (Zalo/Facebook) is shown on every conversation.

## Anti-patterns

- `ObservableCollection.Insert(0, x)` in a loop for history pages. Use a batch insert and one
  anchor restore.
- Auto-scrolling to the bottom when a message arrives while the user has scrolled up. Show a
  "new messages" pill instead.
- Caching presigned URLs as image keys. Key by file id and re-request the URL when it expires.
- Treating a deep link or QR code as trust. It only pre-fills the URL. Full verification still runs.
- Keeping every server connected on mobile. Connect only the foreground server and rely on push
  for the rest.
- Android foreground services or iOS background sockets to "stay online". FCM/APNs are the only
  background channel.
- Mention/emoji autocomplete that replaces text during `TextChanged` while composing.
- Embedding a remote image from markdown. Only Nx file ids render as images.

## Detail reference — load when needed

| Trigger | Reference file |
| :--- | :--- |
| Creating projects, csproj/props, DI/composition, ViewModel patterns, AOT/trim settings, view mapping | `reference/solution-layout-and-mvvm.md` |
| Message list, history paging, scroll anchor, markdown/emoji/images/video, composer, IME matrix | `reference/message-list-and-composer.md` |
| Choose-server flow, discovery document, Tenant Registry check, key pinning, sign-in, multi-server/account, badges | `reference/choose-server-and-multi-server.md` |
| Android/iOS/desktop constraints, lifecycle, push handoff, notifications, deep links | `reference/platform-heads.md` |
| Local DB schema, offline cache, outbox, per-room `highest_mod_seq`, media cache, sign-out retention, wipe | `reference/offline-sync-and-storage.md` |
| Accessibility, theming, localization (vi/en), UI testing | `reference/a11y-theming-testing.md` |

## Open (TBD)

- TBD: Mobile runtime. NativeAOT vs Mono AOT per head (iOS/Android). Decide by measured size and
  startup.
- TBD: Video playback (no built-in Avalonia player). v1 fallback: thumbnail + open in system
  player.
- TBD: Push relay for self-hosted servers. Store-signed apps cannot give their FCM/APNs keys to
  self-hosters, so a central Nx push gateway is needed (the Rocket.Chat gateway / Mattermost
  HPNS lesson). The gateway is owned by the server/push skill.
- TBD: SaaS org→node routing (per-org hostname vs redirect after sign-in).
- TBD: Markdown subset parser (hand-written vs a trimmed Markdig).
