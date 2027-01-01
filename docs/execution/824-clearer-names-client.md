# 824 — Clearer names in the client, the socket library and the tests

**Skills:** `csharp-conventions`, `testing`, `avalonia-client`, `wire-and-handlers`.
**Depends on:** 821, 822 and 823 merged. 825 waits for this one.

## Why

The owner decided on 2026-12-31 to correct names (classes, methods, namespaces) after the split of the folders, so that a name says what the thing is and one word means one thing in every layer. This prompt holds 102 of the verified renames. The namespaces are already in order since 812 to 821.

## Findings

- The list below was made at `4e37380a` by reading the code, and each entry was checked by a second reader. "Uses" counts the C#, Razor and AXAML files that name it. The file column gives the place after the split; some folders got another name since (`Staff` became `StaffRecords`), so find a type by its name. The namespace in the old name may be shorter than today's.
- If an old name is gone or a new name is taken by now, leave that entry out and say so. Do not add renames of your own: write further ideas in the pull request.

## Decided

1. **Only names change.** No behaviour, no signature (except where the list says so), no text a person reads, no order of members.
2. **Stay as they are:** everything under `contracts/`, wire and packet names, `[PacketHandler("...")]` strings, permission nodes, audit names, reason codes, log event names and ids, `NOTIFY` channels, SQL objects, environment variables, JSON property names, resx keys, `x:Name` values, element ids, CSS classes, routes, browser storage keys.
3. Rename the symbol, not the text: some old names are part of others that stay (`InboundMessageStore`, `MessageStateStore`, `CustomerClosedCard`). Match whole words, then let the compiler decide.
4. The file takes the name of its type (`git mv`), and so do the test class and the double of a renamed type, also where the list does not name them. A renamed file and its content go in the same commit; git still follows it.
5. One commit for each group below.
6. AXAML: `x:Class`, file name and code-behind change together, and commands generated from `[RelayCommand]` and properties from `[ObservableProperty]` follow. The Android and iOS heads build only in CI: when the code is final, start `ci.yml` and the iOS workflow by hand on your branch and give both run numbers.
7. Comments in `contracts/` that name a type renamed by 822 get the new name (`ContactDomainPolicy` in `SendFriendRequest.cs`, `InboxService` in `MergeContacts.cs` and `UpdateContact.cs`, `ConversationWorkflowService` in `SetConversationAssignees.cs`); nothing else there changes.
8. Clean `scripts/test-seconds.json` of the keys whose class no longer exists, and `NamingTests.cs` of its entry for `InstallUseCaseTests.cs`, which is gone.
9. Two more names that 822 left: the local `omniInboxService` in `HandlerRegistration.cs` and `Startup.cs` of `Nx.Host` becomes `contactService`, and the test class `ContactRelationshipLifecycleTests` becomes `FriendshipLifecycleTests`.

## The renames

### Client names that say something untrue (15)

`SaveCall` also moves from `Workspace/Rooms` to `Workspace`; it is not in `ui.tsv`, add it. `RefusedException` in the same file stays. `StorageUsageSnapshot` exists twice: only the type in `Nx.UI.Core` changes. `KeystoreSorting.Sort` becomes `Classify`; `docs/client-secret-storage.md` names the class. With the two Agent views, the property `WorkspaceViewModel.AgentStatus` should become `AgentAvailability`, or the word stays mixed (not counted in the list).

