# 170 — Add internal-chat typing indicators and "seen by" read receipts end to end

> **Coordinator decisions (binding):**
> - **D1–D8 are accepted as written.**
>   - The per-user `UserPreferences.SendReadReceipts` stays out of scope; it is a follow-up.
>   - There is no admin packet for the org switch in this prompt.
> - **Numbers:**
>   - migration **`0011`**;
>   - opcodes `0x2080`, `0x2082`, `0x2083`;
>   - pushes `0x2804`, `0x2805`;
>   - no `AuditAction`.
>   Do not renumber without a coordinator comment.
> - **Start condition:** none. Start from origin/master now. 157 (PR #222) and 168 run in parallel; merge origin/master often, never rebase, and keep both sides on conflicts.
> - **Architecture budgets** (issue #211 rule):
>   - no new partials on pinned types;
>   - never raise any numeric budget;
>   - the only allowed architecture-test edit is registering the new collaborator name and its cap.
>   If a pinned file must grow, pay for it by deleting dead lines, or open a `blocked` issue.
> - **Contracts:** add only the packets that this prompt's handlers implement. Update the golden manifests in the same PR. `WireProtocol.Version` stays 1.
> - **Privacy:** typing and receipt pushes never carry message text and are never logged with member ids beyond the existing structured patterns.


> **Decisions (D1–D8 are recommended defaults; the owner may overrule them before or during review, record the outcome in the PR description):**
> - **D1 — typing is a pure ephemeral signal.** One C2S packet `SetTyping { RoomId, IsTyping }` (reply `MutationResult`) and one S2C push `RoomTypingEvent { RoomId, MemberId, IsTyping }` multicast to the room group `r:{org}:{room}` (`RealtimeGroupNames.Room`). Nothing is persisted: no table, no `room_member` column, no outbox row (chat-domain skill, "Ephemeral stays in memory"). The server keeps **no typing state at all**; receivers expire an entry 6 s after the last `IsTyping = true` they saw, so a crashed or disconnected sender self-heals without a server timer.
> - **D2 — server-side throttling is the standard Nalix rate limiter only.** `[PacketRateLimit(10, 5)]` on the `SetTyping` handler (per-connection token bucket through the existing `RateLimitMiddleware`, `nalix-core` skill) plus an application-level size cap (D3). **No custom per-room or per-member throttle class is added** (owner rule: do not maintain replacements for Nalix built-ins). The client additionally sends `IsTyping = true` at most once per 3 s while the composer text stays non-empty and sends `false` once on clear/send/room switch (the existing `WorkspaceViewModel.Composer.cs` logic already edge-triggers; add only the 3 s refresh in the new collaborator).
> - **D3 — typing is fanned out only in rooms with `RoomRecord.MemberCount <= 50`** (`ChatReceiptPolicy.TypingMaxRoomMembers`). In a larger room the handler returns `OpStatus.Ok` and does nothing (no error, so clients need no special case). Rationale: one push per ~3 s per typer to every member of a 500-member channel is the exact O(N) storm the chat-domain skill forbids for receipts; Telegram/Slack also hide typing in big channels.
> - **D4 — read position reuses `room_member.last_read_seq` (exists since the baseline; `MarkRoomRead` `0x2012` and `RoomMessagingService.MarkRoomReadAsync` already advance it monotonically).** No new table and no new column for cursors. What is missing and gets built: (a) other members cannot see the position, (b) nothing is pushed to the room when it advances, (c) no query exposes it. New: push `RoomReadReceiptEvent { RoomId, MemberId, LastReadSeq }` and request/reply `GetRoomReadStates`.
> - **D5 — small vs large threshold: `RoomRecord.MemberCount <= 20` is "small"** (`ChatReceiptPolicy.SmallRoomMaxMembers = 20`; every DM is small). Small rooms: per-member positions with identities, live `RoomReadReceiptEvent` pushes, UI shows "Seen by A, B +N" under the caller's latest own message and the DM double tick. Larger rooms: **no per-advance push at all**; `GetRoomReadStates` returns `IsAggregate = true` with `ReadSeqs` only (every other member's `last_read_seq`, **no member ids**), the client computes "Seen by N" as `count(ReadSeqs >= message.RoomSeq)` and shows it only in the message-details modal, fetched when the modal opens (a one-shot pull, never pushed). This honours chat-domain's prohibition on "read receipts broadcast for every read in large channels" and leaks no per-member read time in big rooms.
> - **D6 — privacy: ONE organization-level switch, no per-member opt-out.** New column `organization.chat_receipts_enabled boolean NOT NULL DEFAULT true` (migration `0011`). When `false` the server (i) publishes no `RoomReadReceiptEvent`, (ii) answers `GetRoomReadStates` with `ReceiptsEnabled = false` and empty arrays, and (iii) publishes no typing push either (the switch is named "receipts" but governs both ephemeral signals; one switch, one meaning: "members do not see each other's activity"). The member's own `last_read_seq` keeps advancing (unread counts must not break). No admin packet or portal screen is built now (no speculative contract): operators flip it with SQL / `IOrganizationStore.UpsertOrganizationAsync`; an admin command is a follow-up prompt. The per-user `UserPreferences.SendReadReceipts` toggle that already exists in settings stays **unwired and out of scope** (honouring it needs a second cursor column and reciprocity rules; recorded as a finding). `UserPreferences.SendTypingIndicator` IS honoured (already read in `WorkspaceViewModel.Composer.cs:485`).
> - **D7 — membership and tenancy.** Both new C2S packets require the caller to be an active member of the room in their own organization (`IRoomStore.GetRoomMemberAsync`, org from `RequestContext`, never from the packet); non-members get `ChatDomainPolicy.ResolveNonMemberStatus(room.Kind)`, exactly like `MarkRoomReadAsync`. Fan-out goes only to the room group of the caller's own organization. Oversee mode (`ReadOverseeRoomHistory`) never emits or consumes either signal ("invisible" rule in chat-domain) and a test pins that.
> - **D8 — realtime plumbing without growing pinned files.** `RealtimePublisher` is capped at 210 lines and `ChatRealtimeNotifier` at 170 (`RealtimeStructureTests`). Add a **new** collaborator `RoomPresenceNotifier` (+ port `IRoomPresenceNotifier`) instead of growing them, injected directly into `RoomPresenceService`; register only its file name and a cap in `s_collaboratorCaps` (a new entry, no existing number raised).

> **Type:** feat
> **Scope:** `shared: internal chat presence` (contracts, migration `0011`, `server/chat`, `client/socket`, `app/shell`, `ui/timeline`)
> **Depends on:** none functionally on master (`MarkRoomRead`, `room_member.last_read_seq`, `IRoomStore.ListRoomMembersAsync`, the `r:{org}:{room}` group and `SendTypingAsync` stub all exist today). **Conflict risk (not a dependency):** 157/168 also edit `contracts/Nx.Contracts.Chat/ChatOpCode.cs`, both wire manifests, `IChatRoomService`/`ChatRoomService`, `ChatComposition` and `Strings*.resx`; 164/165 hold migrations `0007`/`0008`, 168 holds `0009`, and `0010_audit_log_targets.sql` exists on `origin/feat/16-omnichannel-tags-and-quick-replies`. Merge `origin/master` into the branch before starting and before the final push; never rebase. If `0011` is already taken on master when you start, stop and raise a `blocked` issue; do not renumber.
> **Declared paths:**
> - `contracts/Nx.Contracts.Chat/ChatOpCode.cs`
> - `contracts/Nx.Contracts.Chat/C2S/SetTyping.cs` (new)
> - `contracts/Nx.Contracts.Chat/C2S/GetRoomReadStates.cs` (new)
> - `contracts/Nx.Contracts.Chat/S2C/GetRoomReadStatesReply.cs` (new)
> - `contracts/Nx.Contracts.Chat/S2C/RoomTypingEvent.cs` (new)
> - `contracts/Nx.Contracts.Chat/S2C/RoomReadReceiptEvent.cs` (new)
> - `tests/contracts/Nx.Contracts.Tests/wire-manifest.v1.txt`
> - `tests/contracts/Nx.Contracts.Tests/wire-dto-manifest.v1.txt`
> - `tests/contracts/Nx.Contracts.Tests/ChatPresenceContractTests.cs` (new)
> - `server/Nx.Infrastructure/Migrations/Scripts/0011_organization_chat_receipts.sql` (new)
> - `tests/server/Nx.Application.Tests/BaselineSchemaMigrationTests.cs` (only the expected-resource list in `EmbeddedMigrations_ExactlyTheKnownSet_ArePresent`)
> - `tests/server/Nx.Application.Tests/SqlMigrationRunnerHistoryIntegrationTests.cs` (only the expected script-name list)
> - `server/Nx.Domain/Identity/OrganizationRecord.cs`
> - `server/Nx.Infrastructure/Persistence/Identity/IdentitySql.cs` (organization select and upsert only)
> - `server/Nx.Infrastructure/Persistence/Identity/*DataReaderMapper*.cs` (only the organization row mapper; locate it with `git grep -n "OrganizationRecord" server/Nx.Infrastructure`)
> - `server/Nx.Domain/Chat/ChatReceiptPolicy.cs` (new)
> - `server/Nx.Abstractions/Chat/IRoomPresenceService.cs` (new)
> - `server/Nx.Abstractions/Chat/IChatRoomService.cs`
> - `server/Nx.Abstractions/Realtime/IRoomPresenceNotifier.cs` (new)
> - `server/Nx.Application/Chat/RoomPresenceService.cs` (new)
> - `server/Nx.Application/Chat/RoomMessagingService.cs` (only `MarkRoomReadAsync`: publish the read receipt after commit)
> - `server/Nx.Application/Chat/ChatRoomService.cs`
> - `server/Nx.Application/Internal/Logging.cs`
> - `server/Nx.Handlers/Chat/ChatHandlers.Presence.cs` (new partial; `ChatHandlers` is not a pinned type)
> - `server/Nx.Handlers/Realtime/RoomPresenceNotifier.cs` (new)
> - `server/Nx.Handlers/Realtime/RealtimeCollaborators.cs` (only construct/expose the new collaborator, no line-cap change)
> - `server/Nx.Handlers/Realtime/RealtimeFailureLog.cs` (only: add `RoomTyping`/`RoomReadReceipt` to the `RealtimeOperation` enum; its 120-line cap must still hold)
> - `server/Nx.Host/Composition/ChatComposition.cs`
> - `tests/architecture/Nx.Architecture.Tests/RealtimeStructureTests.cs` (only add the new file name and its cap to `s_collaboratorCaps`)
> - `tests/server/Nx.Application.Tests/ChatRoomServiceComposer.cs`
> - `tests/server/Nx.Application.Tests/RoomPresenceServiceTests.cs` (new)
> - `tests/server/Nx.Application.Tests/RoomPresenceStoreIntegrationTests.cs` (new)
> - `tests/server/Nx.Host.Tests/ChatPresenceWebSocketIntegrationTests.cs` (new)
> - `client/Nx.Socket/Abstractions/IChatSocketClient.cs`
> - `client/Nx.Socket/Chat/RoomReadStatesOutcome.cs` (new)
> - `client/Nx.Socket/Chat/RoomTypingPush.cs` (new)
> - `client/Nx.Socket/Chat/RoomReadReceiptPush.cs` (new)
> - `client/Nx.Socket/Session/SocketSession.Presence.cs` (new partial; `SocketSession` is not pinned)
> - `tests/client/Nx.Socket.Tests/SocketSessionPresenceTests.cs` (new)
> - `ui/Nx.UI.Core/Abstractions/IRoomPresenceSource.cs` (new)
> - `ui/Nx.UI.Core/Abstractions/IChatWorkspaceSession.cs` (one property `IRoomPresenceSource Presence { get; }`; keep the existing `SendTypingAsync`)
> - `ui/Nx.UI.Core/Models/RoomReadReceiptSummary.cs` (new)
> - `ui/Nx.UI.Core/Resources/Strings.resx`, `ui/Nx.UI.Core/Resources/Strings.en.resx`, `ui/Nx.UI.Core/Localization/LocalizationService.Strings.cs` (append the keys listed in task 12 only)
> - `ui/Nx.UI.Showcase/ShowcaseWorkspaceSession.cs` (add `Presence`)
> - `app/Nx.Shell/Services/RoomPresenceBridge.cs` (new; `IRoomPresenceSource` over `IChatSocketClient`)
> - `app/Nx.Shell/Services/SocketWorkspaceSession.cs` (only: replace the `SendTypingAsync` stub body by a one-line delegation and expose `Presence`; net line change must be `<= 0`)
> - `ui/Nx.UI.ViewModels/Workspace/RoomPresenceViewModel.cs` (new child ViewModel)
> - `ui/Nx.UI.ViewModels/Workspace/TypingTracker.cs` (new collaborator, pure, injectable clock)
> - `ui/Nx.UI.ViewModels/Timeline/SeenByProjector.cs` (new pure collaborator)
> - `ui/Nx.UI.ViewModels/Timeline/TimelineEntryProjector.cs` (only: use `SeenByProjector` output for the delivery label/glyph; no growth beyond +10 lines)
> - `ui/Nx.UI.ViewModels/Workspace/MessageDetailsModalViewModel.cs` (only: show "Seen by N" for large rooms)
> - `ui/Nx.UI.ViewModels/Workspace/WorkspaceViewModel.cs` (only the single construction line `Presence = new RoomPresenceViewModel(...)` and its property, see Constraints for the line budget)
> - `tests/app/Nx.UI.Tests/RoomPresenceViewModelTests.cs` (new)
> - `tests/app/Nx.UI.Tests/SeenByProjectorTests.cs` (new)
> - `tests/app/Nx.UI.Tests/TypingTrackerTests.cs` (new)
> - `.agents/skills/chat-domain/SKILL.md` (only: record the D1–D6 outcomes in the read-receipts/typing rows)

## Context

Internal chat already tracks the caller's own read cursor (`room_member.last_read_seq`, `MarkRoomRead`) and the composer already edge-triggers a typing state, but both stop at the client: `SocketWorkspaceSession.SendTypingAsync` is a stub that discards its arguments, nothing tells other members about a read, and `MessageDeliveryState.Seen` is only ever set by the omnichannel mapper and showcase seed data. v1 scope in `AGENTS.md` lists "read receipts & typing" for internal chat. This prompt adds the missing wire, server fan-out and UI, building on the existing cursor instead of introducing a second read model, and keeps the large-room cost flat as the chat-domain skill requires. Locked rules: Nalix-only realtime, per-organization isolation, ephemeral state never persisted, standard Nalix rate limiting, source generators only (`AGENTS.md`).

## Findings

- Verified: the per-member read position exists and advances monotonically — `server/Nx.Infrastructure/Migrations/Scripts/0001_baseline.sql:277` (`last_read_seq bigint NOT NULL DEFAULT 0` in `room_member`), `server/Nx.Infrastructure/Persistence/Chat/ChatSql.cs:145` (`GREATEST(rm.last_read_seq, LEAST($4, r.last_seq))`), `server/Nx.Abstractions/Persistence/Chat/IRoomTimelineStore.cs:29` (`MarkRoomReadAsync`).
- Verified: `MarkRoomRead` (`0x2012`) is handled and replies `MutationResult` — `server/Nx.Handlers/Chat/ChatHandlers.cs:201-218`, `server/Nx.Application/Chat/RoomMessagingService.cs:280-322`. The only fan-out after it is `PublishRoomListChangedAsync(..., ReadStateUpdated)` to the **caller's own** devices (`server/Nx.Handlers/Realtime/ChatRealtimeNotifier.cs:60-90`, group `m:{org}:{member}`). Other members receive nothing.
- Verified: `IRoomStore.ListRoomMembersAsync` returns `RoomMemberRecord` which carries `LastReadSeq` (`server/Nx.Domain/Chat/RoomMemberRecord.cs:34`), so reader positions need **no new store method**. `RoomRecord.MemberCount` exists (`server/Nx.Domain/Chat/RoomRecord.cs:43`) and gives the small/large decision without a count query.
- Verified: no typing or read-receipt packet exists on master: `contracts/Nx.Contracts.Chat/ChatOpCode.cs` ends at `0x2073` and the S2C pushes `0x2800`–`0x2803`. The client stub is `app/Nx.Shell/Services/SocketWorkspaceSession.cs:376-382`; the VM side already calls it (`ui/Nx.UI.ViewModels/Workspace/WorkspaceViewModel.Composer.cs:485-512`, gated by `UserPreferences.SendTypingIndicator`, `ui/Nx.UI.Core/Models/UserPreferences.cs:32`). The only typing code on the server is the omnichannel connector command kinds 10/11 (`0001_baseline.sql:1011`), which is unrelated and must not be reused.
- Verified: opcodes in use or reserved across `origin/master` and all open branches — chat C2S/reply `0x2000`–`0x206E` (even requests, odd replies), `0x2070`–`0x2073` (oversee, master), `0x2014`/`0x2016` (157 edit/recall), `0x2074`/`0x2076` (168 reactions), pushes `0x2800`–`0x2803`. `0x2080`–`0x2083`, `0x2804`, `0x2805` are free everywhere (checked with `git show <branch>:contracts/Nx.Contracts.Chat/ChatOpCode.cs` over `git branch -r`). `0x2078`–`0x207E` are left free for the parallel mentions prompt. No branch adds an `AuditAction` above 34 (164) and this prompt adds none.
- Verified: migrations on master stop at `0005_retention_purge.sql`; `0006` (16), `0007` (164), `0008` (165), `0009` (168), `0010` (`0010_audit_log_targets.sql` on branch 16) are claimed. `0011` is therefore the next free number.
- Verified: realtime caps — `RealtimePublisher` `FacadeMaxLines = 210` and `ChatRealtimeNotifier` 170 (`tests/architecture/Nx.Architecture.Tests/RealtimeStructureTests.cs:20-32`); `WorkspaceViewModel*.cs` is held to `MeasuredTotalLines = 3840`, 64 observable properties, 50 relay commands plus per-file caps (`WorkspaceViewModelStructureTests.cs:20-22,82-125`); `SocketWorkspaceSession` partial line caps are in `SocketWorkspaceSessionStructureTests.cs:21`.
- Verified: the skill rules this prompt must obey — "Ephemeral stays in memory", oversee is invisible (no receipts, typing), and "Read receipts broadcast for every read in large channels" is a listed prohibition (`.agents/skills/chat-domain/SKILL.md:60-66,103`).
- Verified: `UserPreferences.SendReadReceipts` exists (`ui/Nx.UI.Core/Models/UserPreferences.cs:29`) but nothing reads it.
- Suspected: `ChatMessageItem` exposes the message room sequence under a name other than `RoomSeq` — check `ui/Nx.UI.Core/Models/ChatMessageItem.cs` and use the real property in `SeenByProjector`; if the sequence is not on the item at all, add it in `WorkspaceModelMapper` mapping from `MessageWire.Seq` only if it is a one-line mapping, otherwise raise a `blocked` issue.
- Suspected: the connection is added to every room group of its member at authentication, including rooms joined later (`ConnectionGroupMembership.cs:87-117`). Confirm with the integration test `TypingEvent_IsDeliveredToOtherMemberOnly`; if a newly created room is missing the group join, fix it only if the fix is inside `Declared paths`, else `blocked`.
- Suspected: Nalix serialises `Guid[]` and `long[]` properties on packets (primitive arrays). If `GetRoomReadStatesReply` fails to round-trip, do not invent a DTO array; keep the two parallel arrays and report it.

## Tasks

1. **Opcodes** in `ChatOpCode.cs` with XML docs: `SetTyping = 0x2080`, `GetRoomReadStates = 0x2082`, `GetRoomReadStatesReply = 0x2083`, `RoomTypingEvent = 0x2804`, `RoomReadReceiptEvent = 0x2805`. (`0x2081` stays unused: `SetTyping` replies with the shared `MutationResult`.) Do not use any other number.
2. **Contracts** (2-line PPN header, `[Packet]`, `[GenerateFormatter]`, `[SerializePackable(SerializeLayout.Explicit)]`, `IPacketStaticOpcode`, modelled on `C2S/MarkRoomRead.cs` and `S2C/ListRoomMembersReply.cs`):
   - `C2S/SetTyping`: `0:RoomId:Guid`, `1:IsTyping:Boolean`.
   - `C2S/GetRoomReadStates`: `0:RoomId:Guid`.
   - `S2C/GetRoomReadStatesReply`: `0:Status:OpStatus`, `1:RoomId:Guid`, `2:ReceiptsEnabled:Boolean`, `3:IsAggregate:Boolean`, `4:MemberIds:Guid[]`, `5:ReadSeqs:Int64[]`. Invariant: `MemberIds.Length == ReadSeqs.Length` when `!IsAggregate`, `MemberIds.Length == 0` when `IsAggregate`; both empty when `!ReceiptsEnabled` or `Status != Ok`.
   - `S2C/RoomTypingEvent`: `0:RoomId:Guid`, `1:MemberId:Guid`, `2:IsTyping:Boolean`.
   - `S2C/RoomReadReceiptEvent`: `0:RoomId:Guid`, `1:MemberId:Guid`, `2:LastReadSeq:Int64`.
   - Update both golden manifests in the same change. `WireProtocol.Version` stays `1` (wire contracts may change freely while Nx is in development).
3. **Migration** `0011_organization_chat_receipts.sql`: `ALTER TABLE organization ADD COLUMN IF NOT EXISTS chat_receipts_enabled boolean NOT NULL DEFAULT true;` and nothing else. Update the two migration-list tests. Add the property `ChatReceiptsEnabled` (default `true`) to `OrganizationRecord` and carry it through the organization select, the reader mapper and the upsert in `IdentitySql.cs` (positional parameters, hand-written SQL, Dapper.AOT/Npgsql style already used there; no EF, no reflection).
4. **Policy**: `server/Nx.Domain/Chat/ChatReceiptPolicy.cs`, a `static` class with `public const int SmallRoomMaxMembers = 20;`, `public const int TypingMaxRoomMembers = 50;` and pure methods `IsSmallRoom(int memberCount)` (`memberCount <= 20`) and `CanFanOutTyping(int memberCount)` (`memberCount <= 50`). No I/O.
5. **Application port and service**: `IRoomPresenceService` with `Task<OpStatus> SetTypingAsync(RequestContext, RoomId, bool isTyping, ulong? sourceConnectionKey, CancellationToken)` and `Task<(OpStatus Status, RoomReadStates States)> GetRoomReadStatesAsync(RequestContext, RoomId, CancellationToken)` (`RoomReadStates` a `readonly record struct` in the same file: `bool ReceiptsEnabled, bool IsAggregate, IReadOnlyList<MemberId> MemberIds, IReadOnlyList<long> ReadSeqs`). Add it to the `IChatRoomService` base list and delegate in `ChatRoomService` (model on how 157 adds `IRoomMessageActionService`; update `ChatRoomServiceComposer` and `ChatComposition`). `RoomPresenceService`:
   - `Invalid` for an empty room id; active caller via `OrganizationMemberValidator.GetActiveCallerAsync` (else `Forbidden`); room via `_roomStore.GetRoomAsync` (else `NotFound`); membership via `_roomStore.GetRoomMemberAsync(org, roomId, caller)` (else `ChatDomainPolicy.ResolveNonMemberStatus(room.Kind)`); archived room: `Ok` no-op for typing, normal reply for read states.
   - `SetTypingAsync`: org flag from `IOrganizationStore.GetOrganizationAsync` (`ChatReceiptsEnabled == false` ⇒ `Ok` no-op); `!ChatReceiptPolicy.CanFanOutTyping(room.MemberCount)` ⇒ `Ok` no-op; otherwise `IRoomPresenceNotifier.PublishTypingAsync(org, roomId, caller, isTyping, excludeConnectionKey: sourceConnectionKey, ct)` and return `Ok`. No timers, no dictionaries, no state.
   - `GetRoomReadStatesAsync`: flag off ⇒ `(Ok, ReceiptsEnabled=false, empty)`. Else `_roomStore.ListRoomMembersAsync(org, roomId)`, drop the caller; small room ⇒ `IsAggregate=false` with ids and positions; large room ⇒ `IsAggregate=true`, ids empty, positions only.
6. **`MarkRoomReadAsync` receipt** (`RoomMessagingService.cs`): read the caller's prior `last_read_seq` through `_roomStore.GetRoomMemberAsync` (already used for membership elsewhere) before the store call; after `MarkRoomReadAsync` returns a non-null result **and `updated.LastReadSeq > prior.LastReadSeq`**, if `ChatReceiptPolicy.IsSmallRoom(room.MemberCount)` and the organization flag is on, call `IRoomPresenceNotifier.PublishReadReceiptAsync(org, roomId, caller, updated.LastReadSeq, ct)` after the existing `PublishRoomListChangedAsync`. Large rooms and the flag-off path publish nothing. Never publish when the cursor did not advance. This method must keep returning the same `OpStatus` values as today.
7. **Realtime**: `IRoomPresenceNotifier` (`PublishTypingAsync`, `PublishReadReceiptAsync`) in `Nx.Abstractions/Realtime`; `RoomPresenceNotifier` in `Nx.Handlers/Realtime` using `PacketFactory<T>.Acquire()` + `IConnectionBroadcaster.MulticastAsync(_groups, RealtimeGroupNames.Room(org, roomId), packet, true, ct)` exactly like `ChatRealtimeNotifier`, best-effort with `RealtimeFailureLog` (add `RoomTyping`/`RoomReadReceipt` members to `RealtimeOperation`; if that enum lives outside `Declared paths`, raise a `blocked` issue rather than reusing `RoomListChanged`). Typing excludes the sender's connection (`excludeConnectionKey`); the read receipt goes to everyone including the reader's other devices. Wire it in `RealtimeCollaborators.cs` without touching `RealtimePublisher.cs`; add `("RoomPresenceNotifier.cs", 90)` to `s_collaboratorCaps` and change no existing number.
8. **Handlers** in new `ChatHandlers.Presence.cs`: `HandleSetTypingAsync` (`[PacketOpcode(ChatOpCode.SetTyping)]`, `[PacketPermission(PermissionLevel.GUEST)]`, `[PacketEncryption(true)]`, `[PacketRateLimit(10, 5)]`, `[PacketTimeout(5_000)]`, `[RequirePermission(Permissions.SessionManageOwn)]`, reply through `PacketReplies.ExecuteAuthenticatedMutationAsync`) and `HandleGetRoomReadStatesAsync` (`[PacketRateLimit(20, 10)]`, same attributes, reply `GetRoomReadStatesReply` following `HandleListRoomMembersAsync` in `ChatHandlers.Management.cs:34-56`). Pass the connection key of `context.Connection` as `sourceConnectionKey` (use the same accessor `RoomMessagingService` receives for `excludeConnectionKey` on send; locate it with `git grep -n "excludeConnectionKey" server/Nx.Handlers`). No `System.Security.Cryptography`, no reflection.
9. **Client SDK** (`client/Nx.Socket`): add to `IChatSocketClient` `Task<OpStatus> SetTypingAsync(Guid roomId, bool isTyping, CancellationToken ct = default)`, `Task<RoomReadStatesOutcome> GetRoomReadStatesAsync(Guid roomId, CancellationToken ct = default)`, `IDisposable SubscribeRoomTyping(Action<RoomTypingPush> callback)`, `IDisposable SubscribeRoomReadReceipts(Action<RoomReadReceiptPush> callback)`. Implement in new `SocketSession.Presence.cs` modelled on `SocketSession.Chat.cs` (`SubscribeRoomListChanges` at line 272 and `MarkRoomReadAsync`). Records: `RoomTypingPush(Guid RoomId, Guid MemberId, bool IsTyping)`, `RoomReadReceiptPush(Guid RoomId, Guid MemberId, long LastReadSeq)`, `RoomReadStatesOutcome(OpStatus Status, bool ReceiptsEnabled, bool IsAggregate, IReadOnlyList<Guid> MemberIds, IReadOnlyList<long> ReadSeqs)`. Copy arrays out of the pooled reply inside the callback (same rule as `ChatRoomListPush`).
10. **UI port and bridge**: `ui/Nx.UI.Core/Abstractions/IRoomPresenceSource` with events/methods `event Action<Guid, Guid, bool>? TypingChanged`, `event Action<Guid, Guid, long>? ReadReceived`, `Task<RoomReadReceiptSummary> LoadReadStatesAsync(Guid roomId, CancellationToken ct)`; `RoomReadReceiptSummary` (Core model: `bool Enabled, bool IsAggregate, IReadOnlyDictionary<Guid,long> MemberReadSeqs, IReadOnlyList<long> AnonymousReadSeqs`). `app/Nx.Shell/Services/RoomPresenceBridge.cs` implements it over `IChatSocketClient` and ignores events whose `MemberId` equals the caller's own id. `SocketWorkspaceSession`: replace the `SendTypingAsync` stub body with `=> _presence.SendTypingAsync(roomId, isTyping, ct);` (or call the socket directly in one expression) and add `Presence`; the net line change of the file must be `<= 0` (the stub body being removed pays for it). `ShowcaseWorkspaceSession`: implement `Presence` with an in-memory fake that tests can drive.
11. **ViewModels/collaborators** (no new members on `WorkspaceViewModel` other than the single `Presence` property): `TypingTracker` (pure; `Observe(roomId, memberId, isTyping, now)`, `Prune(now)`, `GetTypers(roomId)`; entry TTL 6 s; clock injected as `TimeProvider`), `RoomPresenceViewModel` (child VM: owns the tracker, subscribes to `IRoomPresenceSource`, exposes `TypingLabel` for the active room — "A is typing…", "A and B are typing…", "Several people are typing…" at `>= 3` — and `ReadSummary`; refreshes read states when the active room changes and on `ReadReceived`; calls `LoadReadStatesAsync` once per room open; throttles outgoing `true` to one per 3 s; no UI-thread blocking, async void forbidden), `SeenByProjector` (pure: given the caller's messages, the summary and `RoomSeq`, returns for the caller's **latest own message only** `SeenBy` names (DM: the other member's name when `readSeq >= message.RoomSeq`, mapped to the existing `MessageDeliveryState.Seen` ✓✓; small group: up to 3 names then "+N"; aggregate: `SeenCount` number used only by `MessageDetailsModalViewModel`). `TimelineEntryProjector` consumes the projector output for the glyph/label (cap +10 lines). Member names come from the existing room-member projection (`RoomMembersViewModel` data), never from a new server call. Omnichannel rooms are unaffected: leave `ChannelRoomStore` rooms on their existing delivery state and do not call the new APIs for them.
12. **Localization** (append only, both `.resx` + `LocalizationService.Strings.cs`): `TypingOne` ("{0} is typing…" / vi "{0} đang soạn tin…"), `TypingTwo` ("{0} and {1} are typing…"), `TypingMany` ("Several people are typing…"), `SeenBy` ("Seen by {0}"), `SeenByMore` ("Seen by {0} +{1}"), `SeenByCount` ("Seen by {0}"). `LocalizationResxTests` must stay green (both locales, same key set).
13. **Skill text**: in `.agents/skills/chat-domain/SKILL.md` record D1–D6 as the typing/receipt rows (threshold 20/50, org switch, no per-member opt-out).
14. **Tests (names are binding)** — see next section.

## Tests (names are binding)

`tests/contracts/Nx.Contracts.Tests/ChatPresenceContractTests.cs`
- `SetTyping_RoundTrips_RoomIdAndFlag`
- `GetRoomReadStatesReply_RoundTrips_ParallelArraysAndFlags`
- `RoomTypingEvent_RoundTrips_AllFields`
- `RoomReadReceiptEvent_RoundTrips_AllFields`
- `PresenceOpcodes_AreExactlyTheDeclaredValues` (asserts `0x2080`, `0x2082`, `0x2083`, `0x2804`, `0x2805` and that none collides with another `ChatOpCode` constant)
- the existing `WireManifestGoldenTests` / `WireDtoManifestGoldenTests` pass with the regenerated manifests.

`tests/server/Nx.Application.Tests/RoomPresenceServiceTests.cs` (in-memory stores + recording `IRoomPresenceNotifier`)
- `SetTyping_MemberOfSmallRoom_PublishesToRoomExcludingSourceConnection`
- `SetTyping_RoomLargerThanFifty_IsOkNoopAndPublishesNothing`
- `SetTyping_NonMember_ReturnsNotFoundForPrivateRoomAndPublishesNothing`
- `SetTyping_OrgReceiptsDisabled_IsOkNoopAndPublishesNothing`
- `SetTyping_EmptyRoomId_ReturnsInvalid`
- `GetRoomReadStates_DirectRoom_ReturnsOtherMemberPositionWithId`
- `GetRoomReadStates_RoomOfTwentyOne_IsAggregateWithNoMemberIds`
- `GetRoomReadStates_RoomOfTwenty_IsNotAggregate`
- `GetRoomReadStates_ExcludesCaller`
- `GetRoomReadStates_OrgReceiptsDisabled_ReturnsEnabledFalseAndEmptyArrays`
- `GetRoomReadStates_NonMember_ReturnsNonMemberStatus`
- `MarkRoomRead_Advances_PublishesReadReceiptOnce`
- `MarkRoomRead_NoAdvance_PublishesNoReceipt`
- `MarkRoomRead_LargeRoom_PublishesNoReceipt`
- `MarkRoomRead_OrgReceiptsDisabled_StillAdvancesCursorButPublishesNoReceipt`

`tests/server/Nx.Application.Tests/RoomPresenceStoreIntegrationTests.cs` (Testcontainers PostgreSQL)
- `Migration0011_AddsChatReceiptsEnabled_DefaultTrue`
- `OrganizationUpsert_RoundTripsChatReceiptsEnabledFalse`
- `ListRoomMembers_ReturnsPerMemberLastReadSeqOnlyForOwnOrganization` (a room id of org A queried under org B returns no rows)

`tests/server/Nx.Host.Tests/ChatPresenceWebSocketIntegrationTests.cs`
- `TypingEvent_IsDeliveredToOtherMemberOnly`
- `TypingEvent_IsNotDeliveredToMemberOfAnotherOrganization`
- `TypingEvent_IsNotDeliveredToNonMemberOfSameOrganization`
- `SetTyping_BurstOverRateLimit_IsRejectedByNalixRateLimiter`
- `ReadReceipt_IsDeliveredToOtherMemberWithAdvancedSeq`
- `GetRoomReadStates_AfterOtherMemberRead_ReportsTheirSeq`
- `OverseeRead_EmitsNoTypingOrReadReceipt`

`tests/client/Nx.Socket.Tests/SocketSessionPresenceTests.cs`
- `SetTypingAsync_SendsSetTypingAndMapsStatus`
- `GetRoomReadStatesAsync_CopiesParallelArraysOutOfPooledReply`
- `SubscribeRoomTyping_DeliversPushSnapshot`
- `SubscribeRoomReadReceipts_DeliversPushSnapshot`

`tests/app/Nx.UI.Tests`
- `TypingTrackerTests.Entry_ExpiresSixSecondsAfterLastTrue`
- `TypingTrackerTests.Stop_RemovesEntryImmediately`
- `TypingTrackerTests.OwnMemberId_IsIgnored`
- `SeenByProjectorTests.Direct_OtherReadPastMessage_YieldsSeenState`
- `SeenByProjectorTests.Direct_OtherReadBeforeMessage_StaysSent`
- `SeenByProjectorTests.SmallGroup_ListsUpToThreeNamesThenPlusN`
- `SeenByProjectorTests.OnlyLatestOwnMessageCarriesSeenBy`
- `SeenByProjectorTests.Aggregate_CountsReadSeqsAtOrAboveMessageSeq`
- `SeenByProjectorTests.ReceiptsDisabled_ShowsNothing`
- `RoomPresenceViewModelTests.OutgoingTrue_IsThrottledToOnePerThreeSeconds`
- `RoomPresenceViewModelTests.TypingPreferenceOff_SendsNothing`
- `RoomPresenceViewModelTests.TypingLabel_FormatsOneTwoAndMany`
- `RoomPresenceViewModelTests.ReadReceiptPush_UpdatesSeenWithoutReload`
- `RoomPresenceViewModelTests.LargeRoom_LoadsAggregateOncePerOpenAndNeverOnPush`

Architecture tests are edited **only** to register the new collaborator name/cap in `RealtimeStructureTests`; `RealtimeStructureTests`, `WorkspaceViewModelStructureTests` and `SocketWorkspaceSessionStructureTests` must pass unchanged otherwise.

## Constraints

- Skills: `do-not-do`, `chat-domain`, `nalix-core`, `csharp-aot`, `identity-and-deployment`, `avalonia-client`, `testing`, `review-gates`. Load them before editing.
- **Architecture budgets (issue #211 rule):** never raise any numeric budget in `tests/architecture/**`; add no new partials on pinned types (`WorkspaceViewModel`, `SocketWorkspaceSession`, `RealtimePublisher`, …); new behaviour lives in `RoomPresenceViewModel`, `TypingTracker`, `SeenByProjector`, `RoomPresenceBridge`, `RoomPresenceNotifier`. The one required `WorkspaceViewModel.cs` construction line (and its property) must fit the file's existing cap in `s_measuredFileLines`; measure first with `wc -l`. If there is no headroom, delete at least as many lines of verified-dead code from the same file in the same PR (net `<= 0`, no behaviour change) — never edit the cap. If neither is possible, stop with a `blocked` issue. Same net `<= 0` rule for `SocketWorkspaceSession.cs`.
- **Prefer standard Nalix:** throttling is `[PacketRateLimit]` through the existing middleware; fan-out is `IConnectionBroadcaster`/`IConnectionGroupRegistry` groups. Do not write a custom throttle, debouncer, TTL cache or presence registry on the server. Wrong fix: adding a `ConcurrentDictionary<(RoomId, MemberId), DateTime>` "typing registry" or a per-room limiter on the server — it duplicates Nalix, adds shared mutable state, and is explicitly rejected (D1/D2).
- **Wrong fix to avoid (receipts):** adding a new `read_receipt` table or a second cursor, or broadcasting every read in every room. The cursor already exists and large rooms must stay pull-only (D4/D5).
- **Tenancy:** organization comes only from `RequestContext`; every query that touches room data is `organization_id`-scoped (fail-closed), fan-out only to the caller-org room group; no cross-org events (`identity-and-deployment`). Cross-org and non-member tests above are mandatory.
- **Privacy:** no message text, names or ids in logs beyond ids already logged by sibling services; never log typing events. Push/notification payloads are untouched (this prompt adds nothing to `notification_outbox`).
- **No speculative contracts:** exactly the five packets listed; no admin packet for the org switch, no presence/online packet, no per-member opt-out field, no `AuditAction` (none is needed; values `<= 40` are untouched). `MarkRoomRead` is not changed on the wire.
- Opcodes are fixed (task 1); do not renumber without a coordinator comment. Leave `0x2074`–`0x207E` untouched (168 and the parallel mentions prompt). If `0x2804`/`0x2805` are claimed by another branch when you start, stop and raise a `blocked` issue.
- C# 14 / Native AOT discipline: 2-line PPN Systems Apache-2.0 header, explicit types (no `var`), `this.` on instance members, no `_fields` prefix rule violations versus surrounding code, no `Nx`/`Nalix`/`Avalonia` type prefixes, source-generated logging only, no reflection, no `System.Security.Cryptography` in `server/` (`csharp-aot`).
- Stay strictly inside `Declared paths`; any required edit outside them is a `blocked` issue, not an ad-hoc change.

## Definition of done

- [ ] `SetTyping` (`0x2080`) from member A in a 2-member room of org X causes member B's session to receive exactly one `RoomTypingEvent` (`0x2804`) with `RoomId`, `MemberId == A`, `IsTyping == true`; A's own connection receives none (`TypingEvent_IsDeliveredToOtherMemberOnly`).
- [ ] The same packet never reaches a session bound to org Y or a non-member of org X (`TypingEvent_IsNotDeliveredToMemberOfAnotherOrganization`, `TypingEvent_IsNotDeliveredToNonMemberOfSameOrganization`), and a non-member caller gets `OpStatus.NotFound` for a private room (`SetTyping_NonMember_ReturnsNotFoundForPrivateRoomAndPublishesNothing`).
- [ ] In a room with 51 members `SetTyping` returns `OpStatus.Ok` and publishes nothing; with 50 it publishes (`SetTyping_RoomLargerThanFifty_IsOkNoopAndPublishesNothing`, `SetTyping_MemberOfSmallRoom_PublishesToRoomExcludingSourceConnection`).
- [ ] Typing is never persisted: the diff contains no SQL touching typing and the server holds no per-typing state (`git grep -n -i typing server/Nx.Infrastructure` returns only the pre-existing connector-kind comment in `0001_baseline.sql`).
- [ ] `MarkRoomRead` (`0x2012`) that advances `last_read_seq` in a 20-member room publishes one `RoomReadReceiptEvent` (`0x2805`) with the new `LastReadSeq`; a repeated call that does not advance publishes none; a 21-member room publishes none (`MarkRoomRead_Advances_PublishesReadReceiptOnce`, `MarkRoomRead_NoAdvance_PublishesNoReceipt`, `MarkRoomRead_LargeRoom_PublishesNoReceipt`). Its `OpStatus` results are unchanged.
- [ ] `GetRoomReadStates` (`0x2082`) returns `IsAggregate == false` with member ids for 20 members and `IsAggregate == true` with an empty `MemberIds` and a non-empty `ReadSeqs` for 21 members; the caller is never in the arrays; an org-B session asking about an org-A room gets the non-member status and no data (`GetRoomReadStates_RoomOfTwentyOne_IsAggregateWithNoMemberIds`, `GetRoomReadStates_ExcludesCaller`, `GetRoomReadStates_NonMember_ReturnsNonMemberStatus`).
- [ ] With `organization.chat_receipts_enabled = false`, no typing push and no read-receipt push is sent, `GetRoomReadStates` returns `ReceiptsEnabled == false` with empty arrays, and the member's own `last_read_seq` and `RoomListChangedEvent.ReadStateUpdated` still advance (`GetRoomReadStates_OrgReceiptsDisabled_ReturnsEnabledFalseAndEmptyArrays`, `MarkRoomRead_OrgReceiptsDisabled_StillAdvancesCursorButPublishesNoReceipt`).
- [ ] `0011_organization_chat_receipts.sql` is the only new migration, applied by the runner, and `Migration0011_AddsChatReceiptsEnabled_DefaultTrue` passes; both migration-list tests list it.
- [ ] A burst of `SetTyping` above the bucket is rejected by Nalix rate limiting with no custom limiter code present (`SetTyping_BurstOverRateLimit_IsRejectedByNalixRateLimiter`).
- [ ] Oversee reads emit and consume neither signal (`OverseeRead_EmitsNoTypingOrReadReceipt`).
- [ ] Client UI: the active room shows "A is typing…" for 6 s after the last push and clears on `IsTyping == false`; the caller's latest own DM message shows ✓✓/"Seen" once the other member's position `>= RoomSeq`; a small group shows "Seen by A, B +N"; a large room shows "Seen by N" only inside the message-details modal (`TypingTrackerTests.*`, `SeenByProjectorTests.*`, `RoomPresenceViewModelTests.*`). Outgoing `true` is sent at most once per 3 s and nothing is sent when `SendTypingIndicator` is off.
- [ ] `WorkspaceViewModelStructureTests`, `SocketWorkspaceSessionStructureTests` and `RealtimeStructureTests` pass with **no** numeric budget changed (`git diff origin/master -- tests/architecture` shows only the new `s_collaboratorCaps` entry) and no new partial on a pinned type.
- [ ] Both golden manifests are updated and `WireProtocol.Version` is still `1`.
- [ ] All `Verification` commands exit `0` with `0 Warning(s), 0 Error(s)`.

## Verification

```pwsh
# Run sequentially — never run dotnet build/test in parallel, and target .csproj directly:
dotnet build contracts/Nx.Contracts.Chat/Nx.Contracts.Chat.csproj -c Release
dotnet test tests/contracts/Nx.Contracts.Tests/Nx.Contracts.Tests.csproj -c Release --verbosity minimal
dotnet build server/Nx.Host/Nx.Host.csproj -c Release
dotnet test tests/server/Nx.Application.Tests/Nx.Application.Tests.csproj -c Release --verbosity minimal
dotnet test tests/server/Nx.Host.Tests/Nx.Host.Tests.csproj -c Release --verbosity minimal
dotnet build client/Nx.Socket/Nx.Socket.csproj -c Release
dotnet test tests/client/Nx.Socket.Tests/Nx.Socket.Tests.csproj -c Release --verbosity minimal
dotnet build app/Nx.Shell/Nx.Shell.csproj -c Release
dotnet test tests/app/Nx.UI.Tests/Nx.UI.Tests.csproj -c Release --verbosity minimal
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal

# AOT gate for the host (server must stay trimming/AOT clean):
dotnet publish server/Nx.Host/Nx.Host.csproj -c Release -r linux-x64 -p:PublishAot=true

# Budget guard (must print nothing):
git diff origin/master -- tests/architecture | grep -E '^[-+].*(Max|Measured|FacadeMax|Budget)' | grep -v 's_collaboratorCaps'
```

## Out of scope

- An admin packet, portal screen or audit entry for toggling `chat_receipts_enabled` (follow-up prompt; flip by SQL meanwhile). No new `AuditAction`.
- Honouring the per-user `UserPreferences.SendReadReceipts` toggle or any per-member opt-out/reciprocity rule (needs a second cursor column).
- Presence/online status, "last seen", delivered (vs seen) receipts, per-message read lists in large rooms, and push-notification changes.
- Omnichannel rooms (Zalo/Messenger typing and seen already flow through the connector commands) and the oversee UI.
- Mentions work (parallel prompt; opcodes `0x2078`–`0x207E` stay free), reactions (168), edit/recall (157), and any change to `MarkRoomRead`'s wire shape.
- Changing any architecture budget, `Directory.Build.props`, `Nx.sln` or `.slnx` files.
