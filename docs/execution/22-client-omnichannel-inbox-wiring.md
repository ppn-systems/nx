# 22 — Wire the client omnichannel inbox to the real server

> **Type:** feat
> **Scope:** `app/socket`, `app/shell`, `ui/omnichannel`
> **Depends on:** 12 (merged), 14 (merged)
> **Declared paths:**
> - `app/Nx.Socket/Abstractions/IOmnichannelSocketClient.cs`
> - `app/Nx.Socket/Abstractions/ISocketSession.cs`
> - `app/Nx.Socket/Session/SocketSession.Omnichannel.cs`
> - `app/Nx.Socket/Omnichannel/**`
> - `app/Nx.Shell/Services/SocketWorkspaceSession.cs`
> - `app/Nx.Shell/Services/SocketWorkspaceSession.Omnichannel.cs`
> - `app/Nx.Shell/Services/OmnichannelModelMapper.cs`
> - `ui/Nx.UI.Core/Nx.UI.Core.csproj`
> - `ui/Nx.UI.Core/Abstractions/IOmnichannelWorkspaceSession.cs`
> - `ui/Nx.UI.Core/Models/ConversationRoomItem.cs`
> - `ui/Nx.UI.Core/Services/ShowcaseWorkspaceSession.Omnichannel.cs`
> - `ui/Nx.UI.Core/Services/ShowcaseSeedCatalog.cs`
> - `ui/Nx.UI.ViewModels/Workspace/WorkspaceViewModel.Omnichannel.cs`
> - `ui/Nx.UI.ViewModels/Workspace/WorkspaceViewModel.cs`
> - `ui/Nx.UI.ViewModels/Workspace/RoomStateCache.cs`
> - `ui/Nx.UI.Components/Views/ConversationDetailsView.axaml`
> - `tests/app/Nx.UI.Tests/SocketWorkspaceOmnichannelTests.cs`
> - `tests/app/Nx.UI.Tests/OmnichannelDetailsAndToolbarTests.cs`
> - `tests/app/Nx.UI.Tests/SettingsViewModelTests.cs`
> - `tests/app/Nx.UI.Tests/SocketWorkspaceDeltaSyncTests.cs`
> - `tests/app/Nx.UI.Tests/CacheFirstWorkspaceTests.cs`
> - `docs/execution/22-client-omnichannel-inbox-wiring.md`

## Context

Prompt 12 put the omnichannel inbox on the server: handlers for opcodes `0x4010`–`0x401C` plus the live events `OmniMessageEvent` (`0x4802`) and `OmniConversationChangedEvent` (`0x4803`). The Avalonia client cannot reach any of it yet:
- `app/Nx.Socket` has no omnichannel client methods.
- `SocketWorkspaceSession` returns chat rooms only.
- `SocketWorkspaceSession.Omnichannel.cs` is in-memory stubs.

So a signed-in agent sees an empty "Đa kênh" (omnichannel) section even when Zalo customers are writing in. This prompt wires the existing UI (built and tested against `ShowcaseWorkspaceSession`) to the real server. It covers the conversation list, the message timeline, replies, internal notes, assignment, open/pending/resolved state, read marks and live updates.

Tags, quick replies, contact edits, the filtered inbox query, quoted replies, recall and reactions have no server handlers yet (prompts 16, 17, 19). Their current client stubs stay as they are.

## Findings

**Server surface on master**
- Verified: the only omnichannel handlers are in `server/Nx.Handlers/Omnichannel/OmnichannelHandlers.cs`:
  - `SyncOmniConversations` `0x4010` (`:168-174`)
  - `SyncOmniConversation` `0x4012` (`:207-213`)
  - `SendOmniReply` `0x4014` (`:255-261`)
  - `AddOmniInternalNote` `0x4016` (`:293-299`)
  - `SetOmniConversationAssignees` `0x4018` (`:332-337`)
  - `SetOmniConversationState` `0x401A` (`:351-356`)
  - `MarkOmniConversationRead` `0x401C` (`:370-375`)
  - Zalo QR login and channel-account admin, `0x4000`–`0x4008`. These are out of scope here.
  - Opcodes `0x4020`–`0x4066` have no handler.
