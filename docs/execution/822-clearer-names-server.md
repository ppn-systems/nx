# 822 — Clearer names on the server and in the satellites

**Skills:** `csharp-conventions`, `testing`, `wire-and-handlers`, `postgres-and-tenancy`, `omnichannel`, `identity-and-privacy`.
**Depends on:** 816 merged. 823 (portal) may run at the same time in `wasm/`; 821 may run in the client and the socket library.

## Why

The owner decided on 2026-12-31 to correct names (classes, methods, namespaces) after the split of the folders, so that a name says what the thing is and one word means one thing in every layer. This prompt holds 76 of the verified renames. The namespaces are already in order since 812 to 821.

## Findings

- The list below was made at `4e37380a` by reading the code, and each entry was checked by a second reader. "Uses" counts the C#, Razor and AXAML files that name it. The file column gives the place after the split; some folders got another name since (`Staff` became `StaffRecords`), so find a type by its name. The namespace in the old name may be shorter than today's.
- If an old name is gone or a new name is taken by now, leave that entry out and say so. Do not add renames of your own: write further ideas in the pull request.

## Decided

1. **Only names change.** No behaviour, no signature (except where the list says so), no text a person reads, no order of members.
2. **Stay as they are:** everything under `contracts/`, wire and packet names, `[PacketHandler("...")]` strings, permission nodes, audit names, reason codes, log event names and ids, `NOTIFY` channels, SQL objects, environment variables, JSON property names, resx keys, `x:Name` values, element ids, CSS classes, routes, browser storage keys.
3. Rename the symbol, not the text: some old names are part of others that stay (`InboundMessageStore`, `MessageStateStore`, `CustomerClosedCard`). Match whole words, then let the compiler decide.
4. The file takes the name of its type (`git mv`), and so do the test class and the double of a renamed type, also where the list does not name them. A renamed file and its content go in the same commit; git still follows it.
5. One commit for each group below.
6. `ILogger<T>` takes the type name as category: name the categories that change in the pull request.

## The renames

### Contacts, inbox and assignment (server) (10)

Folder: the split puts contacts into `Omnichannel/Inbox` in all four server projects, so the namespace stays Inbox. `WireHandlerParityTests.cs` 152-153 holds `OmnichannelInboxHandlers.Handle...` and `InboxService` as text. Keep the `[PacketHandler]` string, the event ids and the event names of `InboxLogging`. Doubles and tests follow: `InMemoryInboxQueryStore` to `InMemoryInboxStore`, `InboxServiceTests` to `ContactServiceTests`. Correct the comment of `IConversationWorkflowService` (it speaks of a state no method sets).

| Kind | Old | New | Uses | File after the split |
|:--|:--|:--|--:|:--|
| type | `Nx.Abstractions.Omnichannel.IInboxService` | `IContactService` | 5 | `server/Nx.Abstractions/Omnichannel/Inbox/IInboxService.cs` |
| type | `Nx.Application.Omnichannel.Inbox.InboxService` | `ContactService` | 11 | `server/Nx.Application/Omnichannel/Inbox/InboxService.cs` |
| type | `Nx.Handlers.Omnichannel.OmnichannelInboxHandlers` | `OmnichannelContactHandlers` | 3 | `server/Nx.Handlers/Omnichannel/OmnichannelInboxHandlers.cs` |
| type | `Nx.Abstractions.Persistence.Omnichannel.IInboxQueryStore` | `IInboxStore` | 35 | `server/Nx.Abstractions/Persistence/Omnichannel/Inbox/IInboxQueryStore.cs` |
| type | `Nx.Infrastructure.Persistence.Omnichannel.PostgresInboxQueryStore` | `PostgresInboxStore` | 18 | `server/Nx.Infrastructure/Persistence/Omnichannel/Inbox/PostgresInboxQueryStore.cs` |
| type | `Nx.Infrastructure.Persistence.Omnichannel.InboxQuerySql` | `InboxSql` | 5 | `server/Nx.Infrastructure/Persistence/Omnichannel/Inbox/InboxQuerySql.cs` |
| type | `Nx.Application.Omnichannel.Inbox.InboxLogging` | `ContactLogging` | 1 | `server/Nx.Application/Omnichannel/Inbox/InboxLogging.cs` |
| type | `Nx.Abstractions.Omnichannel.IConversationWorkflowService` | `IConversationAssignmentService` | 3 | `server/Nx.Abstractions/Omnichannel/Conversations/IConversationWorkflowService.cs` |
| type | `Nx.Application.Omnichannel.Conversations.ConversationWorkflowService` | `ConversationAssignmentService` | 6 | `server/Nx.Application/Omnichannel/Conversations/ConversationWorkflowService.cs` |
| member | `Nx.Abstractions.Persistence.Omnichannel.IInboxQueryStore.GetRowsAsync` | `ListConversationSummariesAsync` | 20 | `server/Nx.Abstractions/Persistence/Omnichannel/Inbox/IInboxQueryStore.cs` |

