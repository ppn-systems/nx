# 38 — Split `PostgresChatStore` and the chat persistence ports along aggregate seams, and inject `ChatRoomService` collaborators

> **Type:** refactor
> **Scope:** `server/chat` persistence (`Nx.Abstractions/Persistence/Chat`, `Nx.Infrastructure/Persistence/Chat`), `server/Nx.Application/Chat` constructors, `server/Nx.Host` chat composition, architecture tests
> **Depends on:** none. **Sequencing:** parallel-safe with prompts that touch only omnichannel, identity, storage, push, `client/`, `ui/`, `app/` or `wasm/`. The only shared files are `server/Nx.Host/Program.cs` (three chat-related edits, Task 7), `server/Nx.Application/Storage/StorageService.cs` (one added `using` line) and, if another prompt edits it, `tests/server/Nx.Server.TestDoubles/InMemoryChatStore.cs`. Before the final push the executor runs `git fetch origin master && git merge origin/master`, resolves those files by keeping both sides, and re-runs `Verification`. `server/Nx.Abstractions/Persistence/INotificationOutboxStore.cs` is deliberately NOT moved (Finding 12) so a push/notification prompt may move it.
> **Branch:** `refactor/38-split-chat-persistence-store`
> **Declared paths:**
> - `server/Nx.Abstractions/Persistence/Chat/**` (new folder; receives the moved and split chat ports)
> - `server/Nx.Abstractions/Persistence/IChatStore.cs` (deleted)
> - `server/Nx.Abstractions/Persistence/IRoomStore.cs`, `IRoomTimelineStore.cs`, `IRoomManagementStore.cs`, `IContactRelationshipStore.cs`, `IConversationLabelStore.cs`, `ChatStoreAppendRequest.cs`, `ChatStoreAppendResult.cs`, `ChatStoreAppendStatus.cs` (all leave this folder)
> - `server/Nx.Infrastructure/Persistence/Chat/**` (new folder)
> - `server/Nx.Infrastructure/Persistence/PostgresChatStore.cs`, `PostgresChatStore.Management.cs`, `PostgresChatStore.Contacts.cs`, `ChatSql.cs`, `ChatSql.Contacts.cs`, `ChatDataReaderMapper.cs` (all leave this folder)
> - `server/Nx.Application/Chat/ChatRoomService.cs`, `CallerRoomAccessGuard.cs`, `ContactRelationshipService.cs`, `ConversationLabelService.cs`, `RoomBoardService.cs`, `RoomLifecycleService.cs`, `RoomMessagingService.cs`, `RoomModerationService.cs`, `RoomPreferenceService.cs`, `RoomSyncService.cs`
> - `server/Nx.Application/Storage/StorageService.cs` (one added `using Nx.Abstractions.Persistence.Chat;` line, nothing else)
> - `server/Nx.Host/Composition/ChatStores.cs`, `server/Nx.Host/Composition/ChatComposition.cs` (new)
> - `server/Nx.Host/Program.cs` (the chat store construction, the `StorageService` room-store argument and the `chatFactory:` argument only)
> - `tests/server/Nx.Server.TestDoubles/InMemoryChatStore.cs`, `InMemoryChatStore.Management.cs`, `InMemoryChatStore.Contacts.cs` (base list and `using` directives only)
> - `tests/server/Nx.Application.Tests/ChatRoomServiceComposer.cs` (new)
> - `tests/server/Nx.Application.Tests/ChatRoomServiceTests.cs`, `ContactRelationshipServiceTests.cs`, `ConversationLabelServiceTests.cs`, `StorageAndManagementTests.cs`, `PostgresChatStoreIntegrationTests.cs` (`using` and construction lines only)
> - `tests/server/Nx.Host.Tests/ChatWebSocketIntegrationTests.cs`, `PostgresChatWebSocketIntegrationTests.cs` (`using` and construction lines only)
> - `tests/architecture/Nx.Architecture.Tests/ChatPersistenceStructureTests.cs` (new)
> - `docs/execution/38-split-chat-persistence-store.md`

## Context

The owner approved a DDD/SOLID refactor of the server in waves. The six server projects already form a correct, test-enforced layer DAG (`ServerProjects_RespectCleanArchitectureDag`), but inside the layers the chat persistence is one god class: `PostgresChatStore` is 2,382 lines in three partial files and implements six ports through the composite `IChatStore`. Two of those ports (`IRoomManagementStore`, `IContactRelationshipStore`) are fat, 14 members each, and each mixes three or four unrelated concerns. `ChatRoomService` is a facade that creates its eight collaborators itself, so they cannot be replaced or composed by the host. This prompt is wave 1 for chat only: split the class and the fat ports along the seams the application services already use, move them into `Persistence/Chat` folders, and move composition to `Nx.Host`. It is behaviour-preserving: no wire contract, SQL text, migration, transaction boundary or `organization_id` predicate changes (`AGENTS.md` tenancy rule; `chat-domain` non-negotiables).

## Findings

All facts below were read from `origin/master` at commit `48b079b` (`git show origin/master:<path>`). Nothing was compiled or run.