- Verified: `SyncOmniConversation` returns messages with `seq > AfterSeq` in ascending order, at most `ClampPage(limit)` of them. `Limited = true` means more exist. `HeadSeq` is the conversation's `LastSeq` (`server/Nx.Application/Omnichannel/OmnichannelService.cs:165-204`).
- Verified: `OmniMessageEvent` and `OmniConversationChangedEvent` are multicast to group `omni:{org}`, which every holder of `omnichannel.conversation.read` joins (`server/Nx.Handlers/Realtime/RealtimePublisher.cs:69-74, 336-373, 538`).
- Verified: the conversation event zeroes `LastReadSeq` and `UnreadCount` (`server/Nx.Handlers/Internal/OmnichannelWireMapper.cs:184-190`). The client must keep its own read state and never overwrite it from this event.
- Verified: `OmniConversationWire` fields are listed in `contracts/Nx.Contracts.Omnichannel/OmniConversationWire.cs`: ConversationId, ChannelAccountId, Channel, ContactId, ContactDisplayName, ContactAvatarObjectId, State, LastSeq, LastReadSeq, UnreadCount, LastMessageAtUnixMs, LastMessagePreview, AssigneeMemberIds, LastInboundAtUnixMs, TagIds, HasPhone, WaitingSinceUnixMs, LastOutboundAtUnixMs.
- Verified: `OmniMessageWire` fields are listed in `contracts/Nx.Contracts.Omnichannel/OmniMessageWire.cs`. `Direction` is Inbound=1, Outbound=2, InternalNote=3.

**Client transport**
- Verified: the `app/Nx.Socket` request pattern uses `RequestPooledAsync<TReq, TReply, TResult>(populate, map)` and `SendMutationAsync<TRequest>(populate)` (`app/Nx.Socket/Session/SocketSession.cs:208-245`).
- Verified: the event pattern is `Subscribe<TPacket>` (`:175-181`). The typed wrapper copies the pooled packet inside the callback (`app/Nx.Socket/Session/SocketSession.Chat.cs:256-281`).
- Verified: `ISocketSession` composes role interfaces (`app/Nx.Socket/Abstractions/ISocketSession.cs:10-18`). There is no omnichannel role. `Nx.Socket.csproj:17` already references `Nx.Contracts.Omnichannel`.

**Client session and UI**
- Verified: `SocketWorkspaceSession.LoadRoomsAsync` maps chat rooms only and then calls `_store.ReplaceRoomsAsync(rooms)` (`app/Nx.Shell/Services/SocketWorkspaceSession.cs:79-103`).
- Verified: `ReplaceRoomsAsync` deletes every cached room missing from the list, together with its messages, members, drafts and sync state (`ui/Nx.UI.Core/LocalStore/SqliteLocalWorkspaceStore.cs:238-270`). If omnichannel rooms are cached but missing from the list passed in, they are wiped.
- Verified: `SendMessageAsync` throws `NotSupportedException` for `isInternalNote` (`SocketWorkspaceSession.cs:206-209`). `MarkReadAsync` always calls the chat `MarkRoomReadAsync` (`:271-272`).
- Verified: the UI room model is `ConversationRoomItem`, a `sealed record`. Omnichannel rooms use:
  - `Section = WorkspaceSection.Omnichannel`, `Kind = ConversationKind.ExternalCustomer`, and `ExternalChannel` = `ZaloPersonal` or `FacebookMessenger`;
  - `AssigneeMemberIds` and `AssigneeName`.

  There is no state field (`ui/Nx.UI.Core/Models/ConversationRoomItem.cs:13-90`). The shape of a showcase room is at `ui/Nx.UI.Core/Services/ShowcaseSeedCatalog.cs:449-584`.
- Verified: customer messages in the showcase have `SenderId` = the customer id and `IsMine = false`. Notes have `IsInternalNote = true`.
- Verified: the VM handles live messages through `MessageReceived` → `AppendOrReplaceMessage` (`ui/Nx.UI.ViewModels/Workspace/WorkspaceViewModel.Timeline.cs:336-384`). It has no event for a room that is new or changed. `RoomStateCache` exposes `FindRoom`, `InsertRoom` and `UpdateRoom` (`ui/Nx.UI.ViewModels/Workspace/RoomStateCache.cs:82-95`).
- Verified: assignment UI already calls `SetOmnichannelAssigneesAsync` (`ui/Nx.UI.ViewModels/Workspace/WorkspaceViewModel.Omnichannel.cs:137-155, 400-433`). The status strings `OmnichannelStatusHeader`, `OmnichannelStatusOpen`, `OmnichannelStatusPending` and `OmnichannelStatusResolved` exist in `Strings.resx` but are not used by any VM.
- Verified: `ui/Nx.UI.Core/Nx.UI.Core.csproj:14-17` references the Chat, Common, Identity and Storage contracts, but not Omnichannel. `AGENTS.md` requires contract enums to be used directly, with no duplicate wrapper enums.
- Verified: the other `IWorkspaceSession` implementations are `ShowcaseWorkspaceSession` and the test double `SecondScopeSession` (`tests/app/Nx.UI.Tests/SettingsViewModelTests.cs:464`).
- Verified: tests use NSubstitute `ISocketSession`. `SocketWorkspaceDeltaSyncTests.CreateSocket` stubs the `Subscribe*` calls (`tests/app/Nx.UI.Tests/SocketWorkspaceDeltaSyncTests.cs:238-247`).

