# 825 — Modal becomes Dialog in the client

**Skills:** `csharp-conventions`, `testing`, `avalonia-client`.
**Depends on:** 824 merged.

## Why

The owner decided on 2026-12-31 to correct names (classes, methods, namespaces) after the split of the folders, so that a name says what the thing is and one word means one thing in every layer. This prompt holds 40 of the verified renames. The namespaces are already in order since 812 to 821.

## Findings

- The list below was made at `4e37380a` by reading the code, and each entry was checked by a second reader. "Uses" counts the C#, Razor and AXAML files that name it. The file column gives the place after the split; some folders got another name since (`Staff` became `StaffRecords`), so find a type by its name. The namespace in the old name may be shorter than today's.
- If an old name is gone or a new name is taken by now, leave that entry out and say so. Do not add renames of your own: write further ideas in the pull request.

## Decided

1. **Only names change.** No behaviour, no signature (except where the list says so), no text a person reads, no order of members.
2. **Stay as they are:** everything under `contracts/`, wire and packet names, `[PacketHandler("...")]` strings, permission nodes, audit names, reason codes, log event names and ids, `NOTIFY` channels, SQL objects, environment variables, JSON property names, resx keys, `x:Name` values, element ids, CSS classes, routes, browser storage keys.
3. Rename the symbol, not the text: some old names are part of others that stay (`InboundMessageStore`, `MessageStateStore`, `CustomerClosedCard`). Match whole words, then let the compiler decide.
4. The file takes the name of its type (`git mv`), and so do the test class and the double of a renamed type, also where the list does not name them. A renamed file and its content go in the same commit; git still follows it.
5. One commit for each group below.
6. AXAML: `x:Class`, file name and code-behind change together, and generated commands follow. `ComposerLimitsTests` and other tests name view files as text. When the code is final, start `ci.yml` by hand on your branch and give the run number.
7. Left over from 824: `KeystoreFailureClassifier.Sort` becomes `Classify` (`KeystoreSecretProtector.cs` calls it twice), and the comment at `MemberDirectoryService.cs:246` says "request" where it says "Wants". A commit of its own.
8. 803 (files of customer conversations) runs at the same time in `server/`, `contracts/`, `socket/` and `ui/Nx.UI.ViewModels/Workspace/State`; keep out of its files where no name of the list stands.

## The renames

### Modal becomes Dialog (client) (40)

Last and widest; one mechanical PR. Several view models named Modal already have a view named DialogView. `ChannelFriendRequestClientStructureTests` 24 and 34, `PersonalDataTokenScanTests` 45 and `ClientColorGuardTests` 65 hold file paths; the first two guard personal data, so check that they still read the file. For a view rename the `.axaml`, the code-behind and `x:Class` together. All resx keys with Modal stay.

