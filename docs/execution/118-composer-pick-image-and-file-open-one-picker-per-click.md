# 118 — Composer "Gửi hình ảnh" / paperclip open the OS file picker twice: remove the cancel-fallback second picker

> **Type:** fix
> **Scope:** `client/ui` — `WorkspaceViewModel.RoomModals.cs` (`PickAndSendImageAsync`, `PickAndSendFileAsync`), the in-memory picker fake used by tests, and one new test file in `tests/app/Nx.UI.Tests`. No wire, contract, resx, axaml or host-composition change.
> **Depends on:** none. Prompt 114 (`refactor/114-remove-dead-client-code-and-unused-resx-keys`) deletes dead client code; if it removes or renames `IFilePickerService.PickAttachmentFileAsync` first, rebase and drop the corresponding hunk.
> **Branch:** `fix/118-composer-pick-image-and-file-open-one-picker-per-click`
> **Migration:** none. **Contracts / wire:** none (`WireProtocol.Version` unchanged). **New packages:** none.
> **Commit read:** `origin/master` at `16c33b7e751cb3223cfc176b382f22f0376843474081b55c17a737e10b2aa988` (every `path:line` is `git show origin/master:<path>`; the working tree lags master).
> **Declared paths:**
> - `ui/Nx.UI.ViewModels/Workspace/WorkspaceViewModel.RoomModals.cs`
> - `ui/Nx.UI.Showcase/Fakes/InMemoryFilePickerService.cs` (only: call counters / optional gate, Task 1)
> - `tests/app/Nx.UI.Tests/ComposerFilePickerInvocationTests.cs` (new)
> - `docs/execution/118-composer-pick-image-and-file-open-one-picker-per-click.md`
>
> Not declared, do not edit: `WorkspaceViewModel.cs`, `WorkspaceViewModel.Timeline.cs` (both exactly at their architecture line caps), `tests/architecture/**`, `app/Nx.Shell/Platform/DesktopFilePickerService.cs`, `ui/Nx.UI.Core/Abstractions/IFilePickerService.cs`, `ConversationTimelineView.axaml(.cs)`, `ui/Nx.UI.Core/Resources/Strings*.resx`, `contracts/**`, every `.csproj`, existing test files.

## Context

Owner report (Windows desktop): clicking the "Gửi hình ảnh" button in the composer toolbar opens the OS picker, and the user has to close **two** picker windows before the composer is usable again.

## Findings

Verified (commit above):

