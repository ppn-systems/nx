# 652 — Pictures leave memory when nobody looks at them

- **Type:** perf (client)
- **Scope:** picture bytes in rows, the photo viewer, avatars
- **Depends on:** nothing. Prompts 653 (timeline rebuild and lists) and 654 (start, hidden dialogs) run at the same time; keep edits in `TimelineRowIntake`, `TimelineEntryProjector` and `AppShellView` small.
- **Declared paths:** `ui/Nx.UI.ViewModels/Workspace/`, `ui/Nx.UI.ViewModels/Shell/`, `ui/Nx.UI.Components/Media/`, `ui/Nx.UI.Components/Controls/`, `ui/Nx.UI.Components/Converters/`, `ui/Nx.UI.Components/Views/PhotoViewer*`, `ui/Nx.UI.Storage/`, `ui/Nx.UI.Core/`, `tests/app/`

## Findings

- The desktop app now runs in the tray all day by default, and phones have little memory.
- Picture bytes that were loaded are written back into the cached rows of every visited room (`MessageTimelineViewModel`, `RoomPhotoViewerAdapter`). Nothing limits or removes them.
- `BitmapDecoder` keeps full-size decoded pictures for as long as those bytes live, up to about 50 MB each, and the photo viewer decodes them on the UI thread.
- `AvatarBadgeControl` decodes its picture again every time its bytes are set, so initials flash while scrolling and each switch of section decodes every visible avatar.

## Decided

1. Picture bytes held by rows have one limit in total; the least recently shown rooms lose theirs first. When the app is no longer in front, everything but what is on screen goes. The disk cache gives it back.
2. The viewer keeps a few decoded pictures (the shown one and its neighbours) and decodes off the UI thread; an answer for a picture no longer shown is dropped.
3. Avatars use the shared thumbnail cache and show at once on a hit.

## Definition of done

- Numbers before and after in the PR: bytes held by rows and by decoded pictures after opening 20 photos in 5 rooms, and again after the app left the front.
- Tests on counts, never on time: the limit holds; a room that lost its bytes shows its pictures again when it is opened, offline too when the disk cache has them; forward, save, copy and the viewer work for a picture whose bytes are gone; an avatar scrolled away and back is decoded once.

## Constraints

- Remove code rather than add layers. No compatibility path for an earlier build. A test that only pinned what you replace goes; name it in the PR.
- The findings come from reading code, not from measuring. Check each one first; where it proves wrong or worth nothing, leave the code and say so in the PR.
- D17: nothing that a locked or removed account must not show stays in a cache; empty the new ones where the old were emptied. Recalled and expired pictures leave them too.
- A picture must not blink or change size when it comes back.
- The plausible wrong fix clears bytes that a pending send or an unsaved forward still needs.

## Verification

`Nx.UI.Tests` and `Nx.Architecture.Tests` in full.

## Out of scope

Rebuild cost (653), hidden dialogs (654), the disk cache's own size.
