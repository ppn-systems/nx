# Client SDK lifecycle (Avalonia: Windows, macOS, Android, iOS, Browser WASM)

Verified against `src/Nalix.SDK/Transport/*` (`TcpSession`, `WebSocketSession`, `TransportSession`,
`Internal/ReconnectSupervisor.cs`), `Options/TransportOptions.cs`, `Options/WebSocketTransportOptions.cs`,
`samples/BlazorWasm/BlazorWasm.Client/Services/NalixClient.cs` (proves Nalix.SDK + handshake run in .NET WASM; its
comment "no built-in auto-reconnect" is stale — `WebSocketSession` now has the supervisor).

## Layering (rule)

- `Nx.Client.Sdk` (shared, trimming/AOT-safe, no Avalonia reference): `INxConnection` (state, `RequestAsync`-style typed
  calls returning `NxResult<T>`, event streams of immutable Nx models). Only `Nx.Client.Sdk.Transport` references
  `Nalix.SDK`.
- ViewModels consume `INxConnection` + domain client services; they never see `TransportSession`, packets, or
  `IDisposable` subscriptions.
- One `INxConnection` per signed-in server account (multi-server/multi-account = multiple instances). Lifetime =
  app session, owned by the composition root, disposed on sign-out/server switch.

## Session construction

```csharp
TransportOptions t = new()
{
    Address = server.Host,
    Port = server.TcpPort,
    ServerPublicKey = server.PinnedPublicKeyHex,  // from the EYC-verified server record, never user input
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

TransportSession session = OperatingSystem.IsBrowser()
    ? new WebSocketSession(t, new WebSocketTransportOptions { Path = "/ws/", UseTls = true })
    : new TcpSession(t);                          // [UnsupportedOSPlatform("browser")]; guard keeps CA1416 + trimming happy
```

- `OperatingSystem.IsBrowser()` guard is mandatory around `TcpSession`; Browser must use `wss` (`UseTls = true`) —
  an HTTPS page cannot open `ws://`, and the browser owns TLS validation.
- Native WSS fallback: after 2 consecutive TCP connect failures (not handshake/pin failures), rebuild the session as
  `WebSocketSession` to the record's `wss` endpoint; retry TCP on next app start. Pin failures never fall back.
- `TimeSyncEnabled` (default true) gives a server clock offset; use it for "x minutes ago" and typing expiry, never
  for ordering (ordering = server sequence numbers).

## Connection state machine (exposed to UI)

`Idle → Connecting → Handshaking → Hello → Ready ⇄ Reconnecting → (Ready | Rejected | SignedOut)`; `Disposed` terminal.

| Transition | Trigger |
| :--- | :--- |
| Idle → Connecting | `StartAsync()` after server selected and pinned key loaded |
| Handshaking → Hello | `ConnectWithResumeAsync()` / `HandshakeAsync()` succeeded |
| Hello → Ready | `NxWelcome.Status == Ok` and negotiated version set; then fire `Sync(since)` |
| Ready → Reconnecting | `OnDisconnected` without intentional disconnect |
| Reconnecting → Ready | supervisor resumed/re-handshook, hook re-sent NxHello, `OnReady` raised |
| any → Rejected | `NxReject` (upgrade/suspended) or pin failure — stop supervisor (`DisconnectGracefullyAsync`) |
| any → SignedOut | `AuthState` Revoked / refresh failed |

## Ordered lifecycle

1. Register subscriptions **before** connecting (`On<T>()` for every push type) and keep every returned `IDisposable`
   in one `CompositeSubscription`-style holder (`NALIX116`). Disposing the holder is part of `DisposeAsync`.
2. Set `session.OnResumedAsync` and `session.OnReauthenticateAsync` to the same `SendHelloAsync` (+ group-independent
   `Sync`). The first connect is **not** supervised: call connect + hello yourself, guarded by a single-flight gate.
3. Connect: `await session.ConnectWithResumeAsync(ct)` (falls back to handshake), then `SendHelloAsync`.
4. Use: typed calls via `RequestAsync<TResponse>(request, RequestOptions.Default.WithTimeout(ms), ct)`; fire-and-forget
   only for ephemeral signals (typing) via `SendAsync`.
5. Teardown: `DisconnectGracefullyAsync()` (sends control frame, marks intentional so the supervisor stops) → dispose
   subscriptions → `DisposeAsync()`.

- Push callbacks: `On<T>(handler)` disposes the packet after the handler (`disposeAfter = true`). Copy into an immutable
  Nx model inside the callback, then publish to the SDK's event stream. Do no UI work in the callback.
- UI thread: leave `TransportOptions.Dispatcher` null. The SDK raises events off-thread; ViewModels marshal with
  `Dispatcher.UIThread.Post`. In Browser WASM (single-threaded unless WASM threads are enabled) the same code runs on
  the one thread — keep callbacks short and non-blocking.
- Caller cancellation surfaces as `OperationCanceledException` (never wrapped); map it to "cancelled", not "offline".
- `RequestAsync` while reconnecting waits for `OnReady` (bounded by its timeout). A request in flight when the socket
  drops fails with `NetworkException` and is **not** replayed — the Nx outbox (chat-domain skill) re-sends sends that
  carry a client message ID; everything else is surfaced as failed.
- Retry (`RequestOptions.WithRetry`) only for read-only requests. Never for send/edit/recall/reaction toggles.
- Server `Directive` FAIL is not surfaced by `RequestAsync` (verify). `Nx.Client.Sdk.Transport` subscribes to Nalix
  `Directive` and fails the matching pending Nx call by `SequenceId`/opcode (`arg2`) to avoid waiting for timeout.
  TBD: propose an upstream Nalix SDK change instead.
- Verify no deadlock: `SendHelloAsync` inside `OnResumedAsync`/`OnReauthenticateAsync` calls `RequestAsync` while the
  supervisor defers readiness; the session is connected at that point so the ready-wait is skipped. Cover with a test.

## Platform lifecycle

| Platform | Background/foreground | Nx rule |
| :--- | :--- | :--- |
| iOS | Sockets suspended/killed shortly after backgrounding | On background: `DisconnectGracefullyAsync` after a short grace; rely on APNs (no message text). On foreground: start immediately, skip backoff. |
| Android | Socket may live briefly; Doze kills it | Same as iOS with FCM; no foreground service for chat in v1. |
| Windows/macOS | Long-lived; sleep/wake and network changes | On resume-from-sleep or network-change event: if not `Ready` within 2 s, force a fresh connect. |
| Browser | Tab throttling of timers; tab close | Keepalive may stretch in hidden tabs; on `visibilitychange` → visible, verify `Ready` and reconnect immediately if not. Desktop notifications via the browser API. |

- TBD: Nalix SDK has no public "reconnect now / reset backoff" API (verify). Interim: on foreground/network-up, if the
  supervisor is mid-backoff, dispose the session and build a new one (subscriptions re-registered by the holder).
- Session resume across app restarts: not supported — `SessionState` (secret + token) stays in memory only. Never
  persist the Nalix secret to disk; app restart = full handshake + NxHello with the Nx session token from secure storage.

## Server selection & pinning (client side of anti-fake-server)

- The pinned key, host, ports, and protocol range come only from the EYC-verified server record obtained through the
  discovery flow (owned by `identity-and-deployment`; screen in `avalonia-client`). Store it per server in platform
  secure storage.
- Handshake proof failure with a pinned key = possible MITM or rotation: refresh the record from EYC once; if the key
  changed and EYC vouches for it, retry; otherwise go to `Rejected` with a clear security message. No "trust anyway".