### Channel messages, reactions and polls (server, used by the connectors) (19)

`DeadMemberAllowList.cs` 82-83 holds `EnqueueActionResult` by full name. `IInboundMessageStore`, `IOutboundMessageStore` and `IRoomMessageActionService` contain the old words and stay. `InMemoryOmniPollActionStore` follows.

| Kind | Old | New | Uses | File after the split |
|:--|:--|:--|--:|:--|
| type | `Nx.Abstractions.Persistence.Omnichannel.IOmniPollStore` | `IChannelPollStore` | 6 | `server/Nx.Abstractions/Persistence/Omnichannel/IOmniPollStore.cs` |
| type | `Nx.Abstractions.Persistence.Omnichannel.IOmniPollActionStore` | `IChannelPollActionStore` | 19 | `server/Nx.Abstractions/Persistence/Omnichannel/IOmniPollActionStore.cs` |
| type | `Nx.Infrastructure.Persistence.Omnichannel.PostgresOmniPollStore` | `PostgresChannelPollStore` | 3 | `server/Nx.Infrastructure/Persistence/Omnichannel/Polls/PostgresOmniPollStore.cs` |
| type | `Nx.Infrastructure.Persistence.Omnichannel.PostgresOmniPollActionStore` | `PostgresChannelPollActionStore` | 4 | `server/Nx.Infrastructure/Persistence/Omnichannel/Polls/PostgresOmniPollActionStore.cs` |
| type | `Nx.Abstractions.Persistence.Omnichannel.IMessageActionStore` | `IReactionJobStore` | 17 | `server/Nx.Abstractions/Persistence/Omnichannel/Messaging/IMessageActionStore.cs` |
| type | `Nx.Infrastructure.Persistence.Omnichannel.PostgresMessageActionStore` | `PostgresReactionJobStore` | 5 | `server/Nx.Infrastructure/Persistence/Omnichannel/Messaging/PostgresMessageActionStore.cs` |
| type | `Nx.Infrastructure.Persistence.Omnichannel.MessageActionSql` | `ReactionJobSql` | 3 | `server/Nx.Infrastructure/Persistence/Omnichannel/Messaging/MessageActionSql.cs` |
| type | `Nx.Domain.Omnichannel.ActionDispatch` | `ReactionDispatch` | 10 | `server/Nx.Domain/Omnichannel/Messaging/OutboundActionDispatch.cs` |
| type | `Nx.Domain.Omnichannel.EnqueueActionResult` | `EnqueueReactionResult` | 9 | `server/Nx.Domain/Omnichannel/Messaging/OutboundActionDispatch.cs` |
| type | `Nx.Abstractions.Persistence.Omnichannel.IMessageStore` | `IChannelMessageStore` | 27 | `server/Nx.Abstractions/Persistence/Omnichannel/Messaging/IMessageStore.cs` |
| type | `Nx.Infrastructure.Persistence.Omnichannel.PostgresMessageStore` | `PostgresChannelMessageStore` | 3 | `server/Nx.Infrastructure/Persistence/Omnichannel/Messaging/PostgresMessageStore.cs` |
| type | `Nx.Infrastructure.Persistence.Omnichannel.MessageSql` | `ChannelMessageSql` | 4 | `server/Nx.Infrastructure/Persistence/Omnichannel/Messaging/MessageSql.cs` |
| type | `Nx.Abstractions.Persistence.Omnichannel.IMessageStateStore` | `IChannelMessageStateStore` | 25 | `server/Nx.Abstractions/Persistence/Omnichannel/Messaging/IMessageStateStore.cs` |
| type | `Nx.Infrastructure.Persistence.Omnichannel.PostgresMessageStateStore` | `PostgresChannelMessageStateStore` | 4 | `server/Nx.Infrastructure/Persistence/Omnichannel/Messaging/PostgresMessageStateStore.cs` |
| type | `Nx.Infrastructure.Persistence.Omnichannel.MessageStateSql` | `ChannelMessageStateSql` | 2 | `server/Nx.Infrastructure/Persistence/Omnichannel/Messaging/MessageStateSql.cs` |
| type | `Nx.Abstractions.Omnichannel.IMessageActionService` | `IChannelMessageActionService` | 3 | `server/Nx.Abstractions/Omnichannel/Messaging/IMessageActionService.cs` |
| type | `Nx.Application.Omnichannel.Messaging.MessageActionService` | `ChannelMessageActionService` | 4 | `server/Nx.Application/Omnichannel/Messaging/MessageActionService.cs` |
| member | `Nx.Abstractions.Persistence.Omnichannel.IMessageActionStore.GetActionDispatchAsync` | `GetReactionDispatchAsync` | 10 | `server/Nx.Abstractions/Persistence/Omnichannel/Messaging/IMessageActionStore.cs` |
| member | `Nx.Abstractions.Persistence.Omnichannel.IMessageActionStore.CompleteActionJobAsync` | `CompleteReactionJobAsync` | 8 | `server/Nx.Abstractions/Persistence/Omnichannel/Messaging/IMessageActionStore.cs` |

