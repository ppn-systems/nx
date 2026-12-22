# 426 — A reconnect updates the screen and chooses nothing for the member

> **Type:** fix
> **Scope:** ui, app
> **Depends on:** none
> **Declared paths:**
> - `ui/Nx.UI.ViewModels/Workspace/WorkspaceViewModel.cs`, `RoomStateCache.cs`, `Timeline/MessageTimelineViewModel.cs`
> - `ui/Nx.UI.Core/Abstractions/IChatWorkspaceSession.cs` or `IOmnichannelWorkspaceSession.cs`
> - `app/Nx.Shell/Services/Omnichannel/OmnichannelRoomSessionService.cs`, `app/Nx.Shell/Services/Session/SocketWorkspaceSession*.cs`
> - `ui/Nx.UI.Showcase/ShowcaseWorkspaceSession*.cs`
> - `tests/app/Nx.UI.Tests/**`

## Findings

All verified by reading, none reproduced: start with failing tests, and say in the PR which of them do not hold.

- `WorkspaceViewModel.ResyncAfterReconnectAsync` runs on every reconnect and ends in `SelectRoomAsync(ResolveInitialRoomId())`, the same path as a click on a room.
- `ResolveInitialRoomId` looks for the open room only among the rows now visible in the list. With a filter, a search or the other section in the list, the open room is not found, and the reconnect opens the first row instead.
- When no room is open, for example because the member was just removed from it (prompt 419), the reconnect opens the first row.
- `SelectRoomCoreAsync` sets `IsMobileConversationOpen = true`. On a phone, a reconnect while the member looks at the list therefore opens a conversation. The first load after sign-in or start goes the same way.
- `SelectRoomCoreAsync` calls `MarkRoomReadIfNeededAsync`, so each of these cases marks messages read, on the server and for the others in the room, that nobody has seen.
- It also calls `RequestScrollToBottom`: a member who was reading older messages is thrown to the end by every reconnect.
- `OmnichannelRoomSessionService.CatchUpAsync` (prompt 414) brings recalls and other changes of cached customer messages into the local store after a list sync, but raises nothing. A timeline already loaded in memory keeps showing the old state, for example a recalled message, until the next reconnect or start.

## Tasks

1. Separate "the member opened this room" from "the data was loaded again". A reload refreshes the room that is open, visible in the list or not, and opens none when none is open.
2. After a reload the member is where they were: same room, section, list or conversation on a phone, open drawer, reading position and composer text. New messages while scrolled up count as on a push.
3. Only messages the member can see are marked read: the room is open, on screen (a phone showing the list does not count) and at its end. Use the rule that already applies to a pushed message, and state it in one place.
4. An open room that is gone after a reload is closed the way prompt 419 closes it, with its notice.
5. First load: a wide layout still selects the first room as today. A compact layout shows the list and opens and marks nothing.
6. When a catch-up changed cached messages of a conversation, a timeline in memory shows them: the open one at once without moving the reading position, another one when it is opened. Raise one event per changed conversation, on the thread convention of the other session events, and none after the session was disposed.

## Constraints

- No additional request to the server for a room that did not change, beyond what a reconnect sends today.
- Internal chat and customer conversations follow the same rules.

## Definition of done

- [ ] A test for each finding fails without the change: filtered list, no open room, phone on the list, scrolled up, catch-up with a loaded timeline. Read marks are asserted as calls to the session.
- [ ] `WorkspaceReconnectTests` and `RoomListMembershipTests` stay green; a changed assertion is justified in the PR.
- [ ] Every `Verification` command exits `0`.

## Verification

```bash
dotnet build app/Nx.Desktop/Nx.Desktop.csproj -c Release
dotnet test tests/app/Nx.UI.Tests/Nx.UI.Tests.csproj -c Release --verbosity minimal
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
```

## Out of scope

- The shell and attaching sessions (open PR #558), error texts of the inbox (open PR #554), server changes.
