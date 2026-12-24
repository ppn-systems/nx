# 558 — No colleague is shown as Offline or Online, and the switch that affects nobody is gone

> **Type:** fix (client)
> **Scope:** `Nx.UI.*`, `Nx.Shell`
> **Depends on:** none
> **Declared paths:**
> - `app/Nx.Shell/Services/Session/WorkspaceModelMapper.cs`
> - `ui/Nx.UI.Core/Models/ConversationRoomItem.cs`
> - `ui/Nx.UI.Core/Models/ConversationMemberItem.cs`
> - `ui/Nx.UI.Core/Models/UserPreferences.cs`
> - `ui/Nx.UI.Core/Localization/LocalizationService.Strings.cs`
> - `ui/Nx.UI.Core/Resources/Strings.resx`
> - `ui/Nx.UI.Core/Resources/Strings.en.resx`
> - `ui/Nx.UI.ViewModels/Settings/SettingsViewModel.cs`
> - `ui/Nx.UI.ViewModels/Shell/AppShellViewModel.cs`
> - `ui/Nx.UI.ViewModels/Shell/ShellPreferencesApplier.cs`
> - `ui/Nx.UI.ViewModels/Workspace/WorkspaceViewModel.cs`
> - `ui/Nx.UI.ViewModels/Workspace/WorkspacePreferences.cs`
> - `ui/Nx.UI.ViewModels/Workspace/State/RoomFacts.cs`
> - `ui/Nx.UI.ViewModels/Workspace/Composer/SendContactModalViewModel.cs`
> - `ui/Nx.UI.ViewModels/Workspace/Conversations/ConversationSidebarFilter.cs`
> - `ui/Nx.UI.ViewModels/Workspace/Conversations/ConversationListItemViewModel.cs`
> - `ui/Nx.UI.ViewModels/Workspace/Conversations/ConversationListViewModel.cs`
> - `ui/Nx.UI.ViewModels/Workspace/Conversations/DirectoryMemberItemViewModel.cs`
> - `ui/Nx.UI.ViewModels/Workspace/Conversations/NewDirectChatModalViewModel.cs`
> - `ui/Nx.UI.ViewModels/Workspace/Rooms/ActiveRoomViewModel.cs`
> - `ui/Nx.UI.ViewModels/Workspace/Rooms/RoomMembersViewModel.cs`
> - `ui/Nx.UI.ViewModels/Workspace/Rooms/RoomMemberEntryViewModel.cs`
> - `ui/Nx.UI.ViewModels/Workspace/Omnichannel/CustomerInfoViewModel.cs`
> - `ui/Nx.UI.ViewModels/Workspace/Omnichannel/OmnichannelAssignmentViewModel.cs`
> - `ui/Nx.UI.ViewModels/Workspace/Omnichannel/OmnichannelAssigneeOptionViewModel.cs`
> - `ui/Nx.UI.ViewModels/Workspace/Omnichannel/OmnichannelAssignedAgentItemViewModel.cs`
> - `ui/Nx.UI.Components/Controls/AvatarBadgeControl.axaml`
> - `ui/Nx.UI.Components/Controls/AvatarBadgeControl.axaml.cs`
> - `ui/Nx.UI.Components/Views/AppShellView.axaml`
> - `ui/Nx.UI.Components/Views/ConversationListView.axaml`
> - `ui/Nx.UI.Components/Views/MobileMeView.axaml`
> - `ui/Nx.UI.Components/Views/Details/AssigneeSectionView.axaml`
> - `ui/Nx.UI.Components/Views/Details/IdentityCardView.axaml`
> - `ui/Nx.UI.Components/Views/Details/MembersPaneView.axaml`
> - `ui/Nx.UI.Components/Views/Settings/AccountSettingsView.axaml`
> - `ui/Nx.UI.Components/Views/Settings/PrivacySettingsView.axaml`
> - `ui/Nx.UI.Components/Views/Timeline/TimelineHeaderView.axaml`
> - `ui/Nx.UI.Components/Views/Workspace/NewDirectChatDialogView.axaml`
> - `ui/Nx.UI.Components/Views/Workspace/SendContactDialogView.axaml`
> - `ui/Nx.UI.Components/Views/Workspace/WorkspaceRailView.axaml`
> - `ui/Nx.UI.Showcase/ShowcaseSeedCatalog.cs`
> - `ui/Nx.UI.Showcase/ShowcaseWorkspaceSession.cs`
> - `ui/Nx.UI.Showcase/ShowcaseWorkspaceSession.Contacts.cs`
> - `ui/Nx.UI.Showcase/ShowcaseWorkspaceSession.Omnichannel.cs`
> - `tests/app/Nx.UI.Tests/`
> - `docs/execution/558-no-false-offline.md`

## Findings (master 9dffd7c5)

The client has no source for a colleague's online state, and states one anyway.