| Kind | Old | New | Uses | File after the split |
|:--|:--|:--|--:|:--|
| type | `Nx.UI.Core.Abstractions.INotificationService` | `INotificationSoundPlayer` | 9 | `ui/Nx.UI.Core/Platform/Abstractions/INotificationService.cs` |
| type | `Nx.Shell.Platform.DesktopNotificationService` | `DesktopNotificationSoundPlayer` | 2 | `app/Nx.Shell/Platform/Desktop/DesktopNotificationService.cs` |
| type | `Nx.UI.Showcase.Fakes.InMemoryNotificationService` | `InMemoryNotificationSoundPlayer` | 13 | `ui/Nx.UI.Showcase/Fakes/InMemoryNotificationService.cs` |
| type | `Nx.UI.ViewModels.Workspace.Rooms.SaveCall` | `SessionCallGuard` | 44 | `ui/Nx.UI.ViewModels/Workspace/Rooms/SaveCall.cs` |
| type | `Nx.UI.Core.Models.ZaloReactionChoice` | `ReactionChoice` | 3 | `ui/Nx.UI.Core/Messages/ReactionCatalog.cs` |
| type | `Nx.UI.Core.Models.StorageUsageSnapshot` | `LocalStorageUsageSnapshot` | 8 | `ui/Nx.UI.Core/Storage/StorageUsageSnapshot.cs` |
| type | `Nx.Shell.Platform.DesktopScopeKeyStore` | `DesktopScopeKeyStoreFactory` | 4 | `app/Nx.Shell/Platform/Vault/DesktopScopeKeyStore.cs` |
| type | `Nx.Shell.Platform.DesktopSessionTokenVault` | `DesktopSessionTokenVaultFactory` | 3 | `app/Nx.Shell/Platform/Vault/DesktopSessionTokenVault.cs` |
| type | `Nx.Shell.Platform.Protection.KeystoreSorting` | `KeystoreFailureClassifier` | 3 | `app/Nx.Shell/Platform/Protection/KeystoreSorting.cs` |
| type | `Nx.UI.ViewModels.Settings.SettingsStorageViewModel` | `StorageSettingsViewModel` | 2 | `ui/Nx.UI.ViewModels/Settings/SettingsStorageViewModel.cs` |
| type | `Nx.UI.ViewModels.Workspace.Rooms.RoomInChatSearchViewModel` | `RoomMessageSearchViewModel` | 13 | `ui/Nx.UI.ViewModels/Workspace/Rooms/RoomInChatSearchViewModel.cs` |
| type | `Nx.UI.Components.Views.AgentStatusDialogView` | `AgentAvailabilityDialogView` | 5 | `ui/Nx.UI.Components/Views/Conversations/AgentStatusDialogView.axaml.cs` |
| type | `Nx.UI.Components.Views.AgentStatusRowView` | `AgentAvailabilityRowView` | 3 | `ui/Nx.UI.Components/Views/Conversations/AgentStatusRowView.axaml.cs` |
| file | `Application.cs` | `AndroidApplication.cs` | 1 | `app/Nx.Android/Application.cs` |
| file | `RoomWriteWatch.cs` | `RoomWriteWatches.cs` | 1 | `ui/Nx.UI.Storage/LocalStore/RoomWriteWatch.cs` |

### Socket library (10)

`SessionTestDoubles.cs` holds the seven Subscribe names as text on both sides, so a miss shows as a failing test, not as a build error. The portal uses the library too: build `wasm/` as well.

