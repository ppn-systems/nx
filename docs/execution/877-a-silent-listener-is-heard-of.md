# 877 — A listener that fails is told at once, and the sweeper logs no key

> **Type:** fix
> **Scope:** `host`
> **Depends on:** 864 and 865 merged. 863, 874, 875 and 876 run at the same time in other parts of the server.
> **Declared paths:**
> - `server/Nx.Host/Omnichannel/**`, `server/Nx.Host/Internal/**`, `server/Nx.Host/Storage/**`
> - `server/Nx.Application/Storage/StoragePendingObjectSweeper.cs`, `server/Nx.Application/**/*Logging.cs`, and the one line that calls a changed log method
> - `satellites/Nx.Satellites.Runtime/Hosting/**`, `satellites/Nx.FCM/Delivery/PushWorker.cs`
> - `tests/server/**`, `tests/satellites/**`, `tests/architecture/Nx.Architecture.Tests/**`

**Skills:** `csharp-conventions`, `omnichannel`, `testing`, `identity-and-privacy`.

## Context

The owner asked on 2027-01-02 for a second round of refactoring: clear names, one place for one thing, a project that is easy to extend. Seven readers went through the repository at `27fb6de8a`, and a second reader checked every proposal in the code. Messages of customers would arrive up to half a minute late, and nothing would say why.

## Work

Lines and numbers are those of `27fb6de8a`; find a member by its name. Where "What is wrong" and "Do" differ, "Do" holds. One commit for each part.

### 1. A listener of the host that fails is heard of only at the stop (H1)

**What is wrong.** `server/Nx.Host/Omnichannel/OmnichannelInboundWorker.cs`, `RunAsync`: `Task.WhenAll(listener, periodic sweep)` ends only when both end. If the listener fails, the sweep goes on every 30 seconds, messages of customers arrive late, and neither the log nor the watch of `HostWorkers` (prompt 865) says anything until the server stops. `satellites/Nx.Satellites.Runtime/Hosting/ConnectorRunLoop.cs` waits for a listener and a loop in the same way.

**Checked by a second reader.** Read on `master` after prompt 865.

**Do.** Log once, at once, with the type of the error and never its message, when the listener ends with an error or ends before the stop; the sweep goes on as today, and the stop still waits for the work that runs. Check every other place in `server/Nx.Host` and `satellites/` that waits for a listener and a loop together, repair those that have the same fault, and name in the pull request those that do not and why.

**Mind.** `PostgresNotificationListener` connects again by itself after a lost connection; only an error that leaves its `RunAsync` is meant.

### 2. The sweeper of uploads writes the whole error into the log (H2)

**What is wrong.** `server/Nx.Application/Storage/StoragePendingObjectSweeper.cs`, `SweepAsync`: `StoragePendingSweepFailed(ex, …)` gets the exception object, for one organization and for the whole pass. The message of an error of the object store can quote the key of a file.

**Checked by a second reader.** D17: no file name and no message text in logs. An object key is an id today, and the log must not depend on that.

**Do.** Log the description the other workers of the host use for an error (type, and SQL state or status where there is one), never the exception object or its message. The justification of the `SuppressMessage` names the loop that now runs in the host. Look through the other log methods of `server/Nx.Application` and `server/Nx.Host` that take an `Exception` and name them in the pull request with what their errors can hold; change only those that can hold a name, a number, a text or a key.

**Mind.** Somebody who reads the log loses the stack; the type and the SQL state or status code stay.

## Constraints

- Behaviour stays as it is, except where a part says that a fault is repaired. A repaired fault gets a test that fails without the repair.
- No packet, opcode, stored value, text a person reads, environment variable or applied migration changes unless a part says so.
- Wrong: a wrapper, alias or second name that keeps the old form alive beside the new one.
- Wrong: widening a part because more could be improved. Write further ideas in the pull request.
- A part whose evidence no longer holds is left out, and the pull request says why.
- No test is deleted or weakened unless a part says so. Instructions in `.agents/skills` that become wrong are corrected in the same pull request.
- A new log event takes a free id; the order of start and stop stays.
- Stay strictly inside `Declared paths`; any required edit outside them is a blocker issue, not an ad-hoc change.

## Definition of done

- [ ] Each part is done as written, or the pull request names what was left out and why
- [ ] A test lets the listener fail while the sweep runs: the log has one entry before the stop, and a pending event is still worked off by the sweep
- [ ] A test gives the store an error whose message holds a made-up key and finds no part of it in the log
- [ ] The test projects of every changed project and the architecture tests pass on the final code; the pull request names what only CI can run
- [ ] No new member, type or file is unused, and no old name is left: `git grep` for each name that went finds nothing outside `docs/execution/`

## Verification

Build each changed project and run its test project with `-c Release`, one command at a time, then `tests/architecture/Nx.Architecture.Tests`. Without Docker add `--filter "Category!=Integration"` and say so.

## Out of scope

- The other parts of this round; they have prompts of their own. Everything under `wasm/` and `tests/wasm/` unless a part names a file there.
