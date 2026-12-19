# 157 — Add internal-chat edit and recall of messages end to end

> **Coordinator decisions (binding):**
> - **Recall window:** the author has 24 h, set as a constant. Moderators and admins have no window, and their recalls are audited.
> - **Edit history:** none is kept. Recall erases the body.
> - **Attachments after recall:** a recalled message's attachment must no longer be downloadable. Deny it in download authorization; the purge itself is left to prompt 158. Make this an in-scope DoD item with a test.
> - **AuditAction:** prompt 159 also wants 23, so use the next free values at merge time.
> - **Merging:** merge origin/master often and never rebase. Prompts 150, 155, 156, 158 and 159 are in flight. On shared resx, localization, manifest and audit files, keep both sides.


> **Type:** feat
> **Scope:** `shared: internal chat edit/recall` (contracts, `server/chat`, `client/socket`, `app/shell`, `ui/timeline`)
> **Depends on:** 109 (merged on master: sorted-insert/preview guard). **Conflict risk with 150** (see Constraints): merge `origin/master` into the branch before starting and again before the final push; never rebase.
> **Declared paths:**
> - `contracts/Nx.Contracts.Chat/ChatOpCode.cs`
> - `contracts/Nx.Contracts.Chat/RoomTimelineEventKind.cs`
> - `contracts/Nx.Contracts.Chat/C2S/EditMessage.cs` (new)
> - `contracts/Nx.Contracts.Chat/C2S/RecallMessage.cs` (new)
> - `contracts/Nx.Contracts.Identity/AuditAction.cs`
> - `contracts/Nx.Contracts.Identity/AuditTargetKind.cs`
> - `tests/contracts/Nx.Contracts.Tests/wire-manifest.v1.txt`
> - `tests/contracts/Nx.Contracts.Tests/wire-dto-manifest.v1.txt`
> - `tests/contracts/Nx.Contracts.Tests/ChatMessageActionContractTests.cs` (new)
> - `server/Nx.Domain/Chat/ChatDomainPolicy.cs`
> - `server/Nx.Domain/Chat/RoomAuthorizer.cs`
> - `server/Nx.Abstractions/Chat/IRoomMessageActionService.cs` (new)
> - `server/Nx.Abstractions/Chat/IChatRoomService.cs`
> - `server/Nx.Abstractions/Persistence/Chat/IMessageMutationStore.cs` (new)
> - `server/Nx.Abstractions/Persistence/Chat/MessageMutationStatus.cs` (new)
> - `server/Nx.Abstractions/Persistence/Chat/MessageMutationResult.cs` (new)
> - `server/Nx.Abstractions/Realtime/IChatRealtimeNotifier.cs`
> - `server/Nx.Abstractions/Realtime/IRealtimePublisher.cs`
> - `server/Nx.Application/Chat/RoomMessageActionService.cs` (new)
> - `server/Nx.Application/Chat/ChatRoomService.cs`
> - `server/Nx.Infrastructure/Persistence/Chat/ChatSql.MessageActions.cs` (new)
> - `server/Nx.Infrastructure/Persistence/Chat/PostgresMessageMutationStore.cs` (new)
> - `server/Nx.Handlers/Chat/ChatHandlers.MessageActions.cs` (new)
> - `server/Nx.Handlers/Realtime/ChatRealtimeNotifier.cs`
> - `server/Nx.Handlers/Realtime/RealtimePublisher.cs`
> - `server/Nx.Handlers/Realtime/RoomDispatcherRegistry.cs`
> - `server/Nx.Handlers/Realtime/RoomTimelineDispatch.cs`
> - `server/Nx.Handlers/Realtime/RoomTimelineWorkItem.cs`
> - `server/Nx.Host/Composition/ChatComposition.cs`
> - `server/Nx.Host/Composition/ChatStores.cs`
> - `tests/server/Nx.Server.TestDoubles/InMemoryChatStore.MessageActions.cs` (new)
> - `tests/server/Nx.Server.TestDoubles/InMemoryChatStore.cs`
> - `tests/server/Nx.Application.Tests/ChatRoomServiceComposer.cs`
> - `tests/server/Nx.Application.Tests/RoomMessageActionServiceTests.cs` (new)
> - `tests/server/Nx.Application.Tests/MessageMutationStoreIntegrationTests.cs` (new)
> - `tests/server/Nx.Application.Tests/MessageActionOrgIsolationIntegrationTests.cs` (new)
> - `tests/server/Nx.Host.Tests/Realtime/ChatRealtimeNotifierTests.cs`
> - `tests/server/Nx.Host.Tests/ChatMessageActionWebSocketIntegrationTests.cs` (new)
> - any other file under `tests/server/**` that implements `IChatRealtimeNotifier`, `IRealtimePublisher` or constructs `ChatRoomService` and stops compiling (compile-fix only)
> - `client/Nx.Socket/Abstractions/IChatMessageActionSocketClient.cs` (new)
> - `client/Nx.Socket/Abstractions/ISocketSession.cs`
> - `client/Nx.Socket/Session/SocketSession.ChatMessageActions.cs` (new)
> - `tests/client/Nx.Socket.Tests/SocketSessionChatMessageActionTests.cs` (new)
> - `ui/Nx.UI.Core/Abstractions/IChatMessageActionWorkspaceSession.cs` (new)
> - `ui/Nx.UI.Core/Abstractions/IWorkspaceSession.cs`
> - `ui/Nx.UI.Core/Models/ChatMessageItem.cs`
> - `ui/Nx.UI.Core/Resources/Strings.resx`
> - `ui/Nx.UI.Core/Resources/Strings.en.resx`
> - `ui/Nx.UI.Core/Localization/LocalizationService.Strings.cs`
> - `ui/Nx.UI.ViewModels/Timeline/MessageEntryViewModel.cs`
> - `ui/Nx.UI.ViewModels/Timeline/TimelineEntryProjector.cs`
> - `ui/Nx.UI.ViewModels/Workspace/RoomStateCache.cs`
> - `ui/Nx.UI.ViewModels/Workspace/WorkspaceViewModel.MessageActions.cs` (new partial; do NOT edit `WorkspaceViewModel.cs` except the minimum one-line wiring if a partial cannot reach it)
> - `ui/Nx.UI.Components/Views/ConversationTimelineView.axaml`
> - `ui/Nx.UI.Showcase/ShowcaseWorkspaceSession.MessageActions.cs` (new)
> - `app/Nx.Shell/Services/SocketWorkspaceSession.MessageActions.cs` (new)
> - `app/Nx.Shell/Services/WorkspaceModelMapper.cs`
> - `tests/app/Nx.UI.Tests/MessageActionTimelineTests.cs` (new)
> - `tests/app/Nx.UI.Tests/MessageActionWorkspaceViewModelTests.cs` (new)
> - `tests/app/Nx.UI.Tests/SocketWorkspaceMessageActionTests.cs` (new)
> - any other file under `tests/app/**` that implements `IWorkspaceSession` or `ISocketSession` by hand and stops compiling (compile-fix only: add forwarding members)
> - `.agents/skills/chat-domain/SKILL.md` (only the `## Open (TBD)` bullets for edit window, recall window, recalled-content retention)
> - `.agents/skills/chat-domain/reference/message-lifecycle.md` (only the `## Edit` and `## Recall` sections)

