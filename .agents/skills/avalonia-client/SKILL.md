---
name: avalonia-client
description: >-
  Use when designing, writing, or reviewing any Nx client code: the Avalonia 12 app
  for Windows, macOS, Android, iOS, and Browser (WASM). Load it for client solution or
  project layout, ViewModels (CommunityToolkit.Mvvm), XAML or compiled bindings, AOT or
  trimming problems in client heads, the message list (virtualization, history paging,
  scroll anchor, markdown, emoji, image previews), the composer and Vietnamese IME
  (Telex/VNI), the "choose server" flow (discovery, EYC verification, key pinning,
  sign-in), multi-server or multi-account local storage, unread badges, the offline
  cache or sync engine, push handoff (FCM/APNs/desktop), mobile lifecycle, browser
  constraints, accessibility, or theming.
---

# Nx Avalonia Client

One shared codebase, five heads: Windows, macOS, Android, iOS, Browser. Linux is not a target.
Avalonia **12.1.x**, .NET 10, CommunityToolkit.Mvvm **8.4.x**, Nalix.SDK for all app traffic.
Server-side message/room semantics belong to the `chat-domain` skill. Packets and opcodes belong
to the protocol skill. This skill covers only how the client consumes them.

## Non-negotiables

- **All app commands go over Nalix packets.** HTTP is allowed only for: (1) the discovery
  document from the sidecar, (2) presigned upload/download URLs, (3) the EYC registry check and
  the IdP OAuth flow. Never add a client REST call for chat features.
- **Trimming-safe and AOT-safe everywhere.** Desktop heads publish Native AOT. Every head must
  build with zero `IL2xxx`/`IL3xxx` warnings. Do not blanket-suppress them in `NoWarn`. Fix the
  cause or isolate it behind a `[DynamicDependency]` with a written justification.
- **No reflection-based UI plumbing.** Compiled bindings only (default in Avalonia 12). Every
  view and `DataTemplate` declares `x:DataType`. No `ReflectionBinding`, no `Type.GetType`
  view locator, no `ObservableValidator`/DataAnnotations validation (not trim-safe), and no
  reflection-based JSON. Use `System.Text.Json` source-generated contexts.
- **ViewModels never reference Avalonia controls.** No `Control`, no `TopLevel`, no
  `Dispatcher.UIThread` in `Nx.Client.ViewModels`. Platform services go behind interfaces
  (`IUiDispatcher`, `ISecureStore`, `ILauncherService`, `IPushRegistrar`, `INotifier`, ...)
  that each head implements.
- **Keep servers and accounts apart.** Every server+account pair gets its own scope: its own
  Nalix session, SQLite file, media cache, secure-store entries, and messenger. No static
  caches, no `WeakReferenceMessenger.Default` for scoped events, and no ViewModel shared across
  servers. Signing out wipes exactly that scope.
- **Only verified servers.** A server is added only after its discovery document passes EYC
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
  through `IUiDispatcher`, coalesced per frame (~16–50 ms). Never run SQLite, decoding, or
  markdown parsing on the UI thread.
- **No secrets in plain files.** Tokens go only in the OS secure store (DPAPI/Credential
  Manager, Keychain, Android Keystore). The browser has none; see the TBD below.

## Decisions (with rationale)

| Decision | Why |
| :--- | :--- |
| Layered projects: Sdk → Core → ViewModels → UI → heads | Heads stay thin. Logic is testable without UI. Browser/mobile reuse 100% of logic. |
| CommunityToolkit.Mvvm source generators (`[ObservableProperty]` on partial properties, `[RelayCommand]`) | Zero reflection. Generated INPC is trim/AOT-safe. |
| `ListBox`/`ItemsControl` + `VirtualizingStackPanel`, chronological order, explicit anchor management | Built into Avalonia 12 core. `ItemsRepeater` is not in core; verify package status before using it. |
| Messages carry `width/height` (+ TBD blurhash) for media | Reserved sizes keep the virtualizer from jumping during scroll and history paging. |
| One SQLite DB per (server, org, account) | Mirrors Mattermost/Rocket.Chat mobile. Wipe = delete a folder. No cross-tenant joins are possible. |
| Server identity = EYC `serverId`, not URL | URLs change (domain migration). Identity and pinning must not. |
| Per-room sync cursors + outbox with client message id | Idempotent resend after reconnect or resume. Dedupe optimistic echoes (`chat-domain`). |
| Sign-in via system browser + PKCE (never an embedded WebView) | Google blocks embedded WebViews (RFC 8252). It also keeps IdP cookies out of the app. |
| Bundle fonts (Inter + emoji strategy) on Browser | WASM has no system fonts. Vietnamese glyphs and emoji would otherwise render as tofu. |
| Fluent theme + token resource dictionaries; Light/Dark/System via `ThemeVariant` | Matches existing team conventions. Theme changes need no restyle. |
| Code-first `App` class, central package management, `.slnx`, layered `Directory.Build.props` | Existing team conventions. |