1. The button: `ConversationTimelineView.axaml:1376-1378` — `Button Command="{Binding PickAndSendImageCommand}"` with tooltip `L.ComposerAttachImageTooltip`, whose text is "Gửi hình ảnh" (`ui/Nx.UI.Core/Resources/Strings.resx:1239-1240`). It is bound by `Command` only; there is no `Click`/`Tapped`/`PointerPressed` handler on it, and `ConversationTimelineView.axaml.cs` has no picker code (its handlers are `AttachedToVisualTree` `:40`/`:47` and `DataContextChanged` `:41`/`:82`, none touching pickers). Two other buttons bind the same command and are mutually exclusive tiles, not parallel handlers: `:1973-1975` (shown when `!CanSendMessage`) and `:2246` (the "add more" tile in the pending-attachment strip). The paperclip/folder buttons: `:1410` (`PickAndSendFileCommand`), `:1421` (`PickAndSendFolderCommand`), plus `:1961`, `:2019`, `:2029`.
2. **Root cause.** `WorkspaceViewModel.RoomModals.cs:72-96` (`PickAndSendImageAsync`): it first calls `_filePickerService.PickImagesAsync(ct)` (`:79`, multi-select), and when that returns **zero** files it calls `_filePickerService.PickImageAsync(ct)` (`:80-82`) — a second picker. On Windows `DesktopFilePickerService` implements both as a real `StorageProvider.OpenFilePickerAsync` call (`app/Nx.Shell/Platform/DesktopFilePickerService.cs:40-48` -> `PickImagesCoreAsync` -> `storage.OpenFilePickerAsync` at `:107`). The first picker returning zero files is exactly "user cancelled / closed it" (also: every selected file unreadable, `ReadMultipleStorageFilesAsync`), so the user must close/cancel **two** pickers. The fallback is dead as a fallback: both calls hit the same OS API; it only turns every cancel into a second dialog.
3. **Same defect on the paperclip.** `RoomModals.cs:98-121` (`PickAndSendFileAsync`) calls `PickAttachmentFilesAsync` then, on empty, `PickAttachmentFileAsync` (`:108`); `DesktopFilePickerService.cs:56-61` both end in `OpenFilePickerAsync` (`:124`). `PickAndSendFolderAsync` (`RoomModals.cs:123-135`) has one call and is correct. The contact-card and snip buttons do not use `IFilePickerService`. There is a single composer view (`ConversationTimelineView.axaml`), shared by internal chat and omnichannel, so there is no second copy of the bug.
4. Not the cause (checked): no event/interaction subscription exists for picking — `git grep` of `PickImage|OpenFilePicker|PickAndSend` over `ui app client` finds only the VM command bodies, `DesktopFilePickerService`, `InMemoryFilePickerService` and the axaml `Command=` bindings; so re-attach / DataContext change cannot add a second subscriber. The VM-side callers `ProfileModalViewModel.cs:381`, `WorkspaceViewModel.cs:152-153` call `PickImageAsync` once each and are correct.
5. Re-entrancy guard: both commands are `[RelayCommand(AllowConcurrentExecutions = false)]` (`RoomModals.cs:71`, `:98`), so the bound `Button` is disabled while a picker is open. Whether a programmatic `ExecuteAsync` while running also opens nothing is **not pinned by any test** (Task 3 verifies empirically).
6. Test infrastructure: `InMemoryFilePickerService` (`ui/Nx.UI.Showcase/Fakes/InMemoryFilePickerService.cs:16`) returns immediately and records **no call counts**, and its `PickImageAsync` returns `NextImages[0]` (`:34-38`) so it would hide the double call (an empty `NextImages` returns null from both). Existing tests drive `ws.PickAndSendImageCommand.ExecuteAsync(null)` with this fake (`tests/app/Nx.UI.Tests/MessageActionsAndMentionTests.cs:534`, `MessageMediaHydrationTests.cs:168`, `CacheFirstWorkspaceTests.cs:125`) and must keep passing. Headless Avalonia infrastructure exists (`HeadlessWorkspaceViewTests.cs:425-455`: `AvaloniaHeadlessPlatform`, `ForceRenderTimerTick`, `HeadlessWindows.Track`, `ConversationTimelineView` found via `GetVisualDescendants`).
7. Line caps: `WorkspaceViewModelStructureTests.cs:33` caps `WorkspaceViewModel.RoomModals.cs` at 298 lines and the file is **exactly 298** now; `:35-36` cap `Timeline.cs` (360) and `WorkspaceViewModel.cs` (1205). The fix deletes lines; never raise a cap. `MeasuredRelayCommands = 53` (`:22`) must not change (no command added or removed).

Suspected: none that affects the fix. A Windows-only secondary effect (the second dialog appearing even when the first returned files) is ruled out: with files the early path at `RoomModals.cs:86-89` stages them and never calls the second picker.

## Tasks

1. **Characterization test first** (commit alone; it must pass on master except where noted). Extend `InMemoryFilePickerService` with `int PickImagesCalls`, `PickImageCalls`, `PickAttachmentFilesCalls`, `PickAttachmentFileCalls`, `PickFolderCalls` (incremented in the matching methods; no behaviour change) and an optional `TaskCompletionSource? Gate` that each pick awaits when set. In new `ComposerFilePickerInvocationTests.cs` (use `FakeTimeProvider`, `ShowcaseWorkspaceSession`, `SynchronousUIDispatcher`, the construction pattern of `MessageActionsAndMentionTests.cs:483-495`) add: (a) picker returns files -> `PickImagesCalls == 1`, `PickImageCalls == 0`, files staged in `PendingAttachments`; (b) **cancel** (empty `NextImages`) -> expect `PickImagesCalls == 1` and `PickImageCalls == 0` (this assertion FAILS on master: it measures 1 + 1 — commit it as the red test); same pair for `PickAndSendFileCommand`; (c) folder -> `PickFolderCalls == 1`.
2. **Fix.** In `RoomModals.cs` delete the `if (files.Count == 0) { ... single fallback ... return; }` block from `PickAndSendImageAsync` and from `PickAndSendFileAsync`; keep the `for` staging loop (an empty list stages nothing). Result: exactly one `OpenFilePickerAsync` per click. Do not touch `DesktopFilePickerService` or the interface (leaving `PickAttachmentFileAsync` unused by the composer is deliberate; removing it is prompt 114 territory). The file must end shorter than 298 lines.
3. **Re-entrancy.** In tests set `Gate`, start `PickAndSendImageCommand.ExecuteAsync(null)` (do not await), assert `PickImagesCalls == 1` and `PickAndSendImageCommand.CanExecute(null) == false`, call `ExecuteAsync(null)` a second time and assert `PickImagesCalls` is still 1, then complete the gate and await both. Same for the file command. If the second `ExecuteAsync` does start a second picker (CommunityToolkit only guards `Execute`/`CanExecute`), add an explicit guard in the same methods (a private `volatile int`/`bool` flag set before the first `await`, cleared in `finally`) and keep the file under 298 lines; extract the shared guard into a tiny private helper rather than duplicating it.
4. **View scenarios (headless).** One headless test: mount the shell/workspace view as in `HeadlessWorkspaceViewTests.cs:425-452`, find the "Gửi hình ảnh" `Button` (`ToolTip.Tip` / `AutomationProperties.Name == loc.ComposerAttachImageTooltip`), raise its `Click`/invoke its command, assert `PickImagesCalls == 1`; then remove the view from the window and re-add it (detach/re-attach) and click again -> total 2; then replace `view.DataContext` with a second `WorkspaceViewModel`-bearing shell and back, click -> exactly +1 each time. If the headless click cannot be driven deterministically, assert via `button.Command.Execute(null)` after `ForceRenderTimerTick` — never `Task.Delay`/sleep.
5. Run the existing tests that call `PickAndSend*Command` (Verification) and confirm they still pass unchanged.