| Kind | Old | New | Uses | File after the split |
|:--|:--|:--|--:|:--|
| type | `Nx.Socket.Identity.SignInGranted` | `GiveSignInOutcome` | 7 | `socket/Nx.Socket/Identity/StaffRecords/StaffRecordSnapshots.cs` |
| type | `Nx.Socket.Abstractions.ICustomerBookClient` | `ICustomerBookSocketClient` | 14 | `socket/Nx.Socket/Omnichannel/Abstractions/ICustomerBookClient.cs` |
| type | `Nx.Socket.Omnichannel.CustomerBookClient` | `CustomerBookSocketClient` | 3 | `socket/Nx.Socket/Omnichannel/Customers/CustomerBookClient.cs` |
| member | `Nx.Socket.Abstractions.IConversationSocketClient.SubscribeConversationChanges` | `SubscribeConversationChanged` | 14 | `socket/Nx.Socket/Omnichannel/Abstractions/IConversationSocketClient.cs` |
| member | `Nx.Socket.Abstractions.IConversationSocketClient.SubscribeConversationRemovals` | `SubscribeConversationRemoved` | 7 | `socket/Nx.Socket/Omnichannel/Abstractions/IConversationSocketClient.cs` |
| member | `Nx.Socket.Abstractions.IConversationSocketClient.SubscribeConversationMarkerChanges` | `SubscribeConversationMarkerChanged` | 5 | `socket/Nx.Socket/Omnichannel/Abstractions/IConversationSocketClient.cs` |
| member | `Nx.Socket.Abstractions.IChannelAccountSocketClient.SubscribeChannelAccountStatusChanges` | `SubscribeChannelAccountStatusChanged` | 8 | `socket/Nx.Socket/Omnichannel/Abstractions/IChannelAccountSocketClient.cs` |
| member | `Nx.Socket.Abstractions.IPollSocketClient.SubscribePollChanges` | `SubscribePollChanged` | 5 | `socket/Nx.Socket/Chat/Abstractions/IPollSocketClient.cs` |
| member | `Nx.Socket.Abstractions.IRoomSocketClient.SubscribeRoomListChanges` | `SubscribeRoomListChanged` | 15 | `socket/Nx.Socket/Chat/Abstractions/IRoomSocketClient.cs` |
| member | `Nx.Socket.Abstractions.IRoomSocketClient.SubscribeRoomMembersChanges` | `SubscribeRoomMembersChanged` | 6 | `socket/Nx.Socket/Chat/Abstractions/IRoomSocketClient.cs` |

### Phone number of a customer (client) (6)

`ConversationRoomItem.CustomerHandle` is JSON on the device and stays. The resx keys and `x:Name` values stay.

| Kind | Old | New | Uses | File after the split |
|:--|:--|:--|--:|:--|
| member | `Nx.UI.Core.Abstractions.IOmnichannelWorkspaceSession.LoadOmnichannelContactAsync` | `LoadCustomerPhoneAsync` | 16 | `ui/Nx.UI.Core/Omnichannel/Abstractions/IOmnichannelWorkspaceSession.cs` |
| member | `Nx.UI.ViewModels.Workspace.Omnichannel.CustomerInfoViewModel.DetailsCustomerHandle` | `CustomerPhone` | 8 | `ui/Nx.UI.ViewModels/Workspace/Omnichannel/CustomerCare/CustomerInfoViewModel.cs` |
| member | `Nx.UI.ViewModels.Workspace.Omnichannel.CustomerInfoViewModel.EditCustomerHandleInput` | `EditCustomerPhoneInput` | 8 | `ui/Nx.UI.ViewModels/Workspace/Omnichannel/CustomerCare/CustomerInfoViewModel.cs` |
| member | `Nx.UI.ViewModels.Workspace.Omnichannel.CustomerInfoViewModel.IsCustomerHandleCopied` | `IsCustomerPhoneCopied` | 4 | `ui/Nx.UI.ViewModels/Workspace/Omnichannel/CustomerCare/CustomerInfoViewModel.cs` |
| member | `Nx.UI.ViewModels.Workspace.Omnichannel.CustomerInfoViewModel.HasCustomerHandle` | `HasCustomerPhone` | 2 | `ui/Nx.UI.ViewModels/Workspace/Omnichannel/CustomerCare/CustomerInfoViewModel.cs` |
| member | `Nx.UI.ViewModels.Workspace.Omnichannel.CustomerInfoViewModel.CopyCustomerHandleAsync (generates CopyCustomerHandleCommand)` | `CopyCustomerPhoneAsync` | 3 | `ui/Nx.UI.ViewModels/Workspace/Omnichannel/CustomerCare/CustomerInfoViewModel.cs` |

### Tags of the organization (client) (6)

The member's own `ConversationLabel*` types stay: they are labels. The resx keys stay.

