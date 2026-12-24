# 579 — An empty file is refused at once, and one add takes a bounded number of files

> **Type:** fix (client, composer)
> **Scope:** picking, pasting and dropping files into a conversation
> **Depends on:** PR 747 (prompt 573), merged. Prompts 572 and 574 also add strings: keep both sides when you merge.
> **Declared paths:**
> - `ui/Nx.UI.Components/Services/StorageItemReader.cs`
> - `ui/Nx.UI.Core/Models/AttachmentBatch.cs`
> - `ui/Nx.UI.Core/Resources/`
> - `ui/Nx.UI.Core/Localization/LocalizationService.Strings.cs`
> - `ui/Nx.UI.ViewModels/Workspace/Composer/`
> - `app/Nx.Shell/Platform/DesktopFilePickerService.cs`
> - `app/Nx.Shell/ShellApplication.cs`
> - `tests/app/Nx.UI.Tests/`
> - `docs/execution/579-empty-and-too-many-files.md`

## Findings (origin/master 17aac1ca, by reading)

1. The server refuses a file of 0 bytes (`StorageDomainPolicy`, `sizeBytes <= 0`). `StorageItemReader.ReadAsync` accepts it, so it is staged, and the member learns only after sending, through a failed message that no retry can cure.
2. A file above 50 MB is never held in memory, but nothing bounds how many files one add reads. Selecting or dropping a folder's worth of files reads all of them into memory before the first is shown; 100 files of 40 MB are 4 GB, which ends the app, and with it the text being written.
3. The three ways in (picker, paste, drop) share `StorageItemReader`; the picker says a refusal through `DesktopFilePickerService.ReadPickedAsync`, paste and drop through `ComposerAttachmentTrayViewModel.StageFiles`. A flag that only one of them says is a file that vanishes silently.

## Decided

- One add takes at most 30 files and at most 200 MB together. What is within the limits, in the order given, is attached; the rest is refused with one text. This is not a limit on what a member can send: they add again.
- The tray of one room holds at most 30 files. Files added beyond that are refused with the same text.

## Tasks

1. Refuse an empty file with a text of its own (vi: "Tệp trống nên chưa đính kèm.", en: "The file is empty, so it was not attached."), by all three ways in. A file whose size is not told by the platform and turns out empty after reading is refused as well.
2. Apply the limits before a file is read whenever its size is known, so that the memory is never used. A file that alone breaks the total is skipped and the later ones that fit are still taken or not: choose one, keep it simple, and state it in the summary comment of the reader.
3. The limit text names both numbers from the constants (vi: "Mỗi lần chỉ đính kèm tối đa {0} tệp, tổng cộng {1} MB. Các tệp còn lại chưa được đính kèm."), by all three ways in.
4. A screenshot or pasted picture into a full tray is refused with the same text, never dropped silently.
5. Files put back after a send that did not go (`Restore`) and files of a restored draft are never refused, even when that leaves more than 30.

## Definition of done

- For picker, paste and drop, each through its own path and not only the reader: an empty file is refused with its text while the other files of the same add are attached; the 31st file and the file that breaks 200 MB are refused with the limit text; one add with several kinds of refusals says each once.
- A test shows that a file beyond the limit is not opened when its size is known, with sizes from a fake storage item rather than real memory.
- Leaving out any single condition or any one way in fails a test. Both languages have the texts.
- Restoring after a failed send keeps every file.

## Constraints

- The 50 MB limit, the channel rules of customer conversations and the order of adds stay as they are.
- No wire or server change.

## Verification

- `tests/app/Nx.UI.Tests`, `tests/architecture/Nx.Architecture.Tests`, build of `app/Nx.Desktop`; mobile heads are built by CI only.

## Out of scope

- Streaming uploads from disk, packing dropped folders, disposing of storage items.
