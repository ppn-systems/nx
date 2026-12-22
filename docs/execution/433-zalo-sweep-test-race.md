# 433 — The Zalo sweep test waits for the slow send to begin

> **Type:** fix
> **Scope:** tests
> **Depends on:** none
> **Declared paths:**
> - `tests/satellites/Nx.Connector.Zalo.Tests/**`, `tests/satellites/Nx.Connector.Messenger.Tests/**`

## Findings

`ZaloConnectorConcurrencyTests.Sweep_TwoManagedAccounts_ASlowSendDoesNotDelayB` failed once in CI (run 51099086723, job 157789267694) on a branch that does not touch the satellites: `CompleteOutboundJobAsync` was received for account B and not for account A.

Cause, found by reading; reproduce it before the fix. A sweep starts the runtimes and returns. An account is signalled to the dispatcher only once its own login has made it sendable, which happens in the background. The test waits for B to finish, releases A and calls `Dispatcher.WhenIdleAsync()`. If A is not sendable yet, no pump runs, `WhenIdleAsync` returns at once and the last assertion fails. The test creates `aBegan` but never waits for it. The assertion that B was not delayed is also empty in that case, because A's send had not begun.

## Tasks

1. Make the test wait for A's send to have begun at the point where that also makes "B is not delayed by A" a real statement.
2. Look for the same pattern in the two declared test projects: a release or a clock step, or `WhenIdleAsync`, without waiting for the work to have started. Fix those that can fail; list what you checked.

## Definition of done

- [ ] The failure is reproduced by holding back A's login, and the changed test passes under the same delay. Do not commit the delay unless it is a deterministic part of a test.
- [ ] No sleep, no longer time limit, no retry. No production code changes; if production code is at fault, open a `blocked` issue.
- [ ] The two test projects pass in 20 runs each, with the machine under load.

## Verification

```bash
dotnet test tests/satellites/Nx.Connector.Zalo.Tests/Nx.Connector.Zalo.Tests.csproj -c Release --verbosity minimal
dotnet test tests/satellites/Nx.Connector.Messenger.Tests/Nx.Connector.Messenger.Tests.csproj -c Release --verbosity minimal
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
```

## Out of scope

- Production code of the satellites.