| Kind | Old | New | Uses | File after the split |
|:--|:--|:--|--:|:--|
| type | `Nx.UI.ViewModels.Workspace.Conversations.OmnichannelOrganizationLabelSessionAdapter` | `OmnichannelTagSessionAdapter` | 2 | `ui/Nx.UI.ViewModels/Workspace/Conversations/Labels/OmnichannelOrganizationLabelSessionAdapter.cs` |
| member | `Nx.UI.Core.Abstractions.IOmnichannelWorkspaceSession.LoadOmnichannelLabelsAsync` | `LoadOmnichannelTagsAsync` | 29 | `ui/Nx.UI.Core/Omnichannel/Abstractions/IOmnichannelWorkspaceSession.cs` |
| member | `Nx.UI.Core.Abstractions.IOmnichannelWorkspaceSession.OmnichannelLabelsChanged` | `OmnichannelTagsChanged` | 12 | `ui/Nx.UI.Core/Omnichannel/Abstractions/IOmnichannelWorkspaceSession.cs` |
| member | `Nx.UI.Core.Abstractions.IOmnichannelWorkspaceSession.UpsertOmnichannelLabelAsync` | `UpsertOmnichannelTagAsync` | 8 | `ui/Nx.UI.Core/Omnichannel/Abstractions/IOmnichannelWorkspaceSession.cs` |
| member | `Nx.UI.Core.Abstractions.IOmnichannelWorkspaceSession.DeleteOmnichannelLabelAsync` | `DeleteOmnichannelTagAsync` | 7 | `ui/Nx.UI.Core/Omnichannel/Abstractions/IOmnichannelWorkspaceSession.cs` |
| member | `Nx.UI.Core.Abstractions.IOmnichannelWorkspaceSession.SetOmnichannelRoomLabelsAsync` | `SetOmnichannelRoomTagsAsync` | 11 | `ui/Nx.UI.Core/Omnichannel/Abstractions/IOmnichannelWorkspaceSession.cs` |

### Deals and stages (client) (19)

Correction of the proposal: `StepName` cannot become `StageName`, because `CustomerRowViewModel` already has a `StageName` with another value (`StepName` is pipeline and stage together). Hence `StageCaption`. The other Step members of `CustomerPipelinesViewModel`, `CustomerListViewModel` and `FilterSheetViewModel` may follow by the same word, except `StepAsync(line, by)`, which moves a line and is no stage. The resx key `CustomerReopen` is spelled like the type and stays, so rename by symbol.