## Context

Internal chat can send and pin messages but cannot edit or recall them: `MessageWire` already carries `EditedAtUnixMs`, `IsRecalled` and `ModSeq`, the `message` table already has `mod_seq`, `edited_at`, `recalled_at`, `recalled_by`, and the client already renders an "edited" label and a recalled tombstone, yet no packet ever sets those fields for internal chat. This prompt adds the two individual per-verb write packets (`EditMessage`, `RecallMessage`), the server rules, one `RoomTimelineEvent` push per change that carries the new `ModSeq`, offline convergence through the existing `SyncRoom(since = mod_seq)` delta, the client SDK methods and the Shell/UI actions. Locked decisions that apply: `AGENTS.md` (individual per-verb packets, per-room monotonic sequence, Nalix hashing/crypto only, no E2EE, per-org isolation, push payloads never carry text, PDP Law 91/2025 minimisation, `WireProtocol.Version` is compared with `==`), and the `chat-domain` skill (every timeline change consumes one `room_seq`; recall is a tombstone, never a `DELETE`; commit then fan out). Per `project_wire_contracts_may_change_in_dev` wire contracts may change freely in development, so `WireProtocol.Version` stays `1` and only the golden manifests change.

The design must be reusable: reactions, mentions and typing follow in later prompts. The reusable pieces are (a) `IChatRealtimeNotifier.PublishRoomMessageChangedAsync(..., RoomTimelineEventKind kind, ...)` which carries a full `MessageWire` snapshot with `ModSeq`, and (b) the client `ModSeq` guard in `RoomStateCache.AppendOrReplaceMessage`. Do not implement reactions, mentions edits, typing or read receipts here.

## Findings

- Verified: internal chat has no edit or recall packet. `contracts/Nx.Contracts.Chat/C2S/` contains no `EditMessage` or `RecallMessage` (listing on `origin/master`); `ChatOpCode` has no such constant (`contracts/Nx.Contracts.Chat/ChatOpCode.cs`). The only `RecallMessage` is Omnichannel (`contracts/Nx.Contracts.Omnichannel/C2S/RecallMessage.cs`); the new packet is `Nx.Contracts.Chat.C2S.RecallMessage`, so the namespaces differ but every `using` in files that see both must be checked.
- Verified: wire shape already supports it. `MessageWire` has `ModSeq` (order 3), `EditedAtUnixMs` (12), `IsRecalled` (13) — `contracts/Nx.Contracts.Chat/MessageWire.cs:33,61,73`; golden line `tests/contracts/Nx.Contracts.Tests/wire-dto-manifest.v1.txt:4`.
- Verified: the schema already has a per-message modification sequence; no migration is needed. `message.mod_seq bigint NOT NULL` with `CHECK (mod_seq >= seq)`, `edited_at`, `recalled_at`, `recalled_by`, `pinned_at` — `server/Nx.Infrastructure/Migrations/Scripts/0001_baseline.sql:299-328`; index `ix_message_sync (organization_id, room_id, mod_seq)` (`:335`). Migrations on master are `0001`..`0003` (`0002_registry_external_account_uid.sql`, `0003_inbound_event_payload_redaction_index.sql`); this prompt adds none (`0004` is not needed). `message_revision` does NOT exist in any script (grep over `server/` returns nothing).
- Verified: the sync protocol is already mod_seq-based. `C2S/SyncRoom.SinceModSeq` (`contracts/Nx.Contracts.Chat/C2S/SyncRoom.cs:29`); `ChatSql.SyncRoomDelta` selects `mod_seq > GREATEST($3, cleared_before_seq)` ordered by `mod_seq` and redacts `body` when `recalled_at IS NOT NULL` (`server/Nx.Infrastructure/Persistence/Chat/ChatSql.cs:25-30,253-267`); `RoomSyncService` additionally calls `ChatDomainPolicy.SanitizeRecalledMessages` (`server/Nx.Application/Chat/RoomSyncService.cs:141,198`). The client delta cursor is "max `ModSeq` actually received" (`app/Nx.Shell/Services/SocketWorkspaceSession.cs:240-245`). So an offline client picks up an edit/recall simply because `mod_seq` was bumped; no sync-protocol change is needed.
- Verified: `mod_seq` allocation precedent is the pin store: `AllocateNextRoomSeq` (`UPDATE room SET last_seq = last_seq + 1 ... RETURNING last_seq`, `ChatSql.cs:129-134`) then update the message with `mod_seq = allocated`; a missing target returns without `CommitAsync` so the seq is rolled back (`server/Nx.Infrastructure/Persistence/Chat/PostgresMessagePinStore.cs:34-82`; integration evidence `tests/server/Nx.Application.Tests/MessagePinStoreIntegrationTests.cs`). Prompt 109 recorded that mod_seq values are therefore not gapless (`docs/execution/109-...md:38`).
- Verified: timeline push has no `Kind` plumbing. `RoomTimelineEventKind` has only `MessageCreated = 1` (`contracts/Nx.Contracts.Chat/RoomTimelineEventKind.cs:9-13`); `RoomTimelineDispatch` hard-codes `packet.Kind = RoomTimelineEventKind.MessageCreated` and sets `packet.RoomSeq = message.RoomSeq` (the original seq, not `ModSeq`) (`server/Nx.Handlers/Realtime/RoomTimelineDispatch.cs:56-60`); `ChatWireMapper.ToWireMessage` already blanks body and attachment fields when `RecalledAt` is set (`server/Nx.Handlers/Internal/ChatWireMapper.cs:159-171`); the pin path re-publishes with `PublishRoomMessageCreatedAsync` and `excludeConnectionKey: null` (`server/Nx.Application/Chat/RoomPreferenceService.cs:170-174`).
- Verified: permissions already exist: `Permissions.ChatMessageEditOwn` (`chat.message.edit_own`), `ChatMessageDeleteOwn`, `ChatMessageDeleteAny` (`server/Nx.Domain/Identity/Permissions.cs:69-75`). Room-moderator rule precedent is `RoomAuthorizer.CanPinMessages` (`server/Nx.Domain/Chat/RoomAuthorizer.cs:200-221`): requires room membership, then room moderator/owner or org Admin/Owner.
- Verified: send is the only writer of `message_mention` and `notification_outbox` rows (`ChatSql.Send.cs` `FanOutMessage`), so an edit/recall never creates a notification. `message_mention` has `ON DELETE CASCADE` to `message` and `MarkRoomRead` recomputes `mention_count` excluding recalled rows (`ChatSql.cs:143-165`). `notification_outbox.state`: 1 pending, 2 sending, 3 sent, 4 failed, 5 no_device (`0001_baseline.sql:379`).
- Verified: no oversee/compliance reader exists yet on master (only the permission `compliance.oversee.read` and `OrganizationCapabilities.Oversee`); `audit_log` exists and `IdentitySql.InsertAuditLog` is the insert (`server/Nx.Infrastructure/Persistence/Identity/IdentitySql.cs:402-407`); `AuditAction` ends at `ChannelAccountTokenUpdated = 22`, `AuditTargetKind` at `ChannelAccount = 4`.
- Verified: client already renders the pieces. `ChatMessageItem.IsEdited/IsRecalled` and `WorkspaceModelMapper` mapping (`app/Nx.Shell/Services/WorkspaceModelMapper.cs:57-68`); `MessageEntryViewModel` takes `isEdited`, `editedText`, `recalledText`; `TimelineEntryProjector` passes `loc.Get("MessageRecalledTombstone")` and `loc.Get("MessageEditedLabel")` (`ui/Nx.UI.ViewModels/Timeline/TimelineEntryProjector.cs:234,241`); resx has `MessageRecalledShort` ("Tin nhắn đã thu hồi" / "Message recalled"), `MessageRecalledTombstone` ("Tin nhắn đã được thu hồi" / "Message was recalled"), `MessageEditedLabel` (vi "đã sửa", en "edited") — `ui/Nx.UI.Core/Resources/Strings.resx:441-449`.
- Verified: the internal-chat quote preview is a placeholder today. `WorkspaceModelMapper` builds `QuoteReplyPreview(replyId, loc.Get("QuoteOriginalAuthorFallback"), loc.Get("QuoteOriginalSnippetFallback"))` for every reply (`app/Nx.Shell/Services/WorkspaceModelMapper.cs:58-63`), and `TimelineEntryProjector` forwards `msg.QuoteReply.Snippet` unchanged (`:~240`). So "quote shows recalled/edited text" requires resolving the target from the room's loaded messages at projection time (Task 9); there is nothing to "stop leaking" server-side because the quote never carries the target body.
- Verified: the client replace path is unguarded. `RoomStateCache.AppendOrReplaceMessage` does `list[existingIdx] = message;` unconditionally and sets `LastMessagePreview = message.Body` when `message.RoomSeq >= room.LastSeq` (`ui/Nx.UI.ViewModels/Workspace/RoomStateCache.cs:234-296`); `ChatMessageItem` has no `ModSeq` (`ui/Nx.UI.Core/Models/ChatMessageItem.cs`). Prompt 109 requires edit/recall pushes to carry `ModSeq` and use this guard (`docs/execution/109-...md:114`). `StoredMessage` already carries `ModSeq` (`WorkspaceModelMapper.cs:25`).
- Verified: client SDK pattern for a status-only write is `SendMutationAsync<TPacket>` in a `SocketSession.*.cs` partial (`client/Nx.Socket/Session/SocketSession.ChatManagement.cs:164-176` for `SetMessagePinnedAsync`); push decoding is `SubscribeRoomTimeline` (`SocketSession.Chat.cs:256-263`) producing `ChatTimelinePush(RoomId, RoomSeq, Kind, Message)`; `OnTimelinePush` maps and persists every kind the same way (`app/Nx.Shell/Services/SocketWorkspaceSession.cs:533-542`). Therefore a new `Kind` needs no client decoding change.
- Suspected: after recall the storage object of a chat attachment is still downloadable by room members who know its object id, because `StorageService` authorizes by room membership only (`server/Nx.Application/Storage/StorageService.cs:303-316`). Check with `git grep -n "ChatAttachment" server/Nx.Application/Storage server/Nx.Infrastructure` whether a purge/sweep marks such objects; if not, record it in the PR description as a follow-up (do not change storage in this prompt).
- Suspected: other test doubles hand-implement `IChatRealtimeNotifier`, `IRealtimePublisher`, `IWorkspaceSession` or `ISocketSession` (known: `tests/app/Nx.UI.Tests/SettingsViewModelTests.cs:~697` forwards pin calls by hand). Confirm by building the test projects; fix only compile errors, with forwarding members.

