# 74 — Stop `PostgresMessagePinStore` committing a burned room seq on a no-op pin, and make the under-lock post check call one `Nx.Domain` rule

> **Type:** fix
> **Scope:** `server/chat` persistence: `server/Nx.Infrastructure/Persistence/Chat` (two stores), `server/Nx.Domain/Chat` (one new pure rule), one test-double edit, new Domain unit tests and new Testcontainers store tests. No wire, SQL text, migration, contract, package or handler change.
> **Depends on:** none (prompt 69, the last edit of `RoomAuthorizer.cs`, is merged; `origin/master` tip read: `47a62f1`).
> **Sequencing with prompts running in parallel:**
> - Prompt 70 edits `ChatSql.Contacts.cs`, `PostgresFriendshipStore.cs`, `PostgresRoomInvitationStore.cs`, `RoomInvitationService.cs`, `InMemoryChatStore.Contacts.cs`. This prompt shares no declared path with it. It does not touch `ChatSql*.cs` at all.
> - Omnichannel and `ui/**` prompts share no declared path.
> - Before the final push run `git fetch origin master && git merge origin/master` and re-run `Verification`.
> **Branch:** `fix/74-pin-seq-rollback-and-single-post-rule`
> **Declared paths:**
> - `server/Nx.Infrastructure/Persistence/Chat/PostgresMessagePinStore.cs`
> - `server/Nx.Infrastructure/Persistence/Chat/PostgresRoomTimelineStore.cs` (only the inline `PostForbidden` condition, lines 121-126 at `47a62f1`)
> - `server/Nx.Domain/Chat/RoomAuthorizer.cs` (one new method; `CanPostMessage` body delegates to it)
> - `tests/server/Nx.Server.TestDoubles/InMemoryChatStore.cs` (only the inline `PostForbidden` condition, lines 353-358 at `47a62f1`)
> - `tests/server/Nx.Application.Tests/RoomPostRuleTests.cs` (new)
> - `tests/server/Nx.Application.Tests/MessagePinStoreIntegrationTests.cs` (new)
> - `docs/execution/74-pin-seq-rollback-and-single-post-rule.md`

## Context

A code survey reported two chat-store defects. Both were re-verified against `origin/master` at `47a62f1` (the coordinator working tree lags master and must not be used for code). (1) `PostgresMessagePinStore.SetMessagePinnedAsync` allocates a room sequence number first and runs the guarded `UPDATE message` second; when the guard matches nothing (message missing, recalled, or in another room) the transaction still commits, so `room.last_seq` advances with no row carrying that `mod_seq`. The chat-domain skill declares the room event stream gapless, which is what makes gap detection exact (`.agents/skills/chat-domain/SKILL.md:37-40`). (2) The "may this member post" rule exists twice: `RoomAuthorizer.CanPostMessage` and an inline copy in `PostgresRoomTimelineStore.AppendMessageAsync` (re-run under the room lock so a concurrent demotion is honoured), and a third copy in the in-memory test double. The copies disagree on unknown enum values. Both fixes are behaviour-preserving for every input the application can produce today; the single deliberate tightening is an owner question (see "Owner question" under Findings). Locked rules apply: per-organization isolation, hand-written Npgsql SQL, Native AOT, no wire change (`AGENTS.md`, skills `chat-domain`, `csharp-aot`, `testing`, `do-not-do`).

## Findings

Item 1 — burned room seq