| Kind | Old | New | Uses | File after the split |
|:--|:--|:--|--:|:--|
| type | `Nx.UI.Core.Models.CustomerClosedRequest` | `ClosedDealRequest` | 6 | `ui/Nx.UI.Core/Omnichannel/CustomerListModels.cs` |
| type | `Nx.UI.Core.Models.CustomerClosedKey` | `ClosedDealKey` | 7 | `ui/Nx.UI.Core/Omnichannel/CustomerListModels.cs` |
| type | `Nx.UI.Core.Models.CustomerClosedPage` | `ClosedDealPage` | 6 | `ui/Nx.UI.Core/Omnichannel/CustomerListModels.cs` |
| type | `Nx.UI.ViewModels.Workspace.Customers.CustomerClosedColumnViewModel` | `ClosedDealsColumnViewModel` | 8 | `ui/Nx.UI.ViewModels/Workspace/Customers/CustomerClosedDealsViewModel.cs` |
| type | `Nx.UI.Components.Views.Customers.CustomerClosedColumnView` | `ClosedDealsColumnView` | 5 | `ui/Nx.UI.Components/Views/Customers/Pipelines/CustomerClosedColumnView.axaml.cs` |
| type | `Nx.UI.ViewModels.Workspace.Customers.CustomerClose` | `DealCloseRequest` | 4 | `ui/Nx.UI.ViewModels/Workspace/Customers/CustomerColumnViewModel.cs` |
| type | `Nx.UI.ViewModels.Workspace.Customers.CustomerMove` | `DealMoveRequest` | 6 | `ui/Nx.UI.ViewModels/Workspace/Customers/CustomerColumnViewModel.cs` |
| type | `Nx.UI.ViewModels.Workspace.Customers.CustomerReopen` | `DealReopenRequest` | 5 | `ui/Nx.UI.ViewModels/Workspace/Customers/CustomerColumnViewModel.cs` |
| type | `Nx.UI.Core.Models.CustomerDealWrite` | `CustomerDealWriteOutcome` | 9 | `ui/Nx.UI.Core/Omnichannel/CustomerCareModels.cs` |
| type | `Nx.UI.Core.Models.CustomerTaskWrite` | `CustomerTaskWriteOutcome` | 10 | `ui/Nx.UI.Core/Omnichannel/CustomerCareModels.cs` |
| type | `Nx.UI.Core.Models.CustomerAdded` | `CustomerAddOutcome` | 7 | `ui/Nx.UI.Core/Omnichannel/CustomerBookModels.cs` |
| type | `Nx.UI.ViewModels.Workspace.Customers.CustomerStepOptionViewModel` | `CustomerStageOptionViewModel` | 3 | `ui/Nx.UI.ViewModels/Workspace/Customers/CustomerFilterViewModels.cs` |
| type | `Nx.UI.ViewModels.Workspace.Omnichannel.CustomerStepRow` | `CustomerStageRow` | 3 | `ui/Nx.UI.ViewModels/Workspace/Omnichannel/CustomerCare/CustomerCareRows.cs` |
| type | `Nx.UI.Components.Views.Customers.CustomerStepFilterView` | `CustomerStageFilterView` | 4 | `ui/Nx.UI.Components/Views/Customers/Pipelines/CustomerStepFilterView.axaml.cs` |
| type | `Nx.UI.Components.Views.Customers.StepNamePanel` | `StageNamePanel` | 2 | `ui/Nx.UI.Components/Views/Customers/Pipelines/StepNamePanel.cs` |
| type | `Nx.UI.ViewModels.Workspace.Customers.CustomerChipViewModel` | `CustomerFilterChipViewModel` | 3 | `ui/Nx.UI.ViewModels/Workspace/Customers/CustomerFilterViewModels.cs` |
| member | `Nx.UI.ViewModels.Workspace.Customers.CustomerRowViewModel.StepName (also CustomerBookRowViewModel, CustomerRecordViewModel)` | `StageCaption` | 10 | `ui/Nx.UI.ViewModels/Workspace/Customers/CustomerRowViewModel.cs` |
| member | `Nx.UI.ViewModels.Workspace.Customers.CustomerRowViewModel.HasStep (also the two others)` | `HasStage` | 10 | `ui/Nx.UI.ViewModels/Workspace/Customers/CustomerRowViewModel.cs` |
| member | `Nx.UI.ViewModels.Workspace.Customers.CustomerRowViewModel.StepColorArgb (also the two others)` | `StageColorArgb` | 8 | `ui/Nx.UI.ViewModels/Workspace/Customers/CustomerRowViewModel.cs` |

### Async suffix and flags (client, mostly private) (12)

No text and no binding involved.