**Suspected**
- `SyncOmniConversations` may already hide conversations a member may not see (`ListConversationsForMemberAsync`). The client must not filter by assignee itself; check `server/Nx.Infrastructure/Persistence/PostgresOmnichannelStore.Inbox.cs:17`.
- A member without `omnichannel.conversation.read` gets `OpStatus.Forbidden` from `0x4010`. Treat it as "no omnichannel rooms", not as a failure.

## Tasks

1. **Socket role** (`app/Nx.Socket`).
   - Create `Abstractions/IOmnichannelSocketClient.cs` and add it to `ISocketSession`'s base list.
   - Methods (all `CancellationToken ct = default`):
     - `Task<SyncOmniConversationsOutcome> SyncOmniConversationsAsync(int limit, …)`
     - `Task<SyncOmniConversationOutcome> SyncOmniConversationAsync(Guid conversationId, long afterSeq, int limit, …)`
     - `Task<SendOmniMessageOutcome> SendOmniReplyAsync(Guid conversationId, Guid clientMessageId, string body, …)`
     - `Task<SendOmniMessageOutcome> AddOmniInternalNoteAsync(Guid conversationId, Guid clientMessageId, string body, …)`
     - `Task<OpStatus> SetOmniConversationAssigneesAsync(Guid conversationId, IReadOnlyList<Guid> assigneeMemberIds, …)`
     - `Task<OpStatus> SetOmniConversationStateAsync(Guid conversationId, OmniConversationState state, …)`
     - `Task<OpStatus> MarkOmniConversationReadAsync(Guid conversationId, long upToSeq, …)`
     - `IDisposable SubscribeOmniMessages(Action<OmniMessageSnapshot> callback)`
     - `IDisposable SubscribeOmniConversationChanges(Action<OmniConversationSnapshot> callback)`
   - Implement them in `Session/SocketSession.Omnichannel.cs`, copying the pattern of `SocketSession.Chat.cs`.
   - Add immutable snapshot records to `app/Nx.Socket/Omnichannel/`: `OmniConversationSnapshot`, `OmniMessageSnapshot`, `SyncOmniConversationsOutcome`, `SyncOmniConversationOutcome`, `SendOmniMessageOutcome`.
     - Each record holds every wire field.
     - Each outcome has `Status` and `IsOk`.
     - Copy every field out of the pooled packet before the lease is released.
     - Use the contract enums (`ChannelKind`, `OmniConversationState`, `OmniMessageDirection`, `OmniDeliveryState`) as they are.
2. **UI model.**
   - Add a ProjectReference to `contracts/Nx.Contracts.Omnichannel` in `ui/Nx.UI.Core/Nx.UI.Core.csproj`.
   - Add to `ConversationRoomItem`:
     - `public OmniConversationState OmniState { get; init; }` (default `0`, i.e. not omnichannel)
     - `public Guid OmniContactId { get; init; }`
   - In `ShowcaseSeedCatalog`, give the seeded omnichannel rooms `OmniState = OmniConversationState.Open`. Leave the other seed data unchanged.
3. **Session port** (`ui/Nx.UI.Core/Abstractions/IOmnichannelWorkspaceSession.cs`). Add:
   - `event Action<ConversationRoomItem>? OmnichannelConversationChanged;`
   - `Task<OpStatus> SetOmnichannelStateAsync(Guid roomId, OmniConversationState state, CancellationToken ct = default);`

   Implement both in `ShowcaseWorkspaceSession.Omnichannel.cs`: update `_rooms`, raise the event and return `Ok`. Also implement both in the `SecondScopeSession` test double (event never raised; method returns `Ok`).