- Verified: `ChatSql.AllocateNextRoomSeq` is `UPDATE room SET last_seq = last_seq + 1 ... RETURNING last_seq` — `server/Nx.Infrastructure/Persistence/Chat/ChatSql.cs:117-122`.
- Verified: `PostgresMessagePinStore.SetMessagePinnedAsync` runs it first (lines 44-55), returns `null` without committing only when the room row is missing (lines 48-51), then runs `ChatSql.SetMessagePinned` (lines 57-63) whose guard is `WHERE organization_id = $1 AND room_id = $2 AND id = $3 AND recalled_at IS NULL` (`ChatSql.cs:392-398`). When that statement returns no row `updated` stays `null`, but `await session.CommitAsync(ct)` at line 76 runs unconditionally, so the `last_seq` increment is committed — `PostgresMessagePinStore.cs:65-78`.
- Verified: `OrganizationDbSession.DisposeAsync` rolls back whenever `CommitAsync` was not called (`_committed` false) — `server/Nx.Infrastructure/Persistence/OrganizationDbSession.cs:231-250`. So "return `null` before `CommitAsync`" is a complete rollback; no explicit rollback API is needed.
- Verified: the only caller maps `null` to `OpStatus.NotFound` and publishes nothing — `server/Nx.Application/Chat/RoomPreferenceService.cs:161-170`. So a burned seq is never pushed to clients.
- Verified: sweep of every statement that raises `room.last_seq` (`git grep -n "last_seq = last_seq + 1\|SET last_seq\|AllocateNextRoomSeq\|mod_seq" origin/master -- server`): exactly two, plus the omnichannel conversation counter which is a different column on a different table (`OmnichannelSql.cs:254`, out of scope).
  1. `ChatSql.AllocateNextRoomSeq` (`ChatSql.cs:117`), one caller: `PostgresMessagePinStore` (`:44`). **Affected** (this prompt fixes it).
  2. `ChatSql.AllocateSeqAndInsertMessage` (`ChatSql.Send.cs:47-61`), caller `PostgresRoomTimelineStore.AppendMessageAsync` (`:151`). **Not affected**: it is one statement (`WITH next AS (UPDATE room ...) INSERT ... FROM next`), so the increment and the insert cannot diverge; every rejection (duplicate, room missing, archived, not a member, post forbidden, invalid reply target) returns before this statement and without `CommitAsync` (`PostgresRoomTimelineStore.cs:56-148`); the unique-violation retry path throws inside the transaction, which rolls back (`:285-317`). Already pinned by `ChatSendPathIntegrationTests.AppendMessage_RejectedSend_DoesNotConsumeSeq` and `..._SenderDemotedWhileWaitingForRoomLock_ReturnsPostForbidden` (`tests/server/Nx.Application.Tests/ChatSendPathIntegrationTests.cs:445-470, 815-829`).
- Verified: no other chat store method allocates a room seq. On master there is no edit, recall, or reaction operation for internal chat rooms (the `RecallMessage`/`EditMessage` hits are Omnichannel conversation messages, a separate counter), and `PostgresRoomBoardStore`, `PostgresRoomModerationStore`, `PostgresRoomStore`, `PostgresRoomPreferenceStore` contain no `last_seq`/`mod_seq` write (`UPDATE room` statements at `ChatSql.cs:88,100,347,357,369` change only `member_count`, `meta_ver`, `archived_at`, profile and management columns). The brief's list (reactions, edit, recall, board, moderation) therefore contains no further affected method; the list will need re-checking when those features land, and the chat-domain skill already says each must be gapless.
- Verified: real client impact of one burned seq `n` (head = `n`, no row has `mod_seq = n`):
  - The next real event `n+1` arrives as a live push with `n+1 > cursor+1`, so the client buffers it and then calls `SyncRoom(since = cursor)` instead of applying it directly (state machine `.agents/skills/chat-domain/reference/sync-protocol.md:50-60`). Cost: one extra delayed sync per burned seq, no data loss (state-based sync returns the `n+1` row).
  - `SocketWorkspaceSession.PersistPushCoreAsync` advances the persisted cursor only when `stored.ModSeq == current + 1` (`app/Nx.Shell/Services/SocketWorkspaceSession.LocalCache.cs:69-80`), so after a burned seq the cursor stays behind until the next full sync.
  - If the burned seq is the newest event in the room, `head > cursor` stays true. `LoadMessagesAsync` calls `SyncRoomAsync(since = cursor)` on every open and sets the cursor only when `stored.Count > 0` (`app/Nx.Shell/Services/SocketWorkspaceSession.cs:181-220`), so each open performs an empty sync that can never advance the cursor until another real event arrives. The cursor is deliberately never set to `HeadSeq` (comment at `:218`; `HeadSeq` has no other client use), so the documented "cursor = head" shortcut does not exist in the client.
  - Unread counts are **not** affected: the server computes them from `message.seq > rm.last_read_seq` rows (`ChatSql.cs:163-176`) and `MarkRoomRead` clamps to `last_seq` (`ChatSql.cs:130-143`); the client `UpdateRoomReadState` compares `lastReadSeq >= r.LastSeq` (`ui/Nx.UI.ViewModels/Workspace/RoomStateCache.cs:245`), so a read cursor sitting on a burned head only clears the badge sooner and never produces a wrong count. The brief's "wrong unread counts" suspicion is not real.
  - Severity: low (wasted work and a stuck "head > cursor" flag, not corruption). It is still a violation of the gapless invariant and trivially fixable.