## Key decisions (record them in the PR description)

1. **Identification:** both packets address a message by `RoomId` + `MessageId` (same as `SetMessagePinned`), not by `seq`.
2. **Edit:** author only (`ChatMessageEditOwn`), text-only, unlimited window (chat-domain proposed default), not on system, recalled, expired, attachment-carrying messages, or in an archived room. An edit whose trimmed-equal body is identical to the stored body is a no-op (`OpStatus.Ok`, no `mod_seq`, no push). Mentions are NOT re-parsed in v1: an edit changes only `body`, `edited_at`, `mod_seq` (a later mentions prompt owns that).
3. **Recall window:** author recall within **24 hours** of `created_at` (`ChatDomainPolicy.AuthorRecallWindow`, constant, not yet org-configurable) — `OWNER DECISION NEEDED` (chat-domain lists this as TBD with proposed default 24 h). Moderator removal (room `Moderator`/`Owner`, or org `Admin`/`Owner`, plus `ChatMessageDeleteAny`, plus room membership) has no window and is audited.
4. **No edit history, no recalled-body retention (PDP Law 91/2025 minimisation).** The old text is overwritten on edit; on recall the body is set to `NULL`. No `message_revision` table. Justification: no oversee/compliance reader exists on master that could use revisions, the skill leaves retention as "needs legal review", and adding retention later is additive (a new migration plus a hook inside the same transaction) while erasing text that was once stored is not. Moderator removal is traceable through `audit_log` (ids only, never text). `OWNER DECISION NEEDED` if compliance requires retained revisions; this prompt deliberately does not build that.
5. **Recall side effects (same transaction):** set `body = NULL`, `recalled_at = now`, `recalled_by = actor`, `pinned_at/pinned_by = NULL`, clear attachment columns (`attachment_object_id = NULL`, name/content-type `''`, size/width/height `0`, `attachment_count = 0`), delete the message's `message_mention` rows and decrement `room_member.mention_count` (floor 0) for members whose `last_read_seq < seq`, and delete `notification_outbox` rows for `(organization_id, room_id, seq)` that are still `state = 1` (pending) so no stale "new message" push fires. Row stays as a tombstone (never `DELETE`).
6. **Sequence:** each effective edit/recall consumes exactly one `room_seq` and sets `message.mod_seq` to it (locks taken in the same order as send/pin: room row via `AllocateNextRoomSeq`, then the message row `FOR UPDATE`). A no-op, an invalid request or a denied request rolls back without consuming a seq.
7. **Push:** new `RoomTimelineEventKind.MessageEdited = 2` and `MessageRecalled = 3`; payload is the existing `RoomTimelineEvent` with the full `MessageWire` snapshot (carries `ModSeq`, body blank when recalled). Broadcast to the `r:{org}:{room}` group through the existing per-room single-writer queue, **including the sender's own connection** (`excludeConnectionKey: null`, same as pin) so the sender's UI converges through the same path as other devices; the reply is the status-only `MutationResult`. Pin keeps `MessageCreated` (unchanged behaviour); clients must treat every kind as "upsert the snapshot guarded by `ModSeq`". Mobile/desktop push notifications (FCM/APNs) are untouched and never carry text.
8. **Client convergence:** push is best-effort; correctness comes from `SyncRoom(sinceModSeq)`. Add a `ModSeq` field to `ChatMessageItem` and make `AppendOrReplaceMessage` ignore an incoming snapshot whose `ModSeq` is lower than the stored one (when both are `> 0`).

