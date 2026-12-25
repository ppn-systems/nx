# 613 — a closed session stays closed, and the unused resume path goes

- **Type:** fix (with a small removal)
- **Scope:** socket transport
- **Depends on:** 607 (PR 784), merged. Start from `origin/master`.
- **Declared paths:**
  - `socket/Nx.Socket/Connection/SocketSession.cs`
  - `tests/socket/Nx.Socket.Tests/**`
  - `tests/server/Nx.Host.Tests/WireHelloWebSocketIntegrationTests.cs`

## Findings (read on `origin/master` 5874352a and Nalix v14.4.5; nothing was reproduced)

1. **Closing while a connect is under way can leave a connection open.** `DisposeAsync` does not wait for `_connectGate`. It disconnects and disposes the `_session` it sees. `ConnectAndNegotiateAsync` checks `_disposed` only before it waits for the gate; `RenewConnectionAsync` then puts a new `WebSocketSession` in `_session` and connects it. If the dispose came just before that swap, nobody owns the new connection: it finishes the handshake and the hello, `_negotiated` is set, and it stays open with its keep-alive until the process ends. A second connect that was waiting at the gate behaves the same. `DisposeAsync` also disposes the gate, so the running connect ends in an `ObjectDisposedException` from `Release()` in its `finally`, which hides its real result.
2. **Nalix session resume can never happen.** Since 607 each connect uses a new `WebSocketSession`. Nalix keeps the resume token and secret in that object (`SessionState`), so `HasResumeState` is always false and `ConnectWithResumeAsync` is connect plus `HandshakeAsync`, exactly what the probe branch writes out. `ResumeEnabled` and `ResumeFallbackToHandshake` have no effect. (The app's own sign-in resume with a stored token is something else and stays.)

## Decided

- After `DisposeAsync` completed, no connection of this session is open, whatever was under way; none is opened afterwards. A connect that was under way or waiting ends with one clear outcome for its caller (its own cancellation, or `ObjectDisposedException`), never with an error about the gate and never with success.
- Dispose does not wait for a server that does not answer: it ends a running connect instead of waiting for the hello timeout. Two disposes at the same time are fine.
- **The dial is the exception** (coordinator decision, 2026-12-24). Nalix v14.4.5 has no public way to end a dial, and Nx does not reach into its private members. Nx never waits for a dial it no longer wants and never uses one: a cancel or dispose ends the attempt for its caller at once, and that `WebSocketSession` goes to a background close that awaits its `DisposeAsync`. So `DisposeAsync` returns also during a stalled dial; such a leftover gets no handshake and no hello, is closed as soon as it opens, and otherwise ends at Nalix's connect timeout. A later connect does not wait for it, and the background close leaves no unobserved exception. Tests: an upgrade let through after dispose is closed without a frame; dispose and a caller's cancel return while it is held; a new connect succeeds meanwhile.
- `IsNegotiated` and `IsAuthenticated` are false after dispose.
- One way to connect for both kinds of session: `ConnectAsync`, then `HandshakeAsync`. The two resume options are set off or left out, whichever leaves resume off explicitly with Nalix's defaults in v14.4.5; check the defaults.
- The key rules of 607 stay: nothing of the app is sent before the hello succeeded, a pinned key stays strict (D2), and the marks `ServerKeyMismatch` sets do not change.

## Definition of done

- [ ] Tests with a real local WebSocket server (the helpers of 607 fit) for a dispose: before the swap, during connect, during the handshake, during the hello, and with a second connect waiting. Each shows that the server sees every connection closed and that the caller gets the outcome above. Steer the order with signals, not with waits.
- [ ] Dispose during a stalled handshake or hello returns well before that timeout.
- [ ] Reconnect on one session, subscriptions after it, and the wrong-key tests still pass unchanged.
- [ ] No use of Nalix resume is left in `socket/`.
- [ ] Each test fails when its production line is reverted.

## Constraints

- No public API change of `ISocketSession`. No sleep-based tests. Nalix itself is not changed.

## Verification

`Nx.Socket.Tests`, `Nx.Socket.Sessions.Tests`, `Nx.Host.Tests` without `Category=Integration` where Docker is missing, `Nx.Wasm`-side tests that use the socket, and `Nx.Architecture.Tests`.

## Out of scope

Automatic reconnect, keep-alive values, the app's sign-in resume, `SessionLifecycle`.
