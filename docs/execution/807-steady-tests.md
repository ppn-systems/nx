# 807 — Tests that fail by chance

> **Type:** test
> **Scope:** `tests`
> **Depends on:** nothing open. In parallel: 767 (`Performance/`, message rows), 796 (removed files); keep out of the tests they change.
> **Declared paths:**
> - the test files named below and the shared helpers of their projects under `tests/`
> - a production file only when the test shows a real fault in it: then a `blocked` issue first

## Context

These tests failed at least once in CI or locally and passed on the next run. Each such failure costs a re-run of a job and hides real faults. They wait for a fixed time, pick a port that another process can take, or loop without a limit.

## Findings

Read at `34be3a35`; causes marked "likely" are not proven.

| Test | Seen | Cause |
|:--|:--|:--|
| `CustomerListViewModelTests.AConversationHandedBack_AsksTheTotalsAgain` (:452) | twice (local, Windows job): expected 3, got 2 | likely: `SettleAsync()` is `Task.Delay(100)` (:879), used 8 times in the file; the read of the totals was still running, so the next one was joined to it |
| a timing test in `Omnichannel/InboxFilterViewModelTests` | once | find it: fixed delays |
| `WaitingReplyTests.PictureReadBeforeTheReplyOfTheSend_IsNotReplacedByTheReply` (:212) | once | unknown |
| `InstallerRulesTests.Window_AsksForTheInstallerBesideTheAppOnlyAfterASuccess` (:253) | once | unknown; a real named pipe and a worker on the pool |
| `PipelineEscapeWebSocketTests.ExceptionThrownAfterAnAwait_...` (:102) | once: two log lines where one is expected | unknown; decide whether the server really can log one failure twice |
| `StorageUnavailableWebSocketTests` | "Address already in use" | a free port is asked for with a `TcpListener`, closed and used later; about every class of `tests/server/Nx.Host.Tests` has its own copy of this helper |
| `InboxFilterHostIntegrationTests` | fails when its class runs alone (needs Docker) | likely: relies on something another class prepared |
| `ZaloBackfillCoordinatorTests.cs:577`, `ZaloConnectorSupervisorTests.cs` (`WaitUntilSendableAsync`, `WaitUntilUnmanagedAsync`), `ConnectorRunLoopTests` (loop over the fake clock) | could hang a job | a `Task.Yield` loop under `WaitAsync` goes on spinning after the limit; `TestData.WaitForAsync` of 806 is the pattern |
| `ReconnectingPageTests.cs:111` | not seen | sets a culture and never restores it |

## Tasks

1. For each row find the cause first. Reproduce it: many runs of the test alone and with its class, also with other work on all cores. Say in the PR what you saw and what you could not reproduce.
2. Repair the cause: wait for the thing itself with a limit (30 s) and a message, not for a time. A check that something does **not** happen needs a point after which it can not happen any more; where there is none, say so and keep the shortest delay.
3. Ports of `tests/server/Nx.Host.Tests`: one helper for all classes that takes a new port and tries again when the host can not bind it. Delete the copies.
4. A test that proves nothing any other test does not prove better is deleted, with the name of the other one in the PR (owner decision 2026-12-31). Tests of isolation, permissions, privacy, key pinning, wire and migrations stay.
5. If a test shows a real fault in the product, open a `blocked` issue with the trace and go on with the rest.

## Constraints

- No test is skipped, repeated by an attribute, moved out of CI or given a longer fixed delay.
- What each test asserts stays or gets stricter.
- No new package.

## Definition of done

- [ ] Each repaired test ran 200 times alone and 20 times with its class while all cores were busy, without a failure; commands and counts in the PR. For the tests that need Docker, CI ran them, and the PR says so.
- [ ] No `Task.Delay` with a fixed time is left in `CustomerListViewModelTests` as a wait for something that can be awaited.
- [ ] The port helper exists once in `Nx.Host.Tests`.
- [ ] The architecture tests pass; more lines are deleted than added, or the PR says why not.
- [ ] A draft pull request with a green `CI gate`.
