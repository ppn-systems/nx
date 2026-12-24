# 559 — A member can find and join a public channel

> **Type:** feat (chat)
> **Scope:** one paged list packet, a browse dialog in the app, and the choice "public" when a group is created
> **Depends on:** 558 (merged)
> **Declared paths:**
> - `contracts/Nx.Contracts.Chat/ChatOpCode.cs`
> - `contracts/Nx.Contracts.Chat/Rooms/`
> - `server/Nx.Abstractions/Chat/`
> - `server/Nx.Abstractions/Persistence/Chat/`
> - `server/Nx.Application/Chat/RoomMembershipService.cs`
> - `server/Nx.Infrastructure/Persistence/Chat/PostgresRoomStore.cs`
> - `server/Nx.Infrastructure/Persistence/Chat/RoomSql.cs`
> - `server/Nx.Infrastructure/Persistence/Chat/ChatDataReaderMapper.cs`
> - `server/Nx.Handlers/Chat/ChatRoomHandlers.cs`
> - `server/Nx.Handlers/Internal/ChatWireMapper.cs`
> - `socket/Nx.Socket/Abstractions/IRoomSocketClient.cs`
> - `socket/Nx.Socket/Chat/`
> - `app/Nx.Shell/Services/Rooms/RoomSyncSessionService.cs`
> - `app/Nx.Shell/Services/Session/SocketWorkspaceSession*.cs`
> - `ui/Nx.UI.Core/Abstractions/IChatWorkspaceSession.cs`
> - `ui/Nx.UI.Core/Models/`
> - `ui/Nx.UI.Core/Resources/Strings.resx`
> - `ui/Nx.UI.Core/Resources/Strings.en.resx`
> - `ui/Nx.UI.Core/Localization/LocalizationService.Strings.cs`
> - `ui/Nx.UI.Showcase/`
> - `ui/Nx.UI.ViewModels/Workspace/Conversations/`
> - `ui/Nx.UI.ViewModels/Workspace/WorkspaceViewModel.cs`
> - `ui/Nx.UI.ViewModels/Workspace/WorkspaceViewModel.Organization.cs`
> - `ui/Nx.UI.Components/Views/Workspace/`
> - `ui/Nx.UI.Components/Views/WorkspaceView.axaml`
> - `ui/Nx.UI.Components/Views/ConversationListView.axaml`
> - `ui/Nx.UI.Components/Views/ConversationListView.axaml.cs`
> - `ui/Nx.UI.Components/Themes/Icons.axaml` (only if no existing icon fits)
> - `ui/Nx.UI.Core/Models/SettingsSection.cs`, `ui/Nx.UI.ViewModels/Workspace/WorkspacePreferences.cs`, `ui/Nx.UI.ViewModels/Shell/ShellPreferencesApplier.cs`, `ui/Nx.UI.Components/Views/Timeline/TimelineHeaderView.axaml` (task 8 only)
> - `tests/contracts/Nx.Contracts.Tests/`
> - `tests/server/Nx.Server.TestDoubles/`
> - `tests/server/Nx.Application.Tests/`
> - `tests/server/Nx.Host.Tests/`
> - `tests/socket/Nx.Socket.Tests/`
> - `tests/app/Nx.UI.Tests/`
> - `docs/execution/559-browse-public-channels.md`

## Findings (master 9dffd7c5)