1. Verified: `PostgresChatStore` is `public sealed partial class PostgresChatStore : IChatStore` in three files: `server/Nx.Infrastructure/Persistence/PostgresChatStore.cs` (1,394 lines, declaration at line 22), `PostgresChatStore.Management.cs` (474) and `PostgresChatStore.Contacts.cs` (514). Total 2,382 lines, 47 public port members.
2. Verified: `IChatStore` (`server/Nx.Abstractions/Persistence/IChatStore.cs:10-16`) has no members of its own; it only combines `IRoomStore` (9 members), `IRoomTimelineStore` (5), `INotificationOutboxStore` (1), `IConversationLabelStore` (4), `IRoomManagementStore` (14) and `IContactRelationshipStore` (14).
3. Verified: `server/Nx.Abstractions/Persistence` is flat with 25 files and `server/Nx.Infrastructure/Persistence` is flat with 34 files. Every `.cs` file under `server/Nx.Abstractions` (92 files) and `server/Nx.Infrastructure` (40 files) currently has a namespace equal to its folder path (checked with a script; zero mismatches).
4. Verified: the only type that names `IChatStore` outside its own file is `ChatRoomService` (`server/Nx.Application/Chat/ChatRoomService.cs:38`), the in-memory double (`tests/server/Nx.Server.TestDoubles/InMemoryChatStore.cs:17`) and one XML `cref` (`server/Nx.Abstractions/Persistence/ChatStoreAppendStatus.cs:7`). The eight sibling services already take the narrower ports.
5. Verified: `ChatRoomService` (371 lines) creates eight services in its constructor (`ChatRoomService.cs:51-80`) and passes the same `chatStore` and `realtime` objects to each. Every other member is a one-line delegation. The logger it receives is only passed on to `RoomLifecycleService` and `RoomMessagingService`, which take a non-generic `ILogger`.
6. Verified: which service uses which `IRoomManagementStore` member (line numbers in `server/Nx.Application/Chat/`): `RoomModerationService.cs:75,120,182,244,291,342` use `ListRoomMemberSummariesAsync`, `RemoveRoomMemberAsync`, `SetRoomMemberRoleAsync`, `UpdateRoomProfileAsync`, `UpdateRoomManagementAsync`, `DeleteRoomAsync`; `RoomPreferenceService.cs:69,108,148,190,223` use `SetRoomPreferenceAsync`, `ClearRoomHistoryAsync`, `SetMessagePinnedAsync`, `SearchRoomMessagesAsync`, `ListMutualGroupsAsync`; `RoomBoardService.cs:60,114,143` use the three board members; `RoomLifecycleService.cs:432` and `ContactRelationshipService.cs:491` use only `ClearRoomHistoryAsync` through an optional store.
7. Verified: which service uses which `IContactRelationshipStore` member: `RoomMessagingService.cs:126` uses only `CanSendDirectMessageAsync`; `ContactRelationshipService.cs:72-85,145,232,278,322,418,465,542` uses the stranger-privacy, friendship and room-invitation members. `AreFriendsAsync` has no caller in `server/Nx.Application`.
8. Verified: every SQL statement of the class is a `const string` in `ChatSql` (`server/Nx.Infrastructure/Persistence/ChatSql.cs`, 511 lines, 55 constants; `ChatSql.Contacts.cs`, 172 lines, 17 constants). The three `PostgresChatStore*.cs` files and `ChatDataReaderMapper.cs` (210 lines) contain no SQL keyword. No file outside `PostgresChatStore*.cs` names `ChatSql` or `ChatDataReaderMapper`.
9. Verified: `SqlTenantIsolationGuardTests.AllSqlConstants_ContainOrganizationIdOrAreExplicitlyAllowlisted` finds SQL holders by reflection on type names ending in `Sql` (`tests/server/Nx.Application.Tests/SqlTenantIsolationGuardTests.cs:31-34`), not by path or namespace, so moving `ChatSql` to another namespace keeps it covered as long as the type name stays `ChatSql`.
10. Verified: the connection/transaction helper already exists and is shared with identity, omnichannel, push and storage stores: `internal sealed class OrganizationDbSession` (`server/Nx.Infrastructure/Persistence/OrganizationDbSession.cs`, 98 lines). Every `PostgresChatStore` member opens one session with `OrganizationDbSession.OpenAsync(_dataSource, organizationId, ct)`.
11. Verified: private helpers and where they are called. In `PostgresChatStore.cs`: `LockRoomForMembershipChangeAsync` (line 923; called at 279, 330, 388), `InsertRoomMemberCoreAsync` (945; 163, 177, 258, 286, 341), `GetRoomMemberCoreAsync` (964; 78, 481), `ListRoomMembersCoreAsync` (988; 93, 559 and `Management.cs:177`), `FindMessageByIdempotencyCoreAsync` (1011; 431, 682), `AttachMentionsAsync` (1050; 831, 877, 1040 and `Management.cs:347`), `ReadMemberLabelsAsync` (1331; 1126, 1213). In `Contacts.cs`: `ListFriendRequestsCoreAsync` (449; 140, 147), `AreFriendsCoreAsync` (499; 91, 165). Cross-member call: `RemoveRoomMemberAsync` is `=> this.LeaveRoomAsync(...)` (`Management.cs:58-63`). `_timeProvider` is read only at `PostgresChatStore.cs:1322`; the constants `UniqueViolationSqlState` and `MessageIdemConstraintName` only at lines 673-674.
12. Verified: `INotificationOutboxStore` (22 lines) has one member, `ListNotificationOutboxAsync`, implemented at `PostgresChatStore.cs:885`. No production code calls it; tests do (`ChatRoomServiceTests.cs:272`, `PostgresChatStoreIntegrationTests.cs:181,200`).
13. Verified: host composition is in `server/Nx.Host/Program.cs`: `PostgresChatStore chatStore = new(dataSource);` (line 74), `chatStore` passed as the `IRoomStore` argument of `StorageService` (line 92), and `chatFactory: realtime => new ChatRoomService(chatStore, store, realtime, TimeProvider.System, loggerFactory.CreateLogger<ChatRoomService>(), storageObjectStore)` (lines 134-140). `server/Nx.Host/Startup.cs:41` only receives `Func<IRealtimePublisher, IChatRoomService>? chatFactory` and needs no change. `Nx.Host` and `Nx.Infrastructure` both grant `InternalsVisibleTo` to `Nx.Host.Tests`; `Nx.Infrastructure` also to `Nx.Application.Tests`.
14. Verified: test construction sites. `new ChatRoomService(` / `ChatRoomService x = new(`: `tests/server/Nx.Application.Tests/ChatRoomServiceTests.cs:45`, `ContactRelationshipServiceTests.cs:45,164`, `StorageAndManagementTests.cs:146,270,285`, `tests/server/Nx.Host.Tests/ChatWebSocketIntegrationTests.cs:120`, `PostgresChatWebSocketIntegrationTests.cs:134`. `PostgresChatStore x = new(`: `PostgresChatStoreIntegrationTests.cs:99` (uses `OpenOrCreateDirectRoomAsync`, `AppendMessageAsync`, `GetRoomAsync`, `SyncRoomDeltaAsync`, `ListNotificationOutboxAsync`) and `PostgresChatWebSocketIntegrationTests.cs:81`. `ConversationLabelServiceTests.cs:71` constructs `ConversationLabelService` directly. `Nx.Application.Tests` does not reference `Nx.Host`.
15. Verified: `InMemoryChatStore` is one partial class in three files (781 + 383 + 373 lines) with one lock and shared dictionaries (`InMemoryChatStore.cs:19-24`).
16. Verified: baseline counts of `[Fact]`/`[Theory]` attributes: `tests/server/Nx.Application.Tests` 251, `tests/server/Nx.Host.Tests` 75, `tests/architecture/Nx.Architecture.Tests` 18. `LayerDependencyTests.cs` is 757 lines and its helper `IsUserDeclaredType` is private (line 739).
17. Suspected: no file under `docs/`, `.agents/` or CI config reads these paths at build time. `git grep -lE "PostgresChatStore|IChatStore" origin/master -- .agents '*.yml' '*.props' '*.slnx'` returned nothing; only older `docs/execution/*.md` prompts mention them, and those are history. Confirm with the same grep before pushing.

