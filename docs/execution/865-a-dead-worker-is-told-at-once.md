# 865 — A background worker that dies is told at once, and the sweeper of uploads loses its own loop

> **Type:** fix
> **Scope:** `host`
> **Depends on:** 854, 855 and 858 merged. 863, 864 and 866 run at the same time; 864 renames members of `PostgresStores` and `StorageServices` that `HostWorkers` uses, and edits the rest of `server/Nx.Host/Composition`.
> **Declared paths:**
> - `server/Nx.Host/Composition/HostWorkers.cs`, `server/Nx.Host/{Internal,Omnichannel,DataSubjects,Retention,Sessions,Storage}/**`, and the logging files of the host
> - `server/Nx.Application/Storage/StoragePendingObjectSweeper.cs` and its logging
> - `tests/server/**`, `tests/architecture/Nx.Architecture.Tests/**`
> - `scripts/test-seconds.json`: only the old test class name (issue 1135)
> - `.agents/skills/{deploy-and-ci,csharp-conventions}/**`

**Skills:** `csharp-conventions`, `testing`, `deploy-and-ci`.

## Context

The owner asked on 2027-01-02 for a second round of refactoring: clear names, one place for one thing, a project that is easy to extend. Seven readers went through the repository at `27fb6de8a`, and a second reader checked every proposal in the code. If one of the eleven workers ends with an error today, nobody hears of it until the server is stopped: reminders, follow-ups or the sending of messages simply stop.

## Work

Lines and numbers are those of `27fb6de8a`; find a member by its name. Where "What is wrong" and "Do" differ, "Do" holds. One commit for each part.

### 1. OrganizationLoop exists, but six other background loops are written by hand (SE07)

**What is wrong.** server/Nx.Host/Internal/OrganizationLoop.cs and DueWorker.cs serve only AnnouncementWorker, ReminderWorker and FollowUpWorker, with a fixed 10 s interval. A PeriodicTimer loop with its own error handling is also written in Omnichannel/OmnichannelRoutingWorker.cs:71, Omnichannel/OmnichannelInboundWorker.cs:195, DataSubjects/DataSubjectWorker.cs:36, Retention/RetentionPurgeWorker.cs:32, Sessions/OpenSessionWorker.cs:21 and server/Nx.Application/Storage/StoragePendingObjectSweeper.cs:67, the only one that runs its loop in the Application layer. HostWorkers.cs takes 11 parameters, repeats the worker order in three comments, and observes a worker that ends with an error only at shutdown, through WhenAllAsync.

**Checked by a second reader.** The loops exist as said, but they differ (first pass at once or after a tick, one pass over the service or per organization, NOTIFY). A forced common form gives little. The dead worker that is seen only at shutdown (WhenAllAsync over _tasks) is a real fault.

**Do.** `OrganizationLoop.RunAsync` takes the interval since prompt 846. 1. `HostWorkers` holds a name and a task for each worker and logs at once, with the name and the type of the error, when one ends with an error or ends before the stop; a worker that is switched off is not one that ended. It does not start it again and does not stop the host: write in the pull request what you would propose. 2. `StoragePendingObjectSweeper` keeps its pass in `Nx.Application` and gets its loop from a small worker in `server/Nx.Host/Storage`, like retention. 3. Use `OrganizationLoop.RunAsync` in the other timer loops only where first pass, interval, errors and the end on a stop stay exactly the same; name the ones left out and why. Leave `OmnichannelInboundWorker` and its sweep alone. 4. Correct the old class name in `scripts/test-seconds.json` (issue 1135) in its own commit, and close the issue through the pull request.

**Mind.** The inbound worker also waits on NOTIFY, so only its sweep half fits. The stop order of workers must stay as documented.

## Constraints

- Behaviour stays as it is, except where a part says that a fault is repaired. A repaired fault gets a test that fails without the repair.
- No packet, opcode, stored value, text a person reads, environment variable or applied migration changes unless a part says so.
- Wrong: a wrapper, alias or second name that keeps the old form alive beside the new one.
- Wrong: widening a part because more could be improved. Write further ideas in the pull request.
- A part whose evidence no longer holds is left out, and the pull request says why.
- No test is deleted or weakened unless a part says so. Instructions in `.agents/skills` that become wrong are corrected in the same pull request.
- The order in which workers start and stop stays. The log holds the name of the worker and the type of the error, never its message (D17).
- Stay strictly inside `Declared paths`; any required edit outside them is a blocker issue, not an ad-hoc change.

## Definition of done

- [ ] Each part is done as written, or the pull request names what was left out and why
- [ ] A test lets one worker fail and sees the log before the host is stopped, and the other workers still run
- [ ] A test shows that a stop and a switched-off worker log nothing
- [ ] The test projects of every changed project and the architecture tests pass on the final code; the pull request names what only CI can run
- [ ] No new member, type or file is unused, and no old name is left: `git grep` for each name that went finds nothing outside `docs/execution/`

## Verification

Build each changed project and run its test project with `-c Release`, one command at a time, then `tests/architecture/Nx.Architecture.Tests`. Without Docker add `--filter "Category!=Integration"` and say so.

## Out of scope

- The other parts of this round; they have prompts of their own. Everything under `wasm/` and `tests/wasm/` unless a part names a file there.