### Storage (server) (5)

`SidecarInspector*` JSON records and sidecar routes stay. `FakeStoredObjectInspector` follows. The packets behind `GetLinksAsync` stay.

| Kind | Old | New | Uses | File after the split |
|:--|:--|:--|--:|:--|
| type | `Nx.Abstractions.Storage.IStoredObjectInspector` | `IStoredObjectClient` | 14 | `server/Nx.Abstractions/Storage/IStoredObjectInspector.cs` |
| type | `Nx.Infrastructure.Storage.SidecarStoredObjectInspector` | `SidecarStoredObjectClient` | 3 | `server/Nx.Infrastructure/Storage/SidecarStoredObjectInspector.cs` |
| type | `Nx.Application.Storage.UnavailableStoredObjectInspector` | `UnavailableStoredObjectClient` | 4 | `server/Nx.Application/Storage/UnavailableStoredObjectInspector.cs` |
| member | `Nx.Abstractions.Storage.IStoredObjectInspector.HeadAsync` | `ProbeAsync` | 12 | `server/Nx.Abstractions/Storage/IStoredObjectInspector.cs` |
| member | `Nx.Abstractions.Storage.IFileLibraryService.GetLinksAsync` | `IssueLinksAsync` | 4 | `server/Nx.Abstractions/Storage/IFileLibraryService.cs` |

### Identity: audit, personal data, staff records, sessions (server) (11)

Packets, audit names and handler methods keep their names; only the server interfaces change. An internal static `AuditLogWriter` already exists: it writes inside an open session and is not the implementation of `IAuditLogWriter`; say so in its comment.

| Kind | Old | New | Uses | File after the split |
|:--|:--|:--|--:|:--|
| type | `Nx.Abstractions.Persistence.Identity.IIdentityAuditWriter` | `IAuditLogWriter` | 18 | `server/Nx.Abstractions/Persistence/Identity/IIdentityAuditWriter.cs` |
| type | `Nx.Infrastructure.Persistence.Identity.PostgresIdentityAuditWriter` | `PostgresAuditLogWriter` | 4 | `server/Nx.Infrastructure/Persistence/Identity/Audit/PostgresIdentityAuditWriter.cs` |
| type | `Nx.Abstractions.Persistence.Identity.IIdentityAuditReader` | `IAuditLogReader` | 5 | `server/Nx.Abstractions/Persistence/Identity/IIdentityAuditReader.cs` |
| type | `Nx.Infrastructure.Persistence.Identity.PostgresIdentityAuditReader` | `PostgresAuditLogReader` | 6 | `server/Nx.Infrastructure/Persistence/Identity/Audit/PostgresIdentityAuditReader.cs` |
| type | `Nx.Domain.Identity.DataSubjectSubjectState` | `DataSubjectState` | 7 | `server/Nx.Domain/Identity/DataSubjects/DataSubjectRequest.cs` |
| member | `Nx.Abstractions.Identity.IDataSubjectService.GetExportDownloadAsync` | `IssueExportDownloadAsync` | 5 | `server/Nx.Abstractions/Identity/IDataSubjectService.cs` |
| member | `Nx.Abstractions.Identity.ILocalDataKeyShareService.GetAsync` | `GetOrCreateAsync` | 9 | `server/Nx.Abstractions/Identity/Sessions/ILocalDataKeyShareService.cs` |
| member | `Nx.Application.Identity.SessionRevoker.EndAsync` | `DisconnectRevokedSessionsAsync` | 3 | `server/Nx.Application/Identity/Sessions/SessionRevoker.cs` |
| member | `Nx.Domain.Identity.StaffFilePolicy.EndsMistake` | `EndsRemovalAsMistake` | 2 | `server/Nx.Domain/Identity/Staff/StaffFiles.cs` |
| member | `Nx.Domain.Identity.MemberRoleGrant.SameLive` | `HoldSameLiveGrants` | 3 | `server/Nx.Domain/Identity/Roles/MemberRoleGrant.cs` |
| member | `Nx.Abstractions.Identity.IStaffValueProtector.OpensCheck` | `CanOpenCheck` | 3 | `server/Nx.Abstractions/Identity/Staff/IStaffValueProtector.cs` |