## Constraints

- Skills: `avalonia-client` (ViewModels never reference Avalonia controls; platform services behind `IFilePickerService`), `testing`, `do-not-do`, `review-gates`, `csharp-aot` (no reflection, warnings as errors).
- Most plausible wrong fix: guarding in the view (`Click` flag, debounce, `Task.Delay`) or in `DesktopFilePickerService`. The defect is the two sequential calls in the command; fix it there. Do not make the picker "remember" cancel state.
- Never raise or edit any cap in `WorkspaceViewModelStructureTests.cs`; do not add a `[RelayCommand]` or `[ObservableProperty]`.
- No resx change. If you nevertheless touch a key, it must exist in both `Strings.resx` and `Strings.en.resx`.
- Tests: deterministic (`TaskCompletionSource` gates, `FakeTimeProvider`), no `Task.Delay`/sleep. Test types carry no `Nx` prefix.

## Definition of done

- `PickAndSendImageCommand.ExecuteAsync` with an empty `NextImages` (user cancel) leaves `InMemoryFilePickerService.PickImagesCalls == 1` and `PickImageCalls == 0`; with two images it stages 2 `PendingAttachments` and leaves the same counts.
- `PickAndSendFileCommand.ExecuteAsync` with an empty `NextFiles` leaves `PickAttachmentFilesCalls == 1` and `PickAttachmentFileCalls == 0`.
- `PickAndSendFolderCommand` leaves `PickFolderCalls == 1`.
- While the gate is held, a second `ExecuteAsync` on the image (and file) command leaves the call counter at 1 and `CanExecute(null) == false`; after the gate completes `CanExecute(null) == true` and a new click makes the counter 2.
- Headless: one click on the "Gửi hình ảnh" button = +1 `PickImagesCalls`, before detach, after detach/re-attach, and after switching `DataContext` and back.
- `WorkspaceViewModel.RoomModals.cs` has < 298 lines; `WorkspaceViewModelStructureTests` passes with no edit to that file.
- Existing `MessageActionsAndMentionTests`, `MessageMediaHydrationTests`, `CacheFirstWorkspaceTests` pass unchanged. Build has 0 warnings.

## Verification

Sequential, never `Nx.sln`:

```
git fetch origin master
dotnet build ui/Nx.UI.ViewModels/Nx.UI.ViewModels.csproj -c Release -p:EnableSourceLink=false -p:EnableSourceControlManagerQueries=false
dotnet test tests/app/Nx.UI.Tests/Nx.UI.Tests.csproj -c Release -p:EnableSourceLink=false -p:EnableSourceControlManagerQueries=false --filter "FullyQualifiedName~ComposerFilePickerInvocation|FullyQualifiedName~MessageActionsAndMention|FullyQualifiedName~MessageMediaHydration|FullyQualifiedName~CacheFirstWorkspace|FullyQualifiedName~HeadlessWorkspaceView"
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release -p:EnableSourceLink=false -p:EnableSourceControlManagerQueries=false --filter "FullyQualifiedName~WorkspaceViewModelStructure"
```

## Out of scope

- Removing now-unused `IFilePickerService.PickAttachmentFileAsync` (and the single-file `PickImageAsync` composer use) — prompt 114 / follow-up.
- Mobile picker implementations, drag-and-drop, paste-image, picker file-type filters, contact-card and snip buttons.
- Any change to `DesktopFilePickerService` (cancel handling there is correct).

## Owner questions

1. Is the multi-select picker the wanted behaviour for "Gửi hình ảnh" (current) rather than single-select? Default: keep multi-select.
