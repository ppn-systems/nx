# 172 — Per-member room notification level end to end (set packet, sync wire, client gate for desktop notifications and badges, room settings UI)

> **Coordinator decisions (binding):**
> - **D1–D10 are accepted as written.**
>   - Use the dedicated `SetRoomNotifyLevel` packet at `0x2090`, with no migration and no `AuditAction`.
>   - The `NotifyLevel` enum moves to `Nx.Contracts.Chat`; delete the domain copy.
> - **Start condition:** none. Start from origin/master now.
>   - 157 (PR #222) is about to merge. Merge origin/master often and never rebase, keeping both sides on conflicts.
>   - If 169's mention properties have landed, derive the direct-mention flag from them.
> - **Architecture budgets** (issue #211 rule):
>   - no new partials on pinned types;
>   - never raise any numeric budget;
>   - pay for added lines by collapsing or removing lines in place, or open a `blocked` issue;
>   - edit architecture test files only to register new type names.
> - **Push:** push payloads stay id-only, and the server outbox policy remains authoritative for mobile push.


> **Coordinator decisions (binding):**
> - **D1–D10 are accepted as written** unless the owner overrules them in review; record the outcome in the PR description.
> - **Numbers:**
>   - opcode **`0x2090`** (`SetRoomNotifyLevel`); nothing else is allocated, the reply is `MutationResult`;
>   - **no migration** (`room_member.notify_level` exists since `0001_baseline.sql`; `0013` stays unused);
>   - **no `AuditAction`**, no `AuditTargetKind`, no push opcode.
>   Do not renumber without a coordinator comment.
> - **Start condition:** none. Start from a freshly fetched `origin/master` now. 157 (PR #222), 168, 169 and 170 run in parallel; this prompt does not depend on any of them.
> - **Push stays id-only.** `PushPayloadBuilder`, the outbox policy and every file under `satellites/` are untouched; the server outbox remains authoritative for mobile push.
> - **Architecture budgets** (issue #211 rule):
>   - no new partials on pinned types, no new `SocketWorkspaceSession*.cs`, no new `WorkspaceViewModel*.cs`;
>   - never raise a numeric budget in `tests/architecture/**`;
>   - put new behaviour in a child ViewModel or a pure static class;
>   - edit architecture test files only to register the new collaborator name.
> - **Merging:** merge `origin/master` often and never rebase. On every conflict keep BOTH sides.

> **Decisions (D1–D10 are recommended defaults; the owner may overrule them before or during review):**
> - **D1 — a dedicated per-verb packet, not a fifth field on `SetRoomPreference`.** New C2S `SetRoomNotifyLevel { RoomId, Level }` at **`0x2090`**, reply `MutationResult`. `SetRoomPreference` (`0x204C`) is a full-state write of pin + mute + hide: adding the level to it would let a second device that holds a stale copy overwrite the level while changing a pin, and would change seven call sites in pinned files. AGENTS.md asks for individual per-verb write packets. Alternative not built: widen `SetRoomPreference`.
> - **D2 — storage is reused; no migration, no audit.** `room_member.notify_level smallint NOT NULL DEFAULT 0` already exists and is already read into `RoomMemberRecord.NotifyLevel` and consumed by `NotificationPolicy`. The level is a personal preference like pin/mute/hide: no `AuditAction`. The change affects only messages sent after it commits (outbox rows are written at append time); say so in the PR description.
> - **D3 — the enum moves to contracts, name and values unchanged.** `Nx.Domain.Chat.NotifyLevel` (`short`) becomes `Nx.Contracts.Chat.NotifyLevel : byte` (`Default = 0`, `All = 1`, `Mentions = 2`, `None = 3`), and the domain file is deleted, because AGENTS.md forbids duplicate wrapper enums across `server/` and `ui/`. `byte` matches every other contract enum (the manifest already holds only `Byte`/`Int32` enums, so `Int16` is not risked). Server code that casts to `short` for SQL keeps compiling. Alternative not built: a second client-side enum.
> - **D4 — the wire carries the raw level; the client resolves `Default`.** `RoomSummaryWire.NotifyLevel` (order `23`) is the stored value, so the UI can show "Default" selected. The per-kind default is documented once on the server (`NotificationPolicy.cs:26-28`: Direct and PrivateChannel resolve to `All`, PublicChannel to `Mentions`) and mirrored by a three-line `RoomNotifyLevelDefaults.Resolve` on the client. Drift is blocked by one shared **parity matrix** (Task 10) asserted on both sides. Alternative not built: a second `EffectiveNotifyLevel` wire field (drift-proof but a second field that still cannot be applied optimistically after a "reset to default").
> - **D5 — accepted values.** Any defined value (`Default`, `All`, `Mentions`, `None`) is accepted, including `Mentions` in a DM (the server treats it like `All` there, `NotificationPolicy.cs:50-52`). Anything else is `OpStatus.Invalid`. The UI hides the `Mentions` option in direct rooms because it would be a lie.
> - **D6 — omnichannel is untouched.** Omnichannel conversations have no `room_member` row, ignore the level, and keep today's rule (notify unless muted). `OmnichannelModelMapper` leaves `NotifyLevel = Default`.
> - **D7 — the client gate mirrors the server rule exactly** (matrix in Task 10), evaluated per new incoming message. A muted room (`MutedUntil > message.CreatedAtUtc`, which is what the server compares against its append time, `PostgresRoomTimelineStore.cs:151`) never notifies, **including an expired timed mute, which today still suppresses (`WorkspaceModelMapper.cs:128` maps `IsMuted = MutedUntilUnixMs != 0` and never looks at expiry)**. Level `None` notifies only for a direct `@you` (not `@all`, not a quote-reply). Levels `All`/`Mentions` always notify for a direct mention, `@all`, or a quote-reply to one of my cached messages; a DM always notifies unless `None`; a plain channel message notifies only at `All`. An unknown room keeps today's behaviour (notify).
> - **D8 — badges.** The per-row unread badge keeps counting every unread message at every level (chat-domain: "badge only"), and muted rooms keep counting as today. The two aggregate counters `internalUnread` and `priorityBadges` in `ConversationSidebarFilter.FilterRooms` exclude a room whose resolved level is `None` except its `MentionCount`. Alternative not built: no aggregate change at all (listed as the owner's fallback if D8 is rejected; then Task 7.3 and its tests are dropped).
> - **D9 — UI.** A modal `RoomNotifyLevelModalView` patterned on `MuteConversationModalView`, opened by a new "Notifications" quick action in the internal-room quick-action bar of the details drawer. Four options (three in a DM). Logic lives in the new child ViewModel `RoomNotifyLevelViewModel`, constructed inside the existing `RoomActionsViewModel` and exposed as `RoomActions.NotifyLevel`, so `WorkspaceViewModel*.cs` and `SocketWorkspaceSession*.cs` file sets stay as they are. No Mentions-in-DM option, no per-device override, no scheduling.
> - **D10 — other devices converge on the next `SyncRooms`.** The service publishes `RoomListChangeKind.MetadataUpdated` to the caller's own devices exactly like `SetRoomPreference`, but the client ignores that kind today (`SocketWorkspaceSession.cs:552-558` handles only `ReadStateUpdated`), so a second device sees the change at its next `SyncRooms`, the same as pin and mute. Making the client react to `MetadataUpdated` is a follow-up, not built.

> **Type:** feat
> **Scope:** `shared: chat notification level` (contracts, `server/chat`, `client/socket`, `app/shell`, `ui/viewmodels`, `ui/components`)
> **Depends on:** none. **Conflict risk (not a dependency):** see Constraints, "Parallel work".
> **Declared paths:**
> - `contracts/Nx.Contracts.Chat/NotifyLevel.cs` (new; moved from `server/Nx.Domain/Chat/NotifyLevel.cs`)
> - `contracts/Nx.Contracts.Chat/ChatOpCode.cs`
> - `contracts/Nx.Contracts.Chat/C2S/SetRoomNotifyLevel.cs` (new)
> - `contracts/Nx.Contracts.Chat/RoomSummaryWire.cs`
> - `tests/contracts/Nx.Contracts.Tests/wire-manifest.v1.txt`
> - `tests/contracts/Nx.Contracts.Tests/wire-dto-manifest.v1.txt`
> - `tests/contracts/Nx.Contracts.Tests/RoomNotifyLevelContractTests.cs` (new)
> - `server/Nx.Domain/Chat/NotifyLevel.cs` (deleted)
> - `server/Nx.Domain/Chat/RoomSummaryRecord.cs`
> - `server/Nx.Domain/Chat/*.cs` (only to add `using Nx.Contracts.Chat;` where the moved enum is referenced and no longer resolves)
> - `server/Nx.Abstractions/Chat/IRoomPreferenceService.cs`
> - `server/Nx.Abstractions/Persistence/Chat/IRoomPreferenceStore.cs`
> - `server/Nx.Application/Chat/RoomPreferenceService.cs`
> - `server/Nx.Application/Chat/ChatRoomService.cs`
> - `server/Nx.Application/Chat/*.cs` (only the `using` fix above)
> - `server/Nx.Infrastructure/Persistence/Chat/ChatSql.cs`
> - `server/Nx.Infrastructure/Persistence/Chat/ChatDataReaderMapper.cs`
> - `server/Nx.Infrastructure/Persistence/Chat/PostgresRoomPreferenceStore.cs`
> - `server/Nx.Infrastructure/Persistence/Chat/*.cs` (only the `using` fix above)
> - `server/Nx.Handlers/Chat/ChatHandlers.Management.cs`
> - `server/Nx.Handlers/Internal/ChatWireMapper.cs`
> - `tests/server/Nx.Server.TestDoubles/InMemoryChatStore.cs`
> - `tests/server/Nx.Application.Tests/RoomLifecycleRoundTripTests.cs` (only the `CountingPreferenceStore` wrapper, compile-fix)
> - `tests/server/Nx.Application.Tests/ChatSendPathIntegrationTests.cs`, `RoomLifecycleCharacterizationTests.cs` (only `using` fixes)
> - `tests/server/Nx.Application.Tests/RoomNotifyLevelServiceTests.cs` (new)
> - `tests/server/Nx.Application.Tests/RoomNotifyLevelIntegrationTests.cs` (new)
> - `tests/server/Nx.Application.Tests/NotificationPolicyClientParityTests.cs` (new)
> - `tests/server/Nx.Host.Tests/ChatNotifyLevelWebSocketIntegrationTests.cs` (new)
> - `client/Nx.Socket/Abstractions/IRoomManagementSocketClient.cs`
> - `client/Nx.Socket/Session/SocketSession.ChatManagement.cs`
> - `client/Nx.Socket/Session/SocketSession.Chat.cs` (only `CopyRoomSummary`)
> - `client/Nx.Socket/Chat/ChatRoomSummarySnapshot.cs`
> - `tests/client/Nx.Socket.Tests/SocketSessionRoomNotifyLevelTests.cs` (new)
> - `ui/Nx.UI.Core/Models/ConversationRoomItem.cs`
> - `ui/Nx.UI.Core/Models/ChatMessageItem.cs` (one init-only property, see Task 5.3)
> - `ui/Nx.UI.Core/Abstractions/IRoomPreferenceWorkspaceSession.cs`
> - `ui/Nx.UI.Core/Services/RoomNotifyLevelDefaults.cs` (new)
> - `ui/Nx.UI.Core/Services/IncomingNotificationPolicy.cs` (new)
> - `ui/Nx.UI.Core/Resources/Strings.resx`, `ui/Nx.UI.Core/Resources/Strings.en.resx`, `ui/Nx.UI.Core/Localization/LocalizationService.Strings.cs` (seven new keys, appended at the end)
> - `app/Nx.Shell/Services/WorkspaceModelMapper.cs`
> - `app/Nx.Shell/Services/SocketWorkspaceSession.Management.cs` (net line count must not grow, see Task 6)
> - `ui/Nx.UI.ViewModels/Workspace/RoomStateCache.cs`
> - `ui/Nx.UI.ViewModels/Workspace/WorkspaceViewModel.Timeline.cs` (ONLY an in-place rename of `isRoomMuted`; line count must not change)
> - `ui/Nx.UI.ViewModels/Workspace/ConversationSidebarFilter.cs`
> - `ui/Nx.UI.ViewModels/Workspace/RoomNotifyLevelViewModel.cs` (new)
> - `ui/Nx.UI.ViewModels/Workspace/RoomActionsViewModel.cs`
> - `ui/Nx.UI.Components/Views/RoomNotifyLevelModalView.axaml` and `.axaml.cs` (new)
> - `ui/Nx.UI.Components/Views/WorkspaceView.axaml` (one host line next to `MuteConversationModalView`)
> - `ui/Nx.UI.Components/Views/ConversationDetailsView.axaml` (one quick-action button in the internal bar)
> - `ui/Nx.UI.Showcase/ShowcaseWorkspaceSession.Management.cs` (override returning `Ok`)
> - `tests/architecture/Nx.Architecture.Tests/WorkspaceViewModelStructureTests.cs` (ONLY add `"RoomNotifyLevelViewModel.cs"` to `s_collaboratorFiles`)
> - `tests/app/Nx.UI.Tests/IncomingNotificationPolicyTests.cs` (new)
> - `tests/app/Nx.UI.Tests/RoomNotifyLevelViewModelTests.cs` (new)
> - `tests/app/Nx.UI.Tests/WorkspaceNotificationCandidateTests.cs` (new)
> - `tests/app/Nx.UI.Tests/ConversationSidebarBadgeTests.cs` (new)
> - `tests/app/Nx.UI.Tests/WorkspaceModelMapperNotifyLevelTests.cs` (new)
> - `tests/app/Nx.UI.Tests/RoomNotifyLevelLocalStoreTests.cs` (new)
> - `tests/app/Nx.UI.Tests/Session/SessionTestDoubles.cs`, `tests/app/Nx.UI.Tests/Session/SocketWorkspaceSessionContractTests.cs` (one forwarding case)
> - `tests/app/Nx.UI.Tests/RoomActionsViewModelTests.cs` (only if the new constructor wiring breaks its harness; compile-fix)
> - `.agents/skills/chat-domain/reference/message-lifecycle.md` (only the "Defaults (TBD)" bullet)

## Context

Nx already stores a per-member notification level and the server uses it to decide which messages create a push outbox row, but nobody can change it and no client can see it. The only knob a member has is the mute timestamp, so desktop "incoming message" notification candidates fire for every unmuted message even in a channel whose level is `Mentions`, and the sidebar aggregates ignore the level entirely. This prompt exposes the stored level on the sync wire, adds the one missing write packet, makes the client apply the same rule as the server for desktop/OS notification candidates and the aggregate badges, and adds a room settings modal to change it. Push stays id-only and the server outbox policy stays authoritative for mobile; the client gate only governs what the live desktop connection shows. 169 recorded this exact gap as its D9 follow-up ("no per-room notify level on the client").

## Findings

- Verified, storage exists: `room_member.notify_level smallint NOT NULL DEFAULT 0` (0 default, 1 all, 2 mentions, 3 none) — `server/Nx.Infrastructure/Migrations/Scripts/0001_baseline.sql:279`; read into `RoomMemberRecord.NotifyLevel` — `server/Nx.Infrastructure/Persistence/Chat/ChatDataReaderMapper.cs:71`, `server/Nx.Domain/Chat/RoomMemberRecord.cs:40`; written only at member insert, always `Default` — `server/Nx.Infrastructure/Persistence/Chat/ChatSql.cs:76,83`, `PostgresRoomStore.cs:165,179,288,340`, `PostgresRoomInvitationStore.cs:229`, `RoomLifecycleService.cs:264`.
- Verified, the server uses it: `NotificationPolicy.EvaluateReason` resolves `Default` as Direct and PrivateChannel to `All`, PublicChannel to `Mentions` (`server/Nx.Domain/Chat/NotificationPolicy.cs:26-28`); level `None` returns a reason only for a direct mention (`:30-33`); then direct mention, quote-reply, `@all`, DM, and a plain channel message only at `All` (`:35-55`). The send path skips a recipient whose `MutedUntil > request.NowUtc` before calling the policy and writes one outbox row per surviving recipient — `server/Nx.Infrastructure/Persistence/Chat/PostgresRoomTimelineStore.cs:151-170`. `NotifyLevel` doc comment — `server/Nx.Domain/Chat/NotifyLevel.cs:9-22`. An oracle test already loops levels x mute x room kinds — `tests/server/Nx.Application.Tests/ChatSendPathIntegrationTests.cs:487-560`.
- Verified, nothing sets it and nothing exposes it: no packet writes `notify_level`; `SetRoomPreference` (`0x204C`) carries only `IsPinned`, `MutedUntilUnixMs`, `IsHidden` and its SQL updates exactly those columns — `contracts/Nx.Contracts.Chat/C2S/SetRoomPreference.cs:20-39`, `server/Nx.Infrastructure/Persistence/Chat/ChatSql.cs:419-426`, handler `server/Nx.Handlers/Chat/ChatHandlers.Management.cs:170-190`, service `server/Nx.Application/Chat/RoomPreferenceService.cs:63-103`, store `PostgresRoomPreferenceStore.cs:32-60`. `RoomSummaryWire` ends at order 22 (`PinnedMessagePreview`) with no level — `contracts/Nx.Contracts.Chat/RoomSummaryWire.cs:109`; `RoomSummaryRecord` and `ChatWireMapper.ToWireRoomSummaries` likewise — `server/Nx.Domain/Chat/RoomSummaryRecord.cs:81`, `server/Nx.Handlers/Internal/ChatWireMapper.cs:134`. The `SyncRooms` query selects `rm.muted_until` but not `rm.notify_level` and ends at `pinned_message_preview` — `ChatSql.cs:169-240`; `ReadRoomSummaryAsync` reads 23 columns (0..22) — `ChatDataReaderMapper.cs:119-148`; `ListMutualGroups` (`ChatSql.cs:472`) and `ReadMutualGroupSummaryAsync` (`ChatDataReaderMapper.cs:154-177`, columns 0..17) feed the same wire type.
- Verified, the client has no level: `git grep -n NotifyLevel origin/master -- contracts client ui app` finds nothing. `ChatRoomSummarySnapshot` (`client/Nx.Socket/Chat/ChatRoomSummarySnapshot.cs`), `CopyRoomSummary` (`client/Nx.Socket/Session/SocketSession.Chat.cs:446-470`) and `ConversationRoomItem` (`ui/Nx.UI.Core/Models/ConversationRoomItem.cs`, persisted as JSON by `LocalStoreJsonContext`, so a new property needs a default and is additive) carry mute/pin/hide only.
- Verified, the notification candidate ignores the level: `WorkspaceViewModel.AppendOrReplaceMessage` raises `_onIncomingNotificationCandidate` when `isNewMessage && !message.IsMine && !isRoomMuted` — `ui/Nx.UI.ViewModels/Workspace/WorkspaceViewModel.Timeline.cs:291-305`; `isRoomMuted` is `room.IsMuted` read inside `RoomStateCache.AppendOrReplaceMessage` — `ui/Nx.UI.ViewModels/Workspace/RoomStateCache.cs:234-296` (line 273). `IsMuted = s.MutedUntilUnixMs != 0` ignores expiry — `app/Nx.Shell/Services/WorkspaceModelMapper.cs:128`.
- Verified, the message already tells me if it mentions me: `ChatMessageItem.MentionsMe` is true for a direct mention OR `@all` (`WorkspaceModelMapper.cs:34-45`, `ChatMessageItem.cs:54`); there is no "direct only" flag. A quote-reply carries only `TargetMessageId` (`ui/Nx.UI.Core/Models/QuoteReplyPreview.cs:11`), so "reply to me" needs the cached target; `RoomStateCache` holds the room's message list (`TryGetRoomMessages`).
- Verified, aggregates: `ConversationSidebarFilter.FilterRooms` sums `internalUnread += r.UnreadCount` and `priorityBadges += r.MentionCount + (Direct ? r.UnreadCount : 0)` for internal rooms — `ui/Nx.UI.ViewModels/Workspace/ConversationSidebarFilter.cs:64-65`; omnichannel rooms add `UnreadCount` to both (`:83-84`).
- Verified, the mute pattern to copy: `MuteConversationModalViewModel` (reads `IActiveRoomContext`, calls `IWorkspaceSession.SetRoomPreferenceAsync`, hands the updated room to a callback), its view `MuteConversationModalView.axaml`, hosted at `ui/Nx.UI.Components/Views/WorkspaceView.axaml:1039`; the internal quick-action bar is `ConversationDetailsView.axaml` (`WrapPanel IsVisible="{Binding !IsOmnichannelRoom}"`, mute button at ~247). `RoomActionsViewModel` (195 lines) already receives the session, `IActiveRoomContext`, an `applyRoom` callback (`_cache.UpdateRoom`) and `refreshConversationList` — `ui/Nx.UI.ViewModels/Workspace/WorkspaceViewModel.cs:220-228`.
- Verified, budgets: `SocketWorkspaceSession.Management.cs` is pinned at 189 lines and is at 189; `RoomManagementSessionService.cs` at 293 (at 293); `SocketWorkspaceSession.cs` at 559 (at 559); `WorkspaceViewModel.Timeline.cs` at 360 (at 360); `WorkspaceViewModel.cs` at 1201 (at 1201). Collaborators may not contain `WorkspaceViewModel`, `RoomStateCache`, `IUIDispatcher`, `Dispatcher`, `Task.Run`, `System.Reflection`, may not use more than two `\bIWorkspaceSession\b` occurrences and are capped at 400 lines — `tests/architecture/Nx.Architecture.Tests/WorkspaceViewModelStructureTests.cs:22-55,140-195`; `SocketWorkspaceSessionStructureTests.cs:20-60`. `.editorconfig` `max_line_length = 150`.
- Verified, free numbers: no `0x2090`..`0x20FF` appears in `contracts/`, `docs/` or `.agents/` on any `origin/*` branch (checked with `git grep` per branch); reserved by other prompts and avoided: `0x2014`, `0x2016`, `0x2070`–`0x207E`, `0x2080`–`0x2083`, `0x2804`, `0x2805`. `ChatOpCode` ends its request block at `ReadOverseeRoomHistoryReply = 0x2073` before the pushes at `0x2800` (`contracts/Nx.Contracts.Chat/ChatOpCode.cs:172`). Migrations on master end at `0005`; `0007` (164), `0009` (168), `0011` (170) are claimed; this prompt needs none.
- Verified, push is already id-only and unaffected: the payload is built in `satellites/Nx.FCM/Payload/PushPayloadBuilder.cs`; this prompt changes nothing under `satellites/`.
- Suspected: Nalix `[SerializePackable(Explicit)]` serialises a `byte`-backed enum member in a nested wire DTO exactly like `RoomKind`/`RoomMemberRole` (both `byte`, both already inside `RoomSummaryWire`). Confirm by the round-trip test in Task 1.6; if it fails, STOP and open a `blocked` issue.
- Suspected: `Enum.IsDefined`-style validation is AOT-safe, but use an explicit `level is NotifyLevel.Default or NotifyLevel.All or NotifyLevel.Mentions or NotifyLevel.None` pattern instead and avoid the question.

## Tasks

1. **Contracts** (`contracts/Nx.Contracts.Chat`).
   1. Create `NotifyLevel.cs`: `public enum NotifyLevel : byte { Default = 0, All = 1, Mentions = 2, None = 3 }` with the four existing doc summaries moved from the domain file. Delete `server/Nx.Domain/Chat/NotifyLevel.cs`. Fix only the resulting `using` gaps in `server/` and `tests/` (the types already `using Nx.Contracts.Chat` mostly resolve it untouched).
   2. `ChatOpCode.cs`: add `/// <summary>Client request updating the caller's per-room notification level.</summary> public const ushort SetRoomNotifyLevel = 0x2090;` after `ReadOverseeRoomHistoryReply`. Do not add a reply opcode.
   3. `C2S/SetRoomNotifyLevel.cs`: copy the shape of `C2S/SetRoomPreference.cs`: `RoomId` (`Guid`, order 0), `Level` (`NotifyLevel`, order 1).
   4. `RoomSummaryWire.cs`: add `[SerializeOrder(23)] public NotifyLevel NotifyLevel { get; set; } = NotifyLevel.Default;` with a summary. Change no existing order.
   5. Golden manifests: regenerate by running the golden tests and copying the printed diff, not by hand. Expected additions only: one `0x2090 Nx.Contracts.Chat.C2S.SetRoomNotifyLevel | 0:RoomId:Guid | 1:Level:NotifyLevel` line in opcode order in `wire-manifest.v1.txt`; in `wire-dto-manifest.v1.txt` the `RoomSummaryWire` line gains `| 23:NotifyLevel:NotifyLevel` and one `enum Nx.Contracts.Chat.NotifyLevel : Byte | Default=0 | All=1 | Mentions=2 | None=3` line in alphabetical position. `WireProtocol.Version` stays `1`.
   6. `RoomNotifyLevelContractTests` (names are binding, see Tests).
2. **Server domain, ports, service, store, SQL, handler.**
   1. `RoomSummaryRecord.NotifyLevel` (`NotifyLevel`, default `Default`); `ChatWireMapper.ToWireRoomSummaries` maps it.
   2. `ChatSql.SyncRooms`: append `rm.notify_level` as the LAST selected column (index 23, after `pinned_message_preview`). `ChatSql.ListMutualGroups`: append `rm_self.notify_level` as the last column (index 18). `ChatDataReaderMapper.ReadRoomSummaryAsync` reads `(NotifyLevel)reader.GetInt16(23)`; `ReadMutualGroupSummaryAsync` reads `(NotifyLevel)reader.GetInt16(18)`. Keep every column index above them unchanged.
   3. New constant `ChatSql.UpdateRoomNotifyLevel`: `UPDATE room_member SET notify_level = $4 WHERE organization_id = $1 AND room_id = $2 AND member_id = $3 RETURNING member_id;` (the literal `organization_id` is required by `SqlTenantIsolationGuardTests`).
   4. `IRoomPreferenceStore.SetRoomNotifyLevelAsync(OrganizationId, RoomId, MemberId, NotifyLevel, CancellationToken) : Task<bool>` (store port stays at 5 methods, under the 9 cap); implement in `PostgresRoomPreferenceStore` with `OrganizationDbSession.OpenDeferredAsync` exactly like `SetRoomPreferenceAsync` (`scalar is not null` means a row was updated). Write `(short)level` to the `smallint` parameter.
   5. `IRoomPreferenceService.SetRoomNotifyLevelAsync(RequestContext, RoomId, NotifyLevel, CancellationToken) : Task<OpStatus>`; implement in `RoomPreferenceService`: `Invalid` for an empty room id or a level outside the four defined values; store call; `NotFound` when no row was updated (non-member, other organization, unknown room); after success publish `_chatNotifier.PublishRoomListChangedAsync(context.OrganizationId, context.MemberId, roomId, RoomListChangeKind.MetadataUpdated, ct: ct)` (same call and receiver as `SetRoomPreferenceAsync`); return `Ok`. Setting the stored value again is `Ok` (idempotent). Delegate from `ChatRoomService` (one method, it already holds `_preferences`).
   6. `ChatHandlers.Management.cs`: `HandleSetRoomNotifyLevelAsync` with `[PacketOpcode(ChatOpCode.SetRoomNotifyLevel)]`, `[PacketPermission(PermissionLevel.GUEST)]`, `[PacketEncryption(true)]`, `[PacketRateLimit(30, 10)]`, `[PacketTimeout(5_000)]`, `[RequirePermission(Permissions.SessionManageOwn)]`, replying through `PacketReplies.ExecuteAuthenticatedMutationAsync` — copy `HandleSetRoomPreferenceAsync` (`:170-190`). The standard Nalix rate limit is the only throttle; add no Nx limiter (`feedback_prefer_nalix_standard`).
   7. `NotificationPolicy.cs` is NOT edited; the server decision is unchanged and is the oracle.
3. **Server test doubles.** `InMemoryChatStore` implements the new store method (find the caller's membership, replace `NotifyLevel`, return whether it existed) and fills `RoomSummaryRecord.NotifyLevel` from the membership (`InMemoryChatStore.cs:~570-600`). Compile-fix the `CountingPreferenceStore` wrapper in `RoomLifecycleRoundTripTests.cs`.
4. **Client SDK** (`client/Nx.Socket`, the SDK lives here, not under `app/`).
   1. `IRoomManagementSocketClient.SetRoomNotifyLevelAsync(Guid roomId, NotifyLevel level, CancellationToken ct = default) : Task<OpStatus>`; implement in `SocketSession.ChatManagement.cs` with `this.SendMutationAsync<SetRoomNotifyLevel>(...)` and a `PopulateSetRoomNotifyLevel` static helper with the same visibility as the existing `PopulateReactMessage`-style helpers so it can be tested.
   2. `ChatRoomSummarySnapshot`: append `NotifyLevel NotifyLevel = NotifyLevel.Default` as the last record parameter; `CopyRoomSummary` passes `w.NotifyLevel`.
5. **UI core** (`ui/Nx.UI.Core`).
   1. `ConversationRoomItem.NotifyLevel` (`NotifyLevel`, default `Default`, summary `Stored per-member notification level.`).
   2. `IRoomPreferenceWorkspaceSession.SetRoomNotifyLevelAsync(Guid roomId, NotifyLevel level, CancellationToken ct = default)` as a **default interface member** returning `Task.FromResult(OpStatus.Forbidden)` (precedent: `IWorkspaceSession.ListOverseeRoomsAsync`). This keeps every hand-written session double compiling.
   3. `ChatMessageItem.MentionsMeDirectly` (`bool`, init-only): true only when the current member's id is in the message's mention ids; `MentionsMe` stays "direct OR `@all`". **If 169's mention properties (member ids and `MentionAll`) are already on master when you start, do not add this property; derive the direct flag from them and say so in the PR.**
   4. `Services/RoomNotifyLevelDefaults.cs`: `public static class RoomNotifyLevelDefaults { public static NotifyLevel Resolve(ConversationKind kind, NotifyLevel stored) }` — `Default` becomes `All` for `Direct` and `PrivateChannel`, `Mentions` for `PublicChannel`; any non-`Default` value is returned unchanged; `ExternalCustomer` resolves to `All`.
   5. `Services/IncomingNotificationPolicy.cs`: `public static bool ShouldNotify(ConversationRoomItem? room, ChatMessageItem message, bool repliesToMyMessage)` implementing D7 exactly (pure, no clock: the mute test uses `message.CreatedAtUtc`). Rules in order: `room is null` returns `true`; omnichannel (`Section == WorkspaceSection.Omnichannel`) returns `!muted`; `muted` returns `false`; resolve the level; `None` returns `message.MentionsMeDirectly`; return `true` when `message.MentionsMe || repliesToMyMessage`; `Direct` returns `true`; otherwise `level == All`. `muted` = `room.MutedUntilUtc is { } until ? until > message.CreatedAtUtc : room.IsMuted`.
   6. Seven resx keys, appended at the end of both files and as properties at the end of `LocalizationService.Strings.cs`: `QuickActionNotifyLabel` (vi `Thông báo`, en `Notifications`), `NotifyLevelModalTitle` (vi `Thông báo của cuộc trò chuyện`, en `Conversation notifications`), `NotifyLevelModalPrompt` (vi `Chọn khi nào bạn muốn được thông báo về tin nhắn mới.`, en `Choose when you want to be notified about new messages.`), `NotifyLevelOptionDefault` (vi `Mặc định`, en `Default`), `NotifyLevelOptionAll` (vi `Mọi tin nhắn`, en `All messages`), `NotifyLevelOptionMentions` (vi `Chỉ khi được nhắc đến hoặc trả lời`, en `Only mentions and replies`), `NotifyLevelOptionNone` (vi `Tắt (trừ khi được @nhắc trực tiếp)`, en `Off (except direct @mentions)`). Reuse the existing `CancelButton` and `ConfirmAcceptButton`. Never reorder or edit an existing key.
6. **Shell** (`app/Nx.Shell`).
   1. `WorkspaceModelMapper.MapRoomSummary` sets `NotifyLevel = s.NotifyLevel`; `MapMessage` sets `MentionsMeDirectly` inside the existing mention loop (Task 5.3 caveat applies). Do not touch `IsMuted`/`MutedUntilUtc` mapping.
   2. `SocketWorkspaceSession.Management.cs`: add the forwarder `public Task<OpStatus> SetRoomNotifyLevelAsync(Guid roomId, NotifyLevel level, CancellationToken ct = default) => _socket.SetRoomNotifyLevelAsync(roomId, level, ct);` preceded by `/// <inheritdoc />` and a blank line (4 lines). **The file is at its 189-line cap: pay for the 4 lines by collapsing four existing multi-line forwarder signatures onto one line each (they fit in 150 columns), for example `LoadMutualGroupsAsync`, `LoadRoomBoardItemsAsync`, `GetMemberProfileAsync` and `UploadProfileImageAsync`; the file must measure exactly 189 lines afterwards.** Do not add a partial and do not touch `RoomManagementSessionService.cs` or `SocketWorkspaceSession.cs`.
   3. Add one forwarding case for `SetRoomNotifyLevelAsync` to `tests/app/Nx.UI.Tests/Session/SessionTestDoubles.cs` / `SocketWorkspaceSessionContractTests.cs` following the `SetRoomPreferenceAsync` case.
7. **View models** (`ui/Nx.UI.ViewModels/Workspace`).
   1. `RoomStateCache.AppendOrReplaceMessage`: keep the signature and the three-element tuple, but the third element changes meaning from `IsRoomMuted` to `IsNotificationSuppressed`, computed as `!IncomingNotificationPolicy.ShouldNotify(room, message, repliesToMyMessage)` where `repliesToMyMessage` is true when `message.QuoteReply` is not null and `list` (the room's cached messages, already in scope) contains an item with `MessageId == message.QuoteReply.TargetMessageId && IsMine`. When the room is not found the value is `false` (notify, as today). The unread increment logic is NOT changed: a message in a `Mentions`-level channel still raises `UnreadCount`.
   2. `WorkspaceViewModel.Timeline.cs`: rename the local `isRoomMuted` to `isSuppressed` in the two places it appears (declaration and the `!isRoomMuted` test). Nothing else; the file must stay at 360 lines.
   3. `ConversationSidebarFilter.FilterRooms` (D8): for an internal room whose `RoomNotifyLevelDefaults.Resolve(r.Kind, r.NotifyLevel)` is `None`, skip `internalUnread += r.UnreadCount` and use `priorityBadges += r.MentionCount` only. Every other case, and all omnichannel rooms, stay byte-for-byte as today.
   4. `RoomNotifyLevelViewModel` (new, `sealed partial class ... : ObservableObject`): constructor `(IRoomPreferenceWorkspaceSession session, LocalizationService localization, IActiveRoomContext room, Action<ConversationRoomItem> applyRoom, Action refreshConversationList)`. Members: `L`, `[ObservableProperty] bool IsOpen`, `[ObservableProperty] NotifyLevel SelectedLevel`, `bool IsMentionsOptionVisible` (false for a `ConversationKind.Direct` room), `[RelayCommand] Open` (no-op when there is no active room or `IsOmnichannelRoom`; selects the room's stored `NotifyLevel`), `Close`, `SelectLevel(NotifyLevel)`, `[RelayCommand(AllowConcurrentExecutions = false)] ConfirmAsync` (closes the modal; does not call the session when the selection equals the stored level; on `OpStatus.Ok` calls `applyRoom(room with { NotifyLevel = level })` then `refreshConversationList()`; on any other status changes nothing locally). The file must not contain any forbidden token of `s_forbiddenInCollaborators` and must not mention `IWorkspaceSession` (use the narrow port; `IsOmnichannelRoom` is read from `IActiveRoomContext`).
   5. `RoomActionsViewModel`: construct `this.NotifyLevel = new RoomNotifyLevelViewModel(session, localization, room, applyRoom, refreshConversationList);` in its constructor and expose `public RoomNotifyLevelViewModel NotifyLevel { get; }`. `WorkspaceViewModel.cs` is not edited. Register `"RoomNotifyLevelViewModel.cs"` in `s_collaboratorFiles`.
8. **Views** (`ui/Nx.UI.Components`). `RoomNotifyLevelModalView.axaml`/`.axaml.cs`: copy `MuteConversationModalView` (backdrop, header with close button, prompt, one option button per level bound to `SelectLevelCommand` with an `x:Byte` command parameter or equivalent compiled-binding-safe form, Cancel/Confirm footer); show a check mark on the selected option; hide the `Mentions` option with `IsVisible="{Binding IsMentionsOptionVisible}"`. Host it in `WorkspaceView.axaml` beside `MuteConversationModalView` as `DataContext="{Binding RoomActions.NotifyLevel}"`. Add one quick-action button (bell icon `Nx.Icon.Bell`, label `L.QuickActionNotifyLabel`, `Command="{Binding RoomActions.NotifyLevel.OpenCommand}"`) to the internal bar in `ConversationDetailsView.axaml`, right after the mute button. No change to the omnichannel bar. Showcase: `ShowcaseWorkspaceSession.Management.cs` overrides `SetRoomNotifyLevelAsync` to return `Task.FromResult(OpStatus.Ok)`.
9. **Docs.** `.agents/skills/chat-domain/reference/message-lifecycle.md`: replace the `Defaults (TBD)` bullet with the verified rule (DM and private channel `all`, public channel `mentions`, `Default` stored as `0`, set by `SetRoomNotifyLevel` `0x2090`). Touch nothing else in the skill.
10. **Parity matrix (binding).** One table asserted on both sides, notify = true. Rows are kind x stored level; columns are the scenario. `D` = direct `@you`, `A` = `@all`, `Q` = quote-reply to me, `P` = plain message. Unmuted room, other member sender.

    | Kind | Level | P | D | A | Q |
    | :-- | :-- | :-: | :-: | :-: | :-: |
    | Direct | Default | T | T | T | T |
    | Direct | All | T | T | T | T |
    | Direct | Mentions | T | T | T | T |
    | Direct | None | F | T | F | F |
    | PrivateChannel | Default | T | T | T | T |
    | PrivateChannel | All | T | T | T | T |
    | PrivateChannel | Mentions | F | T | T | T |
    | PrivateChannel | None | F | T | F | F |
    | PublicChannel | Default | F | T | T | T |
    | PublicChannel | All | T | T | T | T |
    | PublicChannel | Mentions | F | T | T | T |
    | PublicChannel | None | F | T | F | F |

    Server side: `NotificationPolicyClientParityTests.EvaluateReason_MatchesParityMatrix` asserts `NotificationPolicy.EvaluateReason(...) is not null` equals the cell for all 48 combinations (the scenario flags map to `isDirectMention`, `isMentionAll`, `isQuoteReply`). Client side: `IncomingNotificationPolicyTests.ShouldNotify_MatchesServerParityMatrix` asserts `IncomingNotificationPolicy.ShouldNotify` equals the same cell. If either side must change, change both and the table in the same PR.

## Tests (names are binding)

Contracts (`tests/contracts/Nx.Contracts.Tests/RoomNotifyLevelContractTests.cs`):
- `SetRoomNotifyLevel_OpCode_Is0x2090`
- `SetRoomNotifyLevel_RoundTrips_RoomIdAndLevel`
- `NotifyLevel_Values_AreDefault0All1Mentions2None3`
- `NotifyLevel_UnderlyingType_IsByte`
- `RoomSummaryWire_NotifyLevel_RoundTripsAtOrder23`
- `RoomSummaryWire_NotifyLevel_DefaultsToDefault`
- the existing golden-manifest tests pass with the regenerated manifests.

Server unit (`tests/server/Nx.Application.Tests/RoomNotifyLevelServiceTests.cs`, in-memory double):
- `SetRoomNotifyLevel_EmptyRoomId_ReturnsInvalid`
- `SetRoomNotifyLevel_UndefinedLevel_ReturnsInvalid` (cast `4` and `255`)
- `SetRoomNotifyLevel_NonMember_ReturnsNotFound`
- `SetRoomNotifyLevel_Member_StoresLevelAndPublishesMetadataUpdatedToCallerOnly`
- `SetRoomNotifyLevel_SameLevelTwice_IsOkBothTimes`
- `SetRoomNotifyLevel_DoesNotChangePinMuteOrHide`

Server integration (PostgreSQL via Testcontainers, `[Trait("Category","Integration")]`, `RoomNotifyLevelIntegrationTests.cs`):
- `SetRoomNotifyLevel_UpdatesOnlyTheCallersRow`
- `SetRoomNotifyLevel_FromOtherOrganization_ReturnsNotFoundAndChangesNothing`
- `SyncRooms_ReturnsEachMembersOwnNotifyLevel`
- `SyncRooms_NewMember_ReportsDefault`
- `ListMutualGroups_CarriesCallersNotifyLevel`
- `SetRoomPreference_AfterLevelChange_KeepsNotifyLevel`
- `AppendMessage_AfterSettingMentions_PlainChannelMessageWritesNoOutboxRowForThatMember`
- `AppendMessage_AfterSettingAllOnPublicChannel_PlainMessageWritesChannelMessageOutboxRow`
- `AppendMessage_AfterSettingNone_DirectMentionStillWritesDirectMentionOutboxRow`
- the unchanged `ChatSendPathIntegrationTests.AppendMessage_OutboxRows_MatchNotificationPolicyOracle` still passes; the schema/tenant guards `SqlTenantIsolationGuardTests` and `SqlPrepareSmokeIntegrationTests` pass with the new constant.

Server parity (`NotificationPolicyClientParityTests.cs`):
- `EvaluateReason_MatchesParityMatrix`

Server wire (`tests/server/Nx.Host.Tests/ChatNotifyLevelWebSocketIntegrationTests.cs`, in-process Nalix, neighbouring fixtures):
- `SetRoomNotifyLevel_OverWebSocket_ReturnsOkAndSyncRoomsCarriesTheLevel`
- `SetRoomNotifyLevel_UnauthenticatedSession_IsRejected`

Client SDK (`tests/client/Nx.Socket.Tests/SocketSessionRoomNotifyLevelTests.cs`):
- `SetRoomNotifyLevel_Populate_RoundTripsRoomIdAndLevel`
- `CopyRoomSummary_CarriesNotifyLevelFromTheWire`

UI (`tests/app/Nx.UI.Tests`):
- `IncomingNotificationPolicyTests`: `ShouldNotify_MatchesServerParityMatrix`, `Resolve_Default_DirectAndPrivateAreAllPublicIsMentions`, `ShouldNotify_PublicChannelDefaultLevel_PlainMessage_IsFalse`, `ShouldNotify_NoneLevel_AtAll_IsFalse`, `ShouldNotify_NoneLevel_DirectMention_IsTrue`, `ShouldNotify_ActiveMute_AllLevelDirectMention_IsFalse`, `ShouldNotify_ExpiredTimedMute_AllLevel_IsTrue`, `ShouldNotify_IndefiniteMute_IsFalse`, `ShouldNotify_OmnichannelRoom_IgnoresNotifyLevel`, `ShouldNotify_UnknownRoom_KeepsLegacyTrue`.
- `WorkspaceNotificationCandidateTests`: `IncomingMessage_PublicChannelDefaultLevel_Plain_DoesNotRaiseCandidate`, `IncomingMessage_PublicChannelDefaultLevel_Mention_RaisesCandidate`, `IncomingMessage_PublicChannelAllLevel_Plain_RaisesCandidate`, `IncomingMessage_NoneLevel_Plain_DoesNotRaiseCandidate`, `IncomingMessage_MentionsLevel_ReplyToMyCachedMessage_RaisesCandidate`, `IncomingMessage_MentionsLevelChannel_StillIncrementsUnreadCount`, `IncomingMessage_OwnMessage_NeverRaisesCandidate`, `IncomingMessage_ExpiredTimedMute_RaisesCandidate`.
- `ConversationSidebarBadgeTests`: `FilterRooms_NoneLevelRoom_ContributesOnlyMentionCountToPriorityBadges`, `FilterRooms_NoneLevelRoom_IsExcludedFromInternalUnreadTotal`, `FilterRooms_MentionsLevelChannel_StillCountsUnreadInInternalUnreadTotal`, `FilterRooms_MutedRoom_TotalsAreUnchanged`, `FilterRooms_OmnichannelRoom_IgnoresNotifyLevel`.
- `WorkspaceModelMapperNotifyLevelTests`: `MapRoomSummary_CarriesNotifyLevel`, `MapMessage_DirectMention_SetsMentionsMeDirectly`, `MapMessage_MentionAllOnly_DoesNotSetMentionsMeDirectly`.
- `RoomNotifyLevelViewModelTests`: `Open_UsesTheActiveRoomsStoredLevelAsSelection`, `Open_NoActiveRoom_StaysClosed`, `Open_OmnichannelRoom_StaysClosed`, `MentionsOption_DirectRoom_IsHidden`, `MentionsOption_Channel_IsVisible`, `Confirm_Ok_AppliesRoomWithNewLevelRefreshesListAndCloses`, `Confirm_ServerRejects_DoesNotApplyAnyChange`, `Confirm_SelectionUnchanged_DoesNotCallTheSession`.
- `RoomNotifyLevelLocalStoreTests`: `ConversationRoomItem_NotifyLevel_RoundTripsThroughLocalStoreJson`, `ConversationRoomItem_LegacyJsonWithoutNotifyLevel_DeserializesAsDefault`.
- the session forwarding case `SetRoomNotifyLevelAsync` in `SocketWorkspaceSessionContractTests` passes; `LocalizationResxTests` pass with the seven new keys.

Architecture (existing tests, must stay green with only the one registration): `WorkspaceViewModelStructureTests`, `SocketWorkspaceSessionStructureTests`, `RealtimeStructureTests`, `ChatPersistenceStructureTests`, `LayerDependencyTests`.

## Constraints

- **Architecture budgets (`avalonia-client`, `review-gates`).** `SocketWorkspaceSession.Management.cs` must measure exactly 189 lines, `SocketWorkspaceSession.cs` 559, `RoomManagementSessionService.cs` 293, `WorkspaceViewModel.Timeline.cs` 360, `WorkspaceViewModel.cs` 1201; no new `SocketWorkspaceSession*.cs` or `WorkspaceViewModel*.cs`; no number in `tests/architecture/**` is raised. The plausible wrong fixes, a `SocketWorkspaceSession.NotifyLevel.cs` partial, a facade property on `WorkspaceViewModel`, or editing the cap, all fail the structure tests. If the four collapses in Task 6.2 cannot make the file exactly 189 lines, open a `blocked` issue instead of changing a cap.
- **Parallel work.** 157 (PR #222), 168, 169 and 170 run at the same time. Conflict files, by prompt:
  - 157, 168, 169, 170 all touch `RoomStateCache.cs` (`AppendOrReplaceMessage`: 168 adds a "genuinely new" predicate, 169 adds a local mention increment, 157 adds the `ModSeq` guard), `contracts/Nx.Contracts.Chat/ChatOpCode.cs`, both golden manifests, `Strings.resx`, `Strings.en.resx` and `LocalizationService.Strings.cs` (everyone appends at the end).
  - 157 and 169 touch `ChatMessageItem.cs`, `WorkspaceModelMapper.cs`, `SocketWorkspaceSession.cs` (this prompt does not edit it) and `TimelineEntryProjector.cs` (this prompt does not edit it).
  - 169 and 170 touch `WorkspaceViewModelStructureTests.cs` (registration lists) and `WorkspaceViewModel.Timeline.cs` (169 may only decrease its lines).
  - 157, 168 and 170 touch `ChatRoomService.cs`, `ChatComposition.cs` (not edited here) and `IChatRoomService.cs` (not edited here).
  - 168 and 170 also touch `SocketSession*.cs` and `PostgresRoomTimelineStore.cs`/`ChatSql*.cs` (this prompt appends one constant and one column, so merge carefully).
  Before the first commit and before the final push run `git fetch origin && git merge origin/master` (never `git rebase`), keep BOTH sides on every conflict (both enum values, both opcode constants, both manifest lines, both resx key blocks, both registered collaborator names, both mention/predicate changes in `AppendOrReplaceMessage`), and re-run the full Verification list. If 168 has landed, evaluate `IsNotificationSuppressed` only for the branch its "genuinely new" predicate already guards (a reaction or edit push must still never raise a candidate). Re-check opcode `0x2090` is still free before the first commit; renumber only on a verified collision.
- **Org isolation and tenancy (`chat-domain`, `identity-and-deployment`, `do-not-do`).** The new SQL filters by `organization_id` AND `room_id` AND `member_id`, runs inside `OrganizationDbSession` (forced RLS) and fails closed with `NotFound`; the org comes from `RequestContext`, never from the packet; a member can only change their own row. The cross-org test is mandatory.
- **Plausible wrong fix: changing the server rule.** `NotificationPolicy` is the oracle and stays untouched; do not "improve" the defaults or add a client-only rule. The client mirrors it, and the parity matrix fails if they drift.
- **Plausible wrong fix: hiding unread.** Suppressing the notification candidate must not suppress the unread increment or the list row: a `Mentions`-level channel still shows its unread badge (chat-domain: "badge only"). Only the aggregate counters of D8 change.
- **Plausible wrong fix: client-trusted level.** The client never decides what the server pushes. Mobile push, outbox rows and `PushPayloadBuilder` are unchanged; the payload still carries ids, reason and badge only, never message text, sender names or file names.
- **Privacy (`chat-domain`, PDP Law 91/2025).** The level is a personal preference, not content: no body, name or file name in logs or exceptions; no new log line carrying member ids beyond the existing structured patterns.
- **Wire (`nalix-core`).** One individual per-verb packet; status-only reply is `MutationResult` through `PacketReplies.ExecuteAuthenticatedMutationAsync`; update both golden manifests in the same PR; `WireProtocol.Version` stays `1` (`git diff origin/master -- contracts/Nx.Contracts.Common` empty). No packet beyond the one whose handler is in this prompt (`feedback_no_speculative_contracts`); use the Nalix built-ins already used by sibling handlers and no custom limiter (`feedback_prefer_nalix_standard`). New names must not arbitrarily contain `Admin`/`Core` and carry no `Nx`/`Nalix`/`Avalonia` prefix (`feedback_project_naming`).
- **C# 14 / Native AOT (`csharp-aot`).** PPN Systems Apache-2.0 two-line header, explicit types (no `var`), `this.` on instance members (match the local file where it uses `_field`), source generators only, no reflection serializers, no EF Core, no `System.Security.Cryptography` in `server/`, hand-written SQL, line length at most 150.
- **Client (`avalonia-client`).** Avalonia code only in `ui/Nx.UI.Components`; logic in the view model and the pure static classes; compiled bindings (`x:DataType`) must build. Resx keys are append-only and Vietnamese is the default language; keep both files in the same key order.
- **Testing (`testing`).** Testcontainers for the store/isolation tests, in-process Nalix for the wire test, NSubstitute for the view model harness like `MuteConversationModalViewModelTests`; follow neighbouring fixtures.
- Stay strictly inside `Declared paths`; any required edit outside them is a blocker issue, not an ad-hoc change. Compile-fix-only edits are allowed where the declared paths say so.

## Definition of done

- [ ] `SetRoomNotifyLevel` (`0x2090`) with `Level = NotifyLevel.Mentions` sent by a member of a public channel returns `MutationResult` with `OpStatus.Ok`; exactly that member's `room_member.notify_level` becomes `2` and no other row of the room changes; `is_pinned`, `muted_until`, `is_hidden` of that row are unchanged (`SetRoomNotifyLevel_UpdatesOnlyTheCallersRow`, `SetRoomNotifyLevel_DoesNotChangePinMuteOrHide`).
- [ ] An empty `RoomId`, `Level = (NotifyLevel)4` and `Level = (NotifyLevel)255` return `OpStatus.Invalid` and write nothing; a non-member of a private room and an unknown room return `OpStatus.NotFound`.
- [ ] Cross-org: the same packet from a session bound to organization B naming organization A's `RoomId` returns `OpStatus.NotFound` and leaves A's `notify_level` unchanged (`SetRoomNotifyLevel_FromOtherOrganization_ReturnsNotFoundAndChangesNothing`).
- [ ] `SyncRooms` returns `RoomSummaryWire.NotifyLevel` equal to the caller's stored value (two members of one room each see their own value; a freshly added member sees `Default`); `ListMutualGroups` carries the caller's value; `SetRoomPreference` afterwards leaves it unchanged (`SyncRooms_ReturnsEachMembersOwnNotifyLevel`, `ListMutualGroups_CarriesCallersNotifyLevel`, `SetRoomPreference_AfterLevelChange_KeepsNotifyLevel`).
- [ ] Server behaviour follows the stored level for the next message: after `Mentions` a plain channel message writes no outbox row for that member; after `All` on a public channel it writes a `ChannelMessage` row; after `None` a direct `@mention` still writes a `DirectMention` row (the three `AppendMessage_After...` tests); `NotificationPolicy.cs` has no diff.
- [ ] Client desktop gate: in a public channel at `Default` a plain incoming message from another member does NOT raise `_onIncomingNotificationCandidate`, a message with `MentionsMe == true` does; at `All` a plain message does; at `None` a plain message and an `@all` do not, a direct mention does; in a `Mentions`-level private channel a quote-reply to a cached message of mine does; an expired timed mute no longer suppresses; an indefinite mute always suppresses (`WorkspaceNotificationCandidateTests`, `IncomingNotificationPolicyTests`).
- [ ] The 48-cell parity matrix passes on the server (`EvaluateReason_MatchesParityMatrix`) and on the client (`ShouldNotify_MatchesServerParityMatrix`).
- [ ] Unread is unchanged by the gate: a plain message in a `Mentions`-level channel still raises `UnreadCount` by 1 and still updates the list preview (`IncomingMessage_MentionsLevelChannel_StillIncrementsUnreadCount`).
- [ ] Badges (D8): a `None`-level room with `UnreadCount = 5`, `MentionCount = 2` adds `0` to `internalUnread` and `2` to `priorityBadges`; the same room at `Mentions` adds `5` to `internalUnread`; a muted `All` room and every omnichannel room add exactly what they add on `origin/master` (`ConversationSidebarBadgeTests`).
- [ ] UI: the internal-room details drawer shows a Notifications quick action that opens `RoomNotifyLevelModalView`; it lists `Default`, `All`, `Mentions`, `None` for a channel and omits `Mentions` for a DM; confirming a changed selection sends exactly one `SetRoomNotifyLevelAsync(roomId, level)` and updates the cached room's `NotifyLevel`; confirming the unchanged selection sends nothing; a non-`Ok` status changes nothing; the omnichannel bar is unchanged (`RoomNotifyLevelViewModelTests`).
- [ ] Local cache: a `ConversationRoomItem` with `NotifyLevel = None` round-trips through `LocalStoreJsonContext`, and a legacy JSON without the property deserializes with `Default` (`RoomNotifyLevelLocalStoreTests`).
- [ ] `git diff origin/master --stat` shows no file under `satellites/`, no migration, no change to `contracts/Nx.Contracts.Identity`, `contracts/Nx.Contracts.Common`, `NotificationPolicy.cs`, `SocketWorkspaceSession.cs`, `RoomManagementSessionService.cs` or `WorkspaceViewModel.cs`; both golden manifests contain `0x2090`, `RoomSummaryWire` order `23` and the `NotifyLevel` enum line, and the golden tests pass.
- [ ] Architecture: `SocketWorkspaceSession.Management.cs` is exactly 189 lines, `WorkspaceViewModel.Timeline.cs` exactly 360, no existing number in `tests/architecture/**` increased, `RoomNotifyLevelViewModel.cs` registered in `s_collaboratorFiles`, and `Nx.Architecture.Tests` passes.
- [ ] The PR description records D1–D10 with the alternatives not built, the byte-enum serialisation outcome (Findings, suspected), whether 169's mention properties were reused (Task 5.3), the opcode re-check, and the follow-ups: client reaction to `RoomListChangeKind.MetadataUpdated` for multi-device live sync (D10), a per-row "notifications reduced" indicator, an admin default per organization, resolving the "large channel" default threshold, and fixing `IsMuted` to account for expiry in the sidebar bell icon.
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
# Line-count gate (counts '\n', must print the pinned numbers):
#   app/Nx.Shell/Services/SocketWorkspaceSession.Management.cs = 189
#   ui/Nx.UI.ViewModels/Workspace/WorkspaceViewModel.Timeline.cs = 360
```

## Out of scope

- Any change to `NotificationPolicy`, the outbox, `PushPayloadBuilder`, FCM/APNs/WNS satellites or mobile push behaviour; per-device or scheduled ("do not disturb") levels; an organization-wide default level or admin packet; a "large channel" threshold for the default.
- Making the client react to `RoomListChangeKind.MetadataUpdated` for live multi-device sync (D10), a notification-level indicator on list rows, and fixing the sidebar bell icon for expired timed mutes.
- Omnichannel notification levels (Zalo/Messenger) and the Blazor portal (`wasm/Nx.Web`).
- Any change to `AuditAction`/`AuditTargetKind`, `WireProtocol.Version`, `Startup.cs`, `Program.cs`, `Directory.Packages.props`, `Nx.sln`, migrations, `SocketWorkspaceSession.cs`, `RoomManagementSessionService.cs`, `WorkspaceViewModel.cs`, new `SocketWorkspaceSession*`/`WorkspaceViewModel*` files, or any number in `tests/architecture/**`.