- Verified: the in-memory double already does the right thing — `InMemoryChatStore.Management.cs:214-246` returns `null` before incrementing `LastSeq` when the message is missing or recalled. No double change is needed for item 1; the new Testcontainers tests are the only evidence for the Postgres path (the in-memory behaviour must stay identical and is asserted by the same test bodies where practical).
- Verified (do not change): re-pinning an already-pinned message, or unpinning a never-pinned message, still allocates a seq and rewrites `pinned_at`/`pinned_by`; that is a real state change on a live row, so keeping it is correct and out of scope.

Item 2 — duplicated post rule

- Verified: Domain rule — `server/Nx.Domain/Chat/RoomAuthorizer.cs:19-46`: false when `membership is null` or the org permission set lacks `Permissions.ChatMessagePost`; false when `room.Kind != Direct && membership.Role == Member && !MemberPermissions.HasFlag(SendMessages)`; then `PostPolicy switch { AllMembers => true, ModeratorsOnly => role is Moderator or Owner, _ => false }`.
- Verified: store rule — `server/Nx.Infrastructure/Persistence/Chat/PostgresRoomTimelineStore.cs:121-126`: only for `request.Kind == MessageKind.User`, `PostForbidden` when `(postPolicy == ModeratorsOnly && role == Member) || (roomKind != Direct && role == Member && !memberPermissions.HasFlag(SendMessages))`.
- Verified: third copy in the test double, identical to the store — `tests/server/Nx.Server.TestDoubles/InMemoryChatStore.cs:353-358`.
- Verified: enums — `RoomKind {Direct=1, PublicChannel=2, PrivateChannel=3}`, `RoomPostPolicy {AllMembers=0, ModeratorsOnly=1}`, `RoomMemberRole {Member=1, Moderator=2, Owner=3}`, `RoomMemberPermissions [Flags] {..., SendMessages = 1<<3, All = 15}` (`contracts/Nx.Contracts.Chat/*.cs`). The columns are `smallint`/`integer` with **no** CHECK constraint (`server/Nx.Infrastructure/Migrations/Scripts/0001_initial_schema.sql:178,179,206`), cast straight to the enums by the store (`PostgresRoomTimelineStore.cs:92-98`, `ChatDataReaderMapper.cs:42`). Application writes validate `Enum.IsDefined(command.PostPolicy)` (`server/Nx.Application/Chat/RoomLifecycleService.cs:184`), so an undefined value can only come from manual SQL or corruption.
- Verified: exact input-space difference (inputs: kind 3 values, policy 2 + undefined, role 3 + undefined, `SendMessages` flag set/unset, membership present/absent, org permission present/absent):
  1. **`ChatMessagePost` org permission.** Domain requires it; the store never sees an `EffectivePermissionSet`. Not a drift bug: it is checked before the lock by `[RequirePermission(Permissions.ChatMessagePost)]` (`server/Nx.Handlers/Chat/ChatHandlers.cs:160`) and by `RoomAuthorizer.CanPostMessage` in `RoomMessagingService.SendMessageAsync` (`server/Nx.Application/Chat/RoomMessagingService.cs:134`). The under-lock re-check exists only to honour concurrent room-level changes (role demotion, permission flag removal; `ChatSendPathIntegrationTests.cs:815`), which is the room-level sub-rule. The org permission is deliberately NOT re-checked under the lock; the new Domain function therefore covers the room-level part only.
  2. **Undefined `RoomPostPolicy`** (value other than 0/1): Domain returns `false` (fail closed, `_ => false`); store allows the post (only `ModeratorsOnly` is tested). Differs.
  3. **`ModeratorsOnly` with an undefined role** (not 1/2/3): Domain allows only Moderator/Owner, so `false`; store forbids only role `Member`, so it allows. Differs. For the three defined roles both agree.
  4. **Non-`User` message kinds** (system messages): store skips the rule entirely (`request.Kind == MessageKind.User &&`); Domain has no notion of message kind. Not a drift bug; the store keeps this guard outside the new function.
  5. **Undefined `RoomKind`** (e.g. 0): both treat it as non-Direct for the `SendMessages` check. Same. **Undefined role with `AllMembers`:** both allow. Same. These are left unchanged.
  All remaining combinations (defined kind × defined policy × defined role × `SendMessages` set/unset) produce identical results in both copies.