## Tasks

Do the tasks in order. Build after Task 3 and again after Task 8.

1. **Move the unchanged chat ports and DTOs.** `git mv` these from `server/Nx.Abstractions/Persistence/` to `server/Nx.Abstractions/Persistence/Chat/` and change only the namespace line to `namespace Nx.Abstractions.Persistence.Chat;`: `IRoomStore.cs`, `IRoomTimelineStore.cs`, `IConversationLabelStore.cs`, `ChatStoreAppendRequest.cs`, `ChatStoreAppendResult.cs`, `ChatStoreAppendStatus.cs`. In `ChatStoreAppendStatus.cs` also change the `cref` on line 7 from `IChatStore` to `IRoomTimelineStore`. `git rm server/Nx.Abstractions/Persistence/IChatStore.cs`. Do not move `INotificationOutboxStore.cs`.

2. **Segregate the two fat ports.** Member signatures, parameter names, default values and XML docs move verbatim; only the declaring interface changes. One interface per file, all in `server/Nx.Abstractions/Persistence/Chat/`, namespace `Nx.Abstractions.Persistence.Chat`, each with an English `<summary>`.
   - `git mv IRoomManagementStore.cs Chat/IRoomModerationStore.cs`; rename the interface to `IRoomModerationStore` and keep `ListRoomMemberSummariesAsync`, `RemoveRoomMemberAsync`, `SetRoomMemberRoleAsync`, `UpdateRoomProfileAsync`, `UpdateRoomManagementAsync`, `DeleteRoomAsync`.
   - New `IRoomPreferenceStore.cs`: `SetRoomPreferenceAsync`, `ClearRoomHistoryAsync`, `ListMutualGroupsAsync`.
   - New `IMessagePinStore.cs`: `SetMessagePinnedAsync`.
   - New `IMessageSearchStore.cs`: `SearchRoomMessagesAsync`.
   - New `IRoomBoardStore.cs`: `ListRoomBoardItemsAsync`, `UpsertRoomBoardItemAsync`, `DeleteRoomBoardItemAsync`.
   - `git mv IContactRelationshipStore.cs Chat/IFriendshipStore.cs`; rename the interface to `IFriendshipStore` and keep `AreFriendsAsync`, `ListFriendsAsync`, `ListIncomingFriendRequestsAsync`, `ListOutgoingFriendRequestsAsync`, `CreateOrAutoAcceptFriendRequestAsync`, `RespondFriendRequestAsync`, `CancelFriendRequestAsync`, `RemoveFriendAsync`.
   - New `IDirectMessagePolicyStore.cs`: `GetAllowStrangerMessagesAsync`, `SetAllowStrangerMessagesAsync`, `CanSendDirectMessageAsync`.
   - New `IRoomInvitationStore.cs`: `ListPendingRoomInvitationsAsync`, `CreateRoomInvitationAsync`, `RespondRoomInvitationAsync`.
   - `IRoomStore` (9 members) and `IRoomTimelineStore` (5 members, including `MarkRoomReadAsync` and `SyncRoomsAsync`, the read-state members) stay as they are. Do not create a new composite interface.