4. **Mapping.** Create `app/Nx.Shell/Services/OmnichannelModelMapper.cs` (`internal static class`).
   - `MapConversation(OmniConversationSnapshot s, IReadOnlyDictionary<Guid, string> memberNames, LocalizationService loc)` returns a `ConversationRoomItem`:
     - `RoomId = s.ConversationId`, `Section = WorkspaceSection.Omnichannel`, `Kind = ConversationKind.ExternalCustomer`.
     - `ExternalChannel` = `ZaloPersonal` for `ChannelKind.ZaloPersonal`, `FacebookMessenger` for `ChannelKind.FacebookPage`.
     - `Title = ContactDisplayName`. If it is blank, use the existing `FallbackMemberNameFormat` with the first 6 hex characters of `ContactId`.
     - `OmniState = s.State`, `OmniContactId = s.ContactId`, `AvatarObjectId = s.ContactAvatarObjectId`.
     - `LastSeq`, `LastReadSeq` and `UnreadCount` come from the wire. `LastMessagePreview` comes from the wire.
     - `LastActivityAtUtc` comes from `LastMessageAtUnixMs`.
     - `AssigneeMemberIds` comes from the wire. `AssigneeName` is the names joined with `", "`. An id missing from `memberNames` is skipped; when all are missing, use `string.Empty`.
   - `MapMessage(OmniMessageSnapshot m, ConversationRoomItem room, Guid selfMemberId, string selfDisplayName, IReadOnlyDictionary<Guid, string> memberNames)` returns a `ChatMessageItem`:
     - `RoomId = m.ConversationId`, `RoomSeq = m.Seq`, `MessageId`, `ClientMessageId`, `Body`, `IsRecalled`, `CreatedAtUtc`.
     - Inbound: `SenderId = room.OmniContactId`, `SenderName = room.Title`, `IsMine = false`.
     - Outbound or InternalNote: `SenderId = m.SenderMemberId` and `IsMine = m.SenderMemberId == selfMemberId`. `SenderName` is `selfDisplayName` when it is mine, otherwise the directory name.
     - `IsInternalNote = Direction == OmniMessageDirection.InternalNote`.
     - `DeliveryState`: `Failed` maps to `MessageDeliveryState.Failed`; every other value maps to `MessageDeliveryState.Sent`.
     - Map the attachment metadata the same way `WorkspaceModelMapper` maps chat attachments.
5. **Session wiring** (`SocketWorkspaceSession.cs` and `.Omnichannel.cs`).
   - In the constructor, subscribe to both omnichannel streams and dispose them in `DisposeAsync`.
   - Keep `ConcurrentDictionary<Guid, ConversationRoomItem> _omniRooms` as the routing table.
   - Resolve member names from `LoadOrganizationDirectoryAsync`, caching the dictionary once per session and refreshing it when an unknown assignee id appears.
   - `LoadRoomsAsync`:
     - Call `SyncOmniConversationsAsync(limit: 200)` after the chat sync.
     - On `Ok`: map the conversations, refill `_omniRooms`, and pass **chat + omnichannel** rooms together to `_store.ReplaceRoomsAsync`.
     - On `Forbidden`: no omnichannel rooms (clear `_omniRooms`).
     - On any other failure or exception: keep the cached rooms whose `Section == WorkspaceSection.Omnichannel` in both the returned list and the list passed to `ReplaceRoomsAsync`.
     - A chat-sync failure keeps the current cached fallback.
   - `LoadMessagesAsync(roomId)` for a room in `_omniRooms`:
     - `afterSeq` = highest `RoomSeq` among cached messages. With an empty cache, use `Math.Max(0, room.LastSeq - CachedMessageLimit)`.
     - Call `SyncOmniConversationAsync` repeatedly while `Limited` is true, at most 5 pages. Each call's `afterSeq` is the last seq returned.
     - Upsert the results into the store with `StoredMessage(item, 0, 0)` and return the cached list.
     - On failure, return the cached messages.
   - `SendMessageAsync` for an omnichannel room:
     - `isInternalNote` routes to `AddOmniInternalNoteAsync`; otherwise to `SendOmniReplyAsync`.
     - Ignore `quoteReply` and `mentionIds` (no server support yet).
     - Build the returned `ChatMessageItem` the same way as the chat path, with `IsInternalNote` set.
     - For non-omnichannel rooms, `isInternalNote` still throws `NotSupportedException`.
   - `MarkReadAsync` for an omnichannel room: call `MarkOmniConversationReadAsync`. On `Ok`, update `_omniRooms` and the store with `LastReadSeq = upTo`, `UnreadCount = 0`.
   - `SetOmnichannelAssigneesAsync`:
     - Call the server first and return its status.
     - Only on `Ok`, update `_omniRooms` and the store, and return the resolved ids and summary. This keeps the current name-resolution logic.
   - `SetOmnichannelStateAsync`: same flow as assignees, for `OmniState`.
   - `OmniMessageEvent` push: map the message, upsert it into the store, and raise `MessageReceived`. If the room is unknown, ignore the message; the conversation event that follows adds the room.
   - `OmniConversationChangedEvent` push:
     - Map the conversation. If it is already in `_omniRooms`, keep the local `LastReadSeq`, set `UnreadCount = (int)Math.Max(0, LastSeq - LastReadSeq)`, and keep `IsPinned` and `IsMuted`.
     - If it is new, set `LastReadSeq = 0` and `UnreadCount = (int)LastSeq`.
     - Store it in `_omniRooms`, call `_store.UpsertRoomAsync` (best-effort), and raise `OmnichannelConversationChanged`.
   - Leave the quick-reply, label and customer-info stubs unchanged.
