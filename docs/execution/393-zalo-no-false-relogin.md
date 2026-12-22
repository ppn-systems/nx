# 393 — Do not force a new QR login after a passing fault

> **Type:** fix
> **Scope:** satellites
> **Depends on:** none
> **Declared paths:**
> - `satellites/Nx.Connector.Zalo/Runtime/**`
> - `tests/satellites/Nx.Connector.Zalo.Tests/**`: only runtime, supervisor and backfill tests and their doubles

## Context

A short database or network fault can mark a Zalo account as "log in again". Somebody must then scan a QR code although the session is still valid.

## Findings

- Verified: `ZaloAccountRuntime.RunAsync` turns every exception that is not a stop into `EnterTerminalAsync("listener_failed")`, which needs a new login.
- Verified: `ReadStatusesAsync` catches only cancellation. One failed state write ends status handling for the rest of the run.
- Verified: after `RunWithReconnectAsync` returns without a terminal status the account becomes terminal with `listener_stopped`; a lost status event has the same result.
- Hypothesis: the supervisor starts a stopped runtime again on its next sweep.
- Hypothesis: `ZaloBackfillCoordinator` has two identical loops over results and an unused trigger parameter.

## Tasks

1. Only a refused login, an expired session, a duplicate connection and unreadable session material are terminal. Every other fault stops the runtime, sets the account to degraded and lets the supervisor start it again.
2. Restart with growing delays and an upper bound per account. Many logins in a short time are themselves a ban risk, so the delay must survive the restart of the runtime object.
3. A failed state write must not end status handling, and a terminal status must not be lost.
4. Split the class: session bootstrap (material, login, persist) on one side, listener and state handling on the other.
5. Remove the duplicate loop and unused parameter of the backfill coordinator if the hypothesis holds.

## Constraints

- Zalo safety limits and backfill limits stay.
- `TimeProvider` everywhere; no real waits in tests.

## Definition of done

- [ ] Tests show: a database fault at each step (load, persist, state write, listener) never ends in "needs login" and the account is active again later; the four terminal causes still do.
- [ ] A test shows the growing delay over several faults and its reset after a stable run.
- [ ] Every `Verification` command exits `0` with `0 Warning(s), 0 Error(s)`.

## Verification

```pwsh
dotnet build satellites/Nx.Connector.Zalo/Nx.Connector.Zalo.csproj -c Release
dotnet test tests/satellites/Nx.Connector.Zalo.Tests/Nx.Connector.Zalo.Tests.csproj -c Release --verbosity minimal
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
```

## Out of scope

- Sending (392), inbound media and marker sync.