3. **Split `PostgresChatStore`.** Create `server/Nx.Infrastructure/Persistence/Chat/`, namespace `Nx.Infrastructure.Persistence.Chat`.
   - `git mv` `ChatSql.cs`, `ChatSql.Contacts.cs` and `ChatDataReaderMapper.cs` into it and change only the namespace line in each. Type names stay `ChatSql` and `ChatDataReaderMapper`.
   - To keep history, `git mv PostgresChatStore.cs Chat/PostgresRoomTimelineStore.cs`, `git mv PostgresChatStore.Management.cs Chat/PostgresRoomModerationStore.cs`, `git mv PostgresChatStore.Contacts.cs Chat/PostgresFriendshipStore.cs`, then cut the other members out into the new files below.
   - Every destination class is `public sealed class`, not partial, implements exactly the one port in the table, has a `<summary>`, a `private readonly NpgsqlDataSource _dataSource;` field and a constructor `(NpgsqlDataSource dataSource)` with `ArgumentNullException.ThrowIfNull(dataSource);`. Only `PostgresConversationLabelStore` also keeps `TimeProvider? timeProvider = null` and the `_timeProvider` field, exactly as today's constructor (`PostgresChatStore.cs:31-36`).
   - Method bodies move unchanged: same `OrganizationDbSession.OpenAsync` call, same commands in the same order, same `CommitAsync` position, same parameters. Calls to shared helpers become `ChatSessionQueries.<Name>(...)`.

   | Current member (file : first line) | Destination class : port |
   | :--- | :--- |
   | `GetRoomAsync` (`PostgresChatStore.cs:39`), `GetRoomMemberAsync` (67), `ListRoomMembersAsync` (83), `ListMemberRoomIdsAsync` (98), `OpenOrCreateDirectRoomAsync` (127), `CreateChannelAsync` (215), `JoinPublicChannelAsync` (267), `AddRoomMembersAsync` (316), `LeaveRoomAsync` (377) | `PostgresRoomStore : IRoomStore` |
   | `AppendMessageAsync` (415), `MarkRoomReadAsync` (703), `SyncRoomsAsync` (737), `SyncRoomDeltaAsync` (766), `GetRoomHistoryBeforeAsync` (839); private `FindMessageByIdempotencyCoreAsync` (1011); constants `UniqueViolationSqlState`, `MessageIdemConstraintName` (24-25) | `PostgresRoomTimelineStore : IRoomTimelineStore` |
   | `ListNotificationOutboxAsync` (885) | `PostgresNotificationOutboxStore : INotificationOutboxStore` |
   | `ListMemberLabelsAsync` (1116), `UpsertMemberLabelAsync` (1131), `DeleteMemberLabelAsync` (1240), `SetRoomMemberLabelsAsync` (1267); private `ReadMemberLabelsAsync` (1331) | `PostgresConversationLabelStore : IConversationLabelStore` |
   | `ListRoomMemberSummariesAsync` (`PostgresChatStore.Management.cs:19`), `RemoveRoomMemberAsync` (58), `SetRoomMemberRoleAsync` (66), `UpdateRoomProfileAsync` (91), `UpdateRoomManagementAsync` (127), `DeleteRoomAsync` (166) | `PostgresRoomModerationStore : IRoomModerationStore` |
   | `SetRoomPreferenceAsync` (203), `ClearRoomHistoryAsync` (234), `ListMutualGroupsAsync` (352) | `PostgresRoomPreferenceStore : IRoomPreferenceStore` |
   | `SetMessagePinnedAsync` (259) | `PostgresMessagePinStore : IMessagePinStore` |
   | `SearchRoomMessagesAsync` (311) | `PostgresMessageSearchStore : IMessageSearchStore` |
   | `ListRoomBoardItemsAsync` (383), `UpsertRoomBoardItemAsync` (412), `DeleteRoomBoardItemAsync` (453) | `PostgresRoomBoardStore : IRoomBoardStore` |
   | `GetAllowStrangerMessagesAsync` (`PostgresChatStore.Contacts.cs:17`), `SetAllowStrangerMessagesAsync` (37), `CanSendDirectMessageAsync` (58) | `PostgresDirectMessagePolicyStore : IDirectMessagePolicyStore` |
   | `AreFriendsAsync` (80), `ListFriendsAsync` (96), `ListIncomingFriendRequestsAsync` (136), `ListOutgoingFriendRequestsAsync` (143), `CreateOrAutoAcceptFriendRequestAsync` (150), `RespondFriendRequestAsync` (236), `CancelFriendRequestAsync` (279), `RemoveFriendAsync` (309); private `ListFriendRequestsCoreAsync` (449), `AreFriendsCoreAsync` (499) | `PostgresFriendshipStore : IFriendshipStore` |
   | `ListPendingRoomInvitationsAsync` (332), `CreateRoomInvitationAsync` (377), `RespondRoomInvitationAsync` (408) | `PostgresRoomInvitationStore : IRoomInvitationStore` |
   | private static `LockRoomForMembershipChangeAsync` (`PostgresChatStore.cs:923`), `InsertRoomMemberCoreAsync` (945), `GetRoomMemberCoreAsync` (964), `ListRoomMembersCoreAsync` (988), `AttachMentionsAsync` (1050) | `internal static class ChatSessionQueries` (`ChatSessionQueries.cs`), methods become `internal static`, bodies unchanged |
   | body of `LeaveRoomAsync` (377-413) | `ChatSessionQueries.RemoveRoomMemberAsync(NpgsqlDataSource dataSource, OrganizationId organizationId, RoomId roomId, MemberId memberId, CancellationToken ct)`: the body moves here unchanged (it still opens and commits its own `OrganizationDbSession`). `PostgresRoomStore.LeaveRoomAsync` and `PostgresRoomModerationStore.RemoveRoomMemberAsync` each become a one-line call to it. |

   `ChatSessionQueries` is the only shared chat helper. Do not add a base class, and do not move, rename or edit `OrganizationDbSession`, `DataReaderExtensions` or any non-chat file in `server/Nx.Infrastructure/Persistence/`.

