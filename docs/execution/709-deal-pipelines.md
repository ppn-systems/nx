# 709 — Several pipelines, each with its own steps (server, wire, socket client)

> **Type:** feat
> **Scope:** omnichannel, sales care
> **Depends on:** none. In parallel: 708 (one field in `ListEgressProxiesReply`, one in `ChannelCapabilities`) and 712 (staff records: identity contracts, migration `0062`, audit actions from 82). They share the golden files, the audit and permission lists and the portal's resx: add your lines beside, and merge `master` when told. The app (710) and the portal (711) wait for your contracts: **push contracts, socket client and golden files first**, as a commit of their own that compiles, then go on with the server.
> **Declared paths:**
> - `contracts/Nx.Contracts.Omnichannel/`, `contracts/Nx.Contracts.Identity/Audit/`
> - `server/` (deals, steps, customer list and book, inbox filter, permissions and system roles, data subjects, composition), migration `0061_deal_pipelines.sql`
> - `socket/Nx.Socket/`
> - `ui/`, `app/Nx.Shell/Services/Omnichannel/`, `wasm/`: only what a changed contract, a new permission node or a new audit action needs to compile and to be named; no new screen or control
> - `tests/`
> - `AGENTS.md` (D14 only), `.agents/skills/omnichannel/SKILL.md` ("Sales care" only), `docs/pdp-compliance.md`

## Context

The owner on 2026-12-30, looking at the CRM board: customers do not all go through the same life cycle, and each person works with steps of their own, so one list of steps for the whole organization is wrong. Approved the same day: an organization has several pipelines ("quy trình"), each with its own steps; a manager makes shared ones and chooses who uses them; a member with the permission makes their own; a customer in care stands in one pipeline and can be moved to another; the board always ends in the two outcomes. In D14 write "the steps of a deal, in one or more pipelines" and add the date of the amendment.

## Findings

- Verified: `omni_deal_stage` belongs to the organization alone. Its active names are unique per organization (`ux_omni_deal_stage_name_active`), `DealRules.MaxActiveStages` is 8, and `ReorderDealStages` must name every active step.
- Verified: `omni_deal` points to a step only. The pipeline of a deal can therefore be read from its step; a second column could disagree with it.
- Verified: a new direct conversation opens a deal at the organization's first active step (`DealSql.LockFirstStage` through `DealSessionQueries.InsertDealAsync`), and a reopened deal uses the same helper.
- Verified: an organization without steps gets three at the first use (`EnsureStagesAsync`), under an advisory lock of the organization that every write of steps holds.
- Verified: `ListCustomers` and `GetCustomerTotals` cover open deals only. Nothing lists the deals closed lately.
- Verified: organizations made steps named "Win" and "Lost". Standing there closes nothing, so no figure counts them.
- Trap: a migration may not change rows of a table with forced row-level security, and the previous release still reads and writes steps while the migration runs. Steps without a pipeline will therefore exist, before and after.

## Decided

1. **Pipeline** (`DealPipeline`): id, name (1 to 40 characters, unique in folded form among the active ones of the same owner; shared ones count as one owner), order, archived, owner (none = shared), and for a shared one who uses it: everybody, or a list of members.
2. **A step belongs to a pipeline.** A step stored without one belongs to the organization's first pipeline, always, not only until some clean-up ran. An existing organization sees its steps, their order and every deal exactly as before, in a shared pipeline for everybody named "Bán hàng" until somebody renames it. The limit of 8 active steps, the unique names, the order and "the last step cannot be archived" hold per pipeline. The defaults for a new pipeline are the three of today.
3. **One shared pipeline for everybody is the default.** A deal the system opens starts there. A manager can make another one the default; the default cannot be archived or restricted to members.
4. **Limits:** 50 active pipelines in an organization, 5 of them owned by one member. Prove that the largest list fits in one reply; if it does not, page it or read the steps per pipeline. If the event with all steps can no longer hold them, it says only that they changed.
5. **Who may what:**
   - Shared pipelines and any pipeline of somebody else: `omnichannel.conversation.assign`.
   - One's own pipeline: a new node `omnichannel.pipeline.own` together with `omnichannel.conversation.handle`. The system roles that handle customers get it; custom roles do not change.
   - Names of pipelines and steps are no secret inside the organization: whoever reads customers gets every pipeline that stands on a customer, marked with whether they may use it and whether they may change it.
   - Putting a customer into a pipeline (opening there, or moving from another one) needs a pipeline the caller may use: shared for everybody, shared with them, their own; for `assign` every one. Moving inside the pipeline where the customer already stands needs only what it needs today. So a customer handed to a colleague stays where they are until that colleague moves them.
