# 615 — pictures: the media panel follows the room, and previews load, stay and fit in memory

- **Type:** fix
- **Scope:** client (media panel, previews, photo viewer)
- **Depends on:** none
- **Declared paths:**
  - `ui/Nx.UI.ViewModels/Workspace/SharedMedia/**`
  - `ui/Nx.UI.ViewModels/Workspace/Timeline/**` (not `OutgoingMessageSending.cs`)
  - `ui/Nx.UI.ViewModels/Workspace/SessionEvents/RoomSessionEvents.cs`
  - `ui/Nx.UI.ViewModels/Workspace/Connection/**`
  - `ui/Nx.UI.ViewModels/Workspace/State/**`
  - `ui/Nx.UI.ViewModels/Workspace/WorkspaceViewModel.cs`
  - `ui/Nx.UI.Components/Services/ClipboardService.cs`
  - `ui/Nx.UI.Components/Media/**`
  - `ui/Nx.UI.Components/Views/PhotoViewerView.axaml`
  - `tests/app/Nx.UI.Tests/**`

## Findings (read on `origin/master` 9ced957b; nothing was reproduced)

1. **The media panel does not follow the open room.** `RoomSessionEvents.OnSessionMessageReceived` takes a pushed message into the timeline, the viewer and the forwarder, but nobody calls `SharedMedia.Rebuild`. A recalled file keeps its name, thumbnail and "save"; a new file is not listed. `AttachmentActions` refuses only what has ended (`HasEnded`), not what was recalled, and the device cache still has the bytes.
2. **With automatic previews off, a click on a picture does nothing.** `PrimaryAttachmentCardActionAsync` sets `IsAttachmentPreviewLoaded` and `MarkPreviewLoaded` records the id; no download starts, because `Hydrate` gets the same preference as `allowNetworkDownload`. `PrimaryAction_OnUnloadedImage_StillLoadsPreviewOnly` checks only the flag.
3. **A picture whose download failed once stays blank until the app restarts.** `MessageMediaHydrator` remembers failures for the life of the workspace and skips them even when the file is on the device by now. Not repeating at every rebuild is intended (`FailedDownload_IsNotRepeated`).
4. **Copying a picture disposes the shared bitmap.** `ClipboardService.SetImageAsync` has `using` on the bitmap `BitmapDecoder` keeps for that byte array, which the viewer shows and reuses.
5. **The filmstrip of the photo viewer decodes every picture at full size.** `PhotoViewerView.axaml` uses `ByteArrayToBitmapConverter` for 76x76 tiles in a list that is not virtualised; each bitmap lives as long as its row. The media panel already uses `ThumbnailImage` with a decode width.

## Decided

- The panel follows every change of the open room that can alter it: a new file, picture or link from anybody including this member, an edit that adds or removes a link, a recall by push, by this member and by the catch-up after a reconnect. Plain text messages must not rebuild it. Selection and filters survive a rebuild as they do today.
- What was recalled is refused like what has ended: a save, copy or bulk download that is under way when the recall arrives writes nothing. Do it where `HasEnded` is decided, not at each button.
- The click downloads that one picture, whatever the preference says, and shows it. A second click meanwhile starts no second download. When it fails, the "load" state comes back so that the member can try again, and a notice says why, with the texts attachments already use.
- A failed object is skipped only while it is not on the device, and the memory of failures ends when the connection comes back; the visible pictures are then tried again without a click, at most once per reconnect. A failed download is still not repeated by rebuilds.
- Copying leaves the shared bitmap alone. The filmstrip decodes at tile size; the big picture stays as it is.

## Definition of done

- [ ] Panel: each change named above through the session events, with the panel open; a text message causes no rebuild; recall during a running save and a running bulk download writes nothing.
- [ ] Click with previews off: download, shown, double click, failure and retry, cached file.
- [ ] Failed picture: reconnect, cached meanwhile, rebuild without either.
- [ ] Copy twice and view after copying: the bitmap still draws (headless).
- [ ] Filmstrip: headless test that a large picture is decoded at tile size and an undecodable one keeps its placeholder.
- [ ] Each test fails when its production line is reverted.

## Constraints

- No wire or server change. A room that blocks sharing keeps its rules, also for the click of finding 2 (viewing is allowed, saving is not).
- Customer conversations follow the same rules.

## Verification

`Nx.UI.Tests` and `Nx.Architecture.Tests`, plus a build of `app/Nx.Desktop`.

## Out of scope

Media older than the loaded messages, voice messages, BMP previews, video playback. Prompt 614 changes sending and `app/Nx.Shell/Services/Storage`; stay out of those files. Prompt 618 also adds a call to `RoomSessionEvents.cs`.
