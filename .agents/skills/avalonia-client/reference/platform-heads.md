# Platform heads: constraints, lifecycle, push, notifications

Heads are thin. Each one implements Core's platform interfaces and sets up the lifetime. Nothing
else goes there.

| Interface (Core) | Windows | macOS | Android | iOS | Browser |
| :--- | :--- | :--- | :--- | :--- | :--- |
| `ISecureStore` | DPAPI (CurrentUser) or Credential Manager | Keychain | Android Keystore-wrapped key + encrypted prefs | Keychain (`AfterFirstUnlockThisDeviceOnly`) | TBD (WebCrypto non-extractable key + IndexedDB) |
| `IPushRegistrar` | none (live connection) | none (live connection) | FCM token | APNs token | none in v1 (TBD Web Push) |
| `INotifier` | Toast (AppUserModelID) | UNUserNotificationCenter | NotificationManager channels | UNUserNotificationCenter | Web Notifications API via `[JSImport]`, tab must be open |
| `IOAuthBroker` | loopback listener + system browser | loopback + system browser | Custom Tabs + redirect | ASWebAuthenticationSession | redirect/popup |
| `IDeepLinkSource` | protocol registration `nx:` | URL scheme / `ActivationKind.OpenUri` | intent filter | URL scheme | URL query on load |

## Desktop (Windows, macOS)

- Native AOT single executable per RID. Trim warnings are build errors.
- **Close-to-tray** (Windows) / keep running in the dock (macOS) is user-configurable.
  - The connection stays alive while minimized; that is how desktop gets notifications. There is
    no FCM/APNs on desktop.
  - `INotifier` shows the sender + room name, never the message preview if the user enabled
    "hide content", which is the default on shared machines (TBD default).
- **Single instance:** a second launch forwards its deep link to the first instance.
- **Windows:** register the AUMID and `nx:` protocol in the installer (TBD: MSIX vs installer).
  Test with UniKey/EVKey running.
- **macOS:** notarized, hardened runtime. The Keychain access group is per app. The `nx:` URL
  scheme arrives via the `IActivatableLifetime.Activated` event with `ActivationKind.OpenUri`.
  Verify the event args type in Avalonia source.

## Android

- `IActivatableLifetime` (via `Application.TryGetFeature<IActivatableLifetime>()`) raises
  `Deactivated`/`Activated` with `ActivationKind.Background`.
- **On background:**
  1. Flush drafts and outbox to SQLite immediately.
  2. Keep the socket for a short grace period (TBD ~30 s).
  3. Then `DisconnectGracefullyAsync()`.
- **On foreground:** `ConnectWithResumeAsync()`, then per-room cursor sync for the open room
  first, then the room list.
- No foreground service, no persistent socket in the background. FCM is the only background
  channel (battery, Play policy).
- **FCM:**
  - Use **data messages**, not notification messages, so the app controls rendering.
  - Payload: `{ s: scopeKey-or-serverId-hash, o: orgId, r: roomId, m: messageId, k: kind, b: badge }`.
    No text, no sender name.
  - The handler builds a local notification titled "New message" / "New mention", or uses room
    and sender names resolved from the local cache if present. The cache is local data, so this
    stays within the "no text in payload" rule.
  - Never fetch message bodies in the background handler for v1 (TBD).
- **Notification channels:** `dm`, `mentions`, `channels`, `omnichannel`. The user can tune each
  in OS settings. Request POST_NOTIFICATIONS at first sign-in.
- **Tapping a notification** opens `scope → room → message` through the same jump-to-message
  path as search.
- **Insets:** use `IInsetsManager.SafeAreaPadding` and edge-to-edge. Use `IInputPane`
  (`State`, `OccludedRect`, `StateChanged`) to lift the composer above the soft keyboard.
  Never hard-code offsets.

## iOS

- Same lifetime rules as Android. iOS suspends quickly. Treat `Deactivated(Background)` as
  "persist everything now".
- **APNs:**
  - Use `alert` pushes with a generic localized body ("Tin nhắn mới" / "New message"),
    `thread-id` = room, and `badge` = global total from the server/gateway.
  - Custom data carries the same opaque IDs as Android.
  - TBD: a Notification Service Extension to swap in locally cached room/sender names. It is a
    separate tiny extension target; verify .NET iOS support and its memory limit.
- **Keychain:** use `AfterFirstUnlockThisDeviceOnly` so tokens never sync to iCloud or migrate
  to a new device.
- **Requirements:** a privacy manifest (`PrivacyInfo.xcprivacy`) is required, and the
  photo/camera usage strings must be in Vietnamese and English.
- **Runtime:** AOT is mandatory (no JIT). Keep reflection-free (see the layout reference).

## Browser (WASM)

- **Transport:**
  - `WebSocketSession` only. `TcpSession` is `[UnsupportedOSPlatform("browser")]`, as is
    `WebSocketSession.Send(ReadOnlySpan<byte>)`. Use the async APIs.
  - `WebSocketTransportOptions { UseTls = true, Path = <from discovery>, SubProtocol = "nalix.v1" }`.
    Verify the subprotocol against the server binding.
  - The browser WebSocket has no custom headers and no client certificates. All auth happens
    inside Nalix packets.
- **Threading:**
  - Start single-threaded (no `WasmEnableThreads`). Threads need COOP/COEP cross-origin
    isolation headers, complicate JS interop, and add risk to browser IME composition.
  - Long work (markdown parse of a large page, image decode) must be chunked or yield
    (`await Task.Yield()`) so input stays responsive.
  - Revisit threads only with measurements.
- **Bundle size and startup:**
  - Publish trimmed. Remove pdb/xml.
  - Enable Brotli precompression on the static host. Set long-cache immutable headers on
    fingerprinted assets.
  - Show an HTML splash (`index.html`) until Avalonia renders.
  - Budget TBD (e.g. ≤ 15 MB compressed first load, ≤ 4 s to the room list on a mid laptop).
    Measure every release.
  - Keep fonts lean. Inter is required. The emoji strategy is TBD.
- **Storage:**
  - There is no file system. Use IndexedDB/OPFS via `[JSImport]` or memory-only (TBD).
  - The tokens TBD is listed in the table above.
  - Always handle "storage evicted" by falling back to full re-sync and re-sign-in.
- **Notifications:** Web Notifications only while a tab is open. Request permission from a user
  gesture. There is no push when the tab is closed in v1. Update the title and favicon for unread
  counts.
- **Files:**
  - Downloads use presigned GET via an anchor download, or `window.open` for media.
  - Uploads use the storage-provider APIs (`IStorageProvider`) and PUT via `fetch`, which needs
    CORS on the bucket.
- **CSP:** the host page ships a strict Content-Security-Policy. `connect-src` covers the
  server(s), the sidecar, EYC, and the bucket origins. Self-hosted servers are user-added, so CSP
  may need `wss:`/`https:` broadly. TBD with security.

## Push handoff (all mobile)

- **Token registration** happens per scope over a Nalix packet:
  `{ platform, token, appVersion, locale }`. Re-register on token refresh and on every sign-in.
- Self-hosted servers cannot hold the store app's FCM/APNs credentials. Pushes go
  server → Nx push gateway → FCM/APNs (TBD, owned by the push/server skill). The client is
  unaffected beyond the payload contract.
- **Routing:** the payload's scope identifier selects the target `ServerScope` on tap. If that
  scope no longer exists locally (signed out), drop the notification and best-effort unregister.
- **Foreground behavior:** when the app is in the foreground and the room is open, suppress the
  OS notification and let the live stream update the UI.