4. **Update `using` directives in the application layer.** Add `using Nx.Abstractions.Persistence.Chat;` (sorted) to every declared `server/Nx.Application/Chat/*.cs` file that names a moved type and to `server/Nx.Application/Storage/StorageService.cs`. Keep `using Nx.Abstractions.Persistence;` where `IMemberDirectoryReader` or another non-chat port is still used; remove it where it becomes unused.

5. **Narrow the sibling service constructors to the segregated ports.** Only the listed parameter and its field change; argument order, the other parameters and the method bodies stay.
   - `RoomModerationService`: `IRoomManagementStore managementStore` → `IRoomModerationStore moderationStore`.
   - `RoomBoardService`: `IRoomManagementStore managementStore` → `IRoomBoardStore boardStore`.
   - `RoomPreferenceService`: constructor becomes `(IRoomStore roomStore, IRoomPreferenceStore preferenceStore, IMessagePinStore pinStore, IMessageSearchStore searchStore, IMemberDirectoryReader memberDirectory, IChatRealtimeNotifier chatNotifier, TimeProvider time)`; route the five calls of Finding 6 to the matching store.
   - `RoomLifecycleService`: last parameter `IRoomManagementStore? roomManagementStore = null` → `IRoomPreferenceStore? roomPreferenceStore = null`.
   - `RoomMessagingService`: last parameter `IContactRelationshipStore? contactStore = null` → `IDirectMessagePolicyStore? directMessagePolicyStore = null`.
   - `ContactRelationshipService`: constructor becomes `(IFriendshipStore friendshipStore, IDirectMessagePolicyStore directMessagePolicyStore, IRoomInvitationStore invitationStore, IRoomStore roomStore, IMemberDirectoryReader memberDirectory, IRealtimeGroupManager realtimeGroups, IChatRealtimeNotifier chatNotifier, TimeProvider time, IRoomPreferenceStore? roomPreferenceStore = null)`; route each call of Finding 7 to the store that now declares the member.
   - `RoomSyncService`, `ConversationLabelService`, `CallerRoomAccessGuard`: `using` only.

6. **Inject `ChatRoomService` collaborators.** Replace the constructor (`ChatRoomService.cs:37-81`) with
   `public ChatRoomService(IConnectionRoomBinder roomBinder, IRoomLifecycleService lifecycle, IRoomMessagingService messaging, IRoomSyncService sync, IConversationLabelService labels, IRoomModerationService moderation, IRoomPreferenceService preferences, IRoomBoardService board, IContactRelationshipService contacts)`.
   Null-check all nine, store them in fields typed as those interfaces, and make `BindConnectionRoomsAsync` delegate to `roomBinder`. All other members keep their one-line delegation. The class must contain no `new ...Service(` expression and no reference to any persistence port, `TimeProvider` or `ILogger`. Update the class `<summary>` to say the collaborators are injected.