- Verified: the Domain rule's intent is pinned by `tests/server/Nx.Application.Tests/StandaloneAuthAndRbacTests.cs:400-402` (ModeratorsOnly: member false, moderator true, read-only org permissions false). No test pins the undefined-value behaviour of either copy, so the strict (Domain) reading is the only documented one and the store reading is an accident of the `&&` form.
- Verified: layering — `tests/architecture/Nx.Architecture.Tests/LayerDependencyTests.cs:38` allows `Nx.Infrastructure` to reference `Nx.Domain` and `Nx.Abstractions`; `PostgresRoomTimelineStore` already imports `Nx.Domain.Chat` (`:12`) and calls `ChatDomainPolicy.ComputeExpiresAt` (`:130`).
- Verified: `RoomAuthorizer.CanPostMessage` has exactly two callers: `RoomMessagingService.cs:134` and `server/Nx.Application/Storage/StorageService.cs:122` (attachment upload). Both keep identical results after this change for every defined input; for undefined values they already got the strict answer.
- Suspected: `RoomPostPolicy`/role values outside the defined sets exist in some deployed database. Check: none can be created through the application (`RoomLifecycleService.cs:184`); if the owner knows of manual data, run `SELECT count(*) FROM room WHERE post_policy NOT IN (0,1)` and `... FROM room_member WHERE role NOT IN (1,2,3)` before release. The change only matters if the count is non-zero.

### Owner question (prominent)

**Observable behaviour changes for exactly these inputs, only in the store's under-lock re-check:** `room.post_policy` not in {0,1} (today: every member can post; after: `PostForbidden` for every `MessageKind.User` message), and `post_policy = ModeratorsOnly` with a `room_member.role` not in {1,2,3} (today: can post; after: `PostForbidden`). The pre-lock service check already rejected both with `OpStatus.Forbidden`, so for requests through `SendMessage` nothing observable changes; only direct store callers and the race window are affected. Default chosen: the stricter Domain result (fail closed). The owner may instead ask for the store to keep today's permissive behaviour; that is not recommended and would require keeping a second rule.

## Tasks

1. **Domain rule.** In `server/Nx.Domain/Chat/RoomAuthorizer.cs` add, directly above `CanPostMessage`, with an XML doc comment stating that it is the room-level part of the post rule re-run by the store under the room row lock and that org permissions are checked by the caller:
   ```csharp
   public static bool CanPostUnderRoomPolicy(
       RoomKind roomKind,
       RoomPostPolicy postPolicy,
       RoomMemberPermissions memberPermissions,
       RoomMemberRole role)
   ```
   Body (exactly the existing Domain semantics, no new behaviour): `if (roomKind != RoomKind.Direct && role == RoomMemberRole.Member && !memberPermissions.HasFlag(RoomMemberPermissions.SendMessages)) { return false; }` then `return postPolicy switch { RoomPostPolicy.AllMembers => true, RoomPostPolicy.ModeratorsOnly => role is RoomMemberRole.Moderator or RoomMemberRole.Owner, _ => false };`. Then change `CanPostMessage` so that after the `membership is null || !HasPermission(ChatMessagePost)` guard it returns `CanPostUnderRoomPolicy(room.Kind, room.PostPolicy, room.MemberPermissions, membership.Role)`; delete the now-duplicated inline checks. `CanPostMessage` results must be identical for every input.