| Kind | Old | New | Uses | File after the split |
|:--|:--|:--|--:|:--|
| type | `Nx.UI.ViewModels.Workspace.Profile.ProfileModalViewModel` | `ProfileDialogViewModel` | 20 | `ui/Nx.UI.ViewModels/Workspace/Profile/ProfileModalViewModel.cs` |
| type | `Nx.UI.ViewModels.Shell.ProfileModalFactory` | `ProfileDialogFactory` | 2 | `ui/Nx.UI.ViewModels/Shell/ProfileModalFactory.cs` |
| type | `Nx.UI.ViewModels.Workspace.Rooms.AddRoomMembersModalViewModel` | `AddRoomMembersDialogViewModel` | 10 | `ui/Nx.UI.ViewModels/Workspace/Rooms/Members/AddRoomMembersModalViewModel.cs` |
| type | `Nx.UI.ViewModels.Workspace.Rooms.EditRoomProfileModalViewModel` | `EditRoomProfileDialogViewModel` | 6 | `ui/Nx.UI.ViewModels/Workspace/Rooms/Details/EditRoomProfileModalViewModel.cs` |
| type | `Nx.UI.ViewModels.Workspace.Rooms.MuteConversationModalViewModel` | `MuteConversationDialogViewModel` | 5 | `ui/Nx.UI.ViewModels/Workspace/Rooms/RoomSettings/MuteConversationModalViewModel.cs` |
| type | `Nx.UI.ViewModels.Workspace.Conversations.CreateGroupModalViewModel` | `CreateGroupDialogViewModel` | 9 | `ui/Nx.UI.ViewModels/Workspace/Conversations/NewChat/CreateGroupModalViewModel.cs` |
| type | `Nx.UI.ViewModels.Workspace.Conversations.BrowseGroupsModalViewModel` | `BrowseGroupsDialogViewModel` | 6 | `ui/Nx.UI.ViewModels/Workspace/Conversations/NewChat/BrowseGroupsModalViewModel.cs` |
| type | `Nx.UI.ViewModels.Workspace.Conversations.NewDirectChatModalViewModel` | `NewDirectChatDialogViewModel` | 6 | `ui/Nx.UI.ViewModels/Workspace/Conversations/NewChat/NewDirectChatModalViewModel.cs` |
| type | `Nx.UI.ViewModels.Workspace.Composer.CreatePollModalViewModel` | `CreatePollDialogViewModel` | 7 | `ui/Nx.UI.ViewModels/Workspace/Composer/Dialogs/CreatePollModalViewModel.cs` |
| type | `Nx.UI.ViewModels.Workspace.Composer.QuickBoardModalViewModel` | `QuickBoardDialogViewModel` | 5 | `ui/Nx.UI.ViewModels/Workspace/Composer/Dialogs/QuickBoardModalViewModel.cs` |
| type | `Nx.UI.ViewModels.Workspace.Composer.SendContactModalViewModel` | `SendContactDialogViewModel` | 4 | `ui/Nx.UI.ViewModels/Workspace/Composer/Dialogs/SendContactModalViewModel.cs` |
| type | `Nx.UI.ViewModels.Workspace.Timeline.ShareMessageModalViewModel` | `ShareMessageDialogViewModel` | 12 | `ui/Nx.UI.ViewModels/Workspace/Timeline/Forwarding/ShareMessageModalViewModel.cs` |
| type | `Nx.UI.ViewModels.Workspace.Timeline.MessageDetailsModalViewModel` | `MessageDetailsDialogViewModel` | 6 | `ui/Nx.UI.ViewModels/Workspace/Timeline/MessageActions/MessageDetailsModalViewModel.cs` |
| type | `Nx.UI.ViewModels.Workspace.Omnichannel.ChannelFriendRequestModalViewModel` | `ChannelFriendRequestDialogViewModel` | 8 | `ui/Nx.UI.ViewModels/Workspace/Omnichannel/Contacts/ChannelFriendRequestModalViewModel.cs` |
| type | `Nx.UI.Components.Views.ProfileModalView` | `ProfileDialogView` | 10 | `ui/Nx.UI.Components/Views/Profile/ProfileModalView.axaml.cs` |
| type | `Nx.UI.Components.Views.SettingsModalView` | `SettingsDialogView` | 6 | `ui/Nx.UI.Components/Views/Settings/SettingsModalView.axaml.cs` |
| type | `Nx.UI.Components.Views.AddRoomMembersModalView` | `AddRoomMembersDialogView` | 5 | `ui/Nx.UI.Components/Views/Rooms/AddRoomMembersModalView.axaml.cs` |
| type | `Nx.UI.Components.Views.ManageLabelsModalView` | `ManageLabelsDialogView` | 6 | `ui/Nx.UI.Components/Views/Conversations/ManageLabelsModalView.axaml.cs` |
| type | `Nx.UI.Components.Views.ShareMessageModalView` | `ShareMessageDialogView` | 5 | `ui/Nx.UI.Components/Views/Timeline/Dialogs/ShareMessageModalView.axaml.cs` |
| type | `Nx.UI.Components.Views.ChannelFriendRequestModalView` | `ChannelFriendRequestDialogView` | 4 | `ui/Nx.UI.Components/Views/Contacts/ChannelFriendRequestModalView.axaml.cs` |
| type | `Nx.UI.Components.Views.EditRoomProfileModalView` | `EditRoomProfileDialogView` | 4 | `ui/Nx.UI.Components/Views/Rooms/EditRoomProfileModalView.axaml.cs` |
| type | `Nx.UI.Components.Views.MuteConversationModalView` | `MuteConversationDialogView` | 3 | `ui/Nx.UI.Components/Views/Conversations/MuteConversationModalView.axaml.cs` |
| type | `Nx.UI.Components.Views.RoomNotifyLevelModalView` | `RoomNotifyLevelDialogView` | 3 | `ui/Nx.UI.Components/Views/Rooms/RoomNotifyLevelModalView.axaml.cs` |
| type | `Nx.UI.Components.Views.RoomDisappearingModalView` | `RoomDisappearingDialogView` | 4 | `ui/Nx.UI.Components/Views/Rooms/RoomDisappearingModalView.axaml.cs` |
| type | `Nx.UI.Components.Views.CustomerExportModalView` | `CustomerExportDialogView` | 4 | `ui/Nx.UI.Components/Views/Customers/CustomerExportModalView.axaml.cs` |
| type | `Nx.UI.Components.Views.DangerConfirmModalView` | `DangerConfirmDialogView` | 4 | `ui/Nx.UI.Components/Views/Rooms/DangerConfirmModalView.axaml.cs` |
| member | `Nx.UI.ViewModels.Workspace.WorkspaceViewModel.CreateGroupModal` | `CreateGroupDialog` | 19 | `ui/Nx.UI.ViewModels/Workspace/WorkspaceViewModel.cs` |
| member | `Nx.UI.ViewModels.Workspace.WorkspaceViewModel.BrowseGroupsModal` | `BrowseGroupsDialog` | 9 | `ui/Nx.UI.ViewModels/Workspace/WorkspaceViewModel.cs` |
| member | `Nx.UI.ViewModels.Workspace.WorkspaceViewModel.NewDirectChatModal` | `NewDirectChatDialog` | 17 | `ui/Nx.UI.ViewModels/Workspace/WorkspaceViewModel.cs` |
| member | `Nx.UI.ViewModels.Workspace.Rooms.ActiveRoomViewModel.AddMembersModal` | `AddMembersDialog` | 13 | `ui/Nx.UI.ViewModels/Workspace/Rooms/ActiveRoomViewModel.cs` |
| member | `Nx.UI.ViewModels.Workspace.Rooms.ActiveRoomViewModel.MuteModal` | `MuteDialog` | 15 | `ui/Nx.UI.ViewModels/Workspace/Rooms/ActiveRoomViewModel.cs` |
| member | `Nx.UI.ViewModels.Workspace.Rooms.ActiveRoomViewModel.EditRoomProfileModal` | `EditRoomProfileDialog` | 8 | `ui/Nx.UI.ViewModels/Workspace/Rooms/ActiveRoomViewModel.cs` |
| member | `Nx.UI.ViewModels.Workspace.Composer.MessageComposerViewModel.PollModal` | `PollDialog` | 11 | `ui/Nx.UI.ViewModels/Workspace/Composer/MessageComposerViewModel.cs` |
| member | `Nx.UI.ViewModels.Workspace.Composer.MessageComposerViewModel.QuickBoardModal` | `QuickBoardDialog` | 13 | `ui/Nx.UI.ViewModels/Workspace/Composer/MessageComposerViewModel.cs` |
| member | `Nx.UI.ViewModels.Workspace.Composer.MessageComposerViewModel.SendContactModal` | `SendContactDialog` | 12 | `ui/Nx.UI.ViewModels/Workspace/Composer/MessageComposerViewModel.cs` |
| member | `Nx.UI.ViewModels.Workspace.Timeline.MessageTimelineViewModel.ShareModal` | `ShareDialog` | 20 | `ui/Nx.UI.ViewModels/Workspace/Timeline/MessageTimelineViewModel.cs` |
| member | `Nx.UI.ViewModels.Workspace.Omnichannel.CustomerInfoViewModel.ChannelFriendRequestModal` | `ChannelFriendRequestDialog` | 9 | `ui/Nx.UI.ViewModels/Workspace/Omnichannel/CustomerCare/CustomerInfoViewModel.cs` |
| member | `Nx.UI.ViewModels.Workspace.Conversations.ConversationLabelManagerViewModel.IsModalOpen` | `IsDialogOpen` | 9 | `ui/Nx.UI.ViewModels/Workspace/Conversations/Labels/ConversationLabelManagerViewModel.cs` |
| member | `Nx.UI.ViewModels.Workspace.Conversations.ConversationLabelManagerViewModel.OpenManageModal (generates OpenManageModalCommand)` | `OpenManageDialog` | 5 | `ui/Nx.UI.ViewModels/Workspace/Conversations/Labels/ConversationLabelManagerViewModel.cs` |
| member | `Nx.UI.ViewModels.Workspace.Conversations.ConversationLabelManagerViewModel.CloseModal (generates CloseModalCommand)` | `CloseDialog` | 3 | `ui/Nx.UI.ViewModels/Workspace/Conversations/Labels/ConversationLabelManagerViewModel.cs` |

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

`ui/**`, `app/**`. Plus: `tests/**` where a renamed name is used, `scripts/test-seconds.json`, `.agents/**` and `docs/**` (not `docs/execution/` apart from this file) only for a renamed name.

## Constraints

- No test is deleted, skipped or loosened; the number of tests before and after is the same (state it).
- No migration script, no contract file (except as declared), no golden file, no package changes.

## Definition of done

- [ ] Every entry of the list is done, or left out with a reason
- [ ] No old name is left as a whole word outside `docs/execution/`, except where decided 2 keeps it (list those)
- [ ] The golden wire files and the schema snapshot are unchanged
- [ ] All parts of `Nx.UI.Tests` pass; a full run of `ci.yml` on the branch is green
- [ ] The architecture tests pass; `python3 .agents/check_instructions.py` reports nothing that the base commit does not (issue 1088)
