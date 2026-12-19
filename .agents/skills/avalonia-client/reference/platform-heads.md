# Platform heads: constraints, lifecycle, push, notifications

Heads are thin. Each one implements `Nx.UI.Core`'s platform interfaces and sets up the
lifetime. Nothing else goes there.

| Interface (`Nx.UI.Core`) | Windows | macOS | Android | iOS |
| :--- | :--- | :--- | :--- | :--- |
| `ISecureStore` | DPAPI (CurrentUser) or Credential Manager | Keychain | Android Keystore-wrapped key + encrypted prefs | Keychain (`AfterFirstUnlockThisDeviceOnly`) |
| `IPushRegistrar` | none (live connection) | none (live connection) | FCM token | APNs token |
| `INotifier` | Toast (AppUserModelID) | UNUserNotificationCenter | NotificationManager channels | UNUserNotificationCenter |
| `IOAuthBroker` | loopback listener + system browser | loopback + system browser | Custom Tabs + redirect | ASWebAuthenticationSession |
| `IDeepLinkSource` | protocol registration `nx:` | URL scheme / `ActivationKind.OpenUri` | intent filter | URL scheme |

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
  - Payload: `{ s: scopeKey-or-serverId-hash, o: organizationId, r: roomId, m: messageId, k: kind, b: badge }`.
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
