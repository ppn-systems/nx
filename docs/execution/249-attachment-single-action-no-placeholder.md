# 249 — One click, one action on file attachments: open the file, reveal only from the folder button, and drop the empty document placeholder

> **Coordinator decisions (binding):**
> - Nx is in the dev phase. This prompt changes no wire contract, no schema, no `WireProtocol.Version`. Branch name: `fix/249-attachment-single-action-no-placeholder`. Never rebase: merge `origin/master` into the branch.
> - The executor has no Docker. Every command below runs without Testcontainers; say so in the PR body.
> - Never skip or weaken a test, never add a per-file line-count pin or cap (owner decision, prompt 215). Enforce design with the structural tests listed below only.
> - Never write the abbreviation "Org" (write "Organization"). No `Nx` prefix on new C# type names. No new partial file on `WorkspaceViewModel` or `SocketWorkspaceSession`.
> - Recreate behaviour only: do not copy Zalo branding, icons or exact visuals; keep Nx's own look.
> - Logout must not delete local data; this prompt touches no local-store code.

> **Type:** fix
> **Scope:** `ui/timeline` + `app/shell` platform service (desktop file manager / default-app launch)
> **Depends on:** none
> **Declared paths:**
> - `app/Nx.Shell/Platform/DesktopFilePickerService.cs`
> - `ui/Nx.UI.Core/Abstractions/IFilePickerService.cs`
> - `ui/Nx.UI.Showcase/Fakes/InMemoryFilePickerService.cs`
> - `tests/app/Nx.UI.Tests/ProfileAndRoomDetailsTests.cs` (only `StubFilePickerService`, `:379`)
> - `ui/Nx.UI.ViewModels/Timeline/MessageEntryViewModel.cs`
> - `ui/Nx.UI.ViewModels/Timeline/TimelineEntryProjector.cs`
> - `ui/Nx.UI.ViewModels/Workspace/WorkspaceViewModel.Timeline.cs`
> - `ui/Nx.UI.ViewModels/Workspace/WorkspaceViewModel.RoomModals.cs`
> - `ui/Nx.UI.Components/Controls/AttachmentPreviewControl.axaml`
> - `tests/app/Nx.UI.Tests/AttachmentSingleActionTests.cs` (new)
> - `tests/app/Nx.UI.Tests/VideoAttachmentTests.cs`
> - `tests/architecture/Nx.Architecture.Tests/AttachmentCardStructureTests.cs` (new)

## Context

Owner report (Vietnamese): clicking a downloaded PDF file message makes Windows open TWO File Explorer windows. Screenshot `4.png` also shows a PDF message rendering a large empty grey "stacked pages" placeholder above the file row, which Zalo does not do (Zalo shows only a compact file row with folder and download buttons). Today the big placeholder is the only clickable card for a document and its click does not open the file at all: it runs "reveal in folder". The goal is that one click performs exactly one action: the row or thumbnail opens the file in its default app, and only the folder button reveals it in the file manager (one window). Platform-native calls must stay behind `IFilePickerService`, implemented only in `app/Nx.Shell/Platform`.

## Findings

