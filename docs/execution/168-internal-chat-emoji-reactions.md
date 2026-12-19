# 168 — Add internal-chat emoji reactions (Zalo/Telegram style) end to end

> **Coordinator decisions (binding):**
> - **D1–D6 and the permission choice are accepted as written.** Reuse `ChatMessagePost`; add no new permission and no `AuditAction`.
> - **Numbers:**
>   - migration **`0009_message_reaction.sql`** (0007 belongs to 164, 0008 to 165);
>   - opcodes **`0x2074` / `0x2076`**;
>   - `RoomTimelineEventKind.MessageReactionsChanged = 4`.
>   Do not renumber without a coordinator comment.
> - **Start condition:** start only once PR #222 (157) is on master. Your branch starts from origin master after that merge.
> - **Architecture budgets** (issue #211 rule):
>   - no new partials on pinned types;
>   - never raise a numeric budget in `tests/architecture/**`;
>   - put new behaviour in child ViewModels or collaborators;
>   - edit architecture test files only to register new type names.
> - **Wire contracts:** if Nalix cannot serialise `ReactionWire[]` inside `MessageWire`, use the parallel-array fallback. `WireProtocol.Version` stays 1, and the golden manifest is updated in the same PR.
> - **The "genuinely new" unread/notification fix is required,** with regression tests.
> - **Retention purge tombstones messages and does not delete them (finding from prompt 171), so `ON DELETE CASCADE` never fires for purged messages.** Both 158 purge tombstone statements in `RetentionSql` must also delete their victims' `message_reaction` rows explicitly, in the same transaction. Add the test `RetentionPurge_TombstonedMessages_LoseTheirReactions` (real PG). The recall path also deletes reactions explicitly, as the prompt already says. `RetentionSql` and its test file are approved extra paths.
> - **Merging:** merge origin/master often and never rebase.


> **Decisions (D1–D6 are recommended defaults; the owner may overrule them before or during review, record the outcome in the PR description):**
> - **D1 — one or several reactions per member per message:** **one.** A member holds at most one reaction per message; reacting with a different emoji replaces the old one (Zalo/Telegram behaviour). Primary key `(organization_id, message_id, member_id)`. Alternative (several per member, chat-domain's "≤ 3") is NOT built; it would only change the primary key and the `SetReaction` upsert.
> - **D2 — emoji set:** **server-side allowlist of exactly six**, the same glyphs as `ZaloReactionCatalog` (`👍 ❤️ 😆 😮 😭 😡`), so the existing six-item flyout, chips and omnichannel chips stay visually identical and no AXAML changes. Free Unicode with a length cap is NOT built (needs an emoji-sequence validator that is AOT-safe, and allows unbounded distinct emojis per message). Widening the set later is a one-array change plus picker items.
> - **D3 — push path:** **reuse the 157 timeline path.** A reaction change allocates one `room_seq`, sets `message.mod_seq` to it, and publishes the full `MessageWire` snapshot through `IChatRealtimeNotifier.PublishRoomMessageChangedAsync` with a **new kind `RoomTimelineEventKind.MessageReactionsChanged = 4`** (157 gives every change its own kind; clients treat every kind as "upsert guarded by `ModSeq`"). Offline devices converge through `SyncRoom(sinceModSeq)` with no protocol change. No dedicated packet or channel.
> - **D4 — "mine" in a broadcast:** the push is ONE packet for the whole `r:{org}:{room}` group, so it cannot carry per-viewer flags. Pushed snapshots are viewer-neutral (`ReactedByMe = false`) but each `ReactionWire` also carries `ReactorIds` (first 100 reactors by `created_at`); the client derives "mine" from them. Per-viewer reads (`SyncRoom`, `GetRoomHistory`) fill `ReactedByMe` server-side. For a chip with more than 100 reactors where the caller is not listed, the client keeps its previous local flag.
> - **D5 — packets:** idempotent **`SetReaction`** (replace semantics) and **`RemoveReaction`**, not the `ToggleReaction` named in the chat-domain skill (a toggle is not idempotent across retries/devices). The skill text is updated in this prompt.
> - **D6 — rooms that restrict posting:** reactions are allowed for any member of an **active** room, including read-only/announcement rooms (Telegram channel behaviour); only archived rooms, recalled, system and expired messages refuse them.

> **Type:** feat
> **Scope:** `shared: internal chat reactions` (contracts, migration, `server/chat`, `client/socket`, `app/shell`, `ui/timeline`)
> **Depends on:** **157 (internal chat edit/recall, PR #222) merged on `origin/master`** — this prompt calls `IChatRealtimeNotifier.PublishRoomMessageChangedAsync`, `RoomTimelineEventKind` values 2/3, `PostgresMessageMutationStore`, the `ModSeq` guard in `RoomStateCache.AppendOrReplaceMessage` and `CallerRoomAccessGuard.RequireRoomMemberAsync(..., requireActiveRoom: true)`; none of them exist on master without 157. Do not start before 157 is merged. Conflict risk with 158/159/164 (migrations `0005`, `0006`) and 157 follow-ups: merge `origin/master` into the branch before starting and before the final push; never rebase.
> **Declared paths:**
> - `contracts/Nx.Contracts.Chat/ChatOpCode.cs`
> - `contracts/Nx.Contracts.Chat/RoomTimelineEventKind.cs`
> - `contracts/Nx.Contracts.Chat/MessageWire.cs`
> - `contracts/Nx.Contracts.Chat/ReactionWire.cs` (new)
> - `contracts/Nx.Contracts.Chat/ReactionEmoji.cs` (new)
> - `contracts/Nx.Contracts.Chat/C2S/SetReaction.cs` (new)
> - `contracts/Nx.Contracts.Chat/C2S/RemoveReaction.cs` (new)
> - `tests/contracts/Nx.Contracts.Tests/wire-manifest.v1.txt`
> - `tests/contracts/Nx.Contracts.Tests/wire-dto-manifest.v1.txt`
> - `tests/contracts/Nx.Contracts.Tests/ChatReactionContractTests.cs` (new)
> - `server/Nx.Infrastructure/Migrations/Scripts/0009_message_reaction.sql` (new)
> - `tests/server/Nx.Application.Tests/BaselineSchemaMigrationTests.cs` (only the expected-resource list in `EmbeddedMigrations_ExactlyTheKnownSet_ArePresent`)
> - `tests/server/Nx.Application.Tests/SqlMigrationRunnerHistoryIntegrationTests.cs` (only the expected script-name list)
> - `server/Nx.Domain/Chat/MessageRecord.cs`
> - `server/Nx.Domain/Chat/MessageReactionSummary.cs` (new)
> - `server/Nx.Abstractions/Chat/IRoomReactionService.cs` (new)
> - `server/Nx.Abstractions/Chat/IChatRoomService.cs`
> - `server/Nx.Abstractions/Persistence/Chat/IMessageReactionStore.cs` (new)
> - `server/Nx.Abstractions/Persistence/Chat/MessageReactionStatus.cs` (new)
> - `server/Nx.Abstractions/Persistence/Chat/MessageReactionResult.cs` (new)
> - `server/Nx.Application/Chat/RoomReactionService.cs` (new)
> - `server/Nx.Application/Chat/ChatRoomService.cs`
> - `server/Nx.Application/Internal/Logging.cs`
> - `server/Nx.Infrastructure/Persistence/Chat/ChatSql.Reactions.cs` (new)
> - `server/Nx.Infrastructure/Persistence/Chat/ReactionAggregateReader.cs` (new)
> - `server/Nx.Infrastructure/Persistence/Chat/PostgresMessageReactionStore.cs` (new)
> - `server/Nx.Infrastructure/Persistence/Chat/PostgresMessageMutationStore.cs` (157's file: attach aggregates on edit, delete reactions on recall)
> - `server/Nx.Infrastructure/Persistence/Chat/PostgresMessagePinStore.cs` (attach aggregates to the republished pin snapshot)
> - `server/Nx.Infrastructure/Persistence/Chat/PostgresRoomTimelineStore.cs` (viewer-aware aggregates on `SyncRoomDeltaAsync` and `GetRoomHistoryBeforeAsync`)
> - `server/Nx.Handlers/Chat/ChatHandlers.Reactions.cs` (new)
> - `server/Nx.Handlers/Internal/ChatWireMapper.cs`
> - `server/Nx.Host/Composition/ChatComposition.cs`
> - `server/Nx.Host/Composition/ChatStores.cs`
> - `tests/server/Nx.Server.TestDoubles/InMemoryChatStore.Reactions.cs` (new)
> - `tests/server/Nx.Server.TestDoubles/InMemoryChatStore.cs`
> - `tests/server/Nx.Application.Tests/ChatRoomServiceComposer.cs`
> - `tests/server/Nx.Application.Tests/RoomReactionServiceTests.cs` (new)
> - `tests/server/Nx.Application.Tests/MessageReactionStoreIntegrationTests.cs` (new)
> - `tests/server/Nx.Application.Tests/MessageReactionOrgIsolationIntegrationTests.cs` (new)
> - `tests/server/Nx.Host.Tests/ChatReactionWebSocketIntegrationTests.cs` (new)
> - any other file under `tests/server/**` that constructs `ChatRoomService` or implements `IChatRoomService` and stops compiling (compile-fix only)
> - `client/Nx.Socket/Abstractions/IChatReactionSocketClient.cs` (new)
> - `client/Nx.Socket/Abstractions/ISocketSession.cs` (append one base interface)
> - `client/Nx.Socket/Session/SocketSession.ChatReactions.cs` (new)
> - `client/Nx.Socket/Session/SocketSession.Chat.cs` (only `CopyMessage`)
> - `client/Nx.Socket/Chat/ChatMessageSnapshot.cs`
> - `client/Nx.Socket/Chat/ChatReactionSnapshot.cs` (new)
> - `tests/client/Nx.Socket.Tests/SocketSessionChatReactionTests.cs` (new)
> - `app/Nx.Shell/Services/ChatReactionSessionService.cs` (new)
> - `app/Nx.Shell/Services/ReactionSessionService.cs` (new)
> - `app/Nx.Shell/Services/SocketWorkspaceSession.cs` (ONLY the three in-place line swaps in Task 8; line count must not grow)
> - `app/Nx.Shell/Services/WorkspaceModelMapper.cs`
> - `ui/Nx.UI.Core/Models/ReactionSummaryItem.cs` (init-only `ReactorIds`)
> - `ui/Nx.UI.ViewModels/Timeline/ReactionBarBuilder.cs` (new)
> - `ui/Nx.UI.ViewModels/Timeline/TimelineEntryProjector.cs`
> - `ui/Nx.UI.ViewModels/Workspace/RoomStateCache.cs`
> - `tests/app/Nx.UI.Tests/ChatReactionTimelineTests.cs` (new)
> - `tests/app/Nx.UI.Tests/ChatReactionSessionServiceTests.cs` (new)
> - `tests/app/Nx.UI.Tests/ZaloReactionPickerTests.cs` (only `MessengerRoom_And_InternalRoom_KeepSingleQuickLikeAndNoPicker`)
> - any other file under `tests/app/**` that implements `ISocketSession` by hand and stops compiling (compile-fix only: add forwarding members)
> - `tests/architecture/Nx.Architecture.Tests/SocketWorkspaceSessionStructureTests.cs` (ADD two entries to `s_collaboratorLines` for the two new collaborators; never change an existing number)
> - `.agents/skills/chat-domain/SKILL.md` (only the two `ToggleReaction` mentions)
> - `.agents/skills/chat-domain/reference/message-lifecycle.md` (only the `## Reactions` section)
> - `.agents/skills/chat-domain/reference/schema.md` (only the `message_reaction` table block and the "Reactions for returned rows" query)

## Context

Internal chat can send, pin, and (after 157) edit and recall messages, but members cannot react to a message. The client already has a reaction bar (`ReactionBarControl`), chip/choice view models and a six-item flyout, all driven today only by Zalo conversations; the wire, server and local flow for internal rooms do not exist. This prompt adds two individual per-verb write packets (`SetReaction`, `RemoveReaction`), the `message_reaction` table with forced RLS, one `RoomTimelineEvent` push per effective change reusing the 157 `ModSeq`-guarded snapshot path, aggregated reactions on `MessageWire` for push, `SyncRoom` and history, and the Avalonia wiring. Locked decisions that apply: `AGENTS.md` (individual per-verb packets, per-room monotonic sequence, per-organization isolation with forced RLS, hand-written SQL, no E2EE, push payloads never carry text, `WireProtocol.Version` compared with `==`), and the `chat-domain` skill (every timeline change consumes one `room_seq`; no reactions on recalled or system messages; no-op does not consume a seq; commit then fan out). Per `project_wire_contracts_may_change_in_dev` wire contracts may change freely in development, so `WireProtocol.Version` stays `1` and only the golden manifests change. Per `feedback_no_speculative_contracts` only the two packets and the one enum value this prompt's handlers use are added.

## Findings

- Verified: no internal-chat reaction table, packet or opcode exists on `origin/master`. `ChatOpCode` ends at `ReadOverseeRoomHistoryReply = 0x2073` before the push opcodes (`contracts/Nx.Contracts.Chat/ChatOpCode.cs`, listing at `0x2070`–`0x2073`, then `RoomTimelineEvent = 0x2800`); `contracts/Nx.Contracts.Chat/C2S/` has no `*Reaction*`; `server/Nx.Infrastructure/Migrations/Scripts/` holds `0001`..`0004` and no `message_reaction`. The only reaction code is omnichannel: `Nx.Contracts.Omnichannel.Reaction` enum + `C2S/ReactMessage` (`contracts/Nx.Contracts.Omnichannel/Inbox/Reaction.cs`, `C2S/ReactMessage.cs`), `omni_message` customer/agent reaction columns, `IMessageActionStore.EnqueueReactionAsync` (`server/Nx.Abstractions/Persistence/Omnichannel/IMessageActionStore.cs:32`). It is a provider-bound "customer vs agent" single value and is NOT reused or touched.
- Verified: the skill already sketches the table and the aggregate query but with `seq`-keyed rows and `ToggleReaction` (`.agents/skills/chat-domain/reference/schema.md:169-177,318-320`, `reference/message-lifecycle.md:48-57`, `SKILL.md:42,80`). Reference text says "no-op does not consume a seq", "no reactions on recalled/system messages", "archived room: no reactions" (`message-lifecycle.md:21,50-56`), "purge deletes reactions" (`search-retention-oversee.md:60`).
- Verified: `message` already supports a per-row modification stream. `UNIQUE (organization_id, room_id, id)` is the FK target for `(organization_id, room_id, message_id)`; `mod_seq` + `ix_message_sync (organization_id, room_id, mod_seq)` drive `SyncRoomDelta` (`server/Nx.Infrastructure/Migrations/Scripts/0001_baseline.sql:299-335`; `ChatSql.cs:25-30`). RLS pattern for later migrations: `ENABLE` + `FORCE ROW LEVEL SECURITY`, `DROP POLICY IF EXISTS` + `CREATE POLICY nx_<table>_org_isolation ... FOR ALL TO PUBLIC USING/WITH CHECK (organization_id = NULLIF(current_setting('nx.organization_id', true), '')::uuid)`, `GRANT ... TO nx_app` (`0004_member_privacy_ack.sql:11-21`). Migrations `0005` (three in-flight branches: 158, 159, 164), `0006` (`feat/16-omnichannel-tags-and-quick-replies`) and `0007` are taken by in-flight work, so this prompt uses **`0009`** (coordinator-assigned; `0008` belongs to 165); re-check at merge (`git ls-tree --name-only origin/master server/Nx.Infrastructure/Migrations/Scripts/`).
- Verified: tests pin the exact set of embedded migrations, so adding a script requires updating them: `tests/server/Nx.Application.Tests/BaselineSchemaMigrationTests.cs:76` and `SqlMigrationRunnerHistoryIntegrationTests.cs:67`. Every SQL constant in every `*Sql` class must contain the literal `organization_id` or the build's guard fails (`tests/server/Nx.Application.Tests/SqlTenantIsolationGuardTests.cs`, whole-assembly reflection); `SqlPrepareSmokeIntegrationTests` prepares every constant against a real server.
- Verified: wire opcode convention is even = request, odd = reply, and `0x2074`/`0x2076` are free on master and on every open branch that touches `ChatOpCode` (only `feat/157-...` adds `0x2014`/`0x2016`; `0x2070`-`0x2073` are oversee on master). Status-only writes reply `MutationResult` through `PacketReplies.ExecuteAuthenticatedMutationAsync` (`server/Nx.Handlers/Chat/ChatHandlers.Management.cs:213-232`; 157 `ChatHandlers.MessageActions.cs`). `Permissions.ChatMessagePost` is documented as "Post messages or reactions inside rooms where the member participates" (`server/Nx.Domain/Identity/Permissions.cs:65-66`) and no `chat.message.react` permission exists, so reactions use `ChatMessagePost` and add no permission.
- Verified (on `origin/feat/157-internal-chat-edit-and-recall-message`): the reusable pieces exist there. `IChatRealtimeNotifier.PublishRoomMessageChangedAsync(OrganizationId, MessageRecord, RoomTimelineEventKind, ulong? excludeConnectionKey, CancellationToken)`; `RoomTimelineDispatch` sets `packet.Kind = item.Kind` and `packet.RoomSeq = message.RoomSeq` (original seq, not `ModSeq`) and multicasts ONE packet to the group `r:{org}:{room}` via `MulticastAsync` (`server/Nx.Handlers/Realtime/RoomTimelineDispatch.cs`); `PostgresMessageMutationStore` allocates via `ChatSql.AllocateNextRoomSeq` (room row lock) then locks the message `FOR UPDATE`, and returns without `CommitAsync` on every non-`Updated` exit so the seq rolls back; `RoomMessageActionService` uses `CallerRoomAccessGuard.RequireRoomMemberAsync(..., requireActiveRoom: true)` and publishes only after the store returned with `excludeConnectionKey: null`; `RoomStateCache.AppendOrReplaceMessage` ignores a snapshot whose `ModSeq` is lower than the stored one. Because the broadcast is a single packet, a per-viewer `ReactedByMe` cannot ride in it (hence D4). 157 already grew `ChatRealtimeNotifier` to 167 lines (cap 170) and its `AssertSurface` count to 6: this prompt therefore adds NO notifier/publisher method.
- Verified: the client wiring for chips already exists and is generic. `ChatMessageItem.Reactions : IReadOnlyList<ReactionSummaryItem>` and `ReactionSummaryItem(string Emoji, int Count, bool ReactedByMe)` (`ui/Nx.UI.Core/Models/ChatMessageItem.cs:65-66`, `ReactionSummaryItem.cs`); `TimelineEntryProjector` builds one `ReactionChipViewModel` per summary wired to `toggleReactionAsync(roomId, messageId, emoji)` (`ui/Nx.UI.ViewModels/Timeline/TimelineEntryProjector.cs:137-148`) and the picker only when `room.ExternalChannel == ZaloPersonal && DeliveryState == Sent` (`:150-153`, choices built at `:310-335` from `ZaloReactionCatalog.Choices`, six items); `IChatWorkspaceSession.ToggleReactionAsync` returns the updated chips and `WorkspaceViewModel.ToggleReactionCoreAsync` writes them into the cache (`ui/Nx.UI.Core/Abstractions/IChatWorkspaceSession.cs:45-50`, `ui/Nx.UI.ViewModels/Workspace/WorkspaceViewModel.Timeline.cs:~275-287`); the flyout AXAML hard-codes six `ReactionChoices[0..5]` items in both menu blocks (`ui/Nx.UI.Components/Views/ConversationTimelineView.axaml:643-677,1016-1050`) and `ReactionBarControl` renders chips (`ui/Nx.UI.Components/Controls/ReactionBarControl.axaml`). Localized names exist: `ReactionLikeName`..`ReactionAngryName`, `ReactionPickerAccessibleName` (`Strings.resx:1728-1746`). `ChatMessageItem` is persisted as JSON by a source-generated context, so `Reactions` round-trips in the local store with no schema change (`ui/Nx.UI.Storage/LocalStore/LocalStoreJsonContext.cs`).
- Verified: for internal rooms `SocketWorkspaceSession.ToggleReactionAsync` delegates to `ChannelReactionSessionService.ToggleAsync`, which returns an empty list for any room that is not an omnichannel room, so nothing is sent today (`app/Nx.Shell/Services/SocketWorkspaceSession.cs:360-361`, `ChannelReactionSessionService.cs:36-45`). Existing tests assert internal rooms have NO picker: `ZaloReactionPickerTests.MessengerRoom_And_InternalRoom_KeepSingleQuickLikeAndNoPicker` (`tests/app/Nx.UI.Tests/ZaloReactionPickerTests.cs:~120`); the internal case of that test must change.
- Verified: architecture budgets that this prompt must respect (all counted as `'\n'`): `SocketWorkspaceSession.cs` is pinned at 559 and is at 559; any new `SocketWorkspaceSession*.cs` file is rejected ("not a pinned partial; extract into a collaborator"); `WorkspaceViewModel*.cs` file set, per-file lines, properties and commands are pinned (`tests/architecture/Nx.Architecture.Tests/SocketWorkspaceSessionStructureTests.cs:20-35`, `WorkspaceViewModelStructureTests.cs:22-40`); collaborators listed in `s_collaboratorLines` may not contain `SocketWorkspaceSession`, `Dispatcher`, `Task.Run`, `System.Reflection`, `ILogger`, `SynchronizationContext`, `ConfigureAwait(true)`, `Subscribe`, `IUIDispatcher`, and may not name a type with a `Nx`/`Core` prefix or `Core`/`Admin` suffix. `RealtimePublisher.cs` is capped at 210 lines (now 206 on the 157 branch) and `ChatRealtimeNotifier.cs` at 170 (167).
- Verified (code read on the 157 branch): a timeline push for a message that is not in the client cache is treated as a NEW message. `RoomStateCache.AppendOrReplaceMessage` computes `incrementUnread = existingIdx < 0 && !message.IsMine && (...)` and returns `IsNewMessage = existingIdx < 0`, and `WorkspaceViewModel.AppendOrReplaceMessage` then calls `_onIncomingNotificationCandidate` (`ui/Nx.UI.ViewModels/Workspace/RoomStateCache.cs:~234-296`, `WorkspaceViewModel.Timeline.cs:~288-300`). Edits are rare so 157 tolerates it; a reaction on any old or never-opened message would raise a false unread badge and a false "new message" notification. Task 9 fixes this and is a mandatory DoD item.
- Verified: reads that must carry aggregates are the two that already receive the caller's `MemberId`: `PostgresRoomTimelineStore.SyncRoomDeltaAsync(orgId, roomId, memberId, since, limit, ct)` and `GetRoomHistoryBeforeAsync(orgId, roomId, memberId, before, limit, ct)` (called from `server/Nx.Application/Chat/RoomSyncService.cs:~125,~195`). Oversee reads (`ChatHandlers.Oversee.cs:158`) go through the same `ChatWireMapper.ToWireMessages` but have no viewer: they get an empty `Reactions` array (out of scope).
- Suspected: Nalix's source generator may not support an array of a `[SerializePackable]` DTO as a property of another DTO (existing examples are DTO arrays on PACKETS, e.g. `Messages: MessageWire[]`, and primitive arrays on DTOs, e.g. `Guid[] MentionIds`). Check with the very first build of Task 1 and the golden test. If the generator rejects `ReactionWire[]` inside `MessageWire`, fall back to four parallel arrays on `MessageWire` (`ReactionEmojis string[]`, `ReactionCounts int[]`, `ReactionMine bool[]`, and one flattened `ReactorIds Guid[]` with a `ReactionReactorCounts int[]` length array), keep `ReactionWire` out of the contract, and record the fallback in the PR description.
- Suspected: `Nx.Domain` and `Nx.UI.Core` already reference `Nx.Contracts.Chat` (they use `MessageKind`/`RoomKind`). Confirm with `grep -n "Nx.Contracts.Chat" server/Nx.Domain/*.csproj ui/Nx.UI.Core/*.csproj`; if a reference is missing, STOP and file a blocker rather than adding one.
- Suspected: other test doubles implement `IChatRoomService` or `ISocketSession` by hand (known pattern: `tests/app/Nx.UI.Tests/SettingsViewModelTests.cs` forwards chat calls). Confirm by building the test projects; fix only compile errors with forwarding members.

## Key decisions (record them in the PR description)

1. **D1–D6** as in the header block, each with the alternative that was not built.
2. **Addressing:** both packets use `RoomId` + `MessageId` (same as `SetMessagePinned`/157), never `seq`. `SetReaction` also carries `Emoji`.
3. **Canonical emoji:** `ReactionEmoji.TryNormalize(string? value, out string canonical)` accepts exactly the six allowlisted strings (ordinal compare) and additionally maps the heart without variation selector (`"\u2764"`) to the canonical `"\u2764\uFE0F"`; everything else (empty, longer, other emoji, skin-tone variants) is `OpStatus.Invalid`. The allowlist lives once in `Nx.Contracts.Chat` so server and UI share it.
4. **Sequence accounting:** an effective change (new reaction, replacement, removal of an existing reaction) consumes exactly one `room_seq` and sets `message.mod_seq` to it; same-emoji `SetReaction`, `RemoveReaction` with nothing to remove, and every denied or invalid request roll back without consuming a seq and publish nothing. Lock order is the 157 order: room row via `AllocateNextRoomSeq`, then the message row `FOR UPDATE`.
5. **Eligibility for `SetReaction`:** caller is an active org member and a member of the room (private room non-member `NotFound`, via `ResolveNonMemberStatus`); room not archived; message exists in that room and org; `kind` is user (not system); not recalled; not expired (`expires_at` null or in the future); not hidden for the caller by `cleared_before_seq`. Permission `ChatMessagePost`. Statuses: `Invalid`, `NotFound`, `Forbidden` (archived room or missing permission), `Conflict` (system/recalled/expired target). `RemoveReaction` needs only room membership and an existing message row (`NotFound` otherwise); removing a reaction that does not exist is `Ok` (idempotent).
6. **Recall interaction:** the 157 recall transaction additionally deletes the message's reactions (PDP minimisation; the tombstone shows none) and the pushed recalled snapshot has an empty `Reactions` array. An edit or pin republish carries the CURRENT aggregates (viewer-neutral) read in the same transaction, so a later edit/pin snapshot never wipes chips on clients.
7. **Aggregation:** per message, one chip per distinct emoji: `Count`, `ReactedByMe` (true only on per-viewer reads), `ReactorIds` (up to 100 member ids ordered by `created_at, member_id`). Chips are ordered by earliest reaction time then emoji. Only members' ids are exposed, and only inside the same organization (no cross-org path exists).
8. **Not notified:** reactions never create `message_mention`, `notification_outbox` rows or FCM/APNs payloads (push payloads never carry text anyway).
9. **Client convergence:** push is best effort; correctness is `SyncRoom(sinceModSeq)`. After a successful call the toggling client applies the change locally and lets the push (equal or higher `ModSeq`) confirm it.

## Tasks

Implement in this order, one commit per numbered group, building after each.

1. **Contracts.**
   1. `ChatOpCode.cs`: add `SetReaction = 0x2074` and `RemoveReaction = 0x2076` (`0x2075`/`0x2077` stay reserved for replies by convention) with `<summary>` docs. Re-check both are still unused when merging.
   2. `RoomTimelineEventKind.cs`: add `MessageReactionsChanged = 4` (do not renumber `MessageCreated = 1`, `MessageEdited = 2`, `MessageRecalled = 3` from 157).
   3. `ReactionEmoji.cs`: `public static class ReactionEmoji` with `public static readonly string[] Allowed = ["\U0001F44D", "\u2764\uFE0F", "\U0001F606", "\U0001F62E", "\U0001F62D", "\U0001F621"];` (same order as `ZaloReactionCatalog.Choices`), `public const int MaxReactorIds = 100;` and `public static bool TryNormalize(string? value, out string canonical)` per Key decision 3.
   4. `ReactionWire.cs`: `[GenerateFormatter][SerializePackable(SerializeLayout.Explicit)] public sealed partial class ReactionWire` with `Create()` factory (copy `MessageWire`), `Emoji` (string, order 0, default `string.Empty`), `Count` (int, 1), `ReactedByMe` (bool, 2), `ReactorIds` (Guid[], 3, default `[]`).
   5. `MessageWire.cs`: append `[SerializeOrder(22)] public ReactionWire[] Reactions { get; set; } = [];` (do not touch orders 0-21).
   6. `C2S/SetReaction.cs` (`RoomId` order 0, `MessageId` 1, `Emoji` string 2) and `C2S/RemoveReaction.cs` (`RoomId` 0, `MessageId` 1), copying the shape of `C2S/SetMessagePinned.cs` (`[Packet][GenerateFormatter][SerializePackable(SerializeLayout.Explicit)] ... PacketBase<T>, IPacketStaticOpcode`).
   7. Golden manifests: regenerate by running the golden tests and copying the printed diff, not by hand: two C2S lines in `wire-manifest.v1.txt` in opcode order; `wire-dto-manifest.v1.txt` gains `Nx.Contracts.Chat.ReactionWire`, the `MessageWire` line gains `| 22:Reactions:ReactionWire[]`, and the `RoomTimelineEventKind` enum line gains `| MessageReactionsChanged=4`. Change no existing line otherwise.
   8. `ChatReactionContractTests`: `SetReaction_OpCode_Is0x2074`, `RemoveReaction_OpCode_Is0x2076`, `RoomTimelineEventKind_MessageReactionsChanged_IsFour`, `ReactionEmoji_Allowed_IsExactlySixDistinctGlyphsInZaloOrder` (assert equality with `Nx.Contracts.Omnichannel`-free literal list), `ReactionEmoji_TryNormalize_AcceptsBareHeartAndRejectsEverythingElse` (bare `"\u2764"` normalizes to `"\u2764\uFE0F"`; empty, `"x"`, `"\U0001F44D\U0001F3FD"` skin-tone, `"\U0001F600"` and a 40-char string are rejected). `WireProtocol.Version` stays `1`.
2. **Migration `0009_message_reaction.sql`** (two-line SQL license header like `0004`; all statements idempotent):
   ```sql
   CREATE TABLE IF NOT EXISTS message_reaction (
       organization_id uuid        NOT NULL,
       room_id         uuid        NOT NULL,
       message_id      uuid        NOT NULL,
       member_id       uuid        NOT NULL,
       emoji           text        NOT NULL CHECK (char_length(emoji) BETWEEN 1 AND 16),
       created_at      timestamptz NOT NULL,
       PRIMARY KEY (organization_id, message_id, member_id),
       FOREIGN KEY (organization_id, room_id, message_id) REFERENCES message (organization_id, room_id, id) ON DELETE CASCADE,
       FOREIGN KEY (organization_id, member_id) REFERENCES member (organization_id, id)
   );
   CREATE INDEX IF NOT EXISTS ix_message_reaction_room ON message_reaction (organization_id, room_id, message_id);
   CREATE INDEX IF NOT EXISTS ix_message_reaction_member ON message_reaction (organization_id, member_id);
   ```
   plus `ENABLE` + `FORCE ROW LEVEL SECURITY`, `DROP POLICY IF EXISTS nx_message_reaction_org_isolation` + `CREATE POLICY ... FOR ALL TO PUBLIC USING/WITH CHECK` with the exact `NULLIF(current_setting('nx.organization_id', true), '')::uuid` predicate of `0004`, and `GRANT SELECT, INSERT, UPDATE, DELETE ON message_reaction TO nx_app;`. `ON DELETE CASCADE` keeps retention purge (158) and any hard message delete from failing; `ix_message_reaction_member` serves PDP erasure (165). The `char_length` check is a backstop; the allowlist is enforced in code. Update the two expected-migration lists in `BaselineSchemaMigrationTests.cs` and `SqlMigrationRunnerHistoryIntegrationTests.cs` (keep both sides if other prompts appended names; the list is ordinal-sorted).
3. **Domain + persistence ports.**
   1. `MessageReactionSummary` record `(string Emoji, int Count, bool ReactedByMe, IReadOnlyList<MemberId> ReactorIds)`; `MessageRecord` gains `public IReadOnlyList<MessageReactionSummary> Reactions { get; init; } = [];`.
   2. `MessageReactionStatus` enum: `Updated`, `NoOp`, `NotFound`, `NotReactable` (system/recalled/expired/hidden-for-caller). `MessageReactionResult` record: `Status`, `Message` (committed `MessageRecord` with viewer-neutral aggregates, non-null only for `Updated`).
   3. `IMessageReactionStore`: `Task<MessageReactionResult> SetReactionAsync(OrganizationId, RoomId, MessageId, MemberId actorId, string canonicalEmoji, DateTimeOffset nowUtc, CancellationToken)` and `Task<MessageReactionResult> RemoveReactionAsync(OrganizationId, RoomId, MessageId, MemberId actorId, DateTimeOffset nowUtc, CancellationToken)`.
4. **SQL + stores (`ChatSql.Reactions.cs`, partial `ChatSql`, hand-written, every statement filtered by `organization_id` and `room_id`/`message_id`, parameterized).**
   1. Constants: `LockMessageForReaction` (`SELECT m.seq, m.kind, m.recalled_at, m.expires_at, rm.cleared_before_seq FROM message m JOIN room_member rm ON rm.organization_id = m.organization_id AND rm.room_id = m.room_id AND rm.member_id = $4 WHERE m.organization_id = $1 AND m.room_id = $2 AND m.id = $3 FOR UPDATE OF m`), `GetOwnReactionEmoji`, `UpsertReaction` (`INSERT ... ON CONFLICT (organization_id, message_id, member_id) DO UPDATE SET emoji = EXCLUDED.emoji, created_at = EXCLUDED.created_at`), `DeleteOwnReaction`, `BumpMessageModSeq` (`UPDATE message SET mod_seq = $4 WHERE organization_id = $1 AND room_id = $2 AND id = $3 RETURNING {MessageColumns}`), `DeleteReactionsForRecalledMessage` (`DELETE FROM message_reaction WHERE organization_id = $1 AND room_id = $2 AND message_id = $3`), and `ListReactionAggregates` (`SELECT message_id, emoji, count(*)::int, bool_or(member_id = $4), (array_agg(member_id ORDER BY created_at, member_id))[1:100] FROM message_reaction WHERE organization_id = $1 AND room_id = $2 AND message_id = ANY($3::uuid[]) GROUP BY message_id, emoji ORDER BY message_id, min(created_at), emoji`). The `100` must equal `ReactionEmoji.MaxReactorIds` (assert in a unit test that reads the constant text).
   2. `ReactionAggregateReader` (internal static, no logger): `LoadAsync(OrganizationDbSession session, OrganizationId, RoomId, IReadOnlyList<MessageId>, MemberId? viewer, CancellationToken)` returning `Dictionary<MessageId, IReadOnlyList<MessageReactionSummary>>`; `viewer = null` yields `ReactedByMe = false` (pass `Guid.Empty` as `$4`). Messages without reactions are absent from the map. One query per page, never per message.
   3. `PostgresMessageReactionStore` (copy `PostgresMessagePinStore`/157 `PostgresMessageMutationStore` structure: `OrganizationDbSession.OpenAsync`, no EF, no reflection, no logger). Order for both verbs: (a) `AllocateNextRoomSeq` (null scalar => `NotFound`); (b) `LockMessageForReaction` (no row => `NotFound`: the join also proves the actor is a room member); (c) validate under the lock (`SetReaction` only): `kind` system, `recalled_at` set, `expires_at <= nowUtc`, or `cleared_before_seq >= seq` => `NotReactable`; (d) read the actor's current emoji: same emoji on `Set`, or no row on `Remove` => `NoOp`; (e) `UpsertReaction`/`DeleteOwnReaction`; (f) `BumpMessageModSeq` and map the row with `ChatDataReaderMapper.ReadMessageRowAsync`; (g) attach aggregates via `ReactionAggregateReader` (viewer null) to the record with `record with { Reactions = ... }`; (h) `CommitAsync`. Every non-`Updated` exit returns WITHOUT `CommitAsync` so the allocated seq rolls back.
   4. 157 stores: `PostgresMessageMutationStore.EditMessageAsync` attaches viewer-neutral aggregates to the committed record before `CommitAsync`; `RecallMessageAsync` runs `DeleteReactionsForRecalledMessage` inside the same transaction as the tombstone update (the returned record keeps `Reactions = []`); `PostgresMessagePinStore.SetMessagePinnedAsync` attaches viewer-neutral aggregates to the republished record. Keep each edit to a few lines; do not change their locking order or statuses.
   5. `PostgresRoomTimelineStore.SyncRoomDeltaAsync`/`GetRoomHistoryBeforeAsync`: after the rows are read (same session/transaction), call `ReactionAggregateReader.LoadAsync(..., viewer: memberId)` once for the returned non-recalled ids and attach with `with`. Recalled rows get none.
   6. Register `PostgresMessageReactionStore` in `ChatStores.cs`/`ChatComposition.cs` (new `Reactions` member, construct `RoomReactionService` there). No edits to `Startup.cs`/`Program.cs`.
5. **Application service.** `IRoomReactionService` with `Task<OpStatus> SetReactionAsync(RequestContext, RoomId, MessageId, string emoji, CancellationToken)` and `Task<OpStatus> RemoveReactionAsync(RequestContext, RoomId, MessageId, CancellationToken)`; add it to the `IChatRoomService` base list and delegate in `ChatRoomService` (new constructor parameter; update `ChatRoomServiceComposer` and `ChatComposition`). `RoomReactionService` (model on 157 `RoomMessageActionService`): `Invalid` for empty ids or `!ReactionEmoji.TryNormalize(...)`; `CallerRoomAccessGuard.RequireRoomMemberAsync(..., requireActiveRoom: true, ct)` for caller/non-member/archived status (do not re-implement); `Forbidden` without `Permissions.ChatMessagePost` (Set only); map `Updated`/`NoOp` => `Ok`, `NotFound` => `NotFound`, `NotReactable` => `Conflict`. On `Updated` call `_chatNotifier.PublishRoomMessageChangedAsync(orgId, record, RoomTimelineEventKind.MessageReactionsChanged, excludeConnectionKey: null, ct)` strictly after the store returned (commit then fan out; the sender's own devices converge through the same push). Source-generated log methods `ReactionSet`/`ReactionRemoved` in `Logging.cs` (ids and `ModSeq` only; never the emoji text is required, ids suffice).
6. **Handlers.** `ChatHandlers.Reactions.cs` (partial `ChatHandlers`, model on 157 `ChatHandlers.MessageActions.cs`): `[PacketOpcode(ChatOpCode.SetReaction)]`, `[PacketPermission(PermissionLevel.GUEST)]`, `[PacketEncryption(true)]`, `[PacketRateLimit(30, 10)]`, `[PacketTimeout(5_000)]`, `[RequirePermission(Permissions.ChatMessagePost)]`, replying through `PacketReplies.ExecuteAuthenticatedMutationAsync` with `MutationResult`; same for `RemoveReaction` (rate-limit and timeout identical, no `RequirePermission`). `ChatWireMapper.ToWireMessage`: map `record.Reactions` to `ReactionWire[]` (`ReactorIds` as `Guid[]`), and emit `[]` when `RecalledAt is not null`; do not hand-build the wire elsewhere.
7. **Client SDK (`client/Nx.Socket`).** `ChatReactionSnapshot(string Emoji, int Count, bool ReactedByMe, IReadOnlyList<Guid> ReactorIds)`; `ChatMessageSnapshot` gains a last optional parameter `IReadOnlyList<ChatReactionSnapshot>? Reactions = null` (defaults to empty, so existing constructors compile); `SocketSession.Chat.cs` `CopyMessage` copies `wire.Reactions` (null-safe, clones arrays out of the pooled packet). New `IChatReactionSocketClient` with `Task<OpStatus> SetReactionAsync(Guid roomId, Guid messageId, string emoji, CancellationToken ct = default)` and `Task<OpStatus> RemoveReactionAsync(Guid roomId, Guid messageId, CancellationToken ct = default)`, appended to `ISocketSession`'s base list, implemented in the NEW partial `SocketSession.ChatReactions.cs` via `SendMutationAsync<SetReaction>/<RemoveReaction>` (see `SocketSession.ChatManagement.cs:164-176`). Do not edit any other existing `SocketSession*.cs`.
8. **Shell session (collaborators, no new partial).**
   1. `ChatReactionSessionService` (internal sealed, namespace `Nx.Shell.Services`, constructor `(ISocketSession socket, ILocalWorkspaceStore store, int messageWindow)`): `Task<IReadOnlyList<ReactionSummaryItem>> ToggleAsync(Guid roomId, Guid messageId, string emoji, CancellationToken ct)`. Load the cached message (`_store.LoadMessagesAsync(roomId, window)` like `ChannelReactionSessionService`); unknown message or `!ReactionEmoji.TryNormalize` => return current/empty without calling the server; if the chip with `emoji` is already `ReactedByMe` call `RemoveReactionAsync`, else `SetReactionAsync`; wrap in `SocketCallGuard.StatusAsync(...)` (call, never edit it); on non-`Ok` return the current list unchanged; on `Ok` compute the updated list locally (decrement/remove the previous chip of mine, increment/add the new one, keep chip order, `ReactedByMe` flags, `ReactorIds` unchanged), persist `message with { Reactions = updated }` via `_store.UpsertMessagesAsync(roomId, [new StoredMessage(updated, message.ModSeq, 0)], ct)` in the same best-effort `try/catch` style as `ChannelReactionSessionService` lines 104-113, and return it. A push with a higher `ModSeq` supersedes the local value.
   2. `ReactionSessionService` (internal sealed): holds `ChannelReactionSessionService`, `ChatReactionSessionService` and `ChannelRoomStore`; `ToggleAsync` routes to the channel service when `ChannelRoomStore.TryGet(roomId, ...)` finds an omnichannel room, else to the chat service.
   3. In `SocketWorkspaceSession.cs` change ONLY: line 55 field type/name (`private readonly ReactionSessionService _reactions;`), line 89 constructor (`_reactions = new ReactionSessionService(new ChannelReactionSessionService(socket, _channelRoomStore, _store, CachedMessageLimit), new ChatReactionSessionService(socket, _store, CachedMessageLimit), _channelRoomStore);` on one line) and line 361 (`=> _reactions.ToggleAsync(roomId, messageId, emoji, ct);`). The file must still have 559 lines; do not add a partial; do not reformat other lines.
   4. `WorkspaceModelMapper.MapMessage`: set `Reactions` from `ChatMessageSnapshot.Reactions` through a private static method in the same file: one `ReactionSummaryItem(emoji, count, mine) { ReactorIds = ... }` per chip with `Count > 0`, where `mine = r.ReactedByMe || r.ReactorIds.Contains(currentMemberId)`. The "previous mine" fallback for chips with more than 100 reactors cannot be decided here (no previous row); it is applied in `RoomStateCache` (Task 9.1).
   5. Add `ChatReactionSessionService.cs` and `ReactionSessionService.cs` to `s_collaboratorLines` in `SocketWorkspaceSessionStructureTests.cs` with their measured line counts; both files must contain none of the forbidden tokens listed in that test.
9. **Timeline state + UI.**
   1. `RoomStateCache.AppendOrReplaceMessage`: (a) a snapshot is "genuinely new" only when `existingIdx < 0 && (message.RoomSeq == 0 || message.RoomSeq > room.LastSeq)`; use that value for `incrementUnread` and for the returned `IsNewMessage` (an edit/recall/reaction snapshot of an unknown older message is still inserted by `InsertBySeq` but never raises unread or a notification candidate); (b) in the replace branch, when an incoming chip has `Count > ReactorIds.Count`, no `ReactedByMe` and does not list the caller, keep the previous row's `ReactedByMe` for the same emoji (D4 fallback). `ReactionSummaryItem` gains an init-only `public IReadOnlyList<Guid> ReactorIds { get; init; } = [];` property so the positional constructor and every existing call site stay unchanged. Do NOT change `LastSeq`/unread logic for any snapshot that is not genuinely new, and do not touch `InsertBySeq` or the 157 `ModSeq` guard.
   2. `ReactionBarBuilder` (new static class in `ui/Nx.UI.ViewModels/Timeline/`): move nothing out of the projector except what Task 9.3 replaces; it owns `OffersPicker(ConversationRoomItem room, ChatMessageItem msg)` and `BuildChoices(Guid roomId, ChatMessageItem msg, LocalizationService loc, Func<Guid, Guid, string, Task> toggle)`. `OffersPicker` is true for (a) the existing Zalo rule unchanged, or (b) `room.Section == WorkspaceSection.InternalChat && msg.RoomSeq > 0 && !msg.IsSystem && !msg.IsRecalled && !msg.IsInternalNote` (internal messages are mapped with `DeliveryState = Seen`, so do not reuse the Zalo `Sent` test). `BuildChoices` is the current `BuildReactionChoices` body (six `ZaloReactionCatalog.Choices`, `IsSelected` = the chip with `ReactedByMe`); the internal allowlist equals those six glyphs (guarded by a test), so the AXAML is NOT edited.
   3. `TimelineEntryProjector`: replace the inline `hasReactionPicker` expression and `BuildReactionChoices` call with `ReactionBarBuilder`; keep chip creation as is (it already passes `toggleReactionAsync`). Do not add parameters to `Project(...)`, and do not edit `WorkspaceViewModel*.cs`, `WorkspaceView*.axaml` or `ConversationTimelineView.axaml`. For an internal room the quick-like button disappears in favor of the picker (`ShowQuickReact` is already `!HasReactionPicker && !IsRecalled`).
   4. Update `ZaloReactionPickerTests.MessengerRoom_And_InternalRoom_KeepSingleQuickLikeAndNoPicker` so the Messenger case keeps its assertions and the internal (`ExternalChannelKind.None`, `Section = InternalChat`, sequenced message) case now asserts `HasReactionPicker == true`, six `ReactionChoices`, `ShowQuickReact == false`. Rename it `MessengerRoom_KeepsSingleQuickLikeAndNoPicker` and add the internal case to `ChatReactionTimelineTests`.
10. **Chat-domain docs.** Replace the two `ToggleReaction` mentions in `SKILL.md` with `SetReaction`/`RemoveReaction`; rewrite the `## Reactions` section of `message-lifecycle.md` to the decisions above (one reaction per member per message, six-emoji allowlist, idempotent set/remove, no seq on no-op, deleted on recall, push kind `MessageReactionsChanged`, mine derived from `ReactorIds`); update the `message_reaction` block and aggregate query in `schema.md` to the as-built table. Touch nothing else.

## Tests (names are binding)

Contracts: see Task 1.8.

Server unit (`tests/server/Nx.Application.Tests/RoomReactionServiceTests.cs`, in-memory store):
- `SetReaction_ByRoomMember_ReturnsOkAndPublishesReactionsChangedKindWithNewModSeq`
- `SetReaction_SameEmojiTwice_SecondReturnsOkWithoutPublish`
- `SetReaction_DifferentEmoji_ReplacesAndPublishesOnce`
- `SetReaction_EmojiOutsideAllowlist_ReturnsInvalid` (also empty string and the skin-tone variant)
- `SetReaction_BareHeart_IsStoredAsCanonicalHeart`
- `SetReaction_OnRecalledMessage_ReturnsConflictAndPublishesNothing`
- `SetReaction_OnSystemMessage_ReturnsConflict`
- `SetReaction_OnExpiredMessage_ReturnsConflict`
- `SetReaction_InArchivedRoom_ReturnsForbidden`
- `SetReaction_InReadOnlyRoomAsPlainMember_ReturnsOk` (D6)
- `SetReaction_NonMemberOfPrivateRoom_ReturnsNotFound`
- `SetReaction_WithoutChatMessagePostPermission_ReturnsForbidden`
- `RemoveReaction_ExistingReaction_ReturnsOkAndPublishes`
- `RemoveReaction_NothingToRemove_ReturnsOkWithoutPublish`
- `RemoveReaction_NonMember_ReturnsNotFound`
- `ReactionPublishedSnapshot_HasViewerNeutralFlagsAndReactorIds`

Store integration, Testcontainers (`MessageReactionStoreIntegrationTests`, pattern `MessageMutationStoreIntegrationTests`/`MessagePinStoreIntegrationTests` with `SendPathHarness`, `[Trait("Category","Integration")]`):
- `SetReaction_Success_AllocatesExactlyOneSeqAndSetsModSeq` (send seq 1, react => `message.mod_seq = 2`, `room.last_seq = 2`, `seq` still 1, one `message_reaction` row)
- `SetReaction_SameEmoji_NoOpLeavesLastSeqAndModSeqUnchanged`
- `SetReaction_DifferentEmoji_ReplacesRowKeepsOneRowPerMember` (PK enforces one row per `(message, member)`)
- `RemoveReaction_Success_DeletesRowAndBumpsModSeq` and `RemoveReaction_NothingToRemove_LeavesLastSeqUnchanged`
- `SetReaction_OnRecalledOrSystemOrExpiredMessage_DeniedAndLastSeqUnchanged`
- `SetReaction_OnMessageClearedForCaller_DeniedAndLastSeqUnchanged`
- `Aggregation_CountsPerEmojiAndOrdersByFirstReaction` (three members, two emojis)
- `SyncRoomDelta_ReturnsAggregatesWithReactedByMeForCallerOnly` (viewer A sees `ReactedByMe = true` on own chip, viewer B false on it)
- `GetRoomHistory_ReturnsAggregatesInSinglePageQuery` (no per-message queries; assert via row count of results, and one `ListReactionAggregates` call in the store test seam if available)
- `ReactorIds_AreCappedAtOneHundredPerChip` (seed 101 reactors in a large channel, assert 100 ids and `Count = 101`)
- `RecallMessage_DeletesReactionsAndTombstoneCarriesNone` (extends the 157 recall path)
- `EditMessage_RepublishedSnapshotKeepsCurrentReactions` and `PinMessage_RepublishedSnapshotKeepsCurrentReactions`
- `OfflineClient_ReactionChange_ConvergesThroughSyncRoomSinceModSeq` (a client at `sinceModSeq = 1` receives the reacted row with its chips)
- `ConcurrentReactionsFromTwoMembers_BothCommit_SeqsContiguousAndCountsCorrect`
- `HardDeleteOfMessage_CascadesReactions` (FK `ON DELETE CASCADE`, simulating retention purge)

Isolation (`MessageReactionOrgIsolationIntegrationTests`): `SetReaction_MessageIdFromOtherOrganization_ReturnsNotFoundAndWritesNothing`, `RemoveReaction_MessageIdFromOtherOrganization_ReturnsNotFoundAndDeletesNothing`, `ReactionTable_ForcedRls_OrgBSessionSeesZeroOfOrgAReactions` (query `message_reaction` through an org-B `OrganizationDbSession` => 0 rows; with no `nx.organization_id` GUC => fails closed), and `SetReaction_MemberFromOtherOrganizationSameRoomId_ReturnsNotFound`. Seed org A and org B with same-shaped rooms; assert org A's `message.mod_seq`, `room.last_seq` and reaction rows unchanged.

Wire/host (`tests/server/Nx.Host.Tests/ChatReactionWebSocketIntegrationTests.cs`): `SetReaction_FromOneClient_OtherClientReceivesRoomTimelineEventKindReactionsChanged` (push has `Kind == MessageReactionsChanged (4)`, `Message.ModSeq` equals the DB `mod_seq`, one `ReactionWire` with `Count = 1`, `ReactedByMe == false`, `ReactorIds == [sender]`), `SetReaction_SenderOwnConnectionAlsoReceivesPush`, `SetReaction_OnRecalledMessage_ReturnsConflictOverTheWire`, `RemoveReaction_FromOneClient_PushHasNoChipForThatEmoji`.

Client (`tests/client/Nx.Socket.Tests/SocketSessionChatReactionTests.cs`): `SetReactionAsync_SendsSetReactionPacketWithRoomMessageAndEmoji_ReturnsStatus`, `RemoveReactionAsync_SendsRemoveReactionPacket_ReturnsStatus`, `SubscribeRoomTimeline_ReactionsChangedKind_SurfacesKindModSeqAndReactions`, `CopyMessage_ReactionArraysAreClonedOutOfThePooledPacket`.

UI / app (`tests/app/Nx.UI.Tests`):
- `ChatReactionTimelineTests.InternalRoomSequencedMessage_OffersSixChoicePickerAndHidesQuickReact`
- `ChatReactionTimelineTests.InternalRoomRecalledSystemOrNoteMessage_HasNoPicker`
- `ChatReactionTimelineTests.ChipsRenderCountAndMineFlagFromSnapshot`
- `ChatReactionTimelineTests.PushSnapshotWithOwnMemberIdInReactorIds_MarksChipMine`
- `ChatReactionTimelineTests.PushSnapshotWithMoreThanVisibleReactorsAndPreviousMine_KeepsMine`
- `ChatReactionTimelineTests.ReactionPushOfUnknownOlderMessage_DoesNotChangeUnreadOrRaiseNotification` (mandatory regression test for Task 9.1)
- `ChatReactionTimelineTests.GenuinelyNewMessage_StillIncrementsUnreadAndNotifies` (RoomSeq above `LastSeq`; proves the guard did not break creation)
- `ChatReactionTimelineTests.StaleReactionPushWithLowerModSeq_DoesNotOverwriteNewerSnapshot`
- `ChatReactionTimelineTests.RecalledSnapshot_ClearsChips`
- `ChatReactionTimelineTests.AllowlistGlyphs_EqualZaloReactionCatalogChoicesInOrder` (keeps the six hard-coded AXAML items valid)
- `ChatReactionSessionServiceTests.PickNewEmoji_CallsSetReactionAndReturnsUpdatedChips`
- `ChatReactionSessionServiceTests.PickEmojiAlreadyMine_CallsRemoveReaction`
- `ChatReactionSessionServiceTests.PickDifferentEmoji_ReplacesMineAndAdjustsBothCounts`
- `ChatReactionSessionServiceTests.NonOkStatus_ReturnsCurrentChipsUnchanged`
- `ChatReactionSessionServiceTests.EmojiOutsideAllowlistOrUnknownMessage_SendsNothing`
- `ChatReactionSessionServiceTests.StoreWriteFailure_DoesNotFailTheReaction`
- `ChatReactionSessionServiceTests.RouterSendsOmnichannelRoomsToChannelServiceAndInternalRoomsToChatService`
- `SocketWorkspaceReactionTests.OfflineReactionDeliveredBySyncRoomDelta_UpdatesStoredRowChipsAndCursor` (pattern `SocketWorkspaceDeltaSyncTests`/`SocketWorkspacePushCursorTests`)
- the existing `ZaloReactionPickerTests` must still pass (Zalo behaviour unchanged).

## Constraints

- **Architecture budgets (`avalonia-client`, `review-gates`).** Do NOT add any `SocketWorkspaceSession*.cs` partial or any `WorkspaceViewModel*.cs` file/property/command, and NEVER raise a number in `tests/architecture/**`: `SocketWorkspaceSession.cs` must still be exactly 559 lines (only the three in-place swaps), `ChatRealtimeNotifier.cs` stays at 167 and `RealtimePublisher.cs` at 206 (no new notifier method; reuse `PublishRoomMessageChangedAsync`). Only ADD collaborator entries (Task 8.5). The plausible wrong fix, a `SocketWorkspaceSession.Reactions.cs` partial or a new method on `IChatRealtimeNotifier`, fails `SocketWorkspaceSession_PartialsStayWithinMeasuredBudget` / `RealtimeStructureTests`.
- **Parallel work.** 157 (must be merged), 158 (retention purge: relies on `ON DELETE CASCADE`; if its purge lists tables explicitly, add `message_reaction`), 159 and 164 (migration numbers), 165 (erasure should also delete `message_reaction` by `member_id`; record as follow-up, do not implement). Before the first commit and before the final push run `git fetch origin master && git merge origin/master` (never `git rebase`); on a conflict keep BOTH sides (both new enum values, both manifest lines, both migration names in the two expected lists, both new interface lines, both constructor parameters) and re-run the full Verification list. Renumber `0009` and the opcodes only if the check in Findings shows a collision.
- **Org isolation (`chat-domain`, `identity-and-deployment`, `do-not-do`).** Every SQL statement filters by `organization_id` AND `room_id` (or `message_id`), runs inside `OrganizationDbSession` so forced RLS applies, and fails closed (`NotFound`) for any id outside the caller's organization. The cross-org tests are mandatory. The guard `SqlTenantIsolationGuardTests` must stay green with no allowlist entry.
- **Seq discipline (`chat-domain`).** One `room_seq` per effective change, allocated by `AllocateNextRoomSeq` (room row lock), never `max(seq)+1` or in memory; no-op and denied requests roll back; publish only after `CommitAsync`, through the per-room single-writer queue. Plausible wrong fix: toggling with a read-then-write outside the room lock, or pushing from inside the transaction.
- **Plausible wrong fix for "mine".** Putting `ReactedByMe` computed for the SENDER into the broadcast snapshot makes every other member see the sender's flag as theirs; the pushed snapshot must stay viewer-neutral and the client derives mine from `ReactorIds` (D4).
- **Plausible wrong fix for unread.** Treating a reaction push as a new message (raising unread/notification) is wrong; Task 9.1 and its regression test are not optional.
- **Privacy (`chat-domain`, PDP Law 91/2025).** Reactions create no notification rows and no push payloads; recalled messages lose their reactions in the same transaction; logs carry ids and `ModSeq` only; no emoji text in exception messages. Reaction rows hold member ids only inside their own organization.
- **Wire (`nalix-core`).** Individual per-verb packets only (no multiplexed `ToggleReaction`); update both golden manifests in the same PR; leave `WireProtocol.Version = 1`; status-only replies are `MutationResult` through `PacketReplies.ExecuteAuthenticatedMutationAsync`. Prefer the Nalix built-ins already used by sibling handlers (`PacketRateLimit`, `PacketTimeout`, `RequirePermission`); no custom rate limiter (`feedback_prefer_nalix_standard`). New names must not contain `Admin`/`Core` arbitrarily (`feedback_project_naming`).
- **C# 14 / Native AOT (`csharp-aot`).** PPN Systems Apache-2.0 two-line header, explicit types (no `var`), `this.` on instance members (existing files that use `_field` style stay as they are; match the local file), no `Nx`/`Nalix`/`Avalonia` type prefixes, no reflection serializers, no EF Core, no `System.Security.Cryptography` in `server/`, source-generated logging only, hand-written SQL.
- **Client (`avalonia-client`).** No new UI strings (reuse `ReactionLikeName`..`ReactionAngryName` and `ReactionPickerAccessibleName`), so no `Strings*.resx`/`LocalizationService.Strings.cs` edit and no localization conflict; no AXAML edit; Avalonia code stays in `ui/Nx.UI.Components`, logic in view models and the Shell collaborators.
- **Testing (`testing`).** Testcontainers for the store/isolation tests, `[Trait("Category","Integration")]`, in-process Nalix tests for the wire test; follow neighbouring fixtures.
- Stay strictly inside `Declared paths`; any required edit outside them is a blocker issue, not an ad-hoc change. Compile-fix-only edits to test doubles are allowed where the declared paths say so.

## Definition of done

- [ ] `SetReaction` (`0x2074`) by a member of an active room for an allowlisted emoji on a live user message returns `MutationResult` with `OpStatus.Ok`; the DB has exactly one `message_reaction` row `(organization_id, room_id, message_id, member_id)` with the canonical emoji, `message.mod_seq = room.last_seq` (previous head + 1) and unchanged `message.seq`; every connection in `r:{org}:{room}` (including the sender's) receives one `RoomTimelineEvent` with `Kind == RoomTimelineEventKind.MessageReactionsChanged (4)`, `Message.ModSeq` equal to that value, and `Message.Reactions` containing one `ReactionWire` (`Count = 1`, `ReactedByMe = false`, `ReactorIds = [sender]`) (`MessageReactionStoreIntegrationTests.SetReaction_Success_...`, `ChatReactionWebSocketIntegrationTests.SetReaction_FromOneClient_...`).
- [ ] D1: a member's second `SetReaction` with a different emoji leaves exactly one row for that member and message (emoji replaced), counts move from the old to the new chip, and one seq is consumed; the same emoji again returns `Ok` with `room.last_seq` unchanged and no push (idempotent).
- [ ] D2: `SetReaction` with `""`, a non-allowlisted emoji, a skin-tone variant or a string longer than 16 chars returns `OpStatus.Invalid` and writes nothing; bare `"\u2764"` is stored as `"\u2764\uFE0F"`; `ReactionEmoji.Allowed` equals `ZaloReactionCatalog.Choices` glyphs in order.
- [ ] `SetReaction` on a recalled, system or expired message returns `OpStatus.Conflict`; in an archived room `OpStatus.Forbidden`; by a non-member of a private room `OpStatus.NotFound`; without `chat.message.post` `OpStatus.Forbidden`; in each case `room.last_seq` and `message.mod_seq` are unchanged and nothing is published.
- [ ] `RemoveReaction` (`0x2076`) of an existing reaction returns `Ok`, deletes the row, bumps `mod_seq` by one seq, and pushes `MessageReactionsChanged` with that chip gone; with no reaction to remove it returns `Ok` with `room.last_seq` unchanged and no push.
- [ ] Cross-org: `SetReaction`/`RemoveReaction` from a session bound to org B targeting org A's `RoomId` + `MessageId` returns `OpStatus.NotFound` and leaves org A's `message_reaction` rows, `message.mod_seq` and `room.last_seq` unchanged; an org-B `OrganizationDbSession` sees 0 org-A rows in `message_reaction` and a session without the tenant GUC fails closed (`MessageReactionOrgIsolationIntegrationTests`).
- [ ] `SyncRoom(sinceModSeq)` and `GetRoomHistory` return `MessageWire.Reactions` with correct `Count`, `ReactorIds` (max 100 per chip) and `ReactedByMe == true` only for the caller's own chip; a client below the change receives the reacted row via `SyncRoom` and its local cursor advances to that `ModSeq` (`SyncRoomDelta_ReturnsAggregatesWithReactedByMeForCallerOnly`, `SocketWorkspaceReactionTests.OfflineReactionDeliveredBySyncRoomDelta_...`).
- [ ] 157 interaction: recalling a message deletes its reactions in the same transaction and the pushed tombstone has an empty `Reactions` array; an edit or pin republish carries the current chips (`RecallMessage_DeletesReactionsAndTombstoneCarriesNone`, `EditMessage_RepublishedSnapshotKeepsCurrentReactions`, `PinMessage_RepublishedSnapshotKeepsCurrentReactions`).
- [ ] Client: an internal-room sequenced message shows the six-choice picker (`HasReactionPicker == true`, six `ReactionChoices`, `ShowQuickReact == false`); picking a new emoji sends `SetReaction`, picking the emoji already marked mine sends `RemoveReaction`; omnichannel rooms still route to the Zalo/Messenger path unchanged (`ReactionSessionService` routing test, `ZaloReactionPickerTests` green).
- [ ] A reaction push for a message that is not in the client cache changes neither `UnreadCount` nor raises a notification candidate, while a genuinely new message (RoomSeq above `LastSeq`) still does; an older-`ModSeq` snapshot never overwrites a newer one (`ReactionPushOfUnknownOlderMessage_...`, `GenuinelyNewMessage_...`, `StaleReactionPushWithLowerModSeq_...`).
- [ ] `git diff origin/master -- contracts/Nx.Contracts.Common` is empty (`WireProtocol.Version` still `1`); both golden manifests contain `0x2074`/`0x2076`, `ReactionWire`, `MessageWire` order 22 and `MessageReactionsChanged=4`, and the golden tests pass; `AuditAction`/`AuditTargetKind` are unchanged (`git diff origin/master -- contracts/Nx.Contracts.Identity` is empty).
- [ ] Exactly one new migration `server/Nx.Infrastructure/Migrations/Scripts/0009_message_reaction.sql` exists (renumbered only if `0009` was taken at merge time); `BaselineSchemaMigrationTests` and `SqlMigrationRunnerHistoryIntegrationTests` list it; `SqlTenantIsolationGuardTests` and `SqlPrepareSmokeIntegrationTests` pass with the new `ChatSql.Reactions` constants.
- [ ] Architecture: `wc -l`-style count of `app/Nx.Shell/Services/SocketWorkspaceSession.cs` is still 559 (`'\n'` count), no new `SocketWorkspaceSession*.cs` or `WorkspaceViewModel*.cs` file exists, no existing number in `tests/architecture/**` increased, and `Nx.Architecture.Tests` passes.
- [ ] The PR description records D1-D6 with the alternatives not built, the `ReactionWire[]`-in-DTO generator outcome (or the parallel-array fallback), the migration/opcode re-check result, and the follow-ups: PDP erasure of a member's reactions (165), purge-list check (158), reactions in oversee reads, "who reacted" list UI.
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

- Several reactions per member per message (D1 alternative), free Unicode or custom org emoji, skin-tone variants, an emoji picker beyond the six-item flyout, a "who reacted" list/tooltip UI, reaction notifications, reaction analytics.
- Omnichannel/Zalo/Messenger reactions (`Nx.Contracts.Omnichannel.Reaction`, `ReactMessage`, `ChannelReactionSessionService` behaviour) and the Blazor portal (`wasm/Nx.Web`).
- Reactions in oversee/compliance reads (`ReadOverseeRoomHistory` returns empty `Reactions`), search results, and PDP data-subject export/erasure of reactions (prompt 165 follow-up).
- Offline-queued reactions in the client outbox (v1 requires a live connection; a failed call leaves the chips unchanged).
- Any change to `AuditAction`/`AuditTargetKind`, `WireProtocol.Version`, `Startup.cs`, `Program.cs`, `Directory.Packages.props`, `Nx.sln`, localization resources, AXAML, `WorkspaceViewModel*.cs`, `SocketWorkspaceSession*` partials, `IChatRealtimeNotifier`/`IRealtimePublisher`, or any number in `tests/architecture/**`.