2. **Store call site.** In `PostgresRoomTimelineStore.cs` replace lines 121-126 with `if (request.Kind == MessageKind.User && !RoomAuthorizer.CanPostUnderRoomPolicy(roomKind, postPolicy, memberPermissions, role)) { return new ChatStoreAppendResult { Status = ChatStoreAppendStatus.PostForbidden }; }`. Keep the `request.Kind == MessageKind.User` guard in the store. Keep every other line, the lock order (`LockRoomRowForSend` first, then `GetSenderRoleForSend`) and the statement count (`ChatSendPathStatementCountIntegrationTests` asserts it) untouched. `RoomAuthorizer` is in `Nx.Domain.Chat`, already imported.
3. **Test double.** In `tests/server/Nx.Server.TestDoubles/InMemoryChatStore.cs` replace lines 353-358 the same way using `senderMembership.Role`, `room.Kind`, `room.PostPolicy`, `room.MemberPermissions`. No other double edit: `InMemoryChatStore.Management.cs:214-246` (pin) already leaves `LastSeq` unchanged on a miss and must not be edited.
4. **Pin fix.** In `PostgresMessagePinStore.cs` keep the allocation statement first (it takes the room row lock, preserving the room-then-message lock order used by `AppendMessageAsync`). After the `await using (reader...)` block and before `CommitAsync`, add `if (updated is null) { return null; }` with a one-line comment that returning without `CommitAsync` makes `OrganizationDbSession.DisposeAsync` roll the transaction back, so the allocated seq is not consumed. The success path still commits exactly one allocated seq. The returned values (`null` for room missing / message missing / message recalled / message in another room, the updated `MessageRecord` otherwise) and therefore the service status (`NotFound`/`Ok`) are unchanged.
5. **Domain tests** — new `tests/server/Nx.Application.Tests/RoomPostRuleTests.cs` (plain xUnit, no containers, style of `StandaloneAuthAndRbacTests`):
   - `CanPostUnderRoomPolicy_DefinedInputs_MatchTruthTable`: `[Theory]` with one `[InlineData(kind, policy, role, hasSendMessages, expected)]` row for every combination of kind {Direct, PublicChannel, PrivateChannel} × policy {AllMembers, ModeratorsOnly} × role {Member, Moderator, Owner} × `SendMessages` {set (`RoomMemberPermissions.All`), unset (`None`)} = 36 rows, expected values written out by hand (Member+unset+non-Direct is `false` under both policies; Member+ModeratorsOnly is `false`; Moderator/Owner are `true` under both policies; Direct ignores the flag). Do not compute `expected` with the production formula.
   - `CanPostUnderRoomPolicy_UndefinedPolicy_ReturnsFalse`: `(RoomPostPolicy)2` and `(RoomPostPolicy)255` with every defined role and kind returns `false`.
   - `CanPostUnderRoomPolicy_ModeratorsOnlyAndUndefinedRole_ReturnsFalse`: roles `(RoomMemberRole)0` and `(RoomMemberRole)4` return `false`; the same roles under `AllMembers` return `true` (documents the untouched behaviour listed as finding 5 of the input-space difference).
   - `CanPostMessage_MatchesPolicyRuleForAllDefinedInputs`: for the same grid with full permissions and a membership, `CanPostMessage` equals `CanPostUnderRoomPolicy`.
   - `CanPostMessage_MissingMembershipOrChatMessagePostPermission_ReturnsFalse`: `membership: null` is `false`; an `EffectivePermissionSet` without `Permissions.ChatMessagePost` is `false` even for an Owner in an `AllMembers` room (build the sets exactly as `StandaloneAuthAndRbacTests.cs:327-347` does).