## Tasks

Implement in this order, one commit per numbered group, building after each.

1. **Contracts.**
   1. `ChatOpCode.cs`: add `EditMessage = 0x2014` and `RecallMessage = 0x2016` (both unused on master; `0x2012` is `MarkRoomRead`, `0x2020` is `SyncRooms`) with `<summary>` docs.
   2. `RoomTimelineEventKind.cs`: add `MessageEdited = 2`, `MessageRecalled = 3`.
   3. `C2S/EditMessage.cs`: `[Packet][GenerateFormatter][SerializePackable(SerializeLayout.Explicit)] public sealed partial class EditMessage : PacketBase<EditMessage>, IPacketStaticOpcode` with `RoomId` (Guid, order 0), `MessageId` (Guid, 1), `Body` (string, 2, default `string.Empty`). Copy the shape of `C2S/SetMessagePinned.cs`.
   4. `C2S/RecallMessage.cs` in namespace `Nx.Contracts.Chat.C2S`: `RoomId` (0), `MessageId` (1).
   5. `Nx.Contracts.Identity.AuditAction`: add `ChatMessageRemovedByModerator = 23`; `AuditTargetKind`: add `Message = 5`.
   6. Update `wire-manifest.v1.txt` (two C2S lines inserted in opcode order) and `wire-dto-manifest.v1.txt` (the `RoomTimelineEventKind` enum line gains `| MessageEdited=2 | MessageRecalled=3`; `AuditAction` and `AuditTargetKind` enum lines gain the new members). Regenerate by running the golden tests and copying the diff they print, not by hand-guessing; do not change any existing line.
   7. `ChatMessageActionContractTests`: `EditMessage_OpCode_Is0x2014`, `RecallMessage_OpCode_Is0x2016`, `RoomTimelineEventKind_EditedAndRecalled_AreTwoAndThree`, `AuditAction_ChatMessageRemovedByModerator_IsTwentyThree`. Do not touch `WireProtocol.Version` (stays `1`).
2. **Domain policy.** `ChatDomainPolicy`: `public static readonly TimeSpan AuthorRecallWindow = TimeSpan.FromHours(24);` and `public static bool IsWithinAuthorRecallWindow(DateTimeOffset createdAt, DateTimeOffset now)` (`now - createdAt <= AuthorRecallWindow`; a future `createdAt` counts as inside). `RoomAuthorizer`: `CanRemoveOthersMessages(EffectivePermissionSet, OrganizationRole, RoomRecord, RoomMemberRecord?)` — membership non-null, `Permissions.ChatMessageDeleteAny` held, and (room role `Moderator`/`Owner` or caller role `Admin`/`Owner`); a DM never grants removal of the peer's message (`room.Kind == RoomKind.Direct` → `false`). Add `CanEditOwnMessages` / `CanRecallOwnMessages` only if the existing helper style needs them; otherwise check `permissions.HasPermission(...)` in the service.
3. **Persistence port + SQL.**
   1. `MessageMutationStatus` enum: `Updated`, `NoOp`, `NotFound`, `NotAuthor`, `NotEditable` (system/recalled-for-edit/attachment/expired), `WindowExpired`. `MessageMutationResult` record: `Status`, `Message` (the committed `MessageRecord`, null unless `Updated`).
   2. `IMessageMutationStore`: `Task<MessageMutationResult> EditMessageAsync(OrganizationId, RoomId, MessageId, MemberId actorId, string newBody, DateTimeOffset nowUtc, CancellationToken)` and `Task<MessageMutationResult> RecallMessageAsync(OrganizationId, RoomId, MessageId, MemberId actorId, bool canRecallOwn, bool canRemoveOthers, TimeSpan authorWindow, DateTimeOffset nowUtc, CancellationToken)`.
   3. `ChatSql.MessageActions.cs` (partial `ChatSql`, hand-written SQL, every statement filtered by `organization_id` and `room_id`, parameterized): `LockMessageForMutation` (`SELECT sender_id, kind, body, recalled_at, expires_at, created_at, attachment_object_id FROM message WHERE organization_id=$1 AND room_id=$2 AND id=$3 FOR UPDATE`), `ApplyMessageEdit` (`UPDATE message SET body=$4, edited_at=$5, mod_seq=$6 WHERE organization_id=$1 AND room_id=$2 AND id=$3 RETURNING {MessageColumns}`), `ApplyMessageRecall` (sets the columns listed in Key decision 5 and `mod_seq`, `RETURNING {MessageColumns}`), `DeleteRecalledMessageMentions` (`DELETE FROM message_mention ... RETURNING member_id`), `DecrementMentionCountsForRecall` (`UPDATE room_member SET mention_count = GREATEST(0, mention_count - 1) WHERE organization_id=$1 AND room_id=$2 AND member_id = ANY($3::uuid[]) AND last_read_seq < $4 AND cleared_before_seq < $4`), `DeletePendingNotificationsForMessage` (`DELETE FROM notification_outbox WHERE organization_id=$1 AND room_id=$2 AND seq=$3 AND state = 1`), and the moderator audit insert (reuse `IdentitySql.InsertAuditLog` if it is accessible from `Nx.Infrastructure.Persistence.Chat`, else add an identical const; `detail_json` contains only ids and `{"reason":"moderator_remove"}`, never body text; `target_kind = AuditTargetKind.Message`, `target_id = messageId`, `target_member_id = original sender`).
   4. `PostgresMessageMutationStore` (copy `PostgresMessagePinStore` structure: `OrganizationDbSession.OpenAsync`, hand-written reader via `ChatDataReaderMapper.ReadMessageRowAsync`, no EF, no reflection): order is (a) `AllocateNextRoomSeq` (room row lock) → null scalar ⇒ `NotFound`; (b) `LockMessageForMutation` → no row ⇒ `NotFound`; (c) validate under the lock — edit: author == actor else `NotAuthor`; `kind` user, not recalled, not expired, no attachment, else `NotEditable`; identical body ⇒ `NoOp`; recall: already recalled ⇒ `NoOp`; author path needs `canRecallOwn` and `now - created_at <= authorWindow` else `WindowExpired`; non-author path needs `canRemoveOthers` else `NotAuthor`; system message ⇒ `NotEditable`; (d) apply; (e) `CommitAsync`. Every non-`Updated` exit returns WITHOUT `CommitAsync` so the allocated seq rolls back. Never log message text; the store has no logger.
   5. Register `PostgresMessageMutationStore` in `server/Nx.Host/Composition/ChatStores.cs` / `ChatComposition.cs` (new `Mutations` member) and construct the new service there. These are the only edits to host composition; do not touch `Startup.cs` or `Program.cs`.
