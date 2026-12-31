# 762 — Coming back to the app checks the connection at once

> **Type:** feat
> **Scope:** `socket`
> **Depends on:** none. 751 also edits `SocketWorkspaceSession.Connection.cs`; keep your edit there small
> **Declared paths:**
> - `socket/Nx.Socket.Sessions/`, `socket/Nx.Socket/Connection/`, `socket/Nx.Socket/Abstractions/`
> - `app/Nx.Shell/Services/Connection/`, `app/Nx.Shell/Services/Session/SocketWorkspaceSession.Connection.cs`, `SocketWorkspaceSession.LocalData.cs`
> - `ui/Nx.UI.Core/Abstractions/` (one new optional interface)
> - `ui/Nx.UI.ViewModels/Shell/AppShellViewModel.cs` (`SetAppInFront` only), `AppShellViewModel.LocalData.cs`
> - `tests/socket/`, `tests/app/`

## Context

The owner finds the app not smooth on phones (2026-12-31). One cause: after the app was in the background nothing wakes the connection, so a member looks at old data for seconds.

## Findings (master 08b46034)

- `SetAppInFront` (`AppShellViewModel.cs:586`) checks the local data, the lock and the updates. It never touches a session.
- `SessionLifecycle.RunLoopAsync` looks every 3 s, waits 1 to 4 s after a drop and up to 60 s after failures (`ReconnectBackoff.cs`).
- A link that died in the background still says `IsConnected` until the keep-alive gives up: 15 s interval, 5 s timeout, 3 misses (`SocketSession.cs:102-104`). `ISessionTransport` has no way to ask. `Nalix.SDK` 14.4.7 documents `PingExtensions.PingAsync`; check what it does and that it is safe beside other requests.
- After 15 minutes without a connection the account is closed and held (`_closed`, `_waitingForGate`), and its session waits in another place: the back-off, the pause of `ResumeClosedAsync`, or the `TryAgain` delay in `SocketWorkspaceSession.LocalData.cs`, which ignores `_localDataPulse`. These accounts need the check most.

## Tasks

1. A "check now" on `SessionLifecycle` that acts **inside** its own loop, never beside it: connected, one ping with a short limit (about 3 s), and no answer counts as a drop that is followed by an attempt without a wait; waiting, the wait ends and one attempt follows. An attempt that is running stays the only one.
2. The ping goes through `SocketSession` and `SocketSessionTransport` to `ISessionTransport`. `Nalix.SDK` stays in `socket/Nx.Socket` (D1). An unexpected answer of the ping must not end the session.
3. The session offers it through a new optional interface in `Nx.UI.Core`, probed with `is`, so that the many test sessions need no change.
4. `SetAppInFront(true)` calls it, after `CheckLocalData` and `EvaluateIdleLock`, for every live account that is not being closed **and** every held one. The pauses of `ResumeClosedAsync` and of `TryAgain` end on it too.
5. At most one forced check per account in 5 s. The back-off and its jitter stay as they are for drops while the app is in front, so a restart of the server does not bring all clients at once. A forced attempt that fails goes on with the back-off where it was; it does not reset it.
6. Nothing happens for a session that is rejected, signed out, or whose server key changed (D2). D17 stays: the check opens no data and does not move the 15 minutes.
7. On a desktop the same call follows the window: check that switching windows often stays within task 5 and causes no visible "đang kết nối lại".

Out of scope: a callback when the network returns.

## Definition of done

- Tests on a fake clock: in a wait of 60 s the attempt follows without clock time; ten returns within 5 s give one attempt; a dead link is noticed within the limit; a live link stays and nothing is announced; no attempt after rejection, sign-out or a changed key; never two attempts at once; a held account in each of its three waits is reached; an account under closing is left alone.
- The existing reconnect, restore and local data tests pass with their expectations unchanged.
- UI tests, socket tests and `tests/architecture/Nx.Architecture.Tests` pass. A draft pull request with green `CI gate` (the emulator job runs for these paths).