6. **ViewModel** (`WorkspaceViewModel.cs` and `.Omnichannel.cs`, plus a `RoomStateCache.UpsertRoom(ConversationRoomItem)` helper if needed).
   - Subscribe to `OmnichannelConversationChanged` and unsubscribe on dispose.
   - Marshal to `_dispatcher.Post`. If the room is in `_cache`, `UpdateRoom`; otherwise `InsertRoom(0, room)`. Then `RefreshConversationList()`.
   - If it is the active room, refresh the details panel's assignee and state values.
   - Add the commands `SetOmnichannelStateOpenCommand`, `SetOmnichannelStatePendingCommand` and `SetOmnichannelStateResolvedCommand`. Each one:
     - is enabled only when the active room has `Section == WorkspaceSection.Omnichannel`;
     - calls `SetOmnichannelStateAsync`;
     - on `Ok`, updates the room in `_cache` (the details view shows it).
   - Expose `ActiveOmnichannelStateText` for the current state, using the existing `OmnichannelStatusOpen`, `OmnichannelStatusPending` and `OmnichannelStatusResolved` strings.
7. **View.** In `ConversationDetailsView.axaml`, inside the existing omnichannel section, add a status row:
   - the header text is `OmnichannelStatusHeader`, and it shows `ActiveOmnichannelStateText`;
   - three compact buttons are bound to the three commands, labelled with the existing status strings.

   Follow the existing styles and add no new resx keys.
8. **Tests.**
   - Create `tests/app/Nx.UI.Tests/SocketWorkspaceOmnichannelTests.cs` using an NSubstitute `ISocketSession`, `InMemoryLocalWorkspaceStore`, and the same `CreateSocket`/`CreateSession` pattern as `SocketWorkspaceDeltaSyncTests`, with these tests:
     - `LoadRooms_ChatAndOmnichannelOk_ReturnsBothSectionsAndCachesBoth`
     - `LoadRooms_OmnichannelForbidden_ReturnsChatRoomsOnly`
     - `LoadRooms_OmnichannelFails_KeepsCachedOmnichannelRooms`: with an omnichannel room cached, chat `Ok` and omnichannel `Timeout`, the room is still returned and still in the store.
     - `LoadMessages_OmnichannelRoom_PagesUntilNotLimited`: the first reply has `Limited = true`; the second call's `afterSeq` equals the last seq of page 1.
     - `MapMessage_InboundOutboundNote_SetsSenderAndNoteFlags`
     - `SendMessage_OmnichannelNote_CallsAddOmniInternalNote`
     - `SendMessage_OmnichannelReply_CallsSendOmniReply`
     - `SendMessage_ChatRoomNote_StillThrowsNotSupported`
     - `MarkRead_OmnichannelRoom_CallsMarkOmniConversationRead`
     - `SetAssignees_ServerForbidden_ReturnsForbiddenAndLeavesRoomUnchanged`
     - `ConversationChangedPush_ExistingRoom_KeepsLocalReadState`: a local `LastReadSeq` of 5 survives a push with `LastSeq = 8` and zeros, giving `UnreadCount = 3`.
     - `ConversationChangedPush_NewRoom_RaisesOmnichannelConversationChanged`
     - `MessagePush_KnownRoom_RaisesMessageReceived`
   - In `OmnichannelDetailsAndToolbarTests.cs` (showcase session), add:
     - `SetOmnichannelStateResolvedCommand_UpdatesActiveRoomState`
     - `OmnichannelConversationChanged_NewRoom_AppearsInOmnichannelSection`
   - Update the existing `CreateSocket` helpers in `SocketWorkspaceDeltaSyncTests.cs` and `CacheFirstWorkspaceTests.cs` only as much as the new subscriptions and the extra `SyncOmniConversationsAsync` call require, e.g. returning a `Forbidden` outcome by default.