4. **Application service.** `IRoomMessageActionService` with `Task<OpStatus> EditMessageAsync(RequestContext, RoomId, MessageId, string body, CancellationToken)` and `Task<OpStatus> RecallMessageAsync(RequestContext, RoomId, MessageId, CancellationToken)`; add it to the `IChatRoomService` base list and delegate in `ChatRoomService` (new constructor parameter; update `ChatRoomServiceComposer` and `ChatComposition`). `RoomMessageActionService` (model on `RoomPreferenceService.SetMessagePinnedAsync`): `Invalid` for empty ids or a body failing `ChatDomainPolicy.IsValidMessageBody` (edit), `CallerRoomAccessGuard.RequireRoomMemberAsync` for caller status / non-member (`ResolveNonMemberStatus`: private room ⇒ `NotFound`), `Forbidden` for an archived room (`room.ArchivedAt is not null`) and for a missing permission (edit needs `ChatMessageEditOwn`); recall computes `canRecallOwn = HasPermission(ChatMessageDeleteOwn)` and `canRemoveOthers = RoomAuthorizer.CanRemoveOthersMessages(...)`; map store statuses: `Updated`/`NoOp` → `Ok`, `NotFound` → `NotFound`, `NotAuthor`/`WindowExpired` → `Forbidden`, `NotEditable` → `Conflict` (recalled/expired/attachment/system target) except an empty-body edit which is `Invalid`. On `Updated`, call `_chatNotifier.PublishRoomMessageChangedAsync(orgId, record, RoomTimelineEventKind.MessageEdited|MessageRecalled, excludeConnectionKey: null, ct)` strictly after the store returned (commit-then-fan-out). Log only ids through a source-generated logger (reuse the pattern of `RoomMessagingService._logger.MessageCommitted`; add `MessageEdited`/`MessageRecalled` log methods in the existing `Logging` partial the chat services use, ids and seq only — never the body).
5. **Realtime plumbing (reusable by later reaction/mention prompts).** `IChatRealtimeNotifier` and `IRealtimePublisher`: add `Task PublishRoomMessageChangedAsync(OrganizationId, MessageRecord, RoomTimelineEventKind kind, ulong? excludeConnectionKey = null, CancellationToken ct = default)`. Implement in `ChatRealtimeNotifier`/`RealtimePublisher`; thread `kind` through `RoomTimelineWorkItem`, `RoomDispatcherRegistry.EnqueueAsync` and `RoomTimelineDispatch` (replace the hard-coded `MessageCreated`); `PublishRoomMessageCreatedAsync` becomes a one-line call with `MessageCreated`. Keep `packet.RoomSeq = message.RoomSeq` and the full snapshot (`ModSeq` is inside `MessageWire`). The recalled snapshot must go through `ChatWireMapper.ToWireMessage` (already blanks body/attachment) — do not hand-build the wire message. Keep the per-room single-writer queue; do not push from inside the DB transaction.
6. **Handlers.** `ChatHandlers.MessageActions.cs` (partial `ChatHandlers`, model on `HandleSetMessagePinnedAsync` in `ChatHandlers.Management.cs:213-232`): `[PacketOpcode(ChatOpCode.EditMessage)]`, `[PacketPermission(PermissionLevel.GUEST)]`, `[PacketEncryption(true)]`, `[PacketRateLimit(20, 10)]`, `[PacketTimeout(5_000)]`, `[RequirePermission(Permissions.ChatMessageEditOwn)]`, replying through `PacketReplies.ExecuteAuthenticatedMutationAsync` with `MutationResult`; same for `RecallMessage` with `[RequirePermission(Permissions.ChatMessageDeleteOwn)]` (moderators hold both `DeleteOwn` and `DeleteAny` by role grant; the service additionally evaluates `DeleteAny`). Do not write the body into any log or exception message.
7. **Client SDK (`client/Nx.Socket`).** New `IChatMessageActionSocketClient` with `Task<OpStatus> EditMessageAsync(Guid roomId, Guid messageId, string body, CancellationToken ct = default)` and `Task<OpStatus> RecallMessageAsync(Guid roomId, Guid messageId, CancellationToken ct = default)`; add it to `ISocketSession`'s base list; implement in the NEW partial `SocketSession.ChatMessageActions.cs` via `SendMutationAsync<EditMessage>/<RecallMessage>` (see `SocketSession.ChatManagement.cs:164-176`). Do not edit any existing `SocketSession*.cs` file (prompt 150 owns them). Event handling needs no new code: `SubscribeRoomTimeline` already surfaces `Kind` and the snapshot; add one XML-doc note on `ChatTimelinePush.Kind` only if the file is otherwise untouched (it is not in the declared paths, so skip it).
8. **Shell session + UI abstraction.** New `IChatMessageActionWorkspaceSession` (`EditMessageAsync(Guid roomId, Guid messageId, string body, ct)`, `RecallMessageAsync(Guid roomId, Guid messageId, ct)`, both `Task<OpStatus>`), added to `IWorkspaceSession`'s list; implement in the NEW partial `SocketWorkspaceSession.MessageActions.cs` by wrapping `_socket.EditMessageAsync/RecallMessageAsync` in `SocketCallGuard.StatusAsync(...)` (call the guard, do not edit `SocketCallGuard.cs` — prompt 150 touches it); implement the Showcase session in `ShowcaseWorkspaceSession.MessageActions.cs` (returns `OpStatus.Ok`, mutating nothing). Add `public long ModSeq { get; init; }` to `ChatMessageItem` and set it in `WorkspaceModelMapper.MapMessage` from `s.ModSeq` (single added line near `IsEdited`).
9. **Timeline state + UI.**
   1. `RoomStateCache.AppendOrReplaceMessage`: in the `else list[existingIdx] = message;` branch skip the replacement when `message.ModSeq > 0 && list[existingIdx].ModSeq > message.ModSeq` (stale snapshot). Do not change `InsertBySeq`. Preview rule: when the incoming message `IsRecalled`, `LastMessagePreview` is `loc.Get("MessageRecalledShort")` (reuse the pattern already at `RoomStateCache.cs:~215`); the existing `isLatest` check (`message.RoomSeq >= room.LastSeq`) keeps an edit of an old message from regressing the preview, and `incrementUnread` already requires `existingIdx < 0`, so an edit/recall never raises the unread count (assert this in a test). Do NOT feed `ModSeq` into `LastSeq`/unread logic.
   2. `TimelineEntryProjector.Project(...)`: build a `Dictionary<Guid, ChatMessageItem>` of the room's loaded messages once, and for a message with `QuoteReply` resolve the quote: target found and `IsRecalled` → snippet `loc.Get("MessageRecalledShort")`; found and not recalled → current `Body` trimmed to 120 chars with `…`, author = target `SenderName`; not found → keep the existing fallback strings. The quote must never show a recalled body (the cached body is already blank for recalled snapshots). Because any edit/recall snapshot replaces the target row and triggers `RebuildTimeline`, quoted text refreshes with no extra push.
   3. `WorkspaceViewModel.MessageActions.cs` (partial): `EditMessageCoreAsync(Guid messageId, string newBody)` and `RecallMessageCoreAsync(Guid messageId)` that call `_session.EditMessageAsync/RecallMessageAsync` and, on `OpStatus.Ok`, do nothing locally (the push converges the row); on non-Ok surface the existing transient error path used by `TogglePinMessageCoreAsync` (`WorkspaceViewModel.RoomModals.cs:~150`) with a localized message. Wire the commands into `TimelineEntryProjector` through new optional delegate parameters (`Func<Guid, string, Task>? editMessageAsync`, `Func<Guid, Task>? recallMessageAsync`) defaulting to `null` so omnichannel and showcase callers compile unchanged; thread them in at the single existing `TimelineEntryProjector.Project(...)` call site.
   4. `MessageEntryViewModel`: add `CanEditMessage` (`IsOutgoing && !IsRecalled && !HasAttachment && !IsInternalNote && edit delegate present`), `CanRecallMessage` (`!IsRecalled && recall delegate present && caller may recall: author within 24 h for own messages, or `CanModerateMessages` for others` — pass the booleans in from the projector; the server stays authoritative), `EditActionLabel`, `RecallActionLabel`, `EditMessageCommand`, `RecallMessageCommand`. Reuse the existing optional-parameter style. In `ConversationTimelineView.axaml` add two menu items beside the pin item (both menu blocks around lines 751 and 890) bound to these properties, and an inline edit affordance: selecting Edit puts the body into the composer in an "editing" mode with Save/Cancel (or, if the composer cannot host it without touching `WorkspaceView`/composer files owned by 150, use a small modal ViewModel `EditMessageModalViewModel` under `ui/Nx.UI.ViewModels/Workspace/` — choose the modal; it avoids `WorkspaceView*`). Recall asks for confirmation (existing confirm modal pattern; reuse, do not invent a new dialog framework).
   5. Localization (vi-VN default in `Strings.resx`, en-US in `Strings.en.resx`, exposed through `LocalizationService.Strings.cs` like neighbouring keys): change `MessageEditedLabel` vi value from "đã sửa" to "đã chỉnh sửa" and keep en "edited"; render it as "(đã chỉnh sửa)" / "(edited)" by formatting in `TimelineEntryProjector` (`$"({loc.Get("MessageEditedLabel")})"`), not by embedding parentheses in the resource; keep `MessageRecalledTombstone` as is (vi "Tin nhắn đã được thu hồi", en "Message was recalled"). New keys, each in both files: `MessageActionEdit` ("Chỉnh sửa" / "Edit"), `MessageActionRecall` ("Thu hồi" / "Recall"), `MessageEditDialogTitle`, `MessageEditSave`, `MessageEditCancel`, `MessageRecallConfirmTitle`, `MessageRecallConfirmBody` (must not interpolate message text), `MessageActionFailed`. `tests/app/Nx.UI.Tests/LocalizationResxTests.cs` enforces vi/en parity — keep it green.