6. **Moving to a step of another pipeline changes the pipeline**; it is the existing move, one row in `omni_deal_step`, the same version check. Need, amount and follow-up stay.
7. **Opening** names a pipeline or none (none = the default). **Reopening** puts the deal on the first step of the pipeline it was closed in, or of the default when that one is archived.
8. **Archiving a pipeline** with open deals needs a step of another active pipeline to move them to, in the same transaction, like archiving a step. Restoring respects the limits and the names.
9. **A member who is erased** keeps no pipeline: theirs become shared ones for nobody but managers, with the name kept, so that no customer is lost. A locked member's stay as they are; a manager may change them. The name of a pipeline is in the owner's export.
10. **Lists:** `ListCustomers` and `GetCustomerTotals` take an optional pipeline. Customers with only a follow-up have none and are left out when one is given, except in a count of their own that the board already shows. The inbox filter and the customer book keep filtering by step.
11. **Closed deals for the end of the board:** one paged read by outcome and optional pipeline, newest first, at most 30 days back, 50 a page, with the visibility rule of `CustomerListSql` inside the statement and rows like those of `ListCustomers`; and their numbers in the totals. Deals closed by a merge are not in it. Won and lost stay outcomes: no step means either.
12. **Audit:** one new action, number 80 (81 is yours too if you need a second), for a pipeline created, changed, archived, restored, made default or given to other members, with ids only, and its portal texts. Steps keep theirs.
13. Realtime events go where the step event goes today, after the commit.

## Constraints

- D9: `organization_id` in every key and statement, forced row-level security and grants on every new table; the members of a pipeline are members of the same organization.
- Keep the lock order: the steps' lock before any row, then contact, then deals. An inbound message must still open its deal when somebody archives the default's first step at the same time, and a failure to open one must not lose the message.
- The plausible wrong result: a pipeline column on `omni_deal` that a step move forgets, or a migration that fills rows and works only for the superuser of the tests. Prove the first use of an existing organization as `nx_runtime`.
- The other plausible wrong result: hiding a customer because the caller may not use the pipeline. Who sees a customer does not change at all.
- App and portal go on working as they do now on the default pipeline, with no new control. The portal's page of steps edits the default pipeline until its own prompt.
- No name of a pipeline, step or customer in a log, push or audit payload.
- Stay strictly inside `Declared paths`; any required edit outside them is a blocker issue, not an ad-hoc change.

## Definition of done

- [ ] On PostgreSQL as `nx_runtime`: an organization with steps, archived steps and deals from before the migration, read and written after it, also when the previous release adds a step without a pipeline afterwards.
- [ ] Two organizations, for every new statement.
- [ ] A table of caller (manager, user of a restricted one, owner, other agent, reader only) against every operation of decision 5.
- [ ] Races: archive of a step or pipeline against a move, an open and an inbound message; two first uses at once; two members reaching the limit at once.
- [ ] Reopen into an archived pipeline; archive with and without a target; erasure and export of an owner; merge of two contacts whose deals stand in different pipelines.
- [ ] Totals equal what paging finds, per pipeline and for the closed ones, for a manager and for an agent who sees some customers. `EXPLAIN (ANALYZE, BUFFERS)` of the new and changed reads in the PR, with 20 000 contacts and 5 000 in care.
- [ ] Golden files, bounds, parity, role matrix, permission catalog and audit texts updated.
- [ ] Every new client member has a production caller or a reason in `DeadMemberAllowList`, "used by the app or the portal in a later prompt".
- [ ] Every Verification command ends with 0 warnings and 0 errors.

## Verification

Build and test `Nx.Contracts.Tests`, `Nx.Application.Tests`, `Nx.Host.Tests`, `Nx.Socket.Tests`, `Nx.UI.Tests`, `Nx.Web.Tests` and `Nx.Architecture.Tests`; build `app/Nx.Desktop` and `wasm/Nx.Web`; one whole `node wasm/Nx.Web/e2e/smoke.mjs`. Integration tests on a local PostgreSQL if Docker is missing, and say so.

## Out of scope

- Screens of the app and the portal, turning steps named "Win" or "Lost" into outcomes, a default pipeline per channel, automatic moves between pipelines, more than one open deal per customer, new figures.
