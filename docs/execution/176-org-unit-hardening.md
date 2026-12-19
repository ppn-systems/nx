# 176 — Harden org-unit assignment: wire-level member cap, active-only and locked member validation, reconcile audit

> **Coordinator decisions (binding):**
> - **D1–D7 are accepted as written.**
>   - Invited and Active members are assignable.
>   - The cap uses the standard Nalix `IPacketValidatable`, with the service check kept as defense in depth.
>   - Lock members `FOR SHARE` after the `org_unit` and `room` rows.
> - **Numbers:** no migration, packet, opcode or `AuditAction`.
> - **Start condition:** none. Start from origin/master now, merge origin/master often and never rebase. PR #235 (165) is in flight; keep both sides in `SqlEnumValues*`.
> - **Architecture budgets:** never raise one, and add no new partials on pinned types.


> **Type:** fix
> **Scope:** `server/identity-directory` (org units), `contracts/identity` (one packet gains a validator, no field change)
> **Depends on:** 164 (merged, PR #226). Soft ordering only: 165 (PDP erasure, PR #235), 168, 169 and 171 run in parallel; see "Shared files" in Constraints. **No migration is needed**; if the executor proves one is needed, take the next free number at merge (expected `0014`) and stop with a blocker comment first.
> **Declared paths:**
> - `contracts/Nx.Contracts.Identity/C2S/SetOrgUnitMembers.cs` (add `IPacketValidatable` + one `const`; no member, no `SerializeOrder` change)
> - `server/Nx.Infrastructure/Persistence/OrgUnits/OrgUnitSql.cs`, `server/Nx.Infrastructure/Persistence/OrgUnits/PostgresOrgUnitStore.cs`
> - `server/Nx.Infrastructure/Persistence/SqlEnumValues.cs` (append `MemberStatusInvited` only), `tests/server/Nx.Application.Tests/SqlEnumValuesPinTests.cs` (one pin line)
> - `server/Nx.Domain/Identity/OrgUnitRules.cs` (doc comment only, if the cap constant is re-documented)
> - `tests/server/Nx.Server.TestDoubles/InMemoryOrgUnitStore.cs` (status rule only)
> - `tests/contracts/Nx.Contracts.Tests/OrgUnitContractTests.cs` (new tests appended)
> - `tests/server/Nx.Application.Tests/OrgUnitStoreIntegrationTests.cs`, `OrgUnitServiceTests.cs`, `OrgUnitLimitsTests.cs` (new)
> - `tests/server/Nx.Host.Tests/OrgUnitWebSocketIntegrationTests.cs`
> - `.agents/skills/nalix-core/reference/packets-and-opcodes.md` (one bullet: the per-field array cap recipe, see Task 1)

## Context

Prompt 164 shipped org units with managed rooms and a replace-set `SetOrgUnitMembers` packet. The PR #226 review left two hardening items and asked for a sweep of the merged code. (1) The 5000-member limit is enforced only in `OrgUnitService`, after Nalix has already deserialized the whole array. (2) The member existence check `CountExistingMembers` counts any `member` row regardless of `status` and takes no lock, so a Disabled (and, once 165 lands, erased) member can be newly assigned, and a member disabled between the check and the commit is still assigned. This prompt fixes both under the existing lock order (`org_unit` row, then `room` row, then member rows), closes one small audit gap found in the sweep, and records everything else as findings only. Everything stays per-organization with forced RLS (`AGENTS.md` tenancy rule) and no new packet, opcode, `AuditAction` or schema object.

## Findings

Verified (current `origin/master`):

- Verified: the cap is only a service check: `memberIds.Count > OrgUnitRules.MaxAssignedMembers` returns `OpStatus.Invalid` after deserialization and after the handler built a `MemberId[]`. `SetOrgUnitMembers.MemberIds` is a bare `Guid[]` with no bound. — `server/Nx.Application/Identity/OrgUnitService.cs:208`, `server/Nx.Handlers/Identity/OrgUnitHandlers.cs:147-158`, `contracts/Nx.Contracts.Identity/C2S/SetOrgUnitMembers.cs:24-26`, `server/Nx.Domain/Identity/OrgUnitRules.cs:15`
- Verified: Nalix has **no per-field array bound**. The only collection bounds are the process-wide `SerializationOptions.MaxArrayLength` (default 1,048,576 elements, `[IniComment]` config `Serialization.MaxArrayLength`, read by `CollectionGuard.TryEnsureRead`) and the transport `MaxMessageSize` (1 MiB). `[Length]` in `Nalix.Abstractions.Validation` is a **minimum** only, and `SerializeDynamicSize` is a buffer size hint. — Nalix checkout `src/Nalix.Codec/Options/SerializationOptions.cs:21`, `src/Nalix.Codec/Serialization/Internal/CollectionGuard.cs`, `src/Nalix.Abstractions/Validation/LengthAttribute.cs`, `src/Nalix.Abstractions/Serialization/SerializeDynamicSizeAttribute.cs`; Nx doc `.agents/skills/nalix-core/reference/packets-and-opcodes.md:36` and `hosting-and-transports.md:105`
- Verified: the standard Nalix hook is `IPacketValidatable.Validate(out string? failureReason)`. The dispatcher calls it in `ExecuteHandlerAsync` **before** the middleware pipeline and the handler (so before `[RequirePermission]`, rate limit and every service call); on failure it increments the connection error count and sends a `ControlType.FAIL` directive with `ProtocolReason.MALFORMED_PACKET`, no handler runs. Nx documents it ("`IPacketValidatable` for server-side shape checks (lengths, enum ranges)") but no Nx packet implements it yet. — Nalix checkout `src/Nalix.Runtime/Dispatching/Options/PacketDispatchOptions.Execution.cs:38-44, 363-384`, `.agents/skills/nalix-core/reference/packets-and-opcodes.md:33`
- Verified: because the array is read before `Validate` runs, the worst-case deserialization is bounded by the 1 MiB WebSocket message (about 65,000 `Guid`s), not by 1M elements; 5000 ids is about 80 KB. A global `Serialization.MaxArrayLength` of 5000 would break every other list packet and is rejected (D2).
- Verified: `CountExistingMembers` is `SELECT count(*) FROM member WHERE organization_id = $1 AND id = ANY($2)`: no `status` filter, no lock. It runs after the unit and room locks but takes no member lock, and `org_unit_member` inserts only take `FOR KEY SHARE` through the FK, which a status `UPDATE` does not conflict with. — `server/Nx.Infrastructure/Persistence/OrgUnits/OrgUnitSql.cs:72-76`, `PostgresOrgUnitStore.cs:262-276` (`SetUnitMembersAsync`, count call at about `:268`)
- Verified: effect today: a `Disabled` member (`MemberStatus.Disabled = 3`, `contracts/Nx.Contracts.Identity/MemberStatus.cs`) can be newly assigned and is then inserted into the managed room by `ReconcileInsertRoomMembers`. Prompt 165's erasure scrub sets `status = 3` and keeps the `member` row, so an erased member is assignable the same way, and the 165 prompt never touches `org_unit_member` or `room_member` (verified by reading `origin/feat/165-pdp-data-subject-export-and-erasure:docs/execution/165-pdp-data-subject-export-and-erasure.md`: no `org_unit` reference). The in-memory double has the same hole: `GetMemberAsync(...) is null` only. — `tests/server/Nx.Server.TestDoubles/InMemoryOrgUnitStore.cs:170-176`
- Verified: disabling takes a row lock (`UPDATE member SET status = 3`) and a trigger writes only `omni_channel_account`; it never touches `org_unit`, `org_unit_member`, `room` or `room_member`, so adding member-row `FOR SHARE` locks after the unit and room locks cannot form a lock cycle with it. — `server/Nx.Infrastructure/Migrations/Scripts/0001_baseline.sql:1147-1166`, `server/Nx.Application/Identity/MemberAdminService.cs:103-140`
- Verified: `SqlEnumValues` has `MemberStatusActive = "2"` only and every constant is pinned by a test; a lint test forbids bare enum literals in SQL. — `server/Nx.Infrastructure/Persistence/SqlEnumValues.cs:15`, `tests/server/Nx.Application.Tests/SqlEnumValuesPinTests.cs`, `SqlEnumLiteralLintTests.cs`
- Verified: audit gap. `SetUnitMembersAsync` writes `OrgUnitMembersChanged` only when `added + removed > 0`, where both counts are **assignment** rows. A call that only evicts a stray `room_member` row or only re-inserts a missing room row (`roomAdded`/`roomRemoved` non-empty, assignments unchanged) changes who can read the room and writes no audit row. — `PostgresOrgUnitStore.cs:326-342` (the `if (added + removed > 0)` block)
- Verified (no defect): every statement in `OrgUnitSql` filters `organization_id = $1`; both tables have forced RLS and a cross-org test; lock order is unit, then room in all four mutating methods; create-race is closed by `ux_org_unit_name` and rolls the room insert back. — `OrgUnitSql.cs`, `0007_org_unit_auto_groups.sql`, `PostgresOrgUnitStore.cs`

Suspected (not tasks, do not fix; report in the PR):

- Suspected: portal `OrgUnitMembersScreen` has no client-side 5000 guard (`git grep -n "5000\|MaxAssigned" -- wasm client` has no hit). After Task 1 an oversized save gets a transport-level FAIL directive instead of `OpStatus.Invalid`. Confirm how `SocketSession.OrgUnits.cs` surfaces a FAIL directive (timeout vs exception) and open a follow-up if the portal shows no message.
- Suspected: many other C2S arrays have the same unbounded shape (`AddRoomMembers.MemberIds`, `CreateChannel.InitialMemberIds`, `BulkTagConversations.*`, `MergeContacts.SourceContactIds`, `UpsertOrganizationRole.Permissions`, ...). A repo-wide "validate array lengths" prompt is a separate slice.
- Suspected: after 165 merges, an erased member keeps its `org_unit_member` and `room_member` rows (ghost row in the unit room and in `ListOrgUnitMembers`). Cleaning those rows belongs to 165 (or a 165 follow-up), not here; this prompt only stops **new** assignment and tolerates existing rows (D3).
- Suspected: `ListUnits.member_count` counts Disabled assignees; by design under 164 D4.
- Suspected: member-row `FOR SHARE` locks (up to 5000 rows) block concurrent status/profile `UPDATE`s on those members until the Set commits (milliseconds). Acceptable; measure only if a lock-wait complaint appears.

## Owner decisions (recommended default is what this prompt implements)

- **D1 — Who is assignable.** A member id can be **newly** assigned only if it exists in the same organization and `member.status` is `Invited` (1) or `Active` (2). `Disabled` (3), which includes every erased member, is never newly assignable. Invited is included because org admins provision accounts and assign them before first sign-in (`identity-and-deployment`: members are pre-provisioned). Default: Invited + Active. (Flip to Active-only by deleting the `Invited` fragment from one SQL string and one in-memory predicate.)
- **D2 — Where the 5000 cap is enforced.** `SetOrgUnitMembers` implements `IPacketValidatable`: `Validate` fails when `MemberIds is null` or `MemberIds.Length > SetOrgUnitMembers.MaxMemberIds` (5000). That is the earliest rejection Nalix offers: no handler, permission check, request context, `MemberId[]` copy or DB call happens, the connection error count is incremented, and the peer gets `MALFORMED_PACKET`. It is not a deserialization-time bound (Nalix has none per field; the transport 1 MiB message cap already bounds the allocation). The service check stays as defense in depth for in-process callers and in-memory tests. Do **not** change global `Serialization.MaxArrayLength`. Default: validator.
- **D3 — Existing non-assignable assignees are tolerated.** A full-list save that re-sends a member who is **already assigned to this unit** and is now Disabled must still succeed (otherwise one disabled assignee blocks every admin edit of the unit). Only ids not currently assigned to this unit must be Invited/Active. Removing the Disabled member (omitting it) works as today. Default: tolerate already-assigned.
- **D4 — Locking.** Member rows that are validated are locked `FOR SHARE`, `ORDER BY id`, in the same statement that counts them, after the unit and room locks (order: `org_unit` row, `room` row, member rows). Rationale: `FOR SHARE` conflicts with the `FOR NO KEY UPDATE` taken by `UPDATE member SET status = 3` (verified in PostgreSQL docs for row-level locks), so a concurrent disable or erasure either commits first (the Set then sees `Disabled` after re-evaluation and returns `Invalid`) or waits for the Set to commit. `FOR SHARE` locks do not conflict with each other, so two concurrent Sets over overlapping members never block or deadlock on member rows. `FOR KEY SHARE` is rejected: it does not conflict with a status update. Default: `FOR SHARE` ordered by id.
- **D5 — Failure status.** A missing, cross-org or non-assignable member all return `OpStatus.Invalid` with zero changes (no existence oracle, no new status), unchanged from 164. Default: `Invalid`.
- **D6 — Reconcile audit.** `OrgUnitMembersChanged` is written when `added + removed + roomAdded.Count + roomRemoved.Count > 0`; `detail_json` stays integers only: `{"added":A,"removed":R,"roomAdded":X,"roomRemoved":Y}` (the first two keys keep their current meaning so old rows stay readable). An idempotent re-send with all four zero still writes no row. No new `AuditAction`. Default: extend the condition and detail.
- **D7 — No schema change.** No new column, index or constraint (a `CHECK` cannot see another table's status). Enforcement is in the SQL statement and the lock. Default: none.

## Tasks

1. **Wire cap (contracts).** In `contracts/Nx.Contracts.Identity/C2S/SetOrgUnitMembers.cs`: add `using System.Diagnostics.CodeAnalysis;` and `using Nalix.Abstractions.Networking.Packets;` (already present), declare `public sealed partial class SetOrgUnitMembers : PacketBase<SetOrgUnitMembers>, IPacketStaticOpcode, IPacketValidatable`, add `public const int MaxMemberIds = 5000;` (XML doc: "Wire-level cap; must equal `OrgUnitRules.MaxAssignedMembers`") and
   ```csharp
   /// <inheritdoc />
   public bool Validate([NotNullWhen(false)] out string? failureReason)
   {
       if (this.MemberIds is null || this.MemberIds.Length > MaxMemberIds)
       {
           failureReason = "MemberIds exceeds the per-unit assignment cap.";
           return false;
       }

       failureReason = null;
       return true;
   }
   ```
   No new wire member, no `[SerializeOrder]` change, no opcode change, `WireProtocol.Version` stays `1`. The constant and method are not serialized (verify the generated formatter ignores them by running the golden tests: both manifests must show **no diff**; if either prints a diff, stop and open a blocker instead of editing them). Do not put the constant in `Nx.Contracts.Common` and do not make `Nx.Domain` reference the C2S class (layering); the two constants are tied by the test in Task 6. Append one bullet to `.agents/skills/nalix-core/reference/packets-and-opcodes.md` in the section that already mentions `IPacketValidatable`: "Nalix has no per-field array bound. Cap list sizes with `IPacketValidatable.Validate` on the packet (the dispatcher runs it before middleware and the handler and answers `MALFORMED_PACKET`); keep the service-level check as defense in depth. Example: `SetOrgUnitMembers.MaxMemberIds`."
2. **Active-only, locked member validation (SQL).** In `OrgUnitSql.cs` replace `CountExistingMembers` with a statement that takes the unit id and returns the number of **acceptable and locked** rows, using `SqlEnumValues` constants (never bare integers; add `public const string MemberStatusInvited = "1";` next to `MemberStatusActive` in `SqlEnumValues.cs` and one pin assertion in `SqlEnumValuesPinTests`, mirroring the existing `MemberStatusActive` line):
   ```sql
   SELECT count(*)::integer
   FROM (
       SELECT m.id
       FROM member m
       WHERE m.organization_id = $1
         AND m.id = ANY($2::uuid[])
         AND (m.status IN ({MemberStatusInvited}, {MemberStatusActive})
              OR EXISTS (
                  SELECT 1 FROM org_unit_member a
                  WHERE a.organization_id = m.organization_id
                    AND a.unit_id = $3
                    AND a.member_id = m.id))
       ORDER BY m.id
       FOR SHARE OF m) AS acceptable;
   ```
   (Make the constant an interpolated raw string like `ChatSql.Contacts.cs` does; keep `organization_id = $1` on every table reference.) In `PostgresOrgUnitStore.SetUnitMembersAsync` pass the unit id as the third parameter; the call stays after `LockUnitAsync` and `LockRoomForMembershipChangeAsync` and before any `DELETE`/`INSERT`, and the comparison with `desired.Length` and the `Invalid` rollback are unchanged. Update the type-level XML doc of `PostgresOrgUnitStore` to state the full lock order: `org_unit` row, `room` row, then `member` rows `FOR SHARE` ordered by id.
3. **Reconcile audit (store).** In `SetUnitMembersAsync` change the audit condition to `added + removed + roomAdded.Count + roomRemoved.Count > 0` and the detail to `{"added":A,"removed":R,"roomAdded":X,"roomRemoved":Y}` built with `string.Create(CultureInfo.InvariantCulture, ...)` (integers only, no names, no ids). The reply `Added`/`Removed` and the push lists stay as they are.
4. **In-memory double.** `InMemoryOrgUnitStore.SetUnitMembersAsync`: a desired id is acceptable if the member exists in the org and `MemberRecord.Status` is `Invited` or `Active`, **or** it is already in `current` (the unit's assignment set); otherwise `OpStatus.Invalid`. Mirror D6 in its audit entry (same condition and the four-key detail) so the DB-free tests and the real store agree.
5. **Handler.** No change expected. Do not add a second cap check in `OrgUnitHandlers` (the validator already guarantees it); do not alter `[RequirePermission]`, rate limits or timeouts.
6. **Tests.** Names are required. DB tests are `[Trait("Category","Integration")]` Testcontainers tests on `PostgresTestDatabase` under role `nx_runtime` (RLS enforced), using the existing `SeedOrgAsync` helpers in `OrgUnitStoreIntegrationTests`; DB-free tests use `OrgUnitHarness`.
   - Wire cap: `OrgUnitContractTests.SetOrgUnitMembers_Validate_AcceptsExactlyMaxAndEmpty_RejectsMaxPlusOne_AndNull` (5000 ids and 0 ids valid, 5001 invalid, `MemberIds = null!` invalid, `failureReason` non-empty); `OrgUnitContractTests.SetOrgUnitMembers_Serialize_Deserialize_5001Ids_RoundTripsThenValidateFails` (proves the cap is not a codec bound and that the serialized packet stays well under the 1 MiB message size: assert length `< 100_000` bytes for 5000 ids); `OrgUnitLimitsTests.WireCap_EqualsDomainCap` (`SetOrgUnitMembers.MaxMemberIds == OrgUnitRules.MaxAssignedMembers`, in `Nx.Application.Tests`).
   - Wire behavior: `OrgUnitWebSocketIntegrationTests.SetOrgUnitMembers_AboveWireCap_IsRejectedBeforeHandler_StoreNeverCalled` (wrap the `InMemoryOrgUnitStore` in a counting decorator; a 5001-id request from an authorized admin yields no `SetOrgUnitMembersReply`, the decorator saw zero `SetUnitMembersAsync` calls, and a following valid 3-id request on the same connection still succeeds, i.e. the cap does not drop a healthy connection after one rejection); `SetOrgUnitMembers_ExactlyMax_PassesValidator` (5000 ids reach the store; use real member ids seeded in the double or assert the store call count is 1 and status `Invalid` for unknown ids).
   - Active-only: `OrgUnitStoreIntegrationTests.SetUnitMembers_DisabledMember_IsInvalid_AndRollsBackEverything`; `SetUnitMembers_InvitedMember_IsAssignable`; `SetUnitMembers_ErasedStyleScrubbedMember_IsInvalid` (disable the member with `UPDATE member SET status = 3, display_name = '', email_normalized = NULL` as the 165 scrub does, via the admin data source; do not depend on `erased_at`, which does not exist on master); `SetUnitMembers_AlreadyAssignedMemberDisabledLater_ResendingFullList_Succeeds_AndOmittingItRemovesIt` (D3: assign `{A,B}`, disable `B`, `Set {A,B}` returns `Added=0,Removed=0`, `Set {A}` returns `Removed=1`, `B` has no `room_member` row); `SetUnitMembers_DisabledMemberNotYetAssigned_InSecondUnit_IsInvalid` (D3 is per unit: `B` assigned to unit 1 does not make `B` assignable to unit 2); `CrossOrg_MemberIdFromOtherOrg_IsInvalid_NoRowsChanged` stays green unchanged.
   - Locking: `SetUnitMembers_ConcurrentDisableCommittedFirst_ReturnsInvalid_NoAssignment` (on the `nx_runtime` source open a transaction with the org GUC set, `UPDATE member SET status = 3` for member `B` and leave it uncommitted; start `SetUnitMembersAsync` with `{A,B}`; assert it has **not** completed after 500 ms, i.e. it is waiting on the member row; commit the disable; assert the Set returns `OpStatus.Invalid`, no `org_unit_member`/`room_member` row exists for `B` or `A`, and no audit row was written; fail the test with a 10 s timeout, never an unbounded wait); `SetUnitMembers_TwoConcurrentOverlappingSets_BothSucceed_NoMemberRowDeadlock` (20 rounds, `Task.WhenAll` of `Set {A,B,C}` and `Set {B,C,D}` on two **different** units; both `Ok`, no `PostgresException` 40P01/40001); keep the existing 20-round same-unit test green.
   - Audit: `OrgUnitStoreIntegrationTests.Audit_StrayRoomMemberEviction_WritesOneRow_WithRoomRemovedCount` (assignments `{A}`, insert a stray `room_member` row via the admin source, re-send `{A}`: `Added=0,Removed=0` in the reply, one new `OrgUnitMembersChanged` row with `"added":0,"removed":0,"roomAdded":0,"roomRemoved":1`, and `member_count` healed); `Audit_RoomRowMissingForAssignee_ReAdd_WritesOneRow_WithRoomAddedCount`; `Audit_NoOpSet_WritesNothing` and `SetUnitMembers_SameSetTwice_...` stay green (all four counts zero writes nothing); `Audit_CreateRenameSetDelete_WritesOneRowEach_WithIdsOnlyDetail` asserts `detail_json` still contains only the four integer keys.
   - DB-free parity: `OrgUnitServiceTests.SetMembers_DisabledNotYetAssigned_IsInvalid_AlreadyAssignedDisabled_IsTolerated_InvitedIsAssignable` against `InMemoryOrgUnitStore`.
   - Existing 164 tests that assumed any `member` row is assignable must be adjusted only by seeding the member with an Active (or Invited) status; do not weaken their assertions.

## Constraints

- Strict per-organization isolation: `organization_id` leads every key and filters every table reference in the new SQL (including the `EXISTS` subquery and the locked subselect); cross-org or missing ids behave as non-existent (`Invalid`), never `Forbidden`, no existence oracle (`identity-and-deployment`, `chat-domain`, `do-not-do`, `testing`). `SqlTenantIsolationGuardTests` and `SqlEnumLiteralLintTests` must stay green with no allowlist edits.
- Lock order is a hard rule (164 D3): `org_unit` row, then `room` row, then member rows `FOR SHARE ORDER BY id`. Never lock a member row before the unit or room row, and never lock members in a separate statement or transaction from the writes (`chat-domain`).
- Plausible wrong fixes, all rejected: (1) setting global `Serialization.MaxArrayLength` or a custom reflection/array formatter to cap the array (breaks every other list packet; Nalix has no per-field bound); (2) writing a custom length middleware or rate limiter instead of `IPacketValidatable` (`feedback_prefer_nalix_standard`); (3) a status check in the application layer only (a second call to `GetMemberAsync` before the transaction is racy; the check must be in the locked SQL); (4) `FOR KEY SHARE` or no lock at all (does not conflict with a status `UPDATE`); (5) a `CHECK`/trigger/FK that forbids Disabled assignees or auto-deletes assignments when a member is disabled (changes 164 D4, needs its own owner decision and migration); (6) a new `OpStatus` or reply field for "member disabled" (no new wire surface; `Invalid` is the contract); (7) a new `AuditAction` or any name in `detail_json`; (8) rejecting a full-list resend because one already-assigned member was disabled (violates D3); (9) hand-writing `member.status` literals in SQL instead of `SqlEnumValues`.
- No new packets, opcodes, `AuditAction`, `AuditTargetKind`, wire fields or `WireProtocol.Version` change (`feedback_no_speculative_contracts`, `project_wire_contracts_may_change_in_dev`). Both golden manifests must be byte-identical after this prompt.
- Never raise or edit anything in `tests/architecture/**`; add no partials to pinned types. `git diff origin/master --stat -- tests/architecture` must be empty.
- C# 14 / Native AOT (`csharp-aot`): 2-line PPN Systems Apache-2.0 header on any new file, explicit types (no `var`), `this.` on instance members, no `Nx`/`Nalix`/`Avalonia` type prefixes, hand-written Npgsql SQL only (no Dapper/ORM), parameterized SQL, no `System.Security.Cryptography` in `server/`.
- Shared files (merge `origin/master` often, never rebase, keep both sides, append yours last). Likely conflicts with the parallel prompts:
  - **165** (`feat/165-pdp-data-subject-export-and-erasure`): `server/Nx.Infrastructure/Persistence/SqlEnumValues.cs` and `tests/server/Nx.Application.Tests/SqlEnumValuesPinTests.cs` (both append constants; keep both blocks, order alphabetically within the member-status group), `tests/server/Nx.Server.TestDoubles/InMemoryIdentityStore.cs` (not edited here; if 165 changes `MemberRecord`/status handling that `InMemoryOrgUnitStore` reads, adapt the one predicate), `schema-catalog.txt` and the migration directory (not touched here: 165 owns `0008`), both wire manifests and `IdentityOpCode.cs`/`AuditAction.cs` (not touched here).
  - **168 / 169 / 171** (reactions, mentions, recall and retention): `ChatSql*.cs`, `InMemoryChatStore.cs`, chat contracts and manifests. This prompt touches none of them directly, but `InMemoryOrgUnitStore` wraps `InMemoryChatStore`: if a merge changes its member/room signatures, adapt only the call sites in `InMemoryOrgUnitStore`. `OrgUnitWebSocketIntegrationTests.cs` and the shared WebSocket test harness may also be edited by those prompts; keep both sides.
  - Nobody else is expected to edit `OrgUnitSql.cs`, `PostgresOrgUnitStore.cs` or `SetOrgUnitMembers.cs`; if a merge shows otherwise, stop and comment.
- Stay strictly inside `Declared paths`; any required edit outside them is a blocker issue, not an ad-hoc change.

## Definition of done

- [ ] `SetOrgUnitMembers.Validate` returns `true` for 0 and exactly 5000 `MemberIds` and `false` for 5001 and for `null` (`OrgUnitContractTests.SetOrgUnitMembers_Validate_AcceptsExactlyMaxAndEmpty_RejectsMaxPlusOne_AndNull`); `OrgUnitLimitsTests.WireCap_EqualsDomainCap` passes.
- [ ] Through a real WebSocket session, a `SetOrgUnitMembers` (`0x1048`) with 5001 ids produces no `SetOrgUnitMembersReply` (`0x1049`), reaches no store call, and the same connection then completes a valid request (`OrgUnitWebSocketIntegrationTests.SetOrgUnitMembers_AboveWireCap_IsRejectedBeforeHandler_StoreNeverCalled`).
- [ ] `git diff origin/master --stat -- tests/contracts/Nx.Contracts.Tests/wire-manifest.v1.txt tests/contracts/Nx.Contracts.Tests/wire-dto-manifest.v1.txt contracts/Nx.Contracts.Common/WireProtocol.cs` is empty; the golden manifest tests pass unchanged.
- [ ] `SetOrgUnitMembers` with a Disabled (status 3) member that is not already assigned returns `OpStatus.Invalid` and leaves `org_unit_member`, `room_member`, `room.member_count` and `audit_log` unchanged (`SetUnitMembers_DisabledMember_IsInvalid_AndRollsBackEverything`, `SetUnitMembers_ErasedStyleScrubbedMember_IsInvalid`); an Invited member is assignable (`SetUnitMembers_InvitedMember_IsAssignable`).
- [ ] Re-sending a full list that still contains an already-assigned, now-Disabled member returns `Added = 0, Removed = 0`; omitting it returns `Removed = 1` and its `room_member` row is gone (`SetUnitMembers_AlreadyAssignedMemberDisabledLater_ResendingFullList_Succeeds_AndOmittingItRemovesIt`).
- [ ] With a concurrent uncommitted `UPDATE member SET status = 3` on member B, `SetUnitMembersAsync({A,B})` blocks until that transaction commits, then returns `OpStatus.Invalid` with no assignment and no audit row (`SetUnitMembers_ConcurrentDisableCommittedFirst_ReturnsInvalid_NoAssignment`); two concurrent Sets on different units with overlapping members both succeed over 20 rounds with no `40P01`/`40001` (`SetUnitMembers_TwoConcurrentOverlappingSets_BothSucceed_NoMemberRowDeadlock`).
- [ ] A Set that changes only room membership (stray eviction: `roomRemoved = 1`; or missing room row: `roomAdded = 1`) writes exactly one `OrgUnitMembersChanged` row whose `detail_json` is `{"added":0,"removed":0,"roomAdded":<n>,"roomRemoved":<n>}`; an all-zero re-send writes none (`Audit_StrayRoomMemberEviction_WritesOneRow_WithRoomRemovedCount`, `Audit_RoomRowMissingForAssigneeReAdd_WritesOneRow_WithRoomAddedCount`, `Audit_NoOpSet_WritesNothing`).
- [ ] Every statement in `OrgUnitSql.cs` still filters `organization_id`; `SqlTenantIsolationGuardTests`, `SqlEnumLiteralLintTests` and `SqlEnumValuesPinTests` (with the new `MemberStatusInvited` pin) pass with no allowlist change; `git grep -n "status = [0-9]\|status IN (" -- server/Nx.Infrastructure/Persistence/OrgUnits` has no hit.
- [ ] No migration file, `AuditAction`, `AuditTargetKind`, opcode or packet was added; `git diff origin/master --stat -- tests/architecture server/Nx.Infrastructure/Migrations contracts/Nx.Contracts.Identity/AuditAction.cs contracts/Nx.Contracts.Identity/IdentityOpCode.cs` is empty; `git grep -n "System.Security.Cryptography" -- server` has no new hit.
- [ ] All `Verification` commands exit `0` with `0 Warning(s), 0 Error(s)`. The PR description records D1 to D7 as implemented, the suspected-findings list verbatim (not fixed), and the "no migration needed" statement.

## Verification

```pwsh
# Run sequentially — never run dotnet build/test in parallel, and target .csproj directly:
dotnet build contracts/Nx.Contracts.Identity/Nx.Contracts.Identity.csproj -c Release
dotnet test tests/contracts/Nx.Contracts.Tests/Nx.Contracts.Tests.csproj -c Release --verbosity minimal
dotnet build server/Nx.Host/Nx.Host.csproj -c Release
dotnet test tests/server/Nx.Application.Tests/Nx.Application.Tests.csproj -c Release --verbosity minimal
dotnet test tests/server/Nx.Application.Tests/Nx.Application.Tests.csproj -c Release --filter "Category=Integration&FullyQualifiedName~OrgUnit" --verbosity minimal
dotnet test tests/server/Nx.Host.Tests/Nx.Host.Tests.csproj -c Release --verbosity minimal
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
# The Integration filter needs Docker (Testcontainers PostgreSQL). If Docker is unavailable, stop with a blocker; do not skip.
```

## Out of scope

- Any change to 164 decision D4 (disabled members stay assigned): auto-removal of Disabled or erased members from units and rooms is a separate owner decision, and the erased-member cleanup belongs to 165 or its follow-up.
- A portal-side 5000 guard or message for the new rejection, a repo-wide array-length validation sweep over the other C2S packets, and any global `Serialization.MaxArrayLength` change.
- New packets, opcodes, `AuditAction`/`AuditTargetKind` values, wire fields, `WireProtocol.Version`, migrations, indexes or constraints.
- `ListUnits` member-count semantics, unit hierarchy, per-unit managers, retention/oversee for managed rooms, and any edit to `tests/architecture/**`, `Nx.sln`, `Directory.*.props` or other prompts' files.