10. **Chat-domain docs.** In `.agents/skills/chat-domain/SKILL.md` `## Open (TBD)` replace the three bullets (edit window, member-visible edit history, recalled-content retention) with the decisions above (edit unlimited; recall 24 h constant, org-configurable later; no history kept, body erased on recall; owner may revisit). In `reference/message-lifecycle.md` adjust the `## Edit` and `## Recall` sections to say `message_revision` is not created in v1 and recall erases the body in the same transaction. Touch nothing else in those files.

## Tests (names are binding)

Server unit (`tests/server/Nx.Application.Tests/RoomMessageActionServiceTests.cs`, in-memory store):
- `EditMessage_ByAuthor_ReturnsOkAndPublishesEditedKindWithNewModSeq`
- `EditMessage_ByAnotherMember_ReturnsForbiddenAndPublishesNothing`
- `EditMessage_SameBody_ReturnsOkWithoutPublishOrSeqConsumption`
- `EditMessage_OnRecalledMessage_ReturnsConflict`
- `EditMessage_OnAttachmentMessage_ReturnsConflict`
- `EditMessage_WhitespaceBody_ReturnsInvalid`
- `EditMessage_InArchivedRoom_ReturnsForbidden`
- `EditMessage_NonMemberOfPrivateRoom_ReturnsNotFound`
- `RecallMessage_ByAuthorWithin24h_ReturnsOkAndPublishesRecalledKind`
- `RecallMessage_ByAuthorAfter24h_ReturnsForbidden`
- `RecallMessage_ByModeratorAfter24h_ReturnsOk`
- `RecallMessage_ByOrgAdminNotInRoom_ReturnsNotFound` (membership required; admin never reads or acts on a room they are not in)
- `RecallMessage_ByPlainMemberOfAnotherSendersMessage_ReturnsForbidden`
- `RecallMessage_Twice_SecondReturnsOkWithoutPublish`
- `RecallMessage_PublishedSnapshot_HasNoBodyAndNoAttachmentFields`

Store integration, Testcontainers (`MessageMutationStoreIntegrationTests`, pattern `MessagePinStoreIntegrationTests` with `SendPathHarness`, `[Trait("Category","Integration")]`):
- `EditMessage_Success_AllocatesExactlyOneSeqAndSetsModSeqAndEditedAt` (send seq 1, edit ⇒ `message.mod_seq = 2`, `room.last_seq = 2`, `seq` still 1)
- `EditMessage_NoOpAndDenied_LeaveLastSeqUnchanged`
- `RecallMessage_Success_NullsBodyClearsAttachmentPinMentionsAndPendingOutbox` (assert via `AdminScalarAsync`: `body IS NULL`, `recalled_by = actor`, `message_mention` count 0, pending `notification_outbox` count 0 for that seq, `room_member.mention_count` decremented but never below 0)
- `RecallMessage_TombstoneStaysInSyncRoomDelta` (a client at `sinceModSeq = 1` receives the recalled row with `IsRecalled = true`, empty body via `PostgresRoomTimelineStore`/`ChatSql.SyncRoomDelta`)
- `EditThenRecall_OfflineClientConverges_SyncRoomReturnsOnlyLatestState` (state-based sync returns one row with the highest `mod_seq`)
- `RecallMessage_ByModerator_WritesAuditRowWithoutBodyText` (audit `detail_json` does not contain the original body string)
- `ConcurrentEditAndSend_BothCommit_SeqsAreContiguousAndUnique`
- `ReplyToRecalledMessage_StillSyncs_ReplyToMessageIdIntact`

Isolation (`MessageActionOrgIsolationIntegrationTests`): `EditMessage_MessageIdFromOtherOrganization_ReturnsNotFoundAndDoesNotChangeRow` and `RecallMessage_MessageIdFromOtherOrganization_ReturnsNotFoundAndDoesNotChangeRow` — seed org A and org B with the same-shaped room, call the store/service as org B's member with org A's `RoomId`/`MessageId`; assert `OpStatus.NotFound` (service) / `MessageMutationStatus.NotFound` (store), org A's `body`, `mod_seq` and `room.last_seq` unchanged, and no org B row touched.