### Realtime and friendships (server) (5)

`DeclineRoomInvitationAsync` drops the parameter `accept` (the one production caller passes false, the integration test and the double too). That is a signature change: its own commit. The service method `RespondRoomInvitationAsync` does both and stays.

| Kind | Old | New | Uses | File after the split |
|:--|:--|:--|--:|:--|
| type | `Nx.Abstractions.Realtime.IRealtimeGroupManager` | `IConnectionGroupMembership` | 29 | `server/Nx.Abstractions/Realtime/IRealtimeGroupManager.cs` |
| type | `Nx.Abstractions.Chat.IContactRelationshipService` | `IFriendshipService` | 8 | `server/Nx.Abstractions/Chat/Contacts/IContactRelationshipService.cs` |
| type | `Nx.Application.Chat.ContactRelationshipService` | `FriendshipService` | 3 | `server/Nx.Application/Chat/ContactRelationshipService.cs` |
| type | `Nx.Domain.Chat.ContactDomainPolicy` | `FriendshipPolicy` | 6 | `server/Nx.Domain/Chat/Contacts/ContactDomainPolicy.cs` |
| member | `Nx.Abstractions.Persistence.Chat.IRoomInvitationStore.RespondRoomInvitationAsync` | `DeclineRoomInvitationAsync (drops parameter accept)` | 7 | `server/Nx.Abstractions/Persistence/Chat/Rooms/IRoomInvitationStore.cs` |

### Shared access check (server) (2)

The class moves from `Tags/` to `Nx.Application/Omnichannel/`; add that row to `server.tsv`. Private `GateAsync` methods of `RoomAdministrationService` and `EgressProxyService` stay.

| Kind | Old | New | Uses | File after the split |
|:--|:--|:--|--:|:--|
| type | `Nx.Application.Omnichannel.Tags.ConversationAccess` | `OmnichannelAccess` | 14 | `server/Nx.Application/Omnichannel/Tags/ConversationAccess.cs` |
| member | `Nx.Application.Omnichannel.Tags.ConversationAccess.GateAsync (also on CallerAccessGuard, RoutingAccessGuard, private in DealService)` | `RequirePermissionAsync` | 30 | `server/Nx.Application/Omnichannel/Tags/ConversationAccess.cs` |

### Results of a store write (server) (4)

Follows the existing `*WriteStatus` enums. The service results `TagUpsertOutcome` and the like stay.

| Kind | Old | New | Uses | File after the split |
|:--|:--|:--|--:|:--|
| type | `Nx.Domain.Omnichannel.Tags.TagUpsertResult` | `TagWriteResult` | 9 | `server/Nx.Domain/Omnichannel/Tags/TagWriteStatus.cs` |
| type | `Nx.Domain.Omnichannel.QuickReplies.QuickReplyUpsertResult` | `QuickReplyWriteResult` | 10 | `server/Nx.Domain/Omnichannel/QuickReplies/QuickReplyRecords.cs` |
| type | `Nx.Abstractions.Persistence.Omnichannel.DealStageUpsertResult` | `DealStageWriteResult` | 5 | `server/Nx.Abstractions/Persistence/Omnichannel/Deals/IDealStageStore.cs` |
| type | `Nx.Abstractions.Persistence.Omnichannel.DealPipelineUpsertResult` | `DealPipelineWriteResult` | 5 | `server/Nx.Abstractions/Persistence/Omnichannel/Deals/IDealPipelineStore.cs` |

