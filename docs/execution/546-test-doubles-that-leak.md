# 546 — Two test doubles that behave worse than what they stand for

> **Type:** test
> **Scope:** satellites, omnichannel
> **Depends on:** none; start from a `master` that holds 543 (PR #711)
> **Declared paths:** `tests/satellites/**`, `tests/server/**`, `docs/execution/546-test-doubles-that-leak.md`

## Findings

1. `ZaloRuntimeRegistryTests.Dispose_WhileObservedRuntimeEnds_DoesNotThrowOrLeaveAFaultedTask` failed once in CI (job 159118005933, PR #713, which touches nothing near it). The test listens to `TaskScheduler.UnobservedTaskException`, which is process-wide, and got an exception of another test: `ObjectDisposedException` from `CancellationTokenSource.get_Token()` in `TestProxy.ReadHeadAsync`.
2. `TestProxy.AcceptAsync` starts `ServeAsync` for each connection and forgets the task. `DisposeAsync` waits for the accept loop only and then disposes `_stop`. A connection still being served reads `_stop.Token` after that, and `ServeAsync` does not catch `ObjectDisposedException`, so the forgotten task faults. When the garbage collector runs inside the other test, that test fails.
3. `InMemoryOmnichannelStore.CompleteMediaAsync` and `ReleaseMediaAsync` accept an event that is dead-lettered. The SQL requires `dead_lettered_at IS NULL`. Before 543 the double refused too. No test depends on it today (review note on PR #711).

## Tasks

1. `TestProxy` keeps the tasks of the connections it serves and waits for them in `DisposeAsync` before it disposes the token source and the listener. A connection that a client holds open ends with the cancellation, so disposal does not hang. Catching `ObjectDisposedException` in `ServeAsync` instead is not the fix.
2. Look for the same shape in the other test helpers under `tests/satellites/` and `tests/server/`: a started task nobody waits for, with something it uses disposed after. Correct those that can fault. List in the PR text what you looked at.
3. The two methods of the in-memory store refuse a dead-lettered event, as the two claims already do.

## Definition of done

- [ ] The failure is reproduced before the fix, and the way is described in the PR text: a test, or a temporary loop or delay that is not committed
- [ ] A test that disposes the proxy while a connection is in the middle of a request: disposal returns, and nothing the proxy started is still running or faulted. It fails without the fix.
- [ ] A test for task 3 that fails without the change
- [ ] `Nx.Connector.Zalo.Tests` run at least 20 times in a row without a failure

## Constraints

- No production code. No test skipped, moved out of parallel runs, or given a longer wait to hide the race.
- The listening test of finding 1 stays as strict as it is.

## Verification

- `tests/satellites/Nx.Connector.Zalo.Tests`, `tests/server/Nx.Application.Tests`, `tests/server/Nx.Host.Tests`, every other test project whose files change, `tests/architecture/Nx.Architecture.Tests`

## Out of scope

- Issues #243 and #551