7. **Compose in the host.** Namespace `Nx.Host.Composition`, both types `internal`.
   - `server/Nx.Host/Composition/ChatStores.cs`: `internal sealed record ChatStores` with `required ... { get; init; }` properties `IRoomStore Rooms`, `IRoomTimelineStore Timeline`, `IConversationLabelStore Labels`, `IRoomModerationStore Moderation`, `IRoomPreferenceStore Preferences`, `IMessagePinStore Pins`, `IMessageSearchStore Search`, `IRoomBoardStore Board`, `IDirectMessagePolicyStore DirectMessagePolicy`, `IFriendshipStore Friendships`, `IRoomInvitationStore Invitations`.
   - `server/Nx.Host/Composition/ChatComposition.cs`: `internal static class ChatComposition` with
     - `internal static ChatStores CreateStores(NpgsqlDataSource dataSource)`: one `new Postgres...Store(dataSource)` per property.
     - `internal static ChatRoomService CreateChatRoomService(ChatStores stores, IMemberDirectoryReader memberDirectory, IRealtimePublisher realtime, TimeProvider time, ILogger<ChatRoomService> logger, IStorageObjectStore? storageStore = null)` that reproduces today's wiring (`ChatRoomService.cs:51-80`) exactly:
       `RoomLifecycleService lifecycle = new(stores.Rooms, memberDirectory, realtime, realtime, time, logger, stores.Preferences);`
       `RoomMessagingService messaging = new(stores.Rooms, stores.Timeline, memberDirectory, realtime, time, logger, storageStore, stores.DirectMessagePolicy);`
       `RoomSyncService sync = new(stores.Rooms, stores.Timeline, memberDirectory, realtime, time);`
       `ConversationLabelService labels = new(stores.Labels, memberDirectory, realtime, time);`
       `RoomModerationService moderation = new(stores.Rooms, stores.Moderation, memberDirectory, realtime, realtime, time, storageStore);`
       `RoomPreferenceService preferences = new(stores.Rooms, stores.Preferences, stores.Pins, stores.Search, memberDirectory, realtime, time);`
       `RoomBoardService board = new(stores.Rooms, stores.Board, memberDirectory, time);`
       `ContactRelationshipService contacts = new(stores.Friendships, stores.DirectMessagePolicy, stores.Invitations, stores.Rooms, memberDirectory, realtime, realtime, time, stores.Preferences);`
       `return new ChatRoomService(lifecycle, lifecycle, messaging, sync, labels, moderation, preferences, board, contacts);`
   - `server/Nx.Host/Program.cs`: add `using Nx.Host.Composition;`; line 74 becomes `ChatStores chatStores = ChatComposition.CreateStores(dataSource);`; the `chatStore,` argument of `StorageService` (line 92) becomes `chatStores.Rooms,`; the `chatFactory:` argument (lines 134-140) becomes `chatFactory: realtime => ChatComposition.CreateChatRoomService(chatStores, store, realtime, TimeProvider.System, loggerFactory.CreateLogger<ChatRoomService>(), storageObjectStore),`. Touch no other line. Do not edit `Startup.cs`.

8. **Adapt tests and test doubles (no assertion changes).**
   - `InMemoryChatStore.cs:17`: replace `: IChatStore` with the twelve ports `IRoomStore, IRoomTimelineStore, INotificationOutboxStore, IConversationLabelStore, IRoomModerationStore, IRoomPreferenceStore, IMessagePinStore, IMessageSearchStore, IRoomBoardStore, IDirectMessagePolicyStore, IFriendshipStore, IRoomInvitationStore`; add `using Nx.Abstractions.Persistence.Chat;` where needed in the three partial files. Do not split this class: its members share one lock and one set of dictionaries (Finding 15).
   - New `tests/server/Nx.Application.Tests/ChatRoomServiceComposer.cs`: `internal static class ChatRoomServiceComposer` with `internal static ChatRoomService Create(InMemoryChatStore chatStore, IMemberDirectoryReader memberDirectory, IRealtimePublisher realtime, TimeProvider time, IStorageObjectStore? storageStore = null)`. It uses the same nine statements as Task 7 with `chatStore` in place of every `stores.X` and `NullLogger<ChatRoomService>.Instance` as the logger. Replace the six `ChatRoomService` constructions in `ChatRoomServiceTests.cs`, `ContactRelationshipServiceTests.cs` and `StorageAndManagementTests.cs` (Finding 14) with a call to it, passing the same store, directory, realtime, time and storage arguments as today.
   - `PostgresChatStoreIntegrationTests.cs:99`: replace the single store with `PostgresRoomStore`, `PostgresRoomTimelineStore` and `PostgresNotificationOutboxStore` built from `_runtimeDataSource!`, and route each call to the store that declares the member. Test and class names stay.
   - `ChatWebSocketIntegrationTests.cs:120`: `chatFactory: realtime => ChatComposition.CreateChatRoomService(new ChatStores { Rooms = _chatStore, Timeline = _chatStore, ... all eleven ... }, _identityStore, realtime, _time, NullLogger<ChatRoomService>.Instance),`.
   - `PostgresChatWebSocketIntegrationTests.cs:81,134`: `ChatStores chatStores = ChatComposition.CreateStores(_runtimeDataSource);` and `ChatComposition.CreateChatRoomService(chatStores, identityStore, realtime, TimeProvider.System, NullLogger<ChatRoomService>.Instance)`.
   - `ConversationLabelServiceTests.cs`: `using` only if the compiler needs it.