### Connectors and push (types) (8)

`ZaloPollStructureTests` 30 holds the ordered file list with `Commands/ZaloPollCommandHandler.cs`; the order stays right with the new name. The lock key `nx_zalo_uid:` stays. The summary of `ZaloMarkerAccountThrottle` speaks of markers only; correct it.

| Kind | Old | New | Uses | File after the split |
|:--|:--|:--|--:|:--|
| type | `Nx.Connector.Zalo.Runtime.ZaloMarkerAccountThrottle` | `ZaloAccountThrottle` | 23 | `satellites/Nx.Connector.Zalo/Runtime/ZaloMarkerAccountThrottle.cs` |
| type | `Nx.Connector.Zalo.Outbound.ZaloOutboundSender` | `ZaloOutboundDelivery` | 19 | `satellites/Nx.Connector.Zalo/Outbound/ZaloOutboundSender.cs` |
| type | `Nx.Connector.Messenger.Outbound.MessengerOutboundSender` | `MessengerOutboundDelivery` | 13 | `satellites/Nx.Connector.Messenger/Outbound/MessengerOutboundSender.cs` |
| type | `Nx.Connector.Zalo.Inbound.ZaloPollText` | `ZaloText` | 4 | `satellites/Nx.Connector.Zalo/Inbound/ZaloPollText.cs` |
| type | `Nx.Connector.Zalo.Commands.ZaloPollCommandHandler` | `ZaloPollReadCommandHandler` | 7 | `satellites/Nx.Connector.Zalo/Commands/ZaloPollCommandHandler.cs` |
| type | `Nx.Connector.Zalo.Runtime.IZaloLeaseManager` | `IZaloUidLeases` | 11 | `satellites/Nx.Connector.Zalo/Runtime/ZaloLeaseManager.cs` |
| type | `Nx.Connector.Zalo.Runtime.ZaloLeaseManager` | `ZaloUidLeases` | 2 | `satellites/Nx.Connector.Zalo/Runtime/ZaloLeaseManager.cs` |
| type | `Nx.FCM.Providers.Apns.ApnsJwtProvider` | `ApnsTokenSource` | 5 | `satellites/Nx.FCM/Providers/Apns/ApnsJwtProvider.cs` |

### Connectors and push (members) (12)

`DeadMemberAllowList.cs` 42 and 47 hold the two Dispatcher members by full name. The log event `OutboundPumpFailed` already uses the new word.

| Kind | Old | New | Uses | File after the split |
|:--|:--|:--|--:|:--|
| member | `Nx.Connector.Zalo.Runtime.ZaloConnectorSupervisor.Dispatcher` | `OutboundPump` | 3 | `satellites/Nx.Connector.Zalo/Runtime/ZaloConnectorSupervisor.cs` |
| member | `Nx.Connector.Messenger.Runtime.MessengerConnectorSupervisor.Dispatcher` | `OutboundPump` | 2 | `satellites/Nx.Connector.Messenger/Runtime/MessengerConnectorSupervisor.cs` |
| member | `Nx.Satellites.Media.MediaSniffer.TryGetDimensions` | `ReadDimensions` | 2 | `satellites/Nx.Satellites.Media/MediaSniffer.cs` |
| member | `Nx.Satellites.Media.MediaFileName.Forced` | `WithSniffedExtension` | 4 | `satellites/Nx.Satellites.Media/MediaFileName.cs` |
| member | `Nx.Satellites.Runtime.EnvironmentReader.ReadRange` | `ReadLong` | 5 | `satellites/Nx.Satellites.Runtime/EnvironmentReader.cs` |
| member | `Nx.Satellites.Runtime.Outbound.OutboundJobLedger.ProviderAnswered` | `EndRefusalStreak` | 2 | `satellites/Nx.Satellites.Runtime/Outbound/OutboundJobLedger.cs` |
| member | `Nx.Connector.Zalo.Runtime.ZaloRuntimeRegistry.ProxyRefused` | `RefuseProxy` | 3 | `satellites/Nx.Connector.Zalo/Runtime/ZaloRuntimeRegistry.cs` |
| member | `Nx.Connector.Zalo.Runtime.ZaloRestartState.ProxyChangedTo` | `ClearDelayOnProxyChange` | 2 | `satellites/Nx.Connector.Zalo/Runtime/ZaloRestartState.cs` |
| member | `Nx.Connector.Zalo.Commands.ZaloThreadCommandHandler.SeenAsync` | `MarkSeenAsync` | 3 | `satellites/Nx.Connector.Zalo/Commands/ZaloThreadCommandHandler.cs` |
| member | `Nx.Connector.Zalo.Inbound.ZaloPollContent.PollId` | `ReadPollId` | 2 | `satellites/Nx.Connector.Zalo/Inbound/ZaloPollContent.cs` |
| member | `Nx.Connector.Zalo.Inbound.ZaloPollContent.Text` | `ReadText` | 2 | `satellites/Nx.Connector.Zalo/Inbound/ZaloPollContent.cs` |
| member | `Nx.Connector.Zalo.Inbound.ZaloQuote.MessageId` | `ReadMessageId` | 2 | `satellites/Nx.Connector.Zalo/Inbound/ZaloQuote.cs` |