6. **Store tests** — new `tests/server/Nx.Application.Tests/MessagePinStoreIntegrationTests.cs`: `[Trait("Category", "Integration")] public sealed class MessagePinStoreIntegrationTests : IAsyncLifetime`, `InitializeAsync` => `SendPathHarness.StartAsync()` and `new PostgresMessagePinStore(_db.Runtime)` (harness: `ChatSendPathIntegrationTests.cs:36-121`; it is `internal` in the same assembly; do not edit it). Seed with `SeedOrganizationAsync`, `CreateChannelAsync`, append with `_db.Timeline.AppendMessageAsync(org, _db.Request(room, member))`, read `last_seq`/`mod_seq` with `AdminScalarAsync<long>`. Tests:
   - `SetMessagePinned_Success_AllocatesExactlyOneSeq`: after one append (`last_seq = 1`), pin returns a record with `PinnedAt` set and `ModSeq == 2`; `last_seq == 2`; `message.mod_seq == 2`; unpin returns `ModSeq == 3`, `PinnedAt` null, `last_seq == 3`.
   - `SetMessagePinned_UnknownMessage_ReturnsNullAndLeavesLastSeq`: random `MessageId.NewVersion7()` returns `null`; `last_seq` unchanged.
   - `SetMessagePinned_RecalledMessage_ReturnsNullAndLeavesLastSeq`: after `ExecAdminAsync("UPDATE message SET recalled_at = now() WHERE id = '...'")`, pin and unpin both return `null`; `last_seq` and the row's `mod_seq` unchanged.
   - `SetMessagePinned_MessageFromOtherRoom_ReturnsNullAndLeavesBothRooms`: message from room B pinned through room A returns `null`; `last_seq` of A and B unchanged.
   - `SetMessagePinned_UnknownRoom_ReturnsNullAndWritesNothing`: random `RoomId.NewVersion7()` returns `null`; no exception.
   - `SetMessagePinned_AfterFailedPin_NextAppendGetsContiguousSeq`: failed pin, then append: new message `RoomSeq == previous + 1` (no hole).
   - `AppendMessage_PostForbiddenFromUndefinedPolicy_ReturnsPostForbiddenAndLeavesLastSeq`: set `UPDATE room SET post_policy = 2` via `ExecAdminAsync` on a channel where the sender has role Member; append returns `ChatStoreAppendStatus.PostForbidden`, `last_seq` unchanged. Also a case with `post_policy = 1` and a `room_member.role = 4` sender returning `PostForbidden`. (These pin the owner-question default; if the owner answers "keep permissive", delete these two cases and the matching Domain rows in one commit.)
   - Existing tests are not edited. The in-memory path has no Postgres evidence requirement; if the existing harness-style in-memory service tests (`RoomSendPrecheckStatusTests`) still pass unmodified, no in-memory pin test is required.

## Constraints

- Hand-written Npgsql SQL, no new package, no migration, no `ChatSql*.cs` change, no `System.Security.Cryptography` in `server/`, no reflection, AOT-safe; 2-line PPN Systems Apache-2.0 header on new files, explicit types (`no var`), `this.` on instance members, no `Nx`/`Nalix`/`Avalonia` type prefixes (`csharp-aot`, `do-not-do`).
- Scope every query by `organization_id` as today (`identity-and-deployment`); do not weaken fail-closed behaviour. No wire or contract change, no `WireProtocol.Version` bump (`review-gates`).
- Plausible wrong fixes, do not use them: (a) moving the seq allocation after `SetMessagePinned` or merging both into one CTE — that locks the `message` row before the `room` row, reversing the room-then-message order used by `AppendMessageAsync` and inviting deadlocks between a pin and a send; (b) decrementing `last_seq` on a miss — races with concurrent senders and can reuse a seq already delivered; (c) adding a `SELECT ... FOR UPDATE` pre-check on the message — an extra statement per pin for no gain; (d) copying the `ChatMessagePost` permission check into the store or passing `EffectivePermissionSet` into `IRoomTimelineStore` — the store has no permission context and an `Nx.Abstractions` signature change is out of scope; (e) adding a new Domain file instead of the `RoomAuthorizer` method, or editing `CanMentionAll`/`ResolveAddMembersAccess` (prompt 69 territory); (f) editing `ChatSendPathStatementCountIntegrationTests` — the append statement count must not change.
- Do not change which `ChatStoreAppendStatus`/`OpStatus` any defined input returns.
- Stay strictly inside `Declared paths`; any required edit outside them is a blocker issue, not an ad-hoc change.

## Definition of done

