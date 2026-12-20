# 299 — Give every page of the right-hand details panel one shared width

> **Type:** fix
> **Scope:** `ui/workspace` (details drawer host width; client-side only, no wire change)
> **Depends on:** none
> **Declared paths:**
> - `ui/Nx.UI.ViewModels/Workspace/DetailsPaneWidths.cs`
> - `ui/Nx.UI.Components/Views/WorkspaceView.axaml.cs`
> - `tests/app/Nx.UI.Tests/DetailsPaneWidthsTests.cs`
> - `tests/app/Nx.UI.Tests/DetailsPaneWidthHeadlessTests.cs`
> - `tests/app/Nx.UI.Tests/ConversationDetailsActionRowHeadlessTests.cs`
> - `tests/app/Nx.UI.Tests/SharedMediaStorageHeadlessTests.cs`
> - `tests/app/Nx.UI.Tests/SharedMediaMultiSelectHeadlessTests.cs`
> - `tests/app/Nx.UI.Tests/SharedMediaItemMenuHeadlessTests.cs`
> - `tests/architecture/Nx.Architecture.Tests/SharedMediaStorageStructureTests.cs`

## Context

Owner bug report (desktop, 1920 px window): the right-hand panel is about 340 px wide on the group-info page ("Thông tin nhóm") but about 400 px wide on the storage page ("Kho lưu trữ", reached through "Xem tất cả"), so the timeline column jumps narrower when navigating. Owner: both must be the same width. The cause is deliberate but wrong: prompt 250 made the drawer width depend on the active sub-pane. This prompt makes the width independent of the sub-pane, with one constant as the only source. Compact (mobile) layout and the mid-size-window behaviour stay as they are. Client-side only; no packet, no localization, no AXAML change.

## Findings

- Verified: the only width source for the drawer is the host `Border x:Name="DetailsPaneHost"`, which has no `Width` in XAML (`ui/Nx.UI.Components/Views/WorkspaceView.axaml:511-517`) and sits in an `Auto` grid column (`WorkspaceView.axaml:14`, `ColumnDefinitions="Auto,Auto,*,Auto"`). The code-behind sets it on every layout pass: `this.DetailsPaneHost.Width = DetailsPaneWidths.Resolve(_workspace?.DetailsDrawer.SubPane ?? DetailsSubPane.Overview, this.Bounds.Width);` (`WorkspaceView.axaml.cs:291`). On compact layouts it is `double.NaN` and spans columns 1-3 (`WorkspaceView.axaml.cs:307-309`).
- Verified: `DetailsPaneWidths` has `Overview = 340`, `MediaStorage = 400`, `LegacyMinimum = 292`, `WideHostThreshold = 1100`, and `Resolve(DetailsSubPane, double)` returns `LegacyMinimum` below the threshold, else `MediaStorage` for `PhotosVideos`/`Files`/`Links` and `Overview` for every other sub-pane (`ui/Nx.UI.ViewModels/Workspace/DetailsPaneWidths.cs:9-33`). That sub-pane switch is the bug.
- Verified: `WorkspaceView` re-runs the layout whenever `DetailsDrawer.SubPane` changes, through `OnDetailsDrawerPropertyChanged` (`WorkspaceView.axaml.cs:176-182`, hooked/unhooked in `HookWorkspace` at `:188` onwards). Once the width ignores the sub-pane this handler is dead code and must go (`DeadCodeGuardTests` rejects unused production members).
- Verified: no page sets its own outer width: the only `Width`/`MinWidth`/`MaxWidth` literals in `ConversationDetailsView.axaml` are inner controls (icon tiles `:23-90`, action tiles 52/68 px `:244-419`, a 264 px popup `:585`, a 180 px menu `:1305`); the root `UserControl` has none (`:1-11`). Pages are the sub-pane `StackPanel`/`Border` blocks inside one `ScrollViewer` (`:56-59`, `:1268`, `:1331`, `:1352`, `:1386`, `:1622`), so they inherit the host width. There is no `GridSplitter` for the drawer (grep of `WorkspaceView.axaml` shows none). The timeline column is `*` with `MinWidth="320"` (`ConversationTimelineView.axaml:438`, file reserved for prompt 297: do not edit).
- Verified: design intent. Prompt 250 (`docs/execution/250-media-storage-panel-tabs-filters-and-wider-details-pane.md`, title "wider details pane") widened the drawer from 292 to a wider pane so the media tabs and the Sender/Time filter bar fit, and its pre-fix header text records the owner wanting a wider, reference-style panel; it introduced 340 for the non-media pages only as a smaller step. The media pages are the ones that need the room (three tabs, filter dropdowns, a selection bar `ConversationDetailsView.axaml:1386-1400`), while the overview pages fit comfortably in any width at or above 340 (their widest fixed child is the 264 px popup). **Decision: the one shared width is 400** (the wider value, consistent with the earlier "wider" request); shrinking the media pages to 340 would re-squeeze the filter bar that prompt 250 widened the pane for.
- Verified: 400 still leaves the timeline usable at the wide-host threshold: rail 60 (`WorkspaceView.axaml:16-19`) + list 316 (`WorkspaceView.axaml.cs:277`) + timeline `MinWidth` 320 + drawer 400 = 1096, which is at most `WideHostThreshold` (1100). Below 1100 the drawer stays 292 (`DetailsPaneWidths.LegacyMinimum`), unchanged.
- Verified: consumers of the constants: `ConversationDetailsActionRowHeadlessTests.cs:28` (`DetailsPaneWidths.Overview`), `SharedMediaStorageHeadlessTests.cs:237-238`, `SharedMediaMultiSelectHeadlessTests.cs:165-166`, `SharedMediaItemMenuHeadlessTests.cs:202-203` (all `DetailsPaneWidths.MediaStorage`), `DetailsPaneWidthsTests.cs` (the whole file), and `SharedMediaStorageStructureTests.DetailsPaneWidth_HasASingleSource` (`SharedMediaStorageStructureTests.cs:40-53`). Grep over `ui app tests` finds no other user.
- Verified: headless layout test pattern: `MobileZaloLayoutTests.cs:162-230` builds `AppShellView` with `ShowcaseShellFactory.Create(new SynchronousUIDispatcher(), time, startInWorkspace: true)`, hosts it in a `HeadlessWindows.Track(new Window { Width, Height, Content = view })`, calls `Dispatcher.UIThread.RunJobs()` and finds the host by `Name == "DetailsPaneHost"` (`:228`). `IsDetailsPaneOpen` defaults to `true` (`WorkspaceViewModel.cs:610`). Sub-pane commands `DetailsDrawer.OpenFilesCommand` / `OpenPhotosVideosCommand` / `OpenLinksCommand` exist (used at `ConversationDetailsView.axaml:1390-1392`).
- Suspected: none. A Windows window 1920 px wide takes the wide branch (1920 >= 1100), so the report is fully explained by the sub-pane switch above.