| Kind | Old | New | Uses | File after the split |
|:--|:--|:--|--:|:--|
| member | `Nx.UI.ViewModels.Workspace.Composer.ComposerDrafts.StoreActive` | `StoreActiveAsync` | 2 | `ui/Nx.UI.ViewModels/Workspace/Composer/ComposerDrafts.cs` |
| member | `Nx.UI.ViewModels.Workspace.Composer.ComposerDrafts.Store (private)` | `StoreAsync` | 1 | `ui/Nx.UI.ViewModels/Workspace/Composer/ComposerDrafts.cs` |
| member | `Nx.UI.ViewModels.Workspace.Conversations.MemberSearch.Start (private)` | `StartAsync` | 1 | `ui/Nx.UI.ViewModels/Workspace/Conversations/NewChat/MemberSearch.cs` |
| member | `Nx.UI.ViewModels.Workspace.Conversations.BrowseGroupsModalViewModel.Start (private)` | `StartAsync` | 1 | `ui/Nx.UI.ViewModels/Workspace/Conversations/NewChat/BrowseGroupsModalViewModel.cs` |
| member | `Nx.Shell.Services.Contacts.MemberDirectoryService.WantAll` | `RequestNamesAsync` | 2 | `app/Nx.Shell/Services/Contacts/MemberDirectoryService.cs` |
| member | `Nx.Shell.Services.Contacts.MemberDirectoryService.Want` | `RequestName` | 4 | `app/Nx.Shell/Services/Contacts/MemberDirectoryService.cs` |
| member | `Nx.Shell.Services.Rooms.RoomManagementSessionService.Refusable (private)` | `RefusableAsync` | 1 | `app/Nx.Shell/Services/Rooms/RoomManagementSessionService.cs` |
| member | `Nx.Shell.Services.Timeline.ConversationHistorySessionService.TrackFetch (private)` | `TrackFetchAsync` | 1 | `app/Nx.Shell/Services/Timeline/ConversationHistorySessionService.cs` |
| member | `Nx.UI.Showcase.ShowcaseWorkspaceSession.ShowcaseCustomerCareClient.Write (private)` | `WriteDealAsync` | 1 | `ui/Nx.UI.Showcase/ShowcaseWorkspaceSession.CustomerCare.cs` |
| member | `Nx.UI.ViewModels.Workspace.Customers.CustomerBoardColumnViewModel.Reading` | `IsReading` | 3 | `ui/Nx.UI.ViewModels/Workspace/Customers/CustomerColumnViewModel.cs` |
| member | `Nx.UI.ViewModels.Workspace.Customers.CustomerBoardColumnViewModel.LoadingMore` | `IsLoadingMore` | 3 | `ui/Nx.UI.ViewModels/Workspace/Customers/CustomerColumnViewModel.cs` |
| member | `Nx.UI.ViewModels.Workspace.Customers.CustomerBoardColumnViewModel.Loaded` | `IsLoaded` | 3 | `ui/Nx.UI.ViewModels/Workspace/Customers/CustomerColumnViewModel.cs` |

### Test doubles and helpers (13)

Prefix `Fake`, not suffix: 37 types have the prefix, 7 the suffix. This decides against the portal proposal, which wanted the suffix.

| Kind | Old | New | Uses | File after the split |
|:--|:--|:--|--:|:--|
| type | `Nx.Web.Tests.FakeDirectory` | `FakeMemberDirectory` | 17 | `tests/wasm/Nx.Web.Tests/FakeDirectory.cs` |
| type | `Nx.Web.Tests.EveryNode` | `EveryPermission` | 3 | `tests/wasm/Nx.Web.Tests/EveryNode.cs` |
| type | `Nx.Web.Tests.StaffFake` | `FakeStaffRecords` | 13 | `tests/wasm/Nx.Web.Tests/Staff/StaffFake.cs` |
| type | `Nx.Web.Tests.StaffFilesFake` | `FakeStaffFiles` | 3 | `tests/wasm/Nx.Web.Tests/Staff/RecordFiles/StaffFilesFake.cs` |
| type | `Nx.Web.Tests.TransferFake` | `FakeFileTransfer` | 3 | `tests/wasm/Nx.Web.Tests/Staff/RecordFiles/StaffFilesFake.cs` |
| type | `Nx.Web.Tests.DealStagesFake` | `FakeDealStages` | 12 | `tests/wasm/Nx.Web.Tests/Crm/DealStagesFake.cs` |
| type | `Nx.Web.Tests.MembersFake` | `FakeMembers` | 9 | `tests/wasm/Nx.Web.Tests/People/MembersFake.cs` |
| type | `Nx.Web.Tests.SessionFactoryFake` | `FakeSocketSessionFactory` | 23 | `tests/wasm/Nx.Web.Tests/SessionFactoryFake.cs` |
| type | `Nx.UI.Tests.Timeline.HistoryServerDouble` | `FakeHistoryServer` | 9 | `tests/app/Nx.UI.Tests/Timeline/HistoryServerDouble.cs` |
| type | `Nx.UI.Tests.Fixtures.StorageFake` | `FakeStorageFile` | 3 | `tests/app/Nx.UI.Tests/Fixtures/Disk/StorageFake.cs` |
| type | `Nx.Satellites.Media.Tests.S3FailureServer` | `LoopbackS3Store` | 3 | `tests/satellites/Nx.Satellites.Media.Tests/S3FailureServer.cs` |
| type | `Nx.Application.Tests.ChatRoomServiceComposer` | `ChatTestServicesFactory` | 25 | `tests/server/Nx.Application.Tests/Chat/ChatRoomServiceComposer.cs` |
| type | `Nx.Socket.Sessions.Tests.Harness` | `SessionLifecycleHarness` | 10 | `tests/socket/Nx.Socket.Sessions.Tests/Fakes.cs` |

