# 474 — Tests for a failed omnichannel send

> **Type:** test
> **Scope:** server
> **Depends on:** nothing (472 is on `master`)
> **Declared paths:**
> - `tests/server/Nx.Host.Tests/Realtime/**`

## Findings

`server/Nx.Handlers/Realtime/OmnichannelSender.cs` on `master` at 0b4306c9 promises three things. The review of #623 changed each of them and the tests stayed green:

- a connection of a member whose send fails does not stop the sends to that member's other connections (`return` after the first failure: the `Realtime` tests passed);
- a cancelled send is reported and not thrown (letting `OperationCanceledException` out: the `Realtime` tests passed);
- a failed send to the organization's readers is reported under the caller's operation (no `Report` in `ToReadersAsync`: all host tests passed).

`RealtimeFailureIsolationTests` and `RealtimeFailureLoggingTests` cover the same promises for other notifiers.

## Tasks

1. Cover the three promises through the public notifier methods that use the helper, not through the helper itself. Extend the existing failure test classes and their fixtures where they fit; one theory over several notifier methods is better than one test per method.
2. Check that a disposed connection is skipped and the next one still gets its packet.

## Constraints

- No production change. If a promise turns out not to hold, stop that part and report it.
- No assertion on a full log text: assert the operation and that no message text or customer data is in the entry.

## Definition of done

- [ ] Each of the three changes above, made for a moment, turns at least one new test red; the PR body lists each change with the test that failed
- [ ] The same for removing the `IsDisposed` check, or the PR says why it cannot be observed
- [ ] Every command below exits `0`

## Verification

Build and test `tests/server/Nx.Host.Tests` (without Docker: `--filter "Category!=Integration"`) and `tests/architecture/Nx.Architecture.Tests` as `AGENTS.md` describes.

## Out of scope

- The chat notifiers, and any change to what is swallowed or thrown.