9. **Architecture tests.** New file `tests/architecture/Nx.Architecture.Tests/ChatPersistenceStructureTests.cs`, `public sealed class ChatPersistenceStructureTests`, same style as `LayerDependencyTests` (reflection over `RepositoryLayout.Assemblies`, source scan from `RepositoryLayout.Root`, `Assert.True(violations.Count == 0, message)`). Do not edit `LayerDependencyTests.cs`. A type counts when `!type.IsNested && !type.Name.StartsWith('<')`.
   - `ChatPersistenceStores_ImplementExactlyOnePersistencePort`: in assembly `Nx.Infrastructure`, take every non-static class in namespace `Nx.Infrastructure.Persistence.Chat` whose name starts with `Postgres`. Each must implement exactly one interface whose namespace starts with `Nx.Abstractions.Persistence`. Assert the number of classes checked is at least 12. Also assert that no type named `PostgresChatStore` exists in `Nx.Infrastructure` and no type named `IChatStore` exists in `Nx.Abstractions`.
   - `ChatPersistencePorts_StaySegregated`: in assembly `Nx.Abstractions`, take every interface in namespace `Nx.Abstractions.Persistence.Chat`. Each must declare at most 9 methods (`type.GetMethods().Length`) and extend no other interface (`type.GetInterfaces().Length == 0`). Assert at least 11 interfaces were checked.
   - `ServerAbstractionsAndInfrastructure_NamespacesMatchFolders`: for every `*.cs` under `server/Nx.Abstractions` and `server/Nx.Infrastructure` (skip `/bin/` and `/obj/`), the first line starting with `namespace ` must equal `namespace <folder path relative to server/ with '/' replaced by '.'>;`. Assert at least 100 files were scanned and that at least one scanned file lies under each of `server/Nx.Abstractions/Persistence/Chat/` and `server/Nx.Infrastructure/Persistence/Chat/`.

## Constraints

- Behaviour-preserving move (`chat-domain`, `review-gates`): SQL text is byte-identical (the only diff in `ChatSql.cs`, `ChatSql.Contacts.cs` and `ChatDataReaderMapper.cs` is the namespace line); every `organization_id` predicate, every `OrganizationDbSession.OpenAsync`/`CommitAsync` pair and the order of commands inside each transaction are unchanged; `room_seq` allocation stays in the same transaction as the write. No new SQL string may appear outside `ChatSql`.
- No public wire or contract change, no migration, no new package, no `.csproj`, `.slnx`, `Nx.sln`, `Directory.*.props` or `.editorconfig` edit. Nothing under `contracts/`, `server/Nx.Domain`, `server/Nx.Handlers`, `satellites/`, `client/`, `ui/`, `app/`, `wasm/` changes.
- Port member signatures do not change: same name, return type, parameter names, order and defaults. Only the declaring interface and constructor parameter types change.
- Identity, omnichannel, storage and push persistence are other prompts running in parallel: do not move, rename or reformat any non-chat file in `server/Nx.Abstractions/Persistence` or `server/Nx.Infrastructure/Persistence`, including `INotificationOutboxStore.cs` and `OrganizationDbSession.cs`.
- C# 14 / Native AOT discipline (`csharp-aot`, `do-not-do`): 2-line PPN Systems Apache-2.0 header on every new file, explicit types (no `var`), `this.` on instance methods and properties but not on fields, `sealed` classes, one public type per file, namespace equals folder, explicit sorted `using`s, English XML docs on public members, no reflection in production code, no `System.Security.Cryptography` in `server/`, no type name prefixed with `Nx`, no `Common`/`Helpers`/`Utils` folder. AOT/trimming-safe with warnings as errors; never add `<NoWarn>` or `#pragma warning disable`.
- Logging: this prompt adds no log statement. If one becomes necessary it must be a `[LoggerMessage]` method in the project's `Internal/Logging.cs`. The logger passed to `RoomLifecycleService` and `RoomMessagingService` stays an `ILogger<ChatRoomService>` so the log category does not change.
- `git mv` every file that moves whole (Tasks 1 and 3) so history follows; check `git diff --stat` for accidental whole-file rewrites (LF, UTF-8 without BOM).
- Tests: existing test methods keep their names and assertions; only `using` directives and construction lines change. No test is deleted, skipped or merged.
- Plausible wrong fixes: (a) keeping `IChatStore`, or adding a new composite interface or a facade class that implements all ports, so that `ChatRoomService` or the tests compile unchanged — that keeps the god object; (b) introducing a `PostgresChatStoreBase` class for the shared helpers instead of the static `ChatSessionQueries`; (c) making `PostgresRoomModerationStore` hold a `PostgresRoomStore` to reuse `LeaveRoomAsync`; (d) leaving a `ChatRoomService.Create(...)` factory or a second constructor in `Nx.Application` that still creates the services; (e) splitting or renaming `ChatSql`, or reformatting SQL while moving it; (f) passing one transaction across two stores, which would change transaction boundaries; (g) loosening the new architecture tests (for example allowing two ports per class) to make them pass.
- Stay strictly inside `Declared paths`; any required edit outside them is a blocker issue, not an ad-hoc change.

## Definition of done