## Constraints

- Load `avalonia-client`, `omnichannel`, `csharp-aot`, `testing` and `do-not-do`. This is client-only work, so no server, contract, migration or wire-manifest changes.
- C# conventions:
  - 2-line PPN Systems Apache-2.0 header; explicit types (no `var`); `this.` on instance members.
  - No `Nx`-prefixed type names.
  - Trimming/AOT safe: no reflection.
  - VM state changes are marshalled through `_dispatcher.Post`.
- Use contract enums (`OmniConversationState`, `ChannelKind`, …) directly. Do not add a UI copy of `OmniConversationState`.
- **Plausible wrong fix 1:** calling `ReplaceRoomsAsync` twice, once with chat rooms and once with omnichannel rooms. Each call deletes the other section's cached rooms and their messages. Replace once, with the merged list.
- **Plausible wrong fix 2:** taking `LastReadSeq` or `UnreadCount` from `OmniConversationChangedEvent`. The server zeroes them for group pushes, so every push would mark the conversation fully unread or reset it.
- **Plausible wrong fix 3:** filtering the list by "assigned to me" on the client. Visibility is the server's job (prompt 15 adds visibility modes).
- Never log message bodies or contact names. Push payload and privacy rules are unchanged.
- Stay strictly inside `Declared paths`. Any required edit outside them is a blocker issue, not an ad-hoc change.

## Definition of done

- [ ] With chat sync `Ok` (2 rooms) and `SyncOmniConversationsAsync` `Ok` (1 Zalo conversation), `LoadRoomsAsync` returns 3 rooms. The omnichannel one has `Section = Omnichannel`, `Kind = ExternalCustomer`, `ExternalChannel = ZaloPersonal` and `OmniState = Open`, and `InMemoryLocalWorkspaceStore.LoadRoomsAsync` then returns all 3.
- [ ] A `Forbidden` omnichannel sync returns only the chat rooms. A `Timeout` omnichannel sync keeps the previously cached omnichannel room in both the result and the store.
- [ ] `SendMessageAsync(omniRoomId, …, isInternalNote: true, …)` calls `AddOmniInternalNoteAsync` once and `SendMessageAsync` on the chat socket zero times. The returned item has `IsInternalNote = true`.
- [ ] An `OmniConversationChangedEvent` push with `LastSeq = 8, LastReadSeq = 0, UnreadCount = 0`, for a room cached with `LastReadSeq = 5`, results in `LastReadSeq = 5, UnreadCount = 3`.
- [ ] `SetOmnichannelStateResolvedCommand` on an active showcase omnichannel room sets that room's `OmniState` to `Resolved`, and `ActiveOmnichannelStateText` equals the `OmnichannelStatusResolved` string.
- [ ] Every test named in Task 8 passes, and all existing `Nx.UI.Tests` still pass.
- [ ] All `Verification` commands exit `0` with `0 Warning(s), 0 Error(s)`.

## Verification

```pwsh
# Run sequentially — never run dotnet build/test in parallel, and target .csproj directly:
dotnet build app/Nx.Socket/Nx.Socket.csproj -c Release
dotnet build app/Nx.Shell/Nx.Shell.csproj -c Release
dotnet build app/Nx.Desktop/Nx.Desktop.csproj -c Release
dotnet test tests/app/Nx.UI.Tests/Nx.UI.Tests.csproj -c Release --verbosity minimal
dotnet test tests/app/Nx.Socket.Tests/Nx.Socket.Tests.csproj -c Release --verbosity minimal
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
```

## Out of scope

- Zalo QR login, channel-account list, disconnect and reconnect UI (`0x4000`–`0x4008`): a later admin-UI prompt.
- Tags, quick replies, contact edit, filtered inbox query, bulk read, quoted reply, recall, reactions and typing. These have no server handler until prompts 16, 17 and 19; their client stubs stay as they are.
- Routing/availability UI (prompt 15 server side; client later).
- Any change under `server/`, `contracts/`, `satellites/`, or the local store schema.
