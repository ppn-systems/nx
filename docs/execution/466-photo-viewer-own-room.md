# 466 — The photo viewer acts on its own room

> **Type:** fix
> **Scope:** ui
> **Depends on:** PR #613 (on `master`)
> **Declared paths:**
> - `ui/Nx.UI.ViewModels/Workspace/SharedMedia/**`, `ui/Nx.UI.ViewModels/Workspace/Timeline/**`
> - `ui/Nx.UI.Components/Views/PhotoViewerView.axaml*`, `ui/Nx.UI.Components/Windows/PhotoViewerWindow*`
> - `tests/app/**`

## Findings

On the desktop the photo viewer is a window of its own and stays open while the main window shows another room. #613 made its copy and save use the room the viewer was opened from (`RoomPhotoViewerAdapter._viewerRoomId`). The rest still asks for the active room:

- `ToggleLikeAsync` sends the reaction with `_room.ActiveRoomId` and the message id of the first room. The server refuses it, and `LikeOf(ReactionsOf(active room, message))` then shows the count as 0 and "not liked".
- `ShareMessage` looks for the message in the active room, finds nothing and does nothing.
- `DownloadBytesAsync`, used when the member moves to a picture that is not loaded yet, looks in the active room as well: the picture stays empty.
- A failed reaction in the viewer is told in the main window's notice, although the viewer has a notice of its own since #613.

Reproduce each with a two-room test before you change it.

## Tasks

1. Every action of the viewer uses the room it was opened from: like, forward, loading a picture, and what follows from them (reactions in the timeline and in the list).
2. After a refusal the like count shows what it was before.
3. Failures of viewer actions are told in the viewer while it is open, otherwise in the main window.
4. A picture whose message was recalled, removed or expired while the viewer is open can no longer be copied, saved, forwarded or liked, and the viewer no longer shows it.
5. When the room itself is gone (left, removed, signed out), the viewer closes. Check that this works today; test it.

## Constraints

- The sharing block is that of the viewer's room.
- Do not add a second lookup of messages by room; use what the timeline has.
- No behaviour change on phones, where the viewer covers the room.

## Definition of done

- [ ] Two-room tests for like (accepted and refused), forward, a picture loaded later, and the notice.
- [ ] Tests for recall, removal and expiry with the viewer open.
- [ ] Every `Verification` command exits `0`.

## Verification

```bash
dotnet build app/Nx.Desktop/Nx.Desktop.csproj -c Release
dotnet test tests/app/Nx.UI.Tests/Nx.UI.Tests.csproj -c Release --verbosity minimal
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
```

## Out of scope

- Opening and saving files on phones (prompt 465), sender names (PR #608).
