# 464 — A file that could not be loaded is never saved

> **Type:** fix
> **Scope:** ui, app
> **Depends on:** none
> **Declared paths:**
> - `ui/Nx.UI.ViewModels/Workspace/**`
> - `ui/Nx.UI.Core/Abstractions/**`, `ui/Nx.UI.Core/Localization/**`, `ui/Nx.UI.Core/Resources/**`
> - `app/Nx.Shell/Platform/**`, `app/Nx.Shell/Services/Storage/**`
> - `ui/Nx.UI.Components/Views/**` only where a view shows a notice
> - `ui/Nx.UI.Showcase/**`, `tests/app/**`

## Findings

- `Timeline/AttachmentActions.PayloadAsync`: when the download gives no bytes, it falls back to `Encoding.UTF8.GetBytes(fileName)`. "Save", "open" and "show in folder" then write a file that holds only its own name, for example a `.pdf` of 20 bytes, and report success.
- The path of that broken file is remembered (`Remember`, also in the local store), so each later "open" opens the broken file and never downloads again.
- A second way to a broken file: with a remembered path, `RevealAsync` and `OpenAsync` pass an empty array. `DesktopFilePickerService.SaveToDownloadsAsync` writes the data when the remembered file is gone. If the member deleted or moved the file, the next "open" makes a file of 0 bytes and remembers it.
- `DownloadObjectAsync`, `RoomPhotoViewerAdapter.SaveAsync` and `CopyPhotoAsync` do nothing at all when no bytes come back: no file, no message. A download that throws leaves the command without a message as well (check where the exception goes).
- The bulk download in `SharedMedia/RoomSharedMediaViewModel.BulkDownloadAsync` clears the selection whatever happened.
- `SaveFileWithPathAsync` returns the suggested file name, not a path, where the platform gives no local path; it is remembered as a path.

## Tasks

1. No action writes a file unless it has the real bytes of the attachment. Remove the file-name fallback. An attachment of 0 bytes stays possible only if its known size is 0.
2. A remembered path is used only while the file exists; otherwise the attachment is downloaded again. Files that earlier builds broke are not trusted: decide how to tell them (the size in the attachment is known) and say it in the PR.
3. Only a real local path is remembered.
4. Each failed save, open, reveal, copy or download tells the member, with the reason where the client has one (no connection, refused, no longer there), through the notice the timeline already uses. In the photo viewer, which is a window of its own on desktop, the notice is visible in that window. Cancelling the save dialog is not a failure.
5. In a bulk download the items that failed stay selected and one notice says how many.
6. A write that fails half-way (disk full) leaves no file that looks complete.

## Constraints

- Sharing-blocked rooms: every check of `IsBlocked` stays, also after the download.
- No file name, path or object id in logs.
- Executables from a chat are still never started, only shown in the folder.
- Reuse `ActionNotice` and existing texts where one fits; new texts in both languages.

## Definition of done

- [ ] Tests that fail on `master`: download gives null, gives an empty array, throws; for save, open, reveal, photo save and copy: nothing is written or remembered and a notice is shown.
- [ ] A test for a remembered file that is gone, and one for a remembered file of the wrong size.
- [ ] A test that a cancelled dialog shows no notice, and one for a bulk download with one failure among three.
- [ ] Every `Verification` command exits `0`.

## Verification

```bash
dotnet build app/Nx.Desktop/Nx.Desktop.csproj -c Release
dotnet test tests/app/Nx.UI.Tests/Nx.UI.Tests.csproj -c Release --verbosity minimal
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
```

## Out of scope

- Uploads, avatars, the download itself (tickets, cache), and PR #608 (sender names) and prompt 461 (tests of the timeline views), which run beside this one.