## Layout (intended, not yet created)

Root namespace `Nx`. Client projects use the `Nx.Client.*` prefix. Shared packet contracts come
from the protocol skill's contracts project. Details are in `reference/solution-layout-and-mvvm.md`.

```
Nx.Client.Sdk         Nalix session wrapper, typed request APIs, reconnect/resume, sync engine (no UI)
Nx.Client.Core        local store (SQLite), media cache, server registry, discovery+EYC verify, platform interfaces
Nx.Client.ViewModels  CommunityToolkit.Mvvm VMs; depends on Core/Sdk only
Nx.Client.UI          AXAML views, controls, themes, converters, DataTemplates (Avalonia)
Nx.Client.Desktop     Windows + macOS head (Native AOT)
Nx.Client.Android / Nx.Client.iOS / Nx.Client.Browser   thin heads: lifetime, push, secure store, deep links
```

## UX shape

- **Wide layout:** server rail | room list | conversation | optional thread/details pane. This
  is a 3-pane inbox plus a server rail, at parity with the existing EYC chat.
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
- Using `Send(ReadOnlySpan<byte>)` or `TcpSession` in shared code. Both are
  `[UnsupportedOSPlatform("browser")]`. Use `SendAsync` and `WebSocketSession` in code that
  Browser compiles.
- Mention/emoji autocomplete that replaces text during `TextChanged` while composing.
- Embedding a remote image from markdown. Only Nx file ids render as images.

## Detail reference — load when needed

| Trigger | Reference file |
| :--- | :--- |
| Creating projects, csproj/props, DI/composition, ViewModel patterns, AOT/trim settings, view mapping | `reference/solution-layout-and-mvvm.md` |
| Message list, history paging, scroll anchor, markdown/emoji/images/video, composer, IME matrix | `reference/message-list-and-composer.md` |
| Choose-server flow, discovery document, EYC check, key pinning, sign-in, multi-server/account, badges | `reference/choose-server-and-multi-server.md` |
| Browser/Android/iOS/desktop constraints, lifecycle, push handoff, notifications, deep links | `reference/platform-heads.md` |
| Local DB schema, offline cache, outbox, per-room cursors, media cache, wipe/retention | `reference/offline-sync-and-storage.md` |
| Accessibility, theming, localization (vi/en), UI testing | `reference/a11y-theming-testing.md` |

## Open (TBD)

- TBD: Browser token storage (no secure store). Leading option: non-extractable WebCrypto key +
  IndexedDB with a short session TTL.
- TBD: Browser local cache (IndexedDB vs OPFS-SQLite vs memory-only for v1).
- TBD: Mobile runtime. NativeAOT vs Mono AOT per head (iOS/Android). Browser: interpreter+trim vs
  WASM AOT. Decide by measured size and startup.
- TBD: Video playback (no built-in Avalonia player). v1 fallback: thumbnail + open in system
  player / browser `<video>`.
- TBD: Emoji rendering on Browser (bundled color font subset vs image sprites).
- TBD: Push relay for self-hosted servers. Store-signed apps cannot give their FCM/APNs keys to
  self-hosters, so a central Nx push gateway is needed (the Rocket.Chat gateway / Mattermost
  HPNS lesson). The gateway is owned by the server/push skill.
- TBD: SaaS org→node routing (per-org hostname vs redirect after sign-in).
- TBD: Markdown subset parser (hand-written vs a trimmed Markdig).