- Verified: the document placeholder `Button` is bound to `PrimaryAttachmentCardActionCommand` and shown by `ShowDocumentPlaceholderCard` (`ui/Nx.UI.Components/Controls/AttachmentPreviewControl.axaml:57-60`, `ui/Nx.UI.ViewModels/Timeline/MessageEntryViewModel.cs:417`). It is a fixed `Height="172"` canvas drawn from hard-coded grey `Border`s (`AttachmentPreviewControl.axaml:57-107`) and is also shown for images whose bytes are not loaded (`MessageEntryViewModel.cs:417`: `HasAttachment && !ShowRenderedImagePreview && !IsVideoAttachment`).
- Verified: for a non-image, non-video attachment `PrimaryAttachmentCardActionAsync` ends in `this.OpenAttachmentFolderCommand.Execute(null)` (`MessageEntryViewModel.cs:543-547`), so a card click means "reveal in folder", the same action as the folder button (`AttachmentPreviewControl.axaml:163`).
- Verified: that command runs `WorkspaceViewModel.OpenAttachmentFolderAsync` once per click (`ui/Nx.UI.ViewModels/Workspace/WorkspaceViewModel.RoomModals.cs:258-289`), which calls `IFilePickerService.SaveToDownloadsAndRevealAsync` once; nothing in the view layer handles the click twice (`grep Tapped|PointerPressed` in `ui/Nx.UI.Components/Controls` finds only `RichMessageTextControl.axaml.cs:69`, which is text selection). Only one `AttachmentPreviewControl` is instantiated per message (the two usages `ConversationTimelineView.axaml:599` and `:986` are the incoming and outgoing templates).
- Verified: the Windows reveal launches `explorer.exe` with `/select,"<path>"` and `UseShellExecute = true` (`app/Nx.Shell/Platform/DesktopFilePickerService.cs:329-336`), and there is no re-entrancy guard and no way to observe the launch from a test (static `RevealInFileManager`, `:325`).
- Verified: tests only cover the view-model side today (`tests/app/Nx.UI.Tests/MessageActionsAndMentionTests.cs:519-523` asserts one `RevealedFiles` entry after executing the folder command directly); no test clicks the control, and `VideoAttachmentTests.cs:341` asserts `ShowDocumentPlaceholderCard` is false.
- Verified: while `IsAttachmentPreviewLoaded` is false, `PrimaryAttachmentCardActionAsync` returns early after `LoadAttachmentPreview()` for ANY attachment kind (`MessageEntryViewModel.cs:523-527`; `ShowAttachmentLoadButton` is `HasAttachment && !IsAttachmentPreviewLoaded`, `:411`), so with auto-preload off the first click on a PDF is swallowed.
- Suspected (confirm with task 1's test, do not assume): the second Explorer window comes from the platform launch (`UseShellExecute = true` on `explorer.exe /select`, which goes through ShellExecute and can open an extra window) and/or a second launch from a repeat click while the first launch is still resolving. The view-model layer is proven to issue exactly one reveal per click by test A below; if test A already shows two reveals for one click, the cause is in the view layer and the executor must fix that instead and state it in the PR body.

## Tasks

1. **Characterization tests first** in the new `tests/app/Nx.UI.Tests/AttachmentSingleActionTests.cs` (`[Collection("Headless")]`, header, explicit types, `this.` rules as in the sibling tests). Write and run these before changing code, record which fail in the PR body:
   - A `PdfRow_SinglePointerClick_RunsPrimaryActionOnce`: build a `MessageEntryViewModel` for `ChatAttachmentPreview.Create(Guid.NewGuid(), "Ke_Hoach.pdf", "application/pdf", 655360)` with `isAttachmentPreviewLoaded: true`, `openAttachmentFolderCommand` wired to `InMemoryFilePickerService.SaveToDownloadsAndRevealAsync`, host `AttachmentPreviewControl` in a tracked headless `Window` (copy the setup from `VideoAttachmentTests.VideoCard_Renders_PlayGlyph_NotDocumentPlaceholder`, `VideoAttachmentTests.cs:318-350`), find the button by `x:Name`, send ONE `window.MouseDown(center, MouseButton.Left)` then `window.MouseUp(center, MouseButton.Left)` (pattern: `tests/app/Nx.UI.Tests/AgentAvailabilityPanelViewTests.cs:306`), and assert exactly one entry in the fake's `OpenedFiles` and zero in `RevealedFiles` (after task 3-5; before them assert the current reveal count to document the baseline).
   - B `FolderButton_SinglePointerClick_RevealsOnce`: click the folder `Button` (find by `AutomationProperties.Name == entry.OpenFolderTooltip`), assert `RevealedFiles.Count == 1` and `OpenedFiles.Count == 0`.
2. **`IFilePickerService`** (`ui/Nx.UI.Core/Abstractions/IFilePickerService.cs`): add two ABSTRACT members (coordinator rule: no default interface members on service interfaces), with XML docs:
   - `Task<string?> SaveToDownloadsAsync(string suggestedFileName, byte[] data, string? existingLocalPath = null, CancellationToken ct = default);` saves to the user's Downloads folder (or reuses an existing file) WITHOUT revealing.
   - `Task<bool> OpenInDefaultAppAsync(string localPath, CancellationToken ct = default);` opens a local file with the OS default application.
   Implement both explicitly in EVERY implementation. Verified implementations in the tree: `DesktopFilePickerService`, `InMemoryFilePickerService`, and the test stub `StubFilePickerService` in `tests/app/Nx.UI.Tests/ProfileAndRoomDetailsTests.cs:379` (return `Task.FromResult<string?>(existingLocalPath ?? suggestedFileName)` and `Task.FromResult(false)`). `app/Nx.Android` and `app/Nx.iOS` contain no implementation (verified by grep); `Substitute.For<IFilePickerService>()` uses (`RoomPhotoViewerAdapterTests.cs:34`, `SharingBlockedActionsTests.cs:442`) need no change. Re-run `grep -rn "IFilePickerService" --include=*.cs` before finishing; any other implementer is a blocker.
3. **`DesktopFilePickerService`** (`app/Nx.Shell/Platform/DesktopFilePickerService.cs`):
   - Split `SaveToDownloadsAndRevealAsync` into `SaveToDownloadsAsync` (existing body up to `targetPath`) plus the reveal; `SaveToDownloadsAndRevealAsync` calls `SaveToDownloadsAsync` then reveals once.
   - Introduce an internal seam so the launch is observable: an internal constructor overload (keep the public one) taking `Func<ProcessStartInfo, bool> startProcess`; the default implementation does `using Process? p = Process.Start(info); return p is not null;` inside the existing `catch (Exception ex) when (ex is InvalidOperationException or IOException or Win32Exception)` that returns `false`.
   - Add `internal static ProcessStartInfo? BuildRevealStartInfo(string filePath, FileManagerPlatform platform)` and `internal static ProcessStartInfo? BuildOpenStartInfo(string filePath, FileManagerPlatform platform)` with a new internal enum `FileManagerPlatform { Windows, MacOS, Linux }` declared in the same file. Reveal: Windows `explorer.exe` with `Arguments = $"/select,\"{filePath}\""` and `UseShellExecute = false` (CreateProcess, never ShellExecute); macOS `open -R`; Linux `xdg-open` on the parent folder. Open: Windows `FileName = filePath`, `UseShellExecute = true` (the correct way to open a document with its associated app); macOS `open <path>`; Linux `xdg-open <path>`.
   - Add a single-flight guard around the reveal launch (a private `int` field with `Interlocked.CompareExchange`, released in `finally`) so a second reveal requested while one is still launching is dropped, not queued. Replace the static `RevealInFileManager` with an instance method using the seam. Implement `OpenInDefaultAppAsync(path)`: return `false` when `path` is blank or `File.Exists` is false, otherwise one `startProcess` call with `BuildOpenStartInfo`.
4. **`InMemoryFilePickerService`** (`ui/Nx.UI.Showcase/Fakes/InMemoryFilePickerService.cs`): implement both new members, recording `List<string> SavedToDownloads` and `List<string> OpenedFiles`. `SaveToDownloadsAsync` returns `"memory://downloads/" + name` (or the existing path) like the existing reveal fake; `OpenInDefaultAppAsync` returns `true`.
5. **View-model wiring**:
   - `WorkspaceViewModel.RoomModals.cs`: add `private async Task<string?> OpenAttachmentAsync(Guid messageId, Guid objectId, string fileName, byte[]? fallbackInlineBytes, string? existingLocalPath)` next to `OpenAttachmentFolderAsync` (`:258`): same sharing-blocked guard (`IsRoomSharingBlocked`) returning `null`; resolve bytes exactly like `OpenAttachmentFolderAsync` (skip when `existingLocalPath` is set); `SaveToDownloadsAsync`; then `OpenInDefaultAppAsync(savedPath)`; persist the saved path like `OpenAttachmentFolderAsync` does (`_cache.SetSavedAttachmentPath`, `_session.SetSavedAttachmentPathAsync`); return the path. Do NOT reveal.
   - `TimelineEntryProjector.cs`: add a trailing optional parameter `Func<Guid, Guid, string, byte[]?, string?, Task<string?>>? openAttachmentAsync = null` to `Project` (after `seenByLabelOf`), build an `AsyncRelayCommand` exactly like `openFolderCmd` (`:233-247`, update `createdEntry.LocalSavedPath`), and set it through the object initializer on the created entry (next to `EditMessageCommand`), NOT through the constructor argument list.
   - `WorkspaceViewModel.Timeline.cs:75-80`: pass `this.OpenAttachmentAsync` as the new trailing argument.
   - `MessageEntryViewModel.cs`: add `public IRelayCommand? OpenAttachmentCommand { get; init; }` (docs: opens the attachment in its default app). In `PrimaryAttachmentCardActionAsync` (`:520-553`): restrict the load-first early return to images (`if (this.ShowAttachmentLoadButton && this.IsImageAttachment)`), and replace the `OpenAttachmentFolderCommand` branch with: `OpenAttachmentCommand` first, then `DownloadAttachmentCommand`; the primary action must never execute `OpenAttachmentFolderCommand` again. Delete `ShowDocumentPlaceholderCard` and its `[NotifyPropertyChangedFor]` (`:407`, `:415-417`); add `public bool ShowAttachmentPreviewArea => this.ShowRenderedImagePreview || this.ShowVideoCard;` with the matching `[NotifyPropertyChangedFor(nameof(ShowAttachmentPreviewArea))]` on `IsAttachmentPreviewLoaded`.
6. **View** (`AttachmentPreviewControl.axaml`): delete the whole "Document / Cloud Placeholder Canvas" `Button` and its stacked-page `Border`/`Ellipse` art (`:57-107`). Set `IsVisible="{Binding ShowAttachmentPreviewArea}"` on the outer rounded `Border` (`:15`) so an attachment with no thumbnail renders no preview area at all. Make the left part of the file row (badge + name/size/status stack, `:111-155`) a single transparent `Button x:Name="AttachmentOpenRow"` bound to `PrimaryAttachmentCardActionCommand` (`Cursor="Hand"`, `Padding="0"`, `HorizontalContentAlignment="Stretch"`, `AutomationProperties.Name="{Binding AttachmentDisplayFileName}"`); keep the folder and download buttons as siblings in the right column, never nested inside the row button. Keep the image and video card buttons unchanged.
7. **Update `VideoAttachmentTests.cs:341`**: replace `Assert.False(entry.ShowDocumentPlaceholderCard)` with `Assert.True(entry.ShowAttachmentPreviewArea)` (the video card still renders its preview area).
8. **Behaviour tests** in `AttachmentSingleActionTests.cs`, all using `InMemoryFilePickerService` or a `Func<ProcessStartInfo, bool>` counter:
   - A, B from task 1 (final assertions as described).
   - C `PdfWithoutThumbnail_RendersNoPlaceholderOrPreviewArea`: host the control for a PDF entry with `ImageBytes == null`; assert `entry.ShowAttachmentPreviewArea` is false, assert no visual descendant `Button` is bound to a canvas (no descendant `Ellipse`, and no visual with `Height == 172`), assert `AttachmentOpenRow` exists, and assert the outer preview `Border` has `IsVisible == false`.
   - D `PrimaryAction_OnPdf_NeverExecutesFolderCommand_WhenPreviewNotLoaded`: `isAttachmentPreviewLoaded: false`, execute `PrimaryAttachmentCardActionCommand` once; assert `OpenedFiles.Count == 1`, `RevealedFiles.Count == 0`, and the preview was NOT swallowed by `LoadAttachmentPreview`.
   - E `PrimaryAction_OnUnloadedImage_StillLoadsPreviewOnly`: image attachment with `isAttachmentPreviewLoaded: false`; one execution sets `IsAttachmentPreviewLoaded` true and invokes neither `OpenedFiles` nor `RevealedFiles`.
   - F `DesktopFilePickerService_Reveal_StartsExactlyOneProcess_WithoutShellExecute`: construct via the internal constructor with a counting `startProcess`; create a real temp file; call `SaveToDownloadsAndRevealAsync("x.pdf", [1], existingLocalPath)` once; assert the counter is 1. Use the Windows `BuildRevealStartInfo` result to assert `FileName == "explorer.exe"`, `Arguments == "/select,\"<path>\""`, `UseShellExecute == false`.
   - G `DesktopFilePickerService_ConcurrentReveal_SecondCallIsDropped`: `startProcess` blocks on a `ManualResetEventSlim`; start reveal 1 as a task, call reveal 2 while 1 is parked (poll `ManualResetEventSlim`, no `Thread.Sleep`/`Task.Delay` timing waits, owner rule from prompt 203), release; assert the counter is 1.
   - H `DesktopFilePickerService_OpenInDefaultApp_StartsOneProcess_ForExistingFileOnly`: existing file gives `true` and counter 1; missing file gives `false` and counter unchanged; assert Windows `BuildOpenStartInfo` has `UseShellExecute == true` and `FileName == path`.
   - I `Workspace_PdfPrimaryAction_OpensOnce_RevealsNever_FolderButtonRevealsOnce`: reuse the showcase flow from `MessageActionsAndMentionTests.cs:490-525` (send a PDF through the in-memory picker), execute `PrimaryAttachmentCardActionCommand` once and assert `picker.OpenedFiles` has 1 and `picker.RevealedFiles` has 0 and `picker.SavedToDownloads` has 1; then execute `OpenAttachmentFolderCommand` once and assert `RevealedFiles` has 1 and `OpenedFiles` still 1.
9. **Architecture tests** in the new `tests/architecture/Nx.Architecture.Tests/AttachmentCardStructureTests.cs` (read files via `RepositoryLayout.Root`, pattern `MessageAreaVisualStructureTests.cs:12-24`). They must fail if the removed code returns:
   - `AttachmentPreviewControl_HasNoDocumentPlaceholderCanvas`: the `.axaml` text must not contain `ShowDocumentPlaceholderCard`, `<Ellipse`, or `Height="172"` on a non-video element (exactly one `Height="172"` remains, on `x:Name="VideoCard"`), and must contain `x:Name="AttachmentOpenRow"` exactly once.
   - `MessageEntryViewModel_DoesNotDeclareDocumentPlaceholder`: `MessageEntryViewModel.cs` must not contain `ShowDocumentPlaceholderCard`.
   - `PrimaryAttachmentCardAction_DoesNotExecuteFolderCommand`: slice the body of `PrimaryAttachmentCardActionAsync` out of `MessageEntryViewModel.cs` (from the method name to the next `private async Task<bool> TryOpenVideoAsync`) and assert it does not contain `OpenAttachmentFolderCommand`.
   - `ViewLayer_DoesNotLaunchProcessesDirectly`: no `.cs` or `.axaml` under `ui/Nx.UI.Components`, `ui/Nx.UI.ViewModels`, `ui/Nx.UI.Core` contains `Process.Start` or `explorer.exe`; and `explorer.exe` appears in `app/Nx.Shell/Platform/DesktopFilePickerService.cs` only together with `UseShellExecute = false` (assert the file does not contain a `UseShellExecute = true` within 3 lines after the `explorer.exe` literal).
   - `DesktopFilePickerService_RevealIsSingleFlight`: the file contains `Interlocked.CompareExchange` and exactly one call site of `Process.Start(` (the seam default).

## Constraints

- Follow `avalonia-client`, `csharp-aot`, `testing`, `do-not-do`, `review-gates`: 2-line Apache header on new files, explicit types (no `var`), `this.` on instance members, no `Nx` type prefixes, warnings are errors, `ConfigureAwait(true)` on UI-thread awaits like the surrounding code.
- Native calls (`Process`, file manager, default-app launch) live only in `app/Nx.Shell/Platform`; ViewModels and Components talk to `IFilePickerService` only.
- The plausible wrong fix is to hide or debounce the second window with a `Task.Delay` or a click-time cooldown in the ViewModel, or to keep the card click bound to `OpenAttachmentFolderCommand`. Both leave "click the file" meaning "reveal", which is the owner's complaint. Do not do either.
- Do not make the placeholder conditional or smaller: remove it. Do not add a generic file-type icon canvas.
- Do not touch `ShowAttachmentLoadButton` semantics (`SettingsViewModelTests.cs:416` depends on it); only the early-return in the primary action is restricted to images.
- Do not add any wire packet, contract, migration or localization key (no new visible text; the existing `AttachmentOpenFolderTooltip`/`AttachmentDownloadTooltip` strings are reused). Do not edit `Nx.UI.Tests.cs`, `Nx.Shell.cs`, `ChatMessageItem.cs`, or any other file outside `Declared paths`; if a required edit is outside, stop and file a blocker issue.
- Logout must not delete local data: nothing here deletes files. `SaveToDownloadsAsync` never overwrites an existing file (reuse `BuildUniqueFilePath`).

## Definition of done

- [ ] `AttachmentSingleActionTests.PdfRow_SinglePointerClick_RunsPrimaryActionOnce` passes: one pointer down+up on `AttachmentOpenRow` yields `InMemoryFilePickerService.OpenedFiles.Count == 1` and `RevealedFiles.Count == 0`.
- [ ] `FolderButton_SinglePointerClick_RevealsOnce` passes: one click on the folder button yields `RevealedFiles.Count == 1` and `OpenedFiles.Count == 0`.
- [ ] `DesktopFilePickerService_Reveal_StartsExactlyOneProcess_WithoutShellExecute` and `DesktopFilePickerService_ConcurrentReveal_SecondCallIsDropped` pass: the process-start counter is exactly 1 and the Windows reveal `ProcessStartInfo` has `UseShellExecute == false`.
- [ ] `PdfWithoutThumbnail_RendersNoPlaceholderOrPreviewArea` passes: no preview `Border` is visible and `ShowAttachmentPreviewArea` is false for a PDF without bytes; the file row (`AttachmentOpenRow`, folder button, download button) is still present.
- [ ] `PrimaryAction_OnPdf_NeverExecutesFolderCommand_WhenPreviewNotLoaded` passes (first click on a PDF opens it even when auto-preload is off).
- [ ] The five `AttachmentCardStructureTests` pass and would fail if `ShowDocumentPlaceholderCard`, the stacked-page canvas, a `Process.Start` outside `app/Nx.Shell/Platform`, `UseShellExecute = true` on `explorer.exe`, or `OpenAttachmentFolderCommand` inside the primary action came back.
- [ ] The existing `MessageActionsAndMentionTests` (folder command reveals once, `:519-523`), `VideoAttachmentTests` and `SettingsViewModelTests` still pass unmodified except `VideoAttachmentTests.cs:341`.
- [ ] All verification commands exit `0` with `0 Warning(s), 0 Error(s)`; the PR body states which of the task 1 tests failed before the fix, and that the second-window cause was confirmed or narrowed to the platform launch (and that no Windows machine was available to reproduce it).

## Verification

```pwsh
# Run sequentially, never in parallel; target .csproj files directly.
dotnet build ui/Nx.UI.Components/Nx.UI.Components.csproj -c Release
dotnet build app/Nx.Shell/Nx.Shell.csproj -c Release
dotnet test tests/app/Nx.UI.Tests/Nx.UI.Tests.csproj -c Release --verbosity minimal --filter "FullyQualifiedName~AttachmentSingleActionTests|FullyQualifiedName~VideoAttachmentTests|FullyQualifiedName~MessageActionsAndMentionTests|FullyQualifiedName~SettingsViewModelTests"
dotnet test tests/app/Nx.UI.Tests/Nx.UI.Tests.csproj -c Release --verbosity minimal
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
```

## Out of scope

- The "Media storage" right panel (Photos/Videos, Files, Links tabs, filters, wider panel, date grouping): separate prompts.
- Any change to image thumbnails, the photo viewer, or video playback (`VideoPlaybackService`); the video card keeps its play-glyph canvas.
- Android/iOS heads: no `IFilePickerService` implementation exists there today.
- Download-button behaviour (`DownloadAttachmentCommand`, Save dialog) and the sharing-blocked policy.
- Localization, theme resources (`Nx.AttachmentPreviewCanvasBg` stays, still used by the image/video area), and any wire contract or schema change.
