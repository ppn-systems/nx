# 403 — File picker: no silent loss, no unbounded read

> **Type:** fix
> **Scope:** app
> **Depends on:** none
> **Declared paths:**
> - `app/Nx.Shell/Platform/*FilePicker*.cs` and new files next to them
> - `ui/Nx.UI.Core/Abstractions/IFilePickerService.cs`, `ui/Nx.UI.Showcase/*FilePicker*.cs`, `ui/Nx.UI.Core/**/*FilePicker*.cs`
> - `ui/Nx.UI.ViewModels/Workspace/Composer/**`: only the call that shows a rejected file
> - `ui/Nx.UI.Core/Localization/**`: only new texts
> - `tests/app/Nx.UI.Tests/**`: only file picker tests and doubles

## Findings

- Verified: `DesktopFilePickerService` has 566 lines and packs folders, checks limits, reads files and measures images.
- Hypothesis: the 50 MB check is skipped when the size is unknown, as with some cloud files on phones; the whole file is then read into memory.
- Hypothesis: when a folder is packed, files after the 200th or above 50 MB are left out without telling the user.
- Hypothesis: every chosen file is copied twice, and an image is fully decoded only to get its size.
- Hypothesis: `PickAttachmentFileAsync` has no caller except tests.

## Tasks

1. Read with a hard limit that also holds for an unknown size. A file above it is rejected with the text the user sees today for a file that is too large.
2. A folder above a limit is rejected as a whole with a clear reason, never sent incomplete.
3. Read a file once, and read the image size without decoding the picture where Avalonia or Skia allows it.
4. Move folder packing into its own class. Remove dead members with their tests.

## Constraints

- The limits come from one place. Entry names in the archive never contain a path outside the folder; links out of the folder are not followed.
- Desktop and mobile keep their present dialogs. Texts in `vi-VN` and `en-US`.

## Definition of done

- [ ] Tests cover: unknown size above the limit, exactly at the limit, folder above each limit, a link out of the folder.
- [ ] Every `Verification` command exits `0` with `0 Warning(s), 0 Error(s)`.

## Verification

```pwsh
dotnet build app/Nx.Desktop/Nx.Desktop.csproj -c Release
dotnet test tests/app/Nx.UI.Tests/Nx.UI.Tests.csproj -c Release --verbosity minimal
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
```

## Out of scope

- Upload itself and other changes of the composer.