### Test classes and test files (21)

`scripts/test-seconds.json` holds the full names of the UI test classes, for nine of them with `serial: true`. A forgotten entry would lose that mark, so update it in the same commit. The folder split changes the same file.

| Kind | Old | New | Uses | File after the split |
|:--|:--|:--|--:|:--|
| type | `Nx.Application.Tests.RoomActorGuardTests` | `CallerRoomAccessGuardTests` | 1 | `tests/server/Nx.Application.Tests/Chat/Rooms/RoomActorGuardTests.cs` |
| type | `Nx.Application.Tests.ChatOverseeServiceTests` | `RoomOverseeServiceTests` | 1 | `tests/server/Nx.Application.Tests/Chat/ChatOverseeServiceTests.cs` |
| type | `Nx.Application.Tests.TenantReadSessionIntegrationTests` | `OrganizationReadSessionIntegrationTests` | 1 | `tests/server/Nx.Application.Tests/Persistence/TenantReadSessionIntegrationTests.cs` |
| type | `Nx.Application.Tests.IdentityGuardsServiceTests` | `MemberRoleAndSessionGuardTests` | 1 | `tests/server/Nx.Application.Tests/Identity/IdentityGuardsServiceTests.cs` |
| type | `Nx.Application.Tests.PostgresRoomInvitationCreateStoreTests` | `RoomInvitationCreateStoreIntegrationTests` | 1 | `tests/server/Nx.Application.Tests/Chat/Invitations/RoomInvitationCreateStoreTests.cs` |
| type | `Nx.FCM.Tests.ProviderTests` | `PushSenderTests` | 1 | `tests/satellites/Nx.FCM.Tests/ProviderTests.cs` |
| type | `Nx.UI.Tests.Timeline.ForwardAttachmentViewModelTests` | `ForwardAttachmentTests` | 1 | `tests/app/Nx.UI.Tests/Timeline/MessageActions/ForwardAttachmentViewModelTests.cs` |
| type | `Nx.UI.Tests.Timeline.ChannelRecallDialogViewModelTests` | `ChannelRecallDialogTests` | 1 | `tests/app/Nx.UI.Tests/Timeline/MessageActions/ChannelRecallDialogViewModelTests.cs` |
| type | `Nx.UI.Tests.Rooms.HeadlessSearchOfferedTests` | `SearchOfferedHeadlessTests` | 1 | `tests/app/Nx.UI.Tests/Rooms/Search/HeadlessSearchOfferedTests.cs` |
| type | `Nx.UI.Tests.Rooms.HeadlessSearchFailedTests` | `SearchFailedHeadlessTests` | 1 | `tests/app/Nx.UI.Tests/Rooms/Search/HeadlessSearchFailedTests.cs` |
| type | `Nx.UI.Tests.Rooms.HeadlessChatSearchFlowTests` | `ChatSearchFlowHeadlessTests` | 1 | `tests/app/Nx.UI.Tests/Rooms/Search/HeadlessChatSearchFlowTests.cs` |
| type | `Nx.UI.Tests.Rooms.HeadlessChatSearchFilterTests` | `ChatSearchFilterHeadlessTests` | 1 | `tests/app/Nx.UI.Tests/Rooms/Search/HeadlessChatSearchFilterTests.cs` |
| type | `Nx.UI.Tests.Rooms.HeadlessSharingBlockedViewTests` | `SharingBlockedViewHeadlessTests` | 1 | `tests/app/Nx.UI.Tests/Rooms/Restrictions/HeadlessSharingBlockedViewTests.cs` |
| type | `Nx.UI.Tests.Workspace.HeadlessWorkspaceViewTests` | `WorkspaceViewHeadlessTests` | 1 | `tests/app/Nx.UI.Tests/Workspace/Layout/HeadlessWorkspaceViewTests.cs` |
| type | `Nx.UI.Tests.Contacts.HeadlessStrangerBannerViewTests` | `StrangerBannerViewHeadlessTests` | 1 | `tests/app/Nx.UI.Tests/Contacts/HeadlessStrangerBannerViewTests.cs` |
| type | `Nx.UI.Tests.Conversations.HeadlessSidebarMessageSearchTests` | `SidebarMessageSearchHeadlessTests` | 1 | `tests/app/Nx.UI.Tests/Conversations/Search/HeadlessSidebarMessageSearchTests.cs` |
| type | `Nx.UI.Tests.Timeline.HeadlessTypingLabelViewTests` | `TypingLabelViewHeadlessTests` | 1 | `tests/app/Nx.UI.Tests/Timeline/HeadlessTypingLabelViewTests.cs` |
| file | `KeptAndWaitingMessageTests.cs` | `UnansweredSendTests.KeptAndWaiting.cs` | 1 | `tests/app/Nx.UI.Tests/Composer/Sending/KeptAndWaitingMessageTests.cs` |
| file | `SendShownAtOnceTests.cs` | `UnansweredSendTests.ShownAtOnce.cs` | 1 | `tests/app/Nx.UI.Tests/Composer/Sending/SendShownAtOnceTests.cs` |
| file | `CustomerPipelineViewModelTests.cs` | `CustomerListViewModelTests.Pipelines.cs` | 1 | `tests/app/Nx.UI.Tests/Omnichannel/Customers/CustomerPipelineViewModelTests.cs` |
| file | `CustomerBoardViewModelTests.cs` | `CustomerListViewModelTests.Board.cs` | 1 | `tests/app/Nx.UI.Tests/Omnichannel/Customers/CustomerBoardViewModelTests.cs` |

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

`ui/**`, `app/**`, `socket/**`, names of the socket library in `wasm/**`, the four files of `contracts/` in decided 7 (comments only), `tests/architecture/**/NamingTests.cs`, those two files of `server/Nx.Host` in decided 9. Plus: `tests/**` where a renamed name is used, `scripts/test-seconds.json`, `.agents/**` and `docs/**` (not `docs/execution/` apart from this file) only for a renamed name.

## Constraints

- No test is deleted, skipped or loosened; the number of tests before and after is the same (state it).
- No migration script, no contract file (except as declared), no golden file, no package changes.

## Definition of done

- [ ] Every entry of the list is done, or left out with a reason
- [ ] No old name is left as a whole word outside `docs/execution/`, except where decided 2 keeps it (list those)
- [ ] The golden wire files and the schema snapshot are unchanged
- [ ] All parts of `Nx.UI.Tests`, the socket tests and `Nx.Web.Tests` pass; a full run of `ci.yml` and the iOS build on the branch are green
- [ ] The architecture tests pass; `python3 .agents/check_instructions.py` reports nothing that the base commit does not (issue 1088)