- [ ] `server/Nx.Infrastructure/Persistence/` contains no file named `PostgresChatStore*.cs`, `ChatSql*.cs` or `ChatDataReaderMapper.cs`; `server/Nx.Infrastructure/Persistence/Chat/` contains exactly these 16 files: the 12 `Postgres*Store.cs` classes of the Task 3 table, `ChatSessionQueries.cs`, `ChatSql.cs`, `ChatSql.Contacts.cs`, `ChatDataReaderMapper.cs`; none of the 12 store files is longer than 800 lines.
- [ ] `server/Nx.Abstractions/Persistence/Chat/` contains exactly 14 files: 11 port interfaces (`IRoomStore`, `IRoomTimelineStore`, `IConversationLabelStore`, `IRoomModerationStore`, `IRoomPreferenceStore`, `IMessagePinStore`, `IMessageSearchStore`, `IRoomBoardStore`, `IDirectMessagePolicyStore`, `IFriendshipStore`, `IRoomInvitationStore`) and the three `ChatStoreAppend*.cs` files. Their members add up to the same 46 members the six old chat ports had minus `INotificationOutboxStore` (9 + 5 + 4 + 6 + 3 + 1 + 1 + 3 + 3 + 8 + 3 = 46).
- [ ] `git grep -nE "\b(IChatStore|PostgresChatStore|IRoomManagementStore|IContactRelationshipStore)\b" -- server tests` returns nothing.
- [ ] `git diff -M --numstat origin/master...HEAD` reports `ChatSql.cs`, `ChatSql.Contacts.cs` and `ChatDataReaderMapper.cs` as renames with exactly `1	1` changed lines each (the namespace line).
- [ ] `git grep -nE "new (Room|Conversation|Contact)[A-Za-z]*Service\(|ILogger|TimeProvider|Nx\.Abstractions\.Persistence" -- server/Nx.Application/Chat/ChatRoomService.cs` returns nothing.
- [ ] `git diff origin/master...HEAD -- server/Nx.Host/Startup.cs server/Nx.Infrastructure/Migrations contracts server/Nx.Domain server/Nx.Handlers satellites` is empty, and the `Program.cs` diff touches only the `using` line and the three places named in Task 7.
- [ ] Tests `ChatPersistenceStructureTests.ChatPersistenceStores_ImplementExactlyOnePersistencePort`, `ChatPersistencePorts_StaySegregated` and `ServerAbstractionsAndInfrastructure_NamespacesMatchFolders` pass, and the first one fails if a second port is temporarily added to any `Postgres*Store` class (check locally, then revert).
- [ ] `SqlTenantIsolationGuardTests.AllSqlConstants_ContainOrganizationIdOrAreExplicitlyAllowlisted` passes without any change to its allowlist.
- [ ] `[Fact]`/`[Theory]` attribute counts are not lower than the baseline: `tests/server/Nx.Application.Tests` ≥ 251, `tests/server/Nx.Host.Tests` ≥ 75, `tests/architecture/Nx.Architecture.Tests` = 21 (18 + 3). `git diff origin/master...HEAD -- tests/server` shows no changed `Assert.` line.
- [ ] All `Verification` build, publish and test commands exit `0` with `0 Warning(s), 0 Error(s)`. If Docker (Testcontainers) or the Native AOT toolchain is not available in the executor environment, the PR body names the exact commands that were not run instead of claiming them.

## Verification

```pwsh
# Run sequentially — never run dotnet build/test in parallel, and target .csproj directly:
dotnet build server/Nx.Abstractions/Nx.Abstractions.csproj -c Release
dotnet build server/Nx.Infrastructure/Nx.Infrastructure.csproj -c Release
dotnet build server/Nx.Application/Nx.Application.csproj -c Release
dotnet build server/Nx.Host/Nx.Host.csproj -c Release
dotnet publish server/Nx.Host/Nx.Host.csproj -c Release -r linux-x64
dotnet test tests/server/Nx.Application.Tests/Nx.Application.Tests.csproj -c Release --verbosity minimal
dotnet test tests/server/Nx.Host.Tests/Nx.Host.Tests.csproj -c Release --verbosity minimal
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
git grep -nE "\b(IChatStore|PostgresChatStore|IRoomManagementStore|IContactRelationshipStore)\b" -- server tests
git diff -M --numstat origin/master...HEAD -- server/Nx.Infrastructure/Persistence
git diff --stat origin/master...HEAD -- server/Nx.Host/Startup.cs server/Nx.Infrastructure/Migrations contracts server/Nx.Domain server/Nx.Handlers satellites
```

## Out of scope

- Identity, omnichannel, storage and push persistence (`PostgresIdentityStore`, `PostgresOmni*`, `PostgresPushDeliveryStore`, `PostgresStorageObjectStore`, their ports and SQL holders), and moving `INotificationOutboxStore`, `IMemberDirectoryReader`, `OrganizationDbSession` or `DataReaderExtensions`.
- Splitting `ChatSql` into per-aggregate SQL holders, changing or reformatting any SQL, adding indexes or migrations.
- Splitting `InMemoryChatStore`, `IChatRoomService` / `IRoomManagementService`, `ChatHandlers`, or changing how `Startup.BuildHost` receives its factories.
- Splitting `IRoomTimelineStore` further (for example a separate read-state port for `MarkRoomReadAsync`), domain-model changes in `server/Nx.Domain/Chat`, or introducing a DI container.
- Any wire contract, opcode, packet, `WireProtocol.Version` or client change.