## Tasks

1. `ui/Nx.UI.ViewModels/Workspace/DetailsPaneWidths.cs`: remove `Overview` and `MediaStorage`; add `public const double Panel = 400;` (XML doc: width of the details drawer on wide hosts, the same for every sub-pane). Keep `LegacyMinimum = 292` and `WideHostThreshold = 1100`. Change `Resolve` to `public static double Resolve(double hostWidth)` returning `LegacyMinimum` below the threshold and `Panel` otherwise. No `DetailsSubPane` parameter or reference remains in this file.
2. `ui/Nx.UI.Components/Views/WorkspaceView.axaml.cs`: change `:291` to `this.DetailsPaneHost.Width = DetailsPaneWidths.Resolve(this.Bounds.Width);`. Delete `OnDetailsDrawerPropertyChanged` and its `+=` / `-=` lines in `HookWorkspace` (the width no longer depends on the sub-pane, so no re-layout is needed). Remove any `using` that becomes unused. Do not touch the compact branch (`double.NaN`, columns 1-3) or the list/timeline widths.
3. Update the existing tests to the new API:
   - `DetailsPaneWidthsTests.cs`: replace the file body with `Resolve_WideHost_ReturnsPanelForEverySubPane` (loop over `Enum.GetValues<DetailsSubPane>()`: for host 1400 the width is `DetailsPaneWidths.Panel` and equals 400 for each, so one value for all), `Resolve_NarrowHost_ReturnsLegacyMinimum` (host 1099 -> 292), `Resolve_ExactlyAtThreshold_IsWide` (host 1100 -> `Panel`), and `Panel_IsWiderThanLegacyMinimum_AndLeavesTheTimelineItsMinimumAtTheThreshold` (assert `60 + 316 + 320 + DetailsPaneWidths.Panel <= DetailsPaneWidths.WideHostThreshold`, naming the four terms in a comment with their sources).
   - `ConversationDetailsActionRowHeadlessTests.cs:28`: `PaneWidth = DetailsPaneWidths.Panel` (also fix the class summary that says "292 px pane width" to say "details pane width"). The two tests keep asserting the same row layout, now at 400.
   - `SharedMediaStorageHeadlessTests.cs`, `SharedMediaMultiSelectHeadlessTests.cs`, `SharedMediaItemMenuHeadlessTests.cs`: replace `DetailsPaneWidths.MediaStorage` with `DetailsPaneWidths.Panel` (4 occurrences in total, pairs at the lines listed above).
4. `tests/architecture/Nx.Architecture.Tests/SharedMediaStorageStructureTests.cs`: extend `DetailsPaneWidth_HasASingleSource` (keep its existing asserts) and add `DetailsPaneWidth_IsIndependentOfTheSubPane`:
   - read `DetailsPaneWidths.cs`: it contains `const double Panel`, does not contain `DetailsSubPane`, `Overview` or `MediaStorage`, and its `Resolve` signature is `Resolve(double hostWidth)`.
   - read `WorkspaceView.axaml.cs`: it does not contain `SubPane` and does not contain `OnDetailsDrawerPropertyChanged`; it contains `DetailsPaneWidths.Resolve(this.Bounds.Width)`.
   - read `ConversationDetailsView.axaml` and assert the root `<UserControl ...>` start tag (up to the first `>`) has no `Width=`, `MinWidth=` or `MaxWidth=` attribute, and that the `MediaStoragePane` start tag (from `x:Name="MediaStoragePane"` to the next `>`) has none either; no `DetailsPaneHost` / `Width="340"` / `Width="400"` literal appears in `ConversationDetailsView.axaml` or `WorkspaceView.axaml`. This fails if a page sets its own outer width again.
