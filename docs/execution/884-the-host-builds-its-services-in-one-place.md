# 884 — A new service of the host is written in one place

> **Type:** refactor
> **Scope:** `host`
> **Depends on:** 864, 875, 876 and 880 merged. 879 merges in these hours and edits no file under `server/Nx.Host`; no other prompt edits `server/` while this one runs.
> **Declared paths:**
> - `server/Nx.Host/Startup.cs`, `server/Nx.Host/Composition/**`, and under `server/Nx.Host/` only what names a slot or `BuildHost`
> - `tests/server/Nx.Host.Tests/**`, and under `tests/` every other file that calls `Startup.BuildHost`: only that call
> - `tests/architecture/Nx.Architecture.Tests/**`
> - `.agents/skills/**`: paths, names and the steps that add a service

**Skills:** `wire-and-handlers`, `postgres-and-tenancy`, `testing`, `csharp-conventions`.

## Context

The owner asked on 2027-01-02 for a second round of refactoring: clear names, one place for one thing, a project that is easy to extend. Seven readers went through the repository at `27fb6de8a`, and a second reader checked every proposal in the code. A new service is a parameter, a local, a member and a lambda in four to seven files, although it only has to be built and registered.

## Work

Lines and numbers are those of `27fb6de8a`; find a member by its name. Where "What is wrong" and "Do" differ, "Do" holds. One commit for each part.

### 1. One new service must be wired by hand in 4 to 7 host composition files (SE01)

**What is wrong.** server/Nx.Host/Startup.cs: BuildHost has 38 parameters (one service or factory each), copies them to locals and then into the 33 nullable members of server/Nx.Host/Composition/HostServices.cs. server/Nx.Host/Composition/HandlerRegistration.cs then has about 30 `if (services.X is {} y) MapHandlers(...)`, and server/Nx.Host/Composition/PostgresHost.cs passes about 35 lambdas to the mostly pass-through creators in server/Nx.Host/Composition/OmnichannelComposition.cs (500 lines). Git log: exec/678, 679, 686, 697, 703, 712, 714, 750, 751, 797 and 798 each changed 4 to 8 files of Startup + Composition. In the last 400 commits PostgresHost changed 24 times, Startup 19, HostServices 16, HandlerRegistration 15. Because services are built inside BuildHost, results are carried out through RoutingServiceSlot, OpenSessionSlot, `omniNotifiersCreated` and a captured `announcements` variable. Stores are also built again: PostgresAuditLogWriter 4 times in PostgresHost (lines 232, 242, 255, 266) although stores.Identity.AuditWriter exists, PostgresChannelFriendRequestStore 3 times (PostgresHost 231, 240; HostWorkers 97), PostgresChannelFriendInviteStore twice (PostgresHost 237, 241).

**Checked by a second reader.** Confirmed: 38 parameters, two slots, omniNotifiersCreated, PostgresAuditLogWriter built four times more, friend stores three times and twice. Same subject as EX01; this one has the better target form, EX01 the better first step. 45 files name BuildHost, and a change in one go is hard to review.

**Do.** Only the third step; the first two are on master (prompt 880). `BuildHost(HostOptions, ILogger, Func<HostRealtime, HostServices>)`. `HostRealtime` is a small record with what exists only once the hub is made: registry, notifiers, publisher, presence, and what the slots carry today. The delegate builds `HostServices` with an object initializer. Each area (Identity, Chat, Storage, Omnichannel) builds its services from the stores and maps its handlers in one file of `Composition/`. The slots, the captured locals and the creators that only pass arguments on go. The tests get one builder in `tests/server/Nx.Host.Tests/Fixtures`, so that the next change of `BuildHost` touches one test file. No container: `HostCompositionStructureTests` forbids one.

**Mind.** Construction order matters (realtime before services, routing before inbound). 42 test files call Startup.BuildHost. Do it as its own PR with no behaviour change and run the host integration tests, which need Docker.

## Constraints

- Behaviour stays as it is, except where a part says that a fault is repaired. A repaired fault gets a test that fails without the repair.
- No packet, opcode, stored value, text a person reads, environment variable or applied migration changes unless a part says so.
- Wrong: a wrapper, alias or second name that keeps the old form alive beside the new one.
- Wrong: widening a part because more could be improved. Write further ideas in the pull request.
- A part whose evidence no longer holds is left out, and the pull request says why.
- No test is deleted or weakened unless a part says so. Instructions in `.agents/skills` that become wrong are corrected in the same pull request.
- The order stays: realtime, services, routing, inbound; and the order in which workers start, stop and are disposed. Write it down before the change and after it, from the code, and put both into the pull request.
- A member of `HostServices` that is null today in a host without a database or without storage is null afterwards, and its packets get the answer they get today. The pull request holds the list, made by a script: each opcode and whether its handler is mapped, before and after, for the host with everything and for the smallest host of the tests.
- Every handler keeps its attributes and its order of registration where the order has a meaning.
- Move first and tidy afterwards, in commits of their own, so that the review can follow.
- Stay strictly inside `Declared paths`; any required edit outside them is a blocker issue, not an ad-hoc change.

## Definition of done

- [ ] Each part is done as written, or the pull request names what was left out and why
- [ ] A test fails when a service is left out, as `PostgresHostServicesTests` does today; where the new form makes the compiler say it, the test that reads source text goes and the pull request names what replaces it
- [ ] Every store is still built once (`PostgresHostStoreOwnershipTests`)
- [ ] The skill that tells how to add a service names the one place
- [ ] The test projects of every changed project and the architecture tests pass on the final code; the pull request names what only CI can run
- [ ] No new member, type or file is unused, and no old name is left: `git grep` for each name that went finds nothing outside `docs/execution/`

## Verification

Build each changed project and run its test project with `-c Release`, one command at a time, then `tests/architecture/Nx.Architecture.Tests`. Without Docker add `--filter "Category!=Integration"` and say so.

## Out of scope

- The other parts of this round; they have prompts of their own. Everything under `wasm/` and `tests/wasm/` unless a part names a file there.