- [ ] `PostgresMessagePinStore.SetMessagePinnedAsync` on an unknown message id, a message with `recalled_at IS NOT NULL`, or a message of another room returns `null` and `SELECT last_seq FROM room` is unchanged (`MessagePinStoreIntegrationTests.SetMessagePinned_UnknownMessage_ReturnsNullAndLeavesLastSeq`, `..._RecalledMessage_...`, `..._MessageFromOtherRoom_...`); `RoomPreferenceService.SetMessagePinnedAsync` therefore still returns `OpStatus.NotFound` for those inputs.
- [ ] A successful pin and a successful unpin each raise `last_seq` by exactly 1 and return a record whose `ModSeq` equals the new `last_seq` (`SetMessagePinned_Success_AllocatesExactlyOneSeq`).
- [ ] An append after a failed pin receives `RoomSeq == previous last_seq + 1` (`SetMessagePinned_AfterFailedPin_NextAppendGetsContiguousSeq`).
- [ ] `grep -n "HasFlag(RoomMemberPermissions.SendMessages)" server/Nx.Infrastructure tests/server/Nx.Server.TestDoubles` returns no match, and `RoomAuthorizer.cs` contains that expression exactly once, inside `CanPostUnderRoomPolicy`.
- [ ] `RoomPostRuleTests.CanPostUnderRoomPolicy_DefinedInputs_MatchTruthTable` (36 rows), `..._UndefinedPolicy_ReturnsFalse`, `..._ModeratorsOnlyAndUndefinedRole_ReturnsFalse`, `CanPostMessage_MatchesPolicyRuleForAllDefinedInputs`, `CanPostMessage_MissingMembershipOrChatMessagePostPermission_ReturnsFalse` pass.
- [ ] `ChatSendPathIntegrationTests`, `ChatSendPathStatementCountIntegrationTests`, `RoomSendPrecheckStatusTests`, `StandaloneAuthAndRbacTests` pass unmodified; `AppendMessage_PostForbiddenFromUndefinedPolicy_ReturnsPostForbiddenAndLeavesLastSeq` passes.
- [ ] `git diff origin/master --stat` lists only the Declared paths; no change under `ChatSql*.cs`, `contracts/**`, migrations, `*.csproj`, `Directory.Packages.props`, `ui/**`, `app/**`.
- [ ] All `Verification` commands exit `0` with `0 Warning(s), 0 Error(s)`.
- [ ] CI green on both legs (Windows and the Ubuntu leg, which is the evidence for the Testcontainers cases) with all 11 test projects printing `Passed!`, and the five Native AOT publish jobs green.

## Verification

```pwsh
# Run sequentially — never run dotnet build/test in parallel, and target .csproj directly:
dotnet build server/Nx.Domain/Nx.Domain.csproj -c Release
dotnet build server/Nx.Infrastructure/Nx.Infrastructure.csproj -c Release
dotnet build tests/server/Nx.Server.TestDoubles/Nx.Server.TestDoubles.csproj -c Release
dotnet test tests/server/Nx.Application.Tests/Nx.Application.Tests.csproj -c Release --verbosity minimal
dotnet test tests/server/Nx.Host.Tests/Nx.Host.Tests.csproj -c Release --verbosity minimal
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
```

The `Integration` tests need Docker (Testcontainers); if Docker is unavailable locally, the Ubuntu CI leg is the only evidence and must be cited in the PR.

## Out of scope

- Any change to `AllocateSeqAndInsertMessage`, `ChatSql*.cs`, wire packets, migrations, `IMessagePinStore`/`IRoomTimelineStore` signatures, or the omnichannel conversation `last_seq`.
- Re-checking the org `ChatMessagePost` permission under the room lock (it stays pre-lock in the handler and service).
- Changing re-pin/unpin of an already-pinned/never-pinned message, archived-room pin semantics, or `CanMentionAll`/`CanAddMembers`/`ResolveAddMembersAccess`.
- Adding edit/recall/reaction operations or their seq allocation (they must follow the same "no commit on no-op" rule when they land).
- Client-side cursor/`HeadSeq` handling (`SocketWorkspaceSession*`) — the burned-seq symptom disappears once the server stops producing holes; no client edit.
- Prompt 70's files and all omnichannel and `ui/**` files.