Wire/host (`tests/server/Nx.Host.Tests`): `ChatMessageActionWebSocketIntegrationTests.EditMessage_FromOneClient_OtherClientReceivesRoomTimelineEventKindEdited` and `RecallMessage_FromOneClient_OtherClientReceivesRoomTimelineEventKindRecalledWithEmptyBody`; extend `ChatRealtimeNotifierTests` with `PublishRoomMessageChangedAsync_UsesGivenKindAndMessageModSeq` (captured `RoomTimelineEvent.Kind == MessageEdited`, `Message.ModSeq` equals the record's). Add an assertion helper that serialised push bytes for a recalled message contain no occurrence of the original body UTF-8 bytes.

Client (`tests/client/Nx.Socket.Tests/SocketSessionChatMessageActionTests.cs`): `EditMessageAsync_SendsEditMessagePacketWithRoomMessageAndBody_ReturnsStatus`, `RecallMessageAsync_SendsRecallMessagePacket_ReturnsStatus`, `SubscribeRoomTimeline_EditedKind_SurfacesKindAndModSeq` (follow the neighbouring `SocketSession*Tests` fakes).

UI / headless where the pattern exists (`tests/app/Nx.UI.Tests`):
- `MessageActionTimelineTests.StalePushWithLowerModSeq_DoesNotOverwriteNewerSnapshot`
- `MessageActionTimelineTests.EditPush_ReplacesBodyAndSetsEditedWithoutIncrementingUnread`
- `MessageActionTimelineTests.RecallPush_ShowsTombstoneAndClearsAttachment`
- `MessageActionTimelineTests.RecallPushOfLatestMessage_SetsRoomPreviewToRecalledShortText`
- `MessageActionTimelineTests.EditPushOfOldMessage_DoesNotRegressRoomPreview`
- `MessageActionTimelineTests.ReplyQuote_TargetRecalled_ShowsRecalledSnippetNotBody`
- `MessageActionTimelineTests.ReplyQuote_TargetEdited_ShowsEditedBodyAfterRebuild`
- `MessageActionTimelineTests.EditedLabel_RendersParenthesizedInViAndEn` (vi "(đã chỉnh sửa)", en "(edited)"; use `LocalizationService` for both cultures)
- `MessageActionTimelineTests.CanEditAndCanRecall_FlagsFollowAuthorshipRecalledAndAttachmentRules`
- `MessageActionWorkspaceViewModelTests.RecallCommand_CallsSessionAndLeavesLocalRowToThePush`
- `SocketWorkspaceMessageActionTests.OfflineEditDeliveredBySyncRoomDelta_UpdatesStoredRowAndCursor` (pattern `SocketWorkspaceDeltaSyncTests`/`SocketWorkspacePushCursorTests`: delta returns the edited snapshot with higher `ModSeq`, cursor advances to it)
- one headless view test in the existing `HeadlessWorkspaceViewTests` style only if its fixtures render the timeline context menu without further changes; otherwise state in the PR that no headless menu test was added and why.

## Constraints

- **Parallel prompt 150.** Prompt 150 runs in parallel or just before and touches `client/Nx.Socket/Session/SocketSession*.cs`, `app/Nx.Shell/Services/SocketCallGuard.cs`, the `ui` localization files and `WorkspaceViewModel`/`WorkspaceView`. This prompt therefore (a) puts all new client code in NEW partial files (`SocketSession.ChatMessageActions.cs`, `SocketWorkspaceSession.MessageActions.cs`, `WorkspaceViewModel.MessageActions.cs`, `ShowcaseWorkspaceSession.MessageActions.cs`) and only appends one interface to `ISocketSession`/`IWorkspaceSession`; (b) only calls `SocketCallGuard`, never edits it; (c) adds resx keys in one contiguous block at the END of each resx file and one block at the end of `LocalizationService.Strings.cs` to keep merges trivial, with the single in-place change being the `MessageEditedLabel` vi value; (d) does not edit `WorkspaceView*.axaml` or `WorkspaceViewModel.cs`. Before the first commit and again right before the final push run `git fetch origin master && git merge origin/master` (never `git rebase`); on a conflict keep BOTH sides (both sets of new resx entries, both new interface lines, both new constructor parameters) and re-run the full Verification list. If 150 changed the shape of a symbol this prompt calls, adapt the call, do not revert 150.
- **Later prompts (reactions, mentions, typing).** Keep `PublishRoomMessageChangedAsync` and the `ModSeq` guard generic; do not add reaction/mention/typing packets, enum values, SQL or UI (`feedback_no_speculative_contracts`: a wire packet is added only in the prompt that implements its handler). `RoomTimelineEventKind` gets only the two values this prompt's handlers emit.
- **Orchestration.** Prefer the Nalix built-ins already used by sibling handlers (`PacketRateLimit`, `PacketTimeout`, `RequirePermission`); do not add a custom limiter (`feedback_prefer_nalix_standard`). New names must not contain `Admin`/`Core` arbitrarily (`feedback_project_naming`).
- Org isolation (`chat-domain`, `identity-and-deployment`, `do-not-do`): every SQL statement filters by `organization_id` AND `room_id`/id; run inside `OrganizationDbSession` so forced RLS applies; fail closed (`NotFound`) for any id not in the caller's org; the cross-org tests above are mandatory, not optional.
- Privacy (`chat-domain`, PDP Law 91/2025): never log, audit-write or push message text; recalled content is erased, not flagged; push/FCM payloads are untouched. The plausible wrong fix — keep the body and only set `recalled_at`, relying on `SanitizeRecalledMessages` to hide it — is wrong: a flag that still stores the body is what the skill rejects ("recall implemented as a flag that still ships the body"); the SQL must null it.
- Another plausible wrong fix: hard `DELETE` of the row on recall, or allocating the seq with `max(seq)+1`/in memory. Both break the gapless-per-row seq stream, the reply FK `(organization_id, room_id, reply_to_message_id)` and delta sync. Use the room-row counter and a tombstone.
- Another plausible wrong fix: pushing before commit, or encoding the edit as a second `MessageCreated`. Publish only after `CommitAsync`, with the new kinds.
- Another plausible wrong fix: client replaces a row by arrival order. Always guard by `ModSeq`; a recall must never be resurrected by a late "edited" snapshot or by an older delta page.
- Wire (`nalix-core`): add individual per-verb packets only; no multiplexed command packet; status-only writes reply `MutationResult` through `PacketReplies.ExecuteAuthenticatedMutationAsync`. Update both golden manifests in the same PR; leave `WireProtocol.Version = 1`.
- C# 14 / Native AOT (`csharp-aot`): PPN Systems Apache-2.0 two-line header, explicit types (no `var`), `this.` on instance members (existing files that use `_field` style stay as they are; match the local file), no `Nx`/`Nalix`/`Avalonia` type prefixes, no reflection serializers, no EF Core, no `System.Security.Cryptography` in `server/`; source-generated logging only.
- Client (`avalonia-client`): vi-VN default and en-US in the same change; no hard-coded UI strings; Avalonia code stays in `ui/Nx.UI.Components`, logic in `ViewModels`; local store must end with an empty body for a recalled row (the mapper already blanks it; assert in the delta test).
- Stay strictly inside `Declared paths`; any required edit outside them is a blocker issue, not an ad-hoc change. Compile-fix-only edits to test doubles are allowed where the declared paths say so.

## Definition of done

- [ ] `EditMessage` (`0x2014`) by the author in an active room returns `MutationResult` with `OpStatus.Ok`; the DB row has the new `body`, `edited_at` set, `mod_seq = room.last_seq` (exactly previous head + 1) and unchanged `seq`; every connection in `r:{org}:{room}` (including the sender's) receives one `RoomTimelineEvent` with `Kind == RoomTimelineEventKind.MessageEdited (2)` and `Message.ModSeq` equal to that value (`MessageMutationStoreIntegrationTests.EditMessage_Success_AllocatesExactlyOneSeqAndSetsModSeqAndEditedAt`, `ChatMessageActionWebSocketIntegrationTests.EditMessage_FromOneClient_...`).
- [ ] `EditMessage` by a non-author returns `OpStatus.Forbidden`; on a recalled message `OpStatus.Conflict`; with the stored body unchanged returns `OpStatus.Ok` and `room.last_seq` is unchanged and no push is emitted.
- [ ] `RecallMessage` (`0x2016`) by the author within 24 h, or by a room moderator/owner/org admin who is a room member at any time, returns `OpStatus.Ok`; the row then has `body IS NULL`, `recalled_at`/`recalled_by` set, `pinned_at IS NULL`, attachment columns cleared, no `message_mention` rows, no `state = 1` `notification_outbox` row for its seq, `mod_seq` = new head; the push has `Kind == MessageRecalled (3)`, `IsRecalled = true`, empty `Body` and empty attachment fields, and the wire bytes do not contain the original text.
- [ ] Author recall after 24 h returns `OpStatus.Forbidden`; a plain member recalling someone else's message returns `OpStatus.Forbidden`; an org admin who is not a room member returns `OpStatus.NotFound`/`Forbidden` per `ResolveNonMemberStatus` and changes nothing.
- [ ] Cross-org: `EditMessage`/`RecallMessage` from a session bound to org B targeting org A's `RoomId` + `MessageId` returns `OpStatus.NotFound` and leaves org A's `message.body`, `message.mod_seq` and `room.last_seq` unchanged (`MessageActionOrgIsolationIntegrationTests`).
- [ ] A client whose cursor is below the change receives the edited/recalled row via `SyncRoom(sinceModSeq)` (state-based, one row with the highest `mod_seq`, recalled rows are tombstones with empty body) and the local cursor advances to that `ModSeq` (`EditThenRecall_OfflineClientConverges_...`, `SocketWorkspaceMessageActionTests.OfflineEditDeliveredBySyncRoomDelta_...`).
- [ ] A reply whose target is recalled shows the `MessageRecalledShort` snippet and never any body text; a reply whose target is edited shows the new body after the edit snapshot arrives (`MessageActionTimelineTests.ReplyQuote_*`); an older-`ModSeq` snapshot never overwrites a newer one (`StalePushWithLowerModSeq_...`); an edit/recall does not change `UnreadCount`.
- [ ] vi-VN renders "(đã chỉnh sửa)" and "Tin nhắn đã được thu hồi"; en-US renders "(edited)" and "Message was recalled"; `LocalizationResxTests` passes with the new keys in both files.
- [ ] `git diff origin/master -- contracts/Nx.Contracts.Common` is empty (`WireProtocol.Version` still `1`); both golden manifests contain `0x2014`/`0x2016`, the two new `RoomTimelineEventKind` members and the two new `AuditAction`/`AuditTargetKind` members, and `WireManifestGoldenTests`/`WireDtoManifestGoldenTests` pass.
- [ ] No new migration file exists (`git diff --name-only origin/master -- server/Nx.Infrastructure/Migrations` is empty); `git grep -n "message_revision" -- server` is empty.
- [ ] The PR description records: the six key decisions, the two `OWNER DECISION NEEDED` items (24 h recall window; no edit history / body erased on recall), the storage-object-after-recall follow-up outcome, and whether a headless menu test was added.
- [ ] All `Verification` commands exit `0` with `0 Warning(s), 0 Error(s)` and zero test failures.

## Verification

```pwsh
# Run sequentially — never run dotnet build/test in parallel, and target .csproj directly:
dotnet build contracts/Nx.Contracts.Chat/Nx.Contracts.Chat.csproj -c Release
dotnet build server/Nx.Host/Nx.Host.csproj -c Release
dotnet build client/Nx.Socket/Nx.Socket.csproj -c Release
dotnet build ui/Nx.UI.Showcase/Nx.UI.Showcase.csproj -c Release
dotnet build app/Nx.Shell/Nx.Shell.csproj -c Release
dotnet test tests/contracts/Nx.Contracts.Tests/Nx.Contracts.Tests.csproj -c Release --verbosity minimal
dotnet test tests/server/Nx.Application.Tests/Nx.Application.Tests.csproj -c Release --verbosity minimal
dotnet test tests/server/Nx.Host.Tests/Nx.Host.Tests.csproj -c Release --verbosity minimal
dotnet test tests/client/Nx.Socket.Tests/Nx.Socket.Tests.csproj -c Release --verbosity minimal
dotnet test tests/app/Nx.UI.Tests/Nx.UI.Tests.csproj -c Release --verbosity minimal
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
# AOT gate for the host (server must stay trimming/AOT clean):
dotnet publish server/Nx.Host/Nx.Host.csproj -c Release -r linux-x64 -p:PublishAot=true
```

## Out of scope

- Reactions, mention re-parsing on edit, typing indicators, read-receipt changes, "delete for me", forward, drafts.
- `message_revision` / edit-history storage, any oversee or compliance reader, org-configurable `edit_window`/`recall_window` settings (constants only; follow-up once the org-settings surface exists).
- Optimistic concurrency (`expected_mod_seq`) on `EditMessage`.
- Offline-queued edits/recalls in the client outbox (v1 requires a live connection; failed calls surface the error).
- Editing messages that carry attachments; storage-object deletion or ACL changes after recall (record as follow-up).
- Omnichannel `RecallMessage` (`Nx.Contracts.Omnichannel`) and Blazor portal (`wasm/Nx.Web`) behaviour.
- Changing the pin republish `Kind` (stays `MessageCreated`), `WireProtocol.Version`, `Startup.cs`, `Program.cs`, `Directory.Packages.props`, `Nx.sln`.
- Any change to prompt 150's files beyond the one-line interface additions and resx/localization appends listed above.