5. New `tests/app/Nx.UI.Tests/DetailsPaneWidthHeadlessTests.cs` (`[Collection("Headless")]`, 2-line header, no `var`), test `DetailsPaneHost_HasTheSameBoundsOnOverviewAndEveryMediaPage_At1920`, modelled on `MobileZaloLayoutTests.cs:162-230`: a 1920x1000 window with `AppShellView` + `ShowcaseShellFactory.Create(..., startInWorkspace: true)`; `Dispatcher.UIThread.RunJobs()`; `WorkspaceViewModel` from `shell.ActiveWorkspace`; select the first conversation as that test does so the details pane is open; find `DetailsPaneHost` by name; record `Bounds.Width` and `Bounds.X` on the overview, then execute `DetailsDrawer.OpenPhotosVideosCommand`, `OpenFilesCommand`, `OpenLinksCommand` (re-run jobs and `AvaloniaHeadlessPlatform.ForceRenderTimerTick(2)` after each) and assert width equals `DetailsPaneWidths.Panel` (400) and X equals the overview X on every page; also assert the timeline host (`TimelinePaneHost`) `Bounds.Width` is identical across the four pages. Add a second test `DetailsPaneHost_At1000Wide_UsesLegacyMinimumOnEveryPage` doing the same at window width 1000 and asserting 292 on each page. If the Showcase room list needs a real selection call, use `workspace.SelectRoomAsync` as `SharedMediaStorageHeadlessTests.cs:234` does.

## Constraints

- `avalonia-client`, `testing`, `do-not-do`, `review-gates`, `csharp-aot`: C# 14, explicit types (no `var`), `this.` on instance members, 2-line PPN Systems Apache-2.0 header on new files, compiled bindings untouched, no reflection, no `Nx`-prefixed type names, never abbreviate "Organization".
- The plausible wrong fix: shrinking the media pages to 340 (re-squeezes the filter bar that prompt 250 widened for), or putting `Width="400"` in `WorkspaceView.axaml` / on each page (creates a second source, which the new structural test forbids). Another wrong fix: pinning the timeline width instead of the drawer width.
- The compact/mobile branch and the sub-1100 `LegacyMinimum` branch must behave exactly as before; do not edit `ConversationTimelineView.axaml` (reserved for prompt 297) or any other AXAML.
- No line-count pins, no sleeps or `Task.Delay` in tests (use `Dispatcher.UIThread.RunJobs()` and `ForceRenderTimerTick`); never weaken or skip tests.
- Stay strictly inside `Declared paths`; any other required edit is a blocker issue, not an ad-hoc change.

## Definition of done

- [ ] `DetailsPaneWidths.Resolve(1920)` returns 400 and `Resolve(1099)` returns 292; `DetailsPaneWidths.Overview` and `MediaStorage` no longer exist and `WorkspaceView.axaml.cs` no longer references `SubPane` (`DetailsPaneWidthsTests`, `SharedMediaStorageStructureTests.DetailsPaneWidth_IsIndependentOfTheSubPane`).
- [ ] `DetailsPaneWidthHeadlessTests.DetailsPaneHost_HasTheSameBoundsOnOverviewAndEveryMediaPage_At1920` passes: `DetailsPaneHost` is 400 wide with identical left edge on Overview, PhotosVideos, Files and Links, and the timeline host width is identical on all four.
- [ ] `DetailsPaneWidthHeadlessTests.DetailsPaneHost_At1000Wide_UsesLegacyMinimumOnEveryPage` passes (292 on all four pages).
- [ ] `DeadCodeGuardTests` and the whole architecture and `Nx.UI.Tests` suites pass, including the four updated headless/media tests.
- [ ] All `Verification` commands exit `0` with `0 Warning(s), 0 Error(s)`.

## Verification

```pwsh
# Run sequentially — never run dotnet build/test in parallel, and target .csproj directly:
dotnet build ui/Nx.UI.Components/Nx.UI.Components.csproj -c Release
dotnet test tests/app/Nx.UI.Tests/Nx.UI.Tests.csproj -c Release --verbosity minimal
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
```

## Out of scope

- Changing the list pane (316), rail (60), compact breakpoint (780) or the timeline `MinWidth` (320); adding a `GridSplitter` or user-resizable drawer.
- Any visual redesign of the details pages, new localization keys, or Zalo visuals; any edit to `ConversationTimelineView.axaml` (prompt 297).
- Wire contracts, server, satellites, migrations.
