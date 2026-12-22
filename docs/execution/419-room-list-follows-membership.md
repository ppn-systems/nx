# 419 — The room list follows joins, removals and renames

> **Type:** fix
> **Scope:** app
> **Depends on:** none (PR #543 is merged). Prompt 418 edits other lines of `WorkspaceViewModel.cs`; merge `master` before the final push
> **Declared paths:**
> - `app/Nx.Shell/Services/Conversations/RoomListPushService.cs`, `app/Nx.Shell/Services/Rooms/**`, `app/Nx.Shell/Services/Session/SocketWorkspaceSession*.cs`: only the room-list push
> - `ui/Nx.UI.Core/Abstractions/IRoomPreferenceWorkspaceSession.cs` (and the interface that takes the new event, if another fits better)
> - `ui/Nx.UI.ViewModels/Abstractions/IRoomMuteStore.cs`, `ui/Nx.UI.ViewModels/Workspace/{RoomStateCache,WorkspaceViewModel}.cs`, `ui/Nx.UI.ViewModels/Workspace/Rooms/**`
> - `ui/Nx.UI.Showcase/**`: only what the interface needs
> - `ui/Nx.UI.Core/Localization/**`: only texts of this change
> - `tests/app/Nx.UI.Tests/**`: only tests of the above

## Findings

- Verified: the server sends `RoomListChangedEvent` with `Joined`, `Left`, `RoomDeleted` and `MetadataUpdated` to the members concerned (`RoomCreationService`, `RoomMembershipService`, `RoomInvitationService`, `RoomModerationService`, `OrganizationUnitService`).
- Verified: on the client `RoomListPushService.OnPush` returns for every kind except `ReadStateUpdated` and `MetadataUpdated`. `Left` and `RoomDeleted` only purge the local database (`RoomCacheEviction`); nothing tells the view models.
- Verified: after `MetadataUpdated` the rooms are synced, but `RoomStateCache.ApplyPreferences` copies only pin, mute, notify level, hidden and sharing-blocked of rooms it already knows. A new name or topic is dropped, and so is a room that is not in the list.
- Consequence, to confirm with a test for each: a member who is added to a group does not see it; a member who is removed, or whose group is deleted, still sees it, with its messages and a working composer; a renamed group keeps the old name. All until a full reload, which happens at start and when contacts change.
- Verified (review of PR #543): absence from a reloaded list is no proof of removal, because the omnichannel part is capped and a failed sync returns the cache. Only an explicit removal may discard drafts and waiting files.

## Tasks

1. A join adds the room to the list without a restart, at its right place, with its unread count.
2. A `Left` or `RoomDeleted` push removes the room, its drafts and its waiting files (`MessageComposer.ForgetRoom`), also when it is the open room: the member then lands where they land after leaving by themselves, and is told in one neutral line that they are no longer in the room.
3. A changed name, topic, type or policy appears in the list and in the open header.
4. Several pushes in a short time cause one sync, as today. A push that arrives while the sync runs is not lost. A removal that arrives while a sync runs wins over the older result.
5. A reconnect in between: what was missed meanwhile appears after the reconnect; say in the PR what does this, and add it if nothing does.

## Constraints

- No wire change and no server change.
- Everything reaches the view models on the UI dispatcher and does nothing after dispose.
- Nothing is announced to a member who left or deleted the room on this device.
- Do not reload messages or rooms that did not change.

## Definition of done

- [ ] Each finding under "Consequence" has a test that fails on `master`.
- [ ] Tests for the open room being removed, with a draft and a file in the tray, and for the two races of task 4.
- [ ] No draft or file of a room that is only absent from a list is lost; the tests of PR #543 stay as they are.
- [ ] Every `Verification` command exits `0` with `0 Warning(s), 0 Error(s)`.

## Verification

```pwsh
dotnet build app/Nx.Desktop/Nx.Desktop.csproj -c Release
dotnet test tests/app/Nx.UI.Tests/Nx.UI.Tests.csproj -c Release --verbosity minimal
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
```

## Out of scope

- The omnichannel conversation list.
- The member list and the roles inside a room.
