# 584 — A member who loses the right to customer conversations no longer sees them

> **Type:** fix (client, access)
> **Scope:** what the running app does when `omnichannel.conversation.read` is taken away, or given
> **Depends on:** nothing. Start from `origin/master`.
> **Declared paths:**
> - `app/Nx.Shell/Services/Omnichannel/`
> - `app/Nx.Shell/Services/Rooms/RoomSyncSessionService.cs`
> - `app/Nx.Shell/Services/Session/`
> - `ui/Nx.UI.Core/Abstractions/`
> - `ui/Nx.UI.ViewModels/Workspace/SessionEvents/`
> - `ui/Nx.UI.ViewModels/Workspace/Loading/`
> - `ui/Nx.UI.ViewModels/Workspace/Rooms/`
> - `ui/Nx.UI.ViewModels/Workspace/WorkspaceViewModel*.cs` (wiring only)
> - `ui/Nx.UI.Showcase/` (only if an interface member forces it)
> - `tests/app/Nx.UI.Tests/`
> - `docs/execution/584-lost-access-leaves-the-screen.md`

## Findings (by reading)

1. When an administrator takes the role away, the server sends the new permission set and nothing else. `SocketWorkspaceSession.OnMemberPermissionsPush` stores it and raises `OmnichannelPermissionsChanged`; the subscribers only re-evaluate buttons (`CustomerInfoViewModel.ApplyOmnichannelPermissions`, `AgentAvailabilityViewModel`). The customer conversations loaded so far, the open one, its messages and the contact's details stay on screen and in the local store until the connection drops or the app restarts. On a desktop that sits in the tray that can be days.
2. `OmnichannelRoomSessionService.AppendRoomsAsync` clears the in-memory rooms when the list sync answers `Forbidden`. Any other failure falls back to the cached rooms, so a reload alone does not guarantee the removal.
3. The initial set is `Empty` before the server has said anything. An app that starts without a connection shows its cached conversations today, and must keep doing so: only a set the server sent may take them away.
4. A list sync or a message load that was sent before the right was lost can answer after it.
5. When the right is given, nothing loads the conversations either, as far as reading shows; confirm.

## Tasks

1. When a set sent by the server has no read right for customer conversations and the app still holds any (in memory or in the local store): remove all of them from both, with their messages, close the open one as `RoomCloser.CloseGone` does (one notice, no other room opened), and refresh the list. A push that changes nothing does nothing.
2. While the last set the server sent has no read right, no path puts a customer conversation back: not the fallback to the cache, not an answer that was under way, not a pushed message or conversation that arrives late.
3. When the right comes back or is given for the first time, the list is loaded once, without a restart.
4. Internal rooms, their drafts and an open internal room are untouched, also when both kinds are on screen at different sizes (compact layout). The draft of a customer conversation follows what `CloseGone` does today; say in the PR what that is.
5. Look at what else of a customer conversation stays reachable: the photo viewer and video opened from it, the forward picker, a running search result, the details pane, a waiting notification tap. What is still shown after the loss is closed or refused as it is for a conversation that is gone.

## Definition of done

- Through the real session with a fake socket and the real view models: with a customer conversation open, a push without the right leaves no customer conversation in the list, none in the store after the change (rooms and messages), and none open; an internal room that was open stays open.
- The same when the list sync answers `RateLimited`, fails, or answers `Ok` late with the old rooms.
- An app that starts offline still shows its cached conversations.
- The right given again: the conversations are listed again with one load; a push with the same grants triggers no load.
- A message pushed after the loss creates no room.
- Each rule fails a test when taken out.

## Constraints

- No wire change and no server change. No new string unless an existing notice does not fit; say which is used.
- A failing store write must not leave the conversation on screen.

## Verification

- `tests/app/Nx.UI.Tests`, `tests/architecture/Nx.Architecture.Tests`; build `app/Nx.Desktop`.

## Out of scope

- A member who keeps the right but is taken off one conversation (needs a server event; own prompt).
- Pushes to phones (583).
