# Client SDK lifecycle (Avalonia: Windows, macOS, Android, iOS)

Verified against Nalix `src/Nalix.SDK/Transport/*` (`WebSocketSession`, `TransportSession`,
`Internal/ReconnectSupervisor.cs`), `Options/TransportOptions.cs`, and `Options/WebSocketTransportOptions.cs`.
Supported client platforms are **Windows, macOS, Android, and iOS only** (the chat client has no Browser WASM head; the admin portal under `wasm/` is Blazor WebAssembly).

## Layering (rule)

- `client/Nx.Socket` (shared, trimming/AOT-safe, no Avalonia reference): `Nalix.SDK` wrapper exposing `INxConnection`
  (state, `RequestAsync`-style typed calls returning `NxResult<T>`, event streams of immutable Nx models). Only
  `Nx.Socket` references `Nalix.SDK`.
- `ui/Nx.UI.ViewModels`, `app/Nx.Shell`, and platform heads (`app/Nx.{Desktop,Android,iOS}`) consume `INxConnection` +
  domain client services; they never see `TransportSession`, packets, or `IDisposable` subscriptions.
- One `INxConnection` per signed-in server account (multi-server/multi-account = multiple instances). Lifetime =
  app session, owned by the composition root, disposed on sign-out/server switch.

## Session construction (`Nx.Socket`)

```csharp
TransportOptions t = new()
{
    Address = server.Host,
    Port = server.WsPort,                         // 443 in production (wss://host/ws/)
    ServerPublicKey = server.PinnedPublicKeyHex,  // from the Tenant Registry-verified server record, never user input
    AllowTofu = false,
    PersistTofuKey = false,
    EncryptRequestsByDefault = true,              // server handlers require [PacketEncryption(true)]
    ResumeEnabled = true,
    ResumeFallbackToHandshake = true,
    AutoReconnectEnabled = true,
    ReconnectBaseDelayMillis = 1_000,
    ReconnectMaxDelayMillis = 30_000,
    ReconnectMaxAttempts = 0,                     // 0 = unlimited (verified in TransportOptions)
    KeepAliveIntervalMillis = 20_000,             // default 0 = off; server reaps idle at 60 s
    KeepAliveMissThreshold = 2,
    ConnectTimeoutMillis = 10_000,
};

WebSocketTransportOptions ws = new()
{
    Path = "/ws/",
    UseTls = true,
};

// Sole realtime transport across Windows, macOS, Android, and iOS:
TransportSession session = new WebSocketSession(t, ws);
```

- `WebSocketSession` (connecting to `MapWebSocket<DefaultProtocol>()` on `/ws/`) is the **sole** realtime
  transport across all 4 client platforms (Windows, macOS, Android, iOS) — works uniformly through Cloudflare
  Tunnel, L7 proxies, firewalls, and mobile NATs.
- `TimeSyncEnabled` (default true) gives a server clock offset; use it for "x minutes ago" and typing expiry, never
  for ordering (ordering = server sequence numbers).

## Connection state machine (exposed to UI)

`Idle → Connecting → Handshaking → Hello → Authenticating → Ready ⇄ Reconnecting → (Ready | Rejected | SignedOut)`; `Disposed` terminal.

| Transition | Trigger |
| :--- | :--- |
| Idle → Connecting | `StartAsync()` after server selected and pinned key loaded |
| Handshaking → Hello | `ConnectWithResumeAsync()` / `HandshakeAsync()` succeeded |
| Hello → Authenticating | `WireHelloReply.Status == WireHelloStatus.Ok`; proceed to sign-in / session token auth (`IdentityOpCode`) |
| Authenticating → Ready | Auth succeeded; fire `Sync(since)` |
| Ready → Reconnecting | `OnDisconnected` without intentional disconnect |
| Reconnecting → Ready | supervisor resumed/re-handshook, hook re-sent `WireHello` + re-validated auth, `OnReady` raised |
| any → Rejected | `WireHelloStatus.VersionMismatch`, org/server rejection, or pin failure — stop supervisor (`DisconnectGracefullyAsync`) |
| any → SignedOut | Token expired/revoked / refresh failed |

## Ordered lifecycle

