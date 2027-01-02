# 880 — A forgotten service of the host is found, and each store is built once

> **Type:** refactor
> **Scope:** `host`
> **Depends on:** 863, 875 and 876 merged. 874, 877 and 879 run at the same time: 874 renames mappers, 877 edits two workers of the host, 879 edits only where a store writes the detail of an audit row.
> **Declared paths:**
> - `server/Nx.Host/Composition/**`, `server/Nx.Host/Startup.cs`
> - `tests/server/Nx.Host.Tests/**`, `tests/architecture/Nx.Architecture.Tests/**`
> - `.agents/skills/{wire-and-handlers,postgres-and-tenancy}/**`

**Skills:** `wire-and-handlers`, `postgres-and-tenancy`, `testing`, `csharp-conventions`.

## Context

The owner asked on 2027-01-02 for a second round of refactoring: clear names, one place for one thing, a project that is easy to extend. Seven readers went through the repository at `27fb6de8a`, and a second reader checked every proposal in the code. A service that is forgotten in the host leaves its packets without an answer, and every test that runs without a database stays green.

## Work

Lines and numbers are those of `27fb6de8a`; find a member by its name. Where "What is wrong" and "Do" differ, "Do" holds. One commit for each part.

### 1. Host composition: one new service is wired by hand through 6-9 files, and a forgotten optional argument silently leaves its packets without a handler (EX01)

**What is wrong.** server/Nx.Host/Startup.cs:42 BuildHost has 38 optional '= null' parameters, mostly Func<> factories. server/Nx.Host/Composition/PostgresHost.cs (about lines 95-255) passes each by name, then HostServices.cs (30+ nullable members), HandlerRegistration.cs (30 'if (services.X is {...})' checks), OmnichannelComposition.cs (500 lines, CreateX pass-through methods) and PostgresStores.cs. In the history (173 commits) PostgresHost.cs changed 24 times, Startup.cs 19, HostServices 16, HandlerRegistration 15, OmnichannelComposition 13. A forgotten argument means service null, so the handler class is not mapped. WireHandlerParityTests.EveryHandlerClass_IsRegisteredInHostComposition only searches the source text for 'new XHandlers(' and stays green. Workarounds for the order of creation: RoutingServiceSlot, OpenSessionSlot, and variables captured in lambdas. Callers of BuildHost: 2 in production, 42 test files.

**Checked by a second reader.** Same finding as SE01. Its step 1 is the valuable extra: a forgotten argument passes every test that runs without Docker today. Step 2 is done under SE01.

**Do.** Only the first step: a test without Docker that fails for each member of `HostServices` the PostgreSQL host leaves null, and names the member and the place to add it. If building the host needs a live data source, test instead that every member is assigned in the production composition. A member that may be null on purpose stands in the test with its reason.

**Mind.** Order of creation and disposal; 42 test files change mechanically. The full host is only covered by integration tests that need Docker. Not built or tried here.

### 2. One new service must be wired by hand in 4 to 7 host composition files (SE01)

**What is wrong.** server/Nx.Host/Startup.cs: BuildHost has 38 parameters (one service or factory each), copies them to locals and then into the 33 nullable members of server/Nx.Host/Composition/HostServices.cs. server/Nx.Host/Composition/HandlerRegistration.cs then has about 30 `if (services.X is {} y) MapHandlers(...)`, and server/Nx.Host/Composition/PostgresHost.cs passes about 35 lambdas to the mostly pass-through creators in server/Nx.Host/Composition/OmnichannelComposition.cs (500 lines). Git log: exec/678, 679, 686, 697, 703, 712, 714, 750, 751, 797 and 798 each changed 4 to 8 files of Startup + Composition. In the last 400 commits PostgresHost changed 24 times, Startup 19, HostServices 16, HandlerRegistration 15. Because services are built inside BuildHost, results are carried out through RoutingServiceSlot, OpenSessionSlot, `omniNotifiersCreated` and a captured `announcements` variable. Stores are also built again: PostgresAuditLogWriter 4 times in PostgresHost (lines 232, 242, 255, 266) although stores.Identity.AuditWriter exists, PostgresChannelFriendRequestStore 3 times (PostgresHost 231, 240; HostWorkers 97), PostgresChannelFriendInviteStore twice (PostgresHost 237, 241).

**Checked by a second reader.** Confirmed: 38 parameters, two slots, omniNotifiersCreated, PostgresAuditLogWriter built four times more, friend stores three times and twice. Same subject as EX01; this one has the better target form, EX01 the better first step. 45 files name BuildHost, and a change in one go is hard to review.

**Do.** Only the second step of it: one owner for each store. The stores of friend requests, friend invites, the care report, the customer list, the customer book and the inbox filters go into `OmnichannelStores`, and `stores.Identity.AuditWriter` is used everywhere in place of a new `PostgresAuditLogWriter`. Look for every other store that the composition builds more than once, also those that prompts 863 and 876 added, and give it one owner too. `BuildHost`, its parameters, the slots and the pass-through creators stay as they are: they come in the next prompt.

**Mind.** Construction order matters (realtime before services, routing before inbound). 42 test files call Startup.BuildHost. Do it as its own PR with no behaviour change and run the host integration tests, which need Docker.

## Constraints

- Behaviour stays as it is, except where a part says that a fault is repaired. A repaired fault gets a test that fails without the repair.
- No packet, opcode, stored value, text a person reads, environment variable or applied migration changes unless a part says so.
- Wrong: a wrapper, alias or second name that keeps the old form alive beside the new one.
- Wrong: widening a part because more could be improved. Write further ideas in the pull request.
- A part whose evidence no longer holds is left out, and the pull request says why.
- No test is deleted or weakened unless a part says so. Instructions in `.agents/skills` that become wrong are corrected in the same pull request.
- A store that holds a state of its own (a cache, a lock, a counter) is named in the pull request with what it means that there is one of it now.
- The order in which the host builds, starts and stops its parts stays.
- Stay strictly inside `Declared paths`; any required edit outside them is a blocker issue, not an ad-hoc change.

## Definition of done

- [ ] Each part is done as written, or the pull request names what was left out and why
- [ ] A test fails when one store class is built twice in the composition
- [ ] The test of the members fails when a service is taken out of `PostgresHost`, shown in the pull request
- [ ] The test projects of every changed project and the architecture tests pass on the final code; the pull request names what only CI can run
- [ ] No new member, type or file is unused, and no old name is left: `git grep` for each name that went finds nothing outside `docs/execution/`

## Verification

Build each changed project and run its test project with `-c Release`, one command at a time, then `tests/architecture/Nx.Architecture.Tests`. Without Docker add `--filter "Category!=Integration"` and say so.

## Out of scope

- The other parts of this round; they have prompts of their own. Everything under `wasm/` and `tests/wasm/` unless a part names a file there.