1. The only chat-side assignment in the real client is `IsOnline = false` (`app/Nx.Shell/Services/Session/WorkspaceModelMapper.cs:236`); `MapRoomSummary` and `MapRoomMember` set none. `ConversationSidebarFilter.FormatRoomSubtitle` (`ConversationSidebarFilter.cs:160-163`) therefore heads every direct chat "Ngoại tuyến" / "Offline".
2. Assigned colleagues of a customer conversation are false too, although they look like agent availability: `OmnichannelAssignmentViewModel.cs:308-309` computes `isSelf && _showSelfOnlineStatus()`. Every colleague reads "Offline", and the own row reads "Online" from the switch alone (`AssigneeSectionView.axaml:93` and `:173` draw the dots).
3. The "Show online status" switch (`PrivacySettingsView.axaml:17-28`) is a local preference that only changes the user's own dot (`WorkspaceRailView.axaml:34`, `MobileMeView.axaml:67`, `AccountSettingsView.axaml:23`, `RoomMembersViewModel.cs:117`). Nothing sends it to the server.
4. Agent availability is real and separate: `AgentAvailabilityWire.IsOnline` comes from the live connections (`ConnectionRegistryAgentPresence.cs:26`, `AgentAvailabilityService.cs:215`), is shown as text by `AgentAvailabilityPanelView.axaml:125-130` and the portal's Availability page, and feeds `OnlinePolicy` in routing. None of these uses an avatar dot. So once findings 1-3 are fixed, `AvatarBadgeControl.IsOnline` and its `OnlineDot` (`AvatarBadgeControl.axaml:24-34`) have no user. No contract, socket, server or portal member becomes dead.
5. The Showcase fakes the state: many `IsOnline = true` values, and `Topic = "Đang hoạt động"` on three direct rooms (`ShowcaseSeedCatalog.cs:171`, `:381`, `:422`).
6. Two more strings promise an activity status: `SettingsPrivacyActivityHeader` and `MobileMePrivacySubtitle`.
7. Cached rooms and members (`LocalStoreJsonContext`) and `preferences.json` still hold the old property names. Both JSON contexts skip unknown members, so nothing has to be migrated.

## Tasks

1. A direct room's header subtitle is empty. The room summary carries no e-mail, and none is added.
2. No avatar anywhere has an online dot. Delete `AvatarBadgeControl.IsOnline` and `OnlineDot` with every binding. The `Nx.Online` brush stays: other views use it.
3. An assigned colleague's row shows the name without a status line.
4. Delete the switch and everything that exists only for it: the preference, the `WorkspacePreferences` flag, `AppShellViewModel.ShowSelfOnlineStatus`, the applier's callback, the constructor delegates, and the member-list rebuild in `WorkspaceViewModel.ApplyPreferences` that only that flag triggers.
5. Delete `IsOnline` from the two models and every row view model that copies it, its line in `RoomFacts` and in the mapper, and the Showcase values of finding 5.
6. In both resx files delete `PresenceOnline`, `PresenceOffline`, `SettingsShowOnlineLabel`, `OmnichannelAssigneeOnlineHint` and `OmnichannelAssigneeOfflineHint` (with their properties), and reword the two strings of finding 6 so that they name only what is left: typing, and messages from strangers.
7. Update the tests that used the removed members. Delete those that test only the switch (for example `Rebuild_SelfRowOnlineFollowsShowSelfOnlineStatus` and `RoomMembers_ShowSelfOnlineStatusChange_RebuildsTheEntries`, and the preference branch of `MemberRows_RedrawnWhileTheNextRoomLoads_DoNotTakeItsMembers`). `ALanguageChangeAfterDispose_RepaintsNothing` relies on a direct room's subtitle; keep what it proves with a subtitle that depends on the language.

## Definition of done

- [ ] A test opens a direct room and sees an empty `ActiveRoomSubtitle` in `vi-VN` and after a change to `en-US`.
- [ ] A headless test of the assignee section, with the signed-in agent and one colleague assigned, sees both names and neither "Ngoại tuyến" nor "Đang trực tuyến".
- [ ] A headless test sees exactly two `ToggleSwitch` controls in `PrivacySettingsView`.
- [ ] A headless test on the Showcase workspace finds no effectively visible `OnlineDot` in the conversation list, the header and the member list.
- [ ] Each new test fails when the change is reverted.
- [ ] `git grep -niE 'onlinestatus|ActiveRoomIsOnline|PresenceO(n|ff)line|OmnichannelAssigneeO(n|ff)|SettingsShowOnline' -- ui app` finds nothing.
- [ ] `git grep -lw IsOnline -- ui app` lists only `AgentAvailabilitySessionService.cs`, `AgentAvailabilityPanelView.axaml`, `AgentAvailabilityItem.cs`, `AgentAvailabilityRowViewModel.cs`, `AgentAvailabilityViewModel.cs`, `WorkspaceConnection.cs` and `WorkspaceViewModel.cs` (the last two are the client's own connection; a use of it that another prompt added is fine too).
- [ ] The existing `AgentAvailabilityPanelViewTests` pass unchanged.

## Constraints

- Delete; do not keep a false value, a hidden switch or a binding that is always off. No code for reading old files.
- `WorkspaceConnection.IsOnline`, `IRoomPresenceSource`, `RoomPresence*` and `ChatPresenceHandlers` are the own connection, typing and read receipts (D13), not colleague presence. Leave them.
- Agent availability and `OnlinePolicy` stay (D14).
- Real presence is not built here. No change under `contracts/`, `server/`, `socket/` or `wasm/`; `WireProtocol.Version` stays 1.
- Both resx files together (D11).
- Prompts 553-560 run at the same time and may touch the resx files, `LocalizationService.Strings.cs`, `AppShellViewModel.cs`, `AppShellView.axaml`, `ConversationListView.axaml`, `ConversationListViewModel.cs`, `WorkspaceViewModel.cs`, the Showcase session and `SendContactModalViewModel.cs` (557). Change only the presence lines there; in a conflict keep both changes.

## Verification

1. `tests/app/Nx.UI.Tests/Nx.UI.Tests.csproj`
2. `tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj`
3. Build `app/Nx.Desktop/Nx.Desktop.csproj`.

A cloud session has no display and cannot run a phone, a real desktop or macOS. Say in the PR that the header, the assignee rows and the settings box were checked only by headless tests.

## Out of scope

Real online presence and a server-side privacy setting (an owner question); an e-mail or other text in the direct-chat header; availability on assignee rows; refreshing the availability panel when an agent connects or disconnects; renaming the `Nx.Online` brush.
