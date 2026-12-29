# 670 — Shared media rows, and the filmstrip follows the picture

- **Type:** refactor and fix (client)
- **Scope:** the shared media panel and the photo viewer
- **Depends on:** nothing. 666 to 669 run at the same time.
- **Declared paths:** `ui/Nx.UI.ViewModels/Workspace/SharedMedia/`, `ui/Nx.UI.ViewModels/Workspace/Rooms/`, `ui/Nx.UI.Components/`, `ui/Nx.UI.Core/Models/`, `tests/app/`

## Findings

- The constructor of `SharedMediaEntryViewModel` has 21 parameters, among them seven callbacks that are the same for every row of a room.
- `ConversationRoomItem.BlocksSharing` and `ShowTitle`: see whether more than one place works the same thing out.
- The filmstrip of the photo viewer does not scroll to the selected photo: opened from an old message, or moved with the arrow keys, the selected tile can be out of sight.
- PR #866 made tiles read only when they are near the visible part. No test shows that a read still waiting is cancelled when its tile goes away or the viewer closes.

## Decided

1. A row takes what it shows (one record, built from the message) and one object with what can be done, shared by all rows of the room. Rows and links use the same constructor.
2. The filmstrip brings the selected tile into sight when the viewer opens and when the selection changes, without a jump when the tile is already visible. A person who scrolls the strip by hand is not pulled back until the selection changes.
3. Tests pin the cancelling of waiting reads. If it does not happen, make it happen.
4. Apart from point 2 a person sees no difference.

## Definition of done

- Headless tests through the view for point 2 (first, last, moved by key, collapsed strip opened later) and point 3.
- With 200 photos, opening the viewer at the oldest one reads only tiles near it, not everything between: a test counts the reads.
- Blocking of sharing still hides or refuses copy, forward, save and download for rows that exist when it is switched on.

## Constraints

- No picture is written to disk unencrypted. Animation follows the reduced-motion setting.

## Verification

`Nx.UI.Tests` in parts, `Nx.Architecture.Tests`.

## Out of scope

The look of the panel, thumbnails made by the server.
