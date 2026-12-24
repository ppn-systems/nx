# 573 — Files can be dropped onto a conversation

> **Type:** feat (chat app, desktop)
> **Scope:** drag and drop of files into the attachment tray, and the same size limit for pasted files
> **Depends on:** may start now. PR 742 (prompt 566) and PR 741 (568), and prompts 572 and 574, add strings to the same resx files: keep edits there additive and merge `origin/master` when asked.
> **Declared paths:**
> - `ui/Nx.UI.Components/Views/ConversationTimelineView.axaml`, `ui/Nx.UI.Components/Views/ConversationTimelineView.axaml.cs`
> - `ui/Nx.UI.Components/Views/Timeline/`
> - `ui/Nx.UI.Components/Services/`
> - `ui/Nx.UI.ViewModels/Workspace/Composer/`
> - `ui/Nx.UI.Core/Models/`, `ui/Nx.UI.Core/Abstractions/`
> - `ui/Nx.UI.Core/Resources/Strings.resx`, `ui/Nx.UI.Core/Resources/Strings.en.resx`
> - `ui/Nx.UI.Core/Localization/LocalizationService.Strings.cs`
> - `app/Nx.Shell/Platform/`, `app/Nx.Shell/ShellApplication.cs`
> - `tests/app/Nx.UI.Tests/`
> - `docs/execution/573-drop-files-into-a-conversation.md`

## Findings (origin/master b7a881ab)

1. There is no drop target in `ui/` or `app/`. Staff who pass on documents from Explorer or Finder must use the picker or copy and paste.
2. What a dropped file needs exists: `ComposerAttachmentTrayViewModel` captures the room at the start (`OpenRoomOrigin`), keeps the order of pastes (`_lastPaste`), stages through `StagePickedFile` and applies the limits of the channel (`RefuseAttachment`). `RefuseAttachment` says nothing about an internal room.
3. Paste has gaps that a drop would share. `ClipboardService.ReadClipboardStorageFileAsync` reads a file of any size into memory; in an internal room one above 50 MB is staged and fails only when it is sent. A folder and a picture that cannot be decoded vanish without a word. The table of file types lacks videos, which the picker's table has (`DesktopFilePickerService.cs`).
4. `_omnichannel.ShowError(OmnichannelAction.Attachment, roomId, text)` shows a refusal above the composer in internal rooms too, and names the other conversation when the room was switched.

## Tasks

1. **One reader** for picked, pasted and dropped storage items in `ui/Nx.UI.Components/Services` (Components cannot reference the shell): the bounded read of `FilePickerReader`, the size check before opening, and one table of file types with the videos. The picker uses it and keeps only its image-size step. It returns the files and what was refused: too large, a folder, unreadable. Delete the copies.
2. **One path in the tray** for paste and drop: room captured at the start, visibility checked there, the present order and exceptions, then `StagePickedFile`. The view hands over a function that reads the items; the view model knows no Avalonia type.
3. **Refusals are said**, for paste and drop, through the way of finding 4. When one action refuses several files, one text covers them and the good files are attached. When the clipboard held files and all were refused, do not go on to its bitmap.
4. **Drop target**: the conversation view (header, messages, composer). Accept only a drag that carries files, while the composer is visible; answer Copy, never Move, because a file manager may delete the source after a Move; leave every other drag alone. Check the visibility again in the tray at the drop. Take the items from the drag data before the first `await`: the platform releases it. A drop attaches and never sends. The typed text stays.
5. While a drag is accepted, a hint covers the conversation ("drop files to attach", with the conversation's name). It takes no pointer input and goes away on leave and drop.
6. Nothing is attached while a dialog, the lock screen or settings cover the conversation, including the dialogs inside the conversation view.

## Definition of done

- Headless tests that inject real drag events with real files: two files in order and nothing sent; over the text box; an offered Copy and Move answers Copy; a text-only drag is not handled; oversee, closed and restricted rooms refuse and stage nothing; a file the channel does not take and one that is too large for it give the channel's text; an internal note; above 50 MB in an internal room beside a good file (use a sparse file); a folder beside a good file; a video keeps its type; a drop under an open dialog and under the lock.
- View-model tests with a gated reader: switching the room during the read attaches to the first room, with draft restoring on; a second drop does not overtake the first.
- The size limit and the folder text are proven for paste as well. The picker's tests stay green.
- Each test fails without the line it covers. If the headless platform cannot show something, say so and name the manual check.

## Constraints

Limits come only from `ChannelCapabilitiesTable`; nothing branches on `ChannelKind` (D15). File names and paths are never logged (D17). Check the drag-and-drop API in the Avalonia version of the repository: `DragEventArgs.DataTransfer`, `DataFormat.File`, `TryGetFiles`. No phone work, no server, wire or migration change. Colours only from theme resources.

## Verification

Build and test `tests/app/Nx.UI.Tests`, build `app/Nx.Desktop`, then `tests/architecture/Nx.Architecture.Tests`. Real dragging on Windows, macOS and Linux needs a person: list it in the PR.

## Out of scope

Zipping a dropped folder, files dragged straight out of Outlook or a browser, dragging files out of Nx, dropping on a row of the conversation list.
