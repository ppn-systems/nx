# 23 — Remove the self "typing status shown" note above the composer

> **Type:** fix
> **Scope:** `ui/timeline`
> **Depends on:** none
> **Declared paths:**
> - `ui/Nx.UI.Components/Views/ConversationTimelineView.axaml`
> - `ui/Nx.UI.ViewModels/Workspace/WorkspaceViewModel.cs`
> - `ui/Nx.UI.Core/Resources/Strings.resx`
> - `ui/Nx.UI.Core/Resources/Strings.en.resx`
> - `tests/app/Nx.UI.Tests/HeadlessWorkspaceViewTests.cs`
> - `docs/execution/23-remove-self-typing-status-note.md`

## Context

While the user types (with the "send typing indicator" privacy setting on), the composer shows the user their own italic line: "Đang hiển thị trạng thái soạn tin với người nhận..." ("Showing typing status to the recipient..."). The product owner asked for this note to be removed (screenshot feedback, 2026-12-18).

Only the visible self-note goes. These stay as they are:
- the typing signal sent to other people (`SendTypingAsync`)
- the `SendTypingIndicator` setting
- the `IsShowingTypingIndicator` state

## Findings

- Verified: the note is a `TextBlock` with `IsVisible="{Binding IsShowingTypingIndicator}"` and `Text="{Binding TypingIndicatorText}"` (`ui/Nx.UI.Components/Views/ConversationTimelineView.axaml:1152-1158`, comment `<!-- Typing Indicator Row -->`).
- Verified: the only consumer of that text is `public string TypingIndicatorText => _loc.Get("TypingIndicatorActiveLabel");` (`ui/Nx.UI.ViewModels/Workspace/WorkspaceViewModel.cs:612-613`). The locale refresh raises `this.OnPropertyChanged(nameof(this.TypingIndicatorText));` (`:1062`).
- Verified: resource key `TypingIndicatorActiveLabel` is at `ui/Nx.UI.Core/Resources/Strings.resx:864-866` and `Strings.en.resx:864-866`. No other code references it.
- Verified: `IsShowingTypingIndicator` (`WorkspaceViewModel.cs:480`) is set in `WorkspaceViewModel.Composer.cs:621` and `WorkspaceViewModel.cs:849`. `SettingsViewModelTests` asserts it at `:344` and `:348`. It also drives sending typing state, so it must stay.
- Suspected: none.

## Tasks

1. Delete the `<!-- Typing Indicator Row -->` comment and its `TextBlock` from `ConversationTimelineView.axaml`.
2. In `WorkspaceViewModel.cs`, delete:
   - the `TypingIndicatorText` property and its XML doc
   - the `this.OnPropertyChanged(nameof(this.TypingIndicatorText));` line
3. Delete the `TypingIndicatorActiveLabel` `<data>` entries from both `Strings.resx` and `Strings.en.resx`. Keep `SettingsTypingIndicatorLabel`.
4. Add `HeadlessWorkspaceViewTests.Composer_TypingWithIndicatorEnabled_ShowsNoSelfTypingNote` in `tests/app/Nx.UI.Tests/HeadlessWorkspaceViewTests.cs`. Follow the existing headless setup in that file and use the showcase session.
   - Select a room.
   - Set `ComposerText = "Xin chao"` with the typing indicator enabled.
   - Assert that no visible `TextBlock` in the rendered `ConversationTimelineView` has text equal to the old Vietnamese string "Đang hiển thị trạng thái soạn tin với người nhận...".
   - Also assert that `IsShowingTypingIndicator` is still `true`.

## Constraints

- Load `avalonia-client`, `csharp-aot`, `testing` and `do-not-do`.
- Do not remove `IsShowingTypingIndicator`, `SendTypingAsync` calls or the `SendTypingIndicator` preference. The likely wrong fix is turning typing off entirely, which would stop other people seeing "đang soạn tin" ("typing…").
- Do not hide the row by binding it to `False` or giving it zero opacity. Delete it.
- Another executor (prompt 22) also edits `WorkspaceViewModel.cs`. Before the final push, run `git merge origin/master` (no rebase, no force-push).
- Stay strictly inside `Declared paths`. Any required edit outside them is a blocker issue, not an ad-hoc change.

## Definition of done

- [ ] `git grep -n "TypingIndicatorActiveLabel\|TypingIndicatorText" -- ui app tests` returns nothing.
- [ ] `HeadlessWorkspaceViewTests.Composer_TypingWithIndicatorEnabled_ShowsNoSelfTypingNote` passes.
- [ ] The existing `SettingsViewModelTests` typing assertions (`IsShowingTypingIndicator` true/false and `TypingHistory`) still pass unchanged.
- [ ] All `Verification` commands exit `0` with `0 Warning(s), 0 Error(s)`.

## Verification

```pwsh
# Run sequentially — never run dotnet build/test in parallel, and target .csproj directly:
dotnet build ui/Nx.UI.Components/Nx.UI.Components.csproj -c Release
dotnet test tests/app/Nx.UI.Tests/Nx.UI.Tests.csproj -c Release --verbosity minimal
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
```

## Out of scope

- Showing other people's typing ("X đang soạn tin…", i.e. "X is typing…"), which is a separate feature.
- Any change to the privacy settings UI.