1. Register subscriptions **before** connecting (`On<T>()` for every push type) and keep every returned `IDisposable`
   in one `CompositeSubscription`-style holder (`NALIX116`). Disposing the holder is part of `DisposeAsync`.
2. Set `session.OnResumedAsync` and `session.OnReauthenticateAsync` to the same `SendWireHelloAndAuthAsync` (+ `Sync`).
   The first connect is **not** supervised: call connect + `WireHello` + auth yourself, guarded by a single-flight gate.
3. Connect: `await session.ConnectWithResumeAsync(ct)` (falls back to handshake), then `SendWireHelloAsync` (`WireHello`
   with `WireProtocol.Version`, `ClientPlatform`, `Build`), then auth (`IdentityOpCode`).
4. Use: typed calls via `RequestAsync<TResponse>(request, RequestOptions.Default.WithTimeout(ms), ct)`; fire-and-forget
   only for ephemeral signals (typing) via `SendAsync`.
5. Teardown: `DisconnectGracefullyAsync()` (sends control frame, marks intentional so the supervisor stops) → dispose
   subscriptions → `DisposeAsync()`.

- Push callbacks: `On<T>(handler)` disposes the packet after the handler (`disposeAfter = true`). Copy into an immutable
  Nx model inside the callback, then publish to `Nx.Socket`'s event stream. Do no UI work in the callback.
- UI thread: leave `TransportOptions.Dispatcher` null. `Nx.Socket` raises events off-thread; ViewModels marshal with
  `Dispatcher.UIThread.Post`.
- Caller cancellation surfaces as `OperationCanceledException` (never wrapped); map it to "cancelled", not "offline".
- `RequestAsync` while reconnecting waits for `OnReady` (bounded by its timeout). A request in flight when the socket
  drops fails with `NetworkException` and is **not** replayed — the Nx outbox (`chat-domain` skill) re-sends sends that
  carry a client message ID; everything else is surfaced as failed.
- Retry (`RequestOptions.WithRetry`) only for read-only requests. Never for send/edit/recall/reaction toggles.
- Server `Directive` FAIL is not surfaced by `RequestAsync` (verify). `Nx.Socket` subscribes to Nalix
  `Directive` and fails the matching pending Nx call by `SequenceId`/opcode (`arg2`) to avoid waiting for timeout.
- Verify no deadlock: `SendWireHelloAsync` inside `OnResumedAsync`/`OnReauthenticateAsync` calls `RequestAsync` while the
  supervisor defers readiness; the session is connected at that point so the ready-wait is skipped. Cover with a test in
  `Nx.Socket.Tests`.

## Platform lifecycle

| Platform | Background/foreground | Nx rule |
| :--- | :--- | :--- |
| iOS | Sockets suspended/killed shortly after backgrounding | On background: `DisconnectGracefullyAsync` after a short grace; rely on APNs (no message text). On foreground: start immediately, skip backoff. |
| Android | Socket may live briefly; Doze kills it | Same as iOS with FCM; no foreground service for chat in v1. |
| Windows/macOS | Long-lived; sleep/wake and network changes | On resume-from-sleep or network-change event: if not `Ready` within 2 s, force a fresh connect. |

- Note: Nalix SDK has no public "reconnect now / reset backoff" API (verify). Interim: on foreground/network-up, if the
  supervisor is mid-backoff, dispose the session and build a new one (subscriptions re-registered by the holder).
- Session resume across app restarts: not supported — `SessionState` (secret + token) stays in memory only. Never
  persist the Nalix secret to disk; app restart = full handshake + `WireHello` + auth with the Nx session token from secure storage.

## Server selection & pinning (client side of anti-fake-server)

- The pinned key, host, and ports come only from the Tenant Registry-verified server record obtained through the
  discovery flow (`/.well-known/nx-chat` on `Nx.Sidecar`, owned by `identity-and-deployment`; screen in `avalonia-client`).
  Store it per server in platform secure storage.
- Handshake proof failure with a pinned key = possible MITM or rotation: refresh the record from Tenant Registry once; if the key
  changed and Tenant Registry vouches for it, retry; otherwise go to `Rejected` with a clear security message. No "trust anyway".
