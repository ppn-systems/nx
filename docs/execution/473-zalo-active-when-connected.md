# 473 — A Zalo account is active only once its listener is connected

> **Type:** fix
> **Scope:** satellites
> **Depends on:** nothing
> **Declared paths:**
> - `satellites/Nx.Connector.Zalo/Runtime/**`, `satellites/Nx.Connector.Zalo/Internal/**` (logging)
> - `tests/satellites/Nx.Connector.Zalo.Tests/**`
> - `.agents/skills/omnichannel/**` only if a line there becomes wrong

Read the `omnichannel` skill first.

## Findings

Read on `master` at 853dc4ee and in the public `ppn-systems/zalo.net` at 6943888.

- `ZaloAccountRuntime.RunAsync` queues `ZaloConnectionStatus.Connected` itself, before it calls `RunWithReconnectAsync`. The account is stored as `Active`, and outbound jobs may start, before any listener is connected.
- The library reports the real thing: `RunWithReconnectAsync` logs in, raises `Reconnecting`, and `ZaloWsListener.RunAsync` raises `Connected` after `ClientWebSocket.ConnectAsync` returned.
- `ConnectAsync` gets only the stop token. If the server or a proxy accepts the connection and never answers the upgrade, nothing ends it: no status, no exception. The account stays `Degraded` ("reconnecting"), its jobs stay pending, no message arrives, and the supervisor does nothing because the runtime is still running.
- After a lost connection the library waits up to about 62 s between two attempts and raises `Reconnecting` before the wait and again after its next login.

The last two points come from reading the code. Prove them with a test before you change anything.

## Tasks

1. The account becomes `Active` only when the library reports `Connected`. Remove the status the runtime makes up. The first connection of a run must still start the same backfill as now, once.
2. A run that has not been connected for a fixed time without any sign of progress from the library ends as a fault, like a listener that failed: listener cancelled, account degraded with an existing reason code, restart by the supervisor after its delay. Choose the limit above the library's longest normal silence and write down in the code how it follows from it. Use the `TimeProvider`.
3. An account that is connected and quiet is never ended by this.

## Constraints

- No second listener for one Zalo account while the first may still run: the existing draining rule covers a listener that ignores its cancellation. Keep it.
- A terminal status (session expired, duplicate connection) still wins over the time limit, and a stop is not a fault.
- No new environment variable, no wire, SQL or reason-code change. No account id beyond what the logs carry now, and no personal data.
- Tests that relied on the made-up status raise `Connected` as the library does. No assertion is loosened.

## Definition of done

- [ ] Test: listener started, nothing reported: the account is not stored as active and `CanSend` is false; after `Connected` both change
- [ ] Test: no `Connected` within the limit: the listener is cancelled, the state is degraded, and the supervisor starts a new run later. Fails on `master`
- [ ] Test: repeated attempts that each report progress, with the library's longest wait between them, are not ended
- [ ] Test: connected and silent for a day: still running
- [ ] Test: `session_expired` just before the limit ends in `needs_relogin`
- [ ] Every command below exits `0`

## Verification

Build and test `tests/satellites/Nx.Connector.Zalo.Tests` and `tests/architecture/Nx.Architecture.Tests` as `AGENTS.md` describes, and build `satellites/Nx.Connector.Zalo`.

## Out of scope

- Changes in `Zalo.Net`, and a connection that opened and then goes dead without closing.