## Glossary (for reading the list; no rename beyond it)

| Word | Meaning | Do not use for it |
|:--|:--|:--|
| Room | an internal chat | conversation |
| Conversation | one customer thread in the inbox | room (exceptions: `ConversationLabel*`, fixed by the wire, and the client's shared list item) |
| Contact | the stored identity of an outside customer: name, phone, merge | friend. Wire names `SyncContacts` and `FriendContactWire` stay |
| Customer | that contact as care and sales see it | |
| Friendship | two members of the organization | contact relationship |
| Member | an account of the organization | user, employee, colleague |
| Staff record, person | the personnel file, with or without an account; one entry of the joined list | member |
| Agent | a member who answers customers. `AgentAvailability` is whether they take work | agent status |
| Assignee | the member in charge of a conversation or customer | person |
| ChannelMessage, ChannelPoll, ChannelFriend... | things on a customer channel. The bare word means internal chat | the prefix Omni |
| Deal, Stage | a deal stands on a stage; a deal is closed, not a customer | step (allowed in visible text) |
| Tag, Label | a tag is the organization's mark, a label is a member's own | each other |
| Phone | a customer's phone number, so that personal data shows in the code | handle |
| Slug | the identifier of a role | code |
| Sign-in | a member enters. QrLogin only for linking a channel account | login |
| StorageObject, StoredObject, Attachment, StaffFile, library file | database row, bytes in the bucket, file on a message, file of a record, file as the portal lists it. Real differences | |
| Follow-up, Task | server and socket say follow-up, app and portal say task (the owner's word in D12). Each side is consistent | |
| WriteStatus, WriteResult | what a store did with a write | UpsertResult |
| Result, Outcome | the server uses mostly Result, the socket library Outcome, for an answer with a status. No mass rename; new code follows its layer | Write, Added, Granted for an answer |
| Require...Async | checks the caller and returns a status | Gate |
| Issue... | hands out a short-lived link and writes an audit row | Get |
| Dialog | a window over the page | Modal |
| Fake..., InMemory..., Recording... | stand-in with behaviour, whole store, records calls | suffix Fake or Double |

## Tasks

1. One group after the other: rename, build the projects concerned with `-c Release`, commit.
2. Then what no compiler sees: search the whole tree outside `docs/execution/` for each old name as a whole word: comments, `DeadMemberAllowList.cs`, `WireHandlerParityTests.cs`, other guards that hold names as strings, `scripts/test-seconds.json` (keep the mark `serial`), `.agents/`, `docs/`. A guard that lists files or names must still find them.
3. Correct a doc comment that repeats the old idea next to a renamed type.

## Declared paths

`server/**`, `satellites/**`. Plus: `tests/**` where a renamed name is used, `scripts/test-seconds.json`, `.agents/**` and `docs/**` (not `docs/execution/` apart from this file) only for a renamed name.

## Constraints

- No test is deleted, skipped or loosened; the number of tests before and after is the same (state it).
- No migration script, no contract file, no golden file, no package changes.

## Definition of done

- [ ] Every entry of the list is done, or left out with a reason
- [ ] No old name is left as a whole word outside `docs/execution/`, except where decided 2 keeps it (list those)
- [ ] The golden wire files and the schema snapshot are unchanged
- [ ] `Nx.Application.Tests`, `Nx.Host.Tests` and all satellite tests pass (integration tests and the Native AOT publish in CI)
- [ ] The architecture tests pass; `python3 .agents/check_instructions.py` reports nothing that the base commit does not (issue 1088)
