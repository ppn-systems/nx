# Prompt 625: the first chat shows its message box, and a direct chat has the other person's name

- Type: `fix`
- Scope: `ui`
- Depends on: none. 619, 622 and 623 run in parallel (tests of `Nx.UI.Tests`, `RoomSyncSessionService`, `SocketWorkspaceSession`); stay out of what they change where you can.

**Declared paths**

```
ui/Nx.UI.ViewModels/Workspace/Composer/
ui/Nx.UI.ViewModels/Workspace/Rooms/
ui/Nx.UI.ViewModels/Workspace/State/
ui/Nx.UI.ViewModels/Workspace/SessionEvents/RoomSessionEvents.cs
ui/Nx.UI.Core/Abstractions/IMemberNameWorkspaceSession.cs
app/Nx.Shell/Services/Session/SocketWorkspaceSession.MemberNames.cs
app/Nx.Shell/Services/Session/WorkspaceModelMapper.cs
app/Nx.Shell/Services/Rooms/RoomSyncSessionService.cs        (OpenDirectAsync only)
app/Nx.Shell/Services/Contacts/MemberDirectoryService.cs
tests/app/Nx.UI.Tests/
docs/execution/625-first-chat-message-box-and-direct-names.md
```

## Findings

Reported by the owner from Windows with a screenshot: a direct chat is open and shows messages, but there is no message box and no line in its place; the header, the list and the details say "Thành viên 01a2aa". Restarting the app brought the message box back. Read from the code, not yet reproduced.

1. `MessageComposerViewModel.IsComposerVisible` is `HasSelectedRoom && !IsOverseeReadOnly && !IsPostingRestricted`. `HasSelectedRoom` follows `ActiveRoomViewModel.ActiveRoomId`, but the `ActiveRoomId` case of `OnRoomPropertyChanged` does not raise `IsComposerVisible`. The other cases raise it only when their own value changes. So when the workspace view is already bound with no room open (a new account, or every room closed) and the first room is an ordinary internal one, nothing raises it and the box stays hidden until a restart, or until a customer, read-only or restricted room is opened. `IsPostingRestricted`, `PostingRestrictedText` and others read the open room too. The same is true in the other direction, when the last room is closed.
2. A direct room has no name on the server (`RoomTimelineSql.SyncRooms`: `coalesce(r.name, '')`). `WorkspaceModelMapper.MapRoomSummary` and `RoomSyncSessionService.OpenDirectAsync` then set `FallbackMemberNameFormat` with six digits of the peer's id. `SocketWorkspaceSession.WithMemberName(ConversationRoomItem)` replaces a direct room's title only for an erased peer; it neither uses a known name nor asks for an unknown one. The first six digits of a version 7 id are its time, so members created together even get the same title.
3. `RoomList` writes `Title = facts.Title` in `WithRoomFacts`; check that every path that takes facts, a reload or a push goes through the naming, so that a name once shown does not fall back.

## Decided

- Opening a first room, changing rooms and closing the last one raise every property of the composer whose value changed. Prefer one place that raises what depends on the open room over another list of names.
- A direct chat is titled with the peer's display name from the member directory, everywhere the title is used: list, header, details, search in the list, forward and share targets, in-app notices and the initials. An unknown peer is asked for the way an unknown sender is (`Want`), within the limits that exist, and the title changes when the answer comes. Until then the present fallback stays. An erased peer keeps `ErasedMemberName`. A direct room that the server does give a name keeps it.
- After a restart without a connection the title is the remembered name, not the fallback. The stored row may keep its fallback title as long as reading it names it again.
- A rename of the peer reaches the title like it reaches the sender names today.
- No wire, server or SQL change. The avatar of the peer is out of scope: say in the PR body what is shown today.

## Definition of done

- [ ] A headless view test: the workspace view is on screen with no room, the first direct chat is opened, and the message box is visible and takes text; closing the last room hides it. Fails on `master`.
- [ ] A test that compares the values of all public readable properties of `MessageComposerViewModel` before and after opening the first room, changing between room kinds and closing the last room, and requires a `PropertyChanged` for each that changed. It names no single property. If it finds more missing notifications, fix them.
- [ ] The same check for `ActiveRoomViewModel` and `RoomPeerRelationshipViewModel`, or a line in the PR body why it does not fit.
- [ ] Tests through the real `SocketWorkspaceSession` with its real directory and local store: a known peer, an unknown peer named later, a rename, an erased peer, a restart offline, a metadata push after the name is known, and a chat opened by `OpenDirectAsync`.
- [ ] Two peers whose ids start with the same six digits have their own names.
- [ ] New tests fail when their production line is reverted.

## Constraints

- D1, D9 and D17 hold: no name in a log, no new request per room when the directory already knows the peer.
- Vietnamese and English fallback texts stay.
- `ConfigureAwait`, explicit types and the other rules of `csharp-conventions`; read `avalonia-client`, `chat-rules` and `testing`.

## Verification

Build and run `Nx.UI.Tests` and `Nx.Architecture.Tests` in full, and build `app/Nx.Desktop`. CI covers Windows and Android.

## Out of scope

The mouse pointer offset reported on another Windows machine (not understood yet), friend requests, the strangers folder, avatars, the admin portal.
