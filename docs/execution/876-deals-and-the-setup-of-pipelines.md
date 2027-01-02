# 876 — The setup of pipelines and the work with a deal are two services

> **Type:** refactor
> **Scope:** `omnichannel`
> **Depends on:** 864 merged. 863, 874, 875 and 877 run at the same time: 863 adds two services to the host, 874 renames the mapper that `OmnichannelDealHandlers` calls.
> **Declared paths:**
> - `server/Nx.Abstractions/Omnichannel/**`: the services of deals
> - `server/Nx.Application/Omnichannel/Deals/**`
> - `server/Nx.Handlers/Omnichannel/OmnichannelDealHandlers.cs`
> - `server/Nx.Host/Composition/**`, `server/Nx.Host/Startup.cs`: the one service more
> - `tests/server/**`, `tests/architecture/Nx.Architecture.Tests/**`
> - `.agents/skills/omnichannel/**`

**Skills:** `omnichannel`, `identity-and-privacy`, `wire-and-handlers`, `testing`, `csharp-conventions`.

## Context

The owner asked on 2027-01-02 for a second round of refactoring: clear names, one place for one thing, a project that is easy to extend. Seven readers went through the repository at `27fb6de8a`, and a second reader checked every proposal in the code. A new setting of a pipeline and a new act on a deal are written into the same class, although they share nothing but the check of the caller.

## Work

Lines and numbers are those of `27fb6de8a`; find a member by its name. Where "What is wrong" and "Do" differ, "Do" holds. One commit for each part.

### 1. DealService: setup of pipelines and steps apart from the work with a deal (SC-07)

**What is wrong.** server/Nx.Application/Omnichannel/Deals/DealService.cs. Setup: ListStages, UpsertStage, SetStageArchived, ReorderStages, ListPipelines, UpsertPipeline, SetPipelineArchived, ReorderPipelines, SetDefaultPipeline (lines 82-318) use IDealStageStore, IDealPipelineStore, GateChangeAsync, PublishStagesAsync and write audit rows. Work: GetContactDeals, Open, Update, Move, Close, Reopen (320-440) use IDealStore, IInboxStore, SeenContactAsync and CompleteAsync and write none. Apart from the permission call, the notifier and Actor() they share nothing. The seven setup writes repeat gate, check, store call, MapStatus, publish. DealStageWriteStatus and DealPipelineWriteStatus are almost the same enum (Ok, NotFound, Forbidden, NameConflict, MoveTargetRequired, LimitReached, Invalid; they differ in LastStage and IsDefault), with two MapStatus switches.

**Checked by a second reader.** The split is right: setup (lines 81-318) and work (324-440) share only the permission call, the notifier and Actor(). Joining the two store enums is not worth it: each has members the other cannot return (LastStage, IsDefault), so one enum would make impossible answers look possible in order to save one switch.

**Do.** IDealPipelineService/DealPipelineService for the nine methods on steps and pipelines, with one private CompleteChangeAsync (publish on Ok). IDealService/DealService for the six deal methods. DealActor creation goes into a small shared internal helper. Keep DealStageWriteStatus and DealPipelineWriteStatus with their own maps. OmnichannelDealHandlers gets both services. HostServices gets one more member.

**Mind.** Two services in HostServices and the handler. The store enum change touches the two Postgres stores and their in-memory doubles. No wire change.

## Constraints

- Behaviour stays as it is, except where a part says that a fault is repaired. A repaired fault gets a test that fails without the repair.
- No packet, opcode, stored value, text a person reads, environment variable or applied migration changes unless a part says so.
- Wrong: a wrapper, alias or second name that keeps the old form alive beside the new one.
- Wrong: widening a part because more could be improved. Write further ideas in the pull request.
- A part whose evidence no longer holds is left out, and the pull request says why.
- No test is deleted or weakened unless a part says so. Instructions in `.agents/skills` that become wrong are corrected in the same pull request.
- Every act keeps its right, its answers, its audit row and what it publishes, also when nothing changed. The pull request holds the table: act, right, answers, audit row, what is published, before and after.
- If one of the two services is missing in the host, the packets of deals are answered as they are today without `IDealService`.
- Stay strictly inside `Declared paths`; any required edit outside them is a blocker issue, not an ad-hoc change.

## Definition of done

- [ ] Each part is done as written, or the pull request names what was left out and why
- [ ] The tests of two organizations and of a caller without the right exist for both services
- [ ] The test projects of every changed project and the architecture tests pass on the final code; the pull request names what only CI can run
- [ ] No new member, type or file is unused, and no old name is left: `git grep` for each name that went finds nothing outside `docs/execution/`

## Verification

Build each changed project and run its test project with `-c Release`, one command at a time, then `tests/architecture/Nx.Architecture.Tests`. Without Docker add `--filter "Category!=Integration"` and say so.

## Out of scope

- The other parts of this round; they have prompts of their own. Everything under `wasm/` and `tests/wasm/` unless a part names a file there.