1. Joining is built and unused. `ChatRoomHandlers.HandleJoinPublicChannelAsync` (`ChatRoomHandlers.cs:84-99`), `RoomMembershipService.JoinPublicChannelAsync` (`RoomMembershipService.cs:56-130`: permission `chat.channel.join_public`, a private channel answers `NotFound`, an archived or closed one `Forbidden`) and `RoomSocketClient.JoinPublicChannelAsync` (`RoomSocketClient.cs:81`) exist; nothing in `app/` or `ui/` calls them.
2. No packet lists a channel the caller is not in, except the administration and oversee lists (`ChatOpCode.cs`), which have other rights and other fields.
3. **No shipped client can create a public channel.** `CreateGroupModalViewModel.ConfirmAsync` passes `isPrivate: true` (`CreateGroupModalViewModel.cs:309`), and the portal creates no channels. The server already creates public ones for a holder of `chat.channel.create_public` (`RoomCreationService.cs:159-163`; the system roles Member and Supervisor name it, `SystemRoleCatalog.cs:103,172`). Without that choice in the app the browse list stays empty, so it is part of this item.
4. The chat band's highest request is `SetRoomClosed` `0x20AA`. `0x20AC`/`0x20AD` occur nowhere in the tree and in no `contracts/` or `tests/contracts/` file of any remote branch at authoring time. Use them: request and reply.
5. A name search that ignores accents and takes `%`, `_` and `\` literally, with keyset paging by folded name and id, is `RoomAdministrationSql.ListRooms` (`RoomAdministrationSql.cs:50-57`). `ix_room_organization_channel_name` (`0039_room_closed.sql`) serves that order: no migration.
6. What a joiner reads is already decided by the insert: `cleared_before_seq` is the greater of `history_floor_seq` and, when the channel gives no history to new members, `last_seq` (`RoomMembershipSql.cs:29`). A new public channel shows its whole history. Nothing to change.
7. Client gates read `Account.EffectivePermissions`, which holds the expanded node names. It is empty after an offline restore (`ServerConnectionGateway.cs:299`) and filled on authentication (`SocketWorkspaceSession.Connection.cs:80`), which then raises `OrganizationProfileChanged` (`:93`). A live permission push does not refresh it; the server decides anyway.
8. Implementers that stop compiling with a new interface member: `InMemoryChatStore`, `CountingRoomStore` in `RoomAccessLookupCountTests.cs:233`, `ChatTestServices` (the membership service), `ShowcaseWorkspaceSession`, and `SecondScopeSession` in `SettingsViewModelTests.cs:513`. `CreateGroupModalViewModelTests` substitutes `IWorkspaceSession`, so its `Account` must be set up there once the dialog reads it.
9. The phone entry is the "+" flyout of `ConversationListView.axaml` (`MobileListPlusButton`, `:70`); on a desktop the buttons beside the search box (`:40-68`). In user-facing text the app calls a channel a "group" (`CreateChannelTooltip` and its neighbours).

## Tasks

1. **Wire.** `ListPublicChannels` (name part, at most 128 characters; cursor room id; limit) and `ListPublicChannelsReply` (status, channels, has-more). A channel carries id, name, topic, member count and whether the caller is in it, and nothing else: no last message, no sequence, no member list.
2. **Server.** The handler sits in `ChatRoomHandlers` with `[RequirePermission(Permissions.ChatChannelJoinPublic)]` and the attributes of its neighbours; the service checks the same permission and that the caller is active. Page size 50 by default and at most. The statement returns only public channels of the caller's organization that are neither archived nor closed, ordered by folded name then id. The cursor is resolved only among public channels of that organization, so a chosen id cannot probe where a private room's name sorts; an id that resolves to nothing gives an empty page. A cursor channel that was closed between two pages must still resolve.
3. **Socket and app.** A read with a typed reply (retried like other reads) behind `IRoomSocketClient`; on `IChatWorkspaceSession` one method to list and one to join. A refused request becomes a status (`SocketCallGuard.RefusableAsync`), not an exception on the screen. The Showcase fake gets both, some public groups the user is not in, and the two permission nodes (also where `ShowcaseWorkspaceSession.Oversee.cs` replaces the set).
4. **Dialog.** A browse dialog of its own, hosted beside the create-group dialog: search box (debounced, a late answer to an older text is dropped), rows with name, topic and member count, more rows on scroll, loading, empty and failed states. A row the caller is in offers "open"; another offers "join". After a join the app reads the room list again, closes the dialog and opens the channel. A refused join says so and lists again; no answer says that it is not known. Nothing from the list is written to the local store.
5. **Entry points.** One button beside the search box on a desktop and one item in the "+" flyout on a phone, both only for a holder of `chat.channel.join_public`, and both appearing when the permissions arrive (Finding 7). The flyout closes when the dialog opens.
6. **Public groups.** The create-group dialog gets a choice "public: anyone in the organization can find and join it", off by default, reset at each opening, shown only to a holder of `chat.channel.create_public`.
7. Strings in both resx files, with the word "group" as the app uses it.
8. Leftovers of prompt 558, in a commit of their own: the summary of `SettingsSection` that still names the online status; the comment in `WorkspacePreferences.cs` that counts eight flags (there are seven); the doubled blank lines in `ShellPreferencesApplier.cs` and `RoomMembersViewModelTests.cs`; in `TimelineHeaderView.axaml` the subtitle text of a direct chat, which is empty, is not shown, so that no empty element is left for a screen reader.

## Definition of done

- [ ] `wire-manifest.v1.txt`, `wire-dto-manifest.v1.txt` and `c2s-bounds.v1.txt` hold the new packets, type and bound; `ExpectedBoundedFieldCount` equals the line count of the bounds file; `PacketRoundTripTests` covers them.
- [ ] A PostgreSQL test with two organizations asserts the exact ids: organization A's caller gets A's open public channels only (no private, direct, closed or archived one, none of B), "joined" is true exactly for the ones the caller is in, "dao tao" finds "Đào tạo", `%` matches only itself, pages of 2 over channels of which two share a name give each id once, and a cursor naming A's private channel or B's public channel gives an empty page.
- [ ] A service test: without `chat.channel.join_public` and for a disabled caller the status is `Forbidden` (not an empty `Ok`), and a limit of 500 returns at most 50.
- [ ] A handler test without a principal replies `Unauthorized`; a WebSocket test lists, joins, lists again with "joined" true, and a member of another organization sees none of them.
- [ ] A socket test holds the new request among the retried reads.
- [ ] View-model tests: one request per pause in typing; a late answer is not applied; join sends the id once, reloads, closes and opens the channel; a refusal keeps the dialog open with a message; a joined row sends no join.
- [ ] A headless test: with the permission the desktop button and the phone item are visible, without it neither is, and both appear after the permission arrives on an open workspace.
- [ ] Tests of the create dialog: by default `isPrivate: true` is sent; with the choice on, `false`; without the create permission the choice is hidden; reopening resets it.
- [ ] Each new test fails when its change is reverted.
- [ ] The PR text says which tests needed Docker and did not run, and that the dialog was not seen on a phone or a real desktop.

## Constraints

- D1, D9, D11. `WireProtocol.Version` stays 1. No migration, no new permission node, no audit action.
- The likely wrong result is a list built from the administration or oversee query with its fields or rights, or one that shows private channels (every unit group is one) or closed channels.
- `JoinPublicChannelAsync` and its history rules do not change.
- Colours and radii only from the theme keys; icon buttons have automation names.
- Prompts 553 to 560 run at the same time. Keep edits to shared files (resx, `LocalizationService.Strings.cs`, wire goldens, `WorkspaceViewModel.cs`, `SocketWorkspaceSession.cs`, the Showcase) additive; after a merge of `master` keep both sides' lines and count the bounds file again.

## Verification

`Nx.Contracts.Tests`, `Nx.Application.Tests`, `Nx.Host.Tests`, `Nx.Socket.Tests`, `Nx.UI.Tests`, `Nx.Architecture.Tests`, in that order, as `AGENTS.md` says.

## Out of scope

Join requests or approval; finding private channels; channel pictures in the list; turning a group public or private after creation; stopping a removed member from joining a public channel again; creating or browsing channels in the portal.
