# 601 — A dialog owns the keyboard

> **Type:** fix (desktop app)
> **Scope:** focus, Tab, Escape and Enter in every dialog drawn over the workspace; no key reaches what the dialog covers
> **Depends on:** nothing. Start from `origin/master`.
> **Declared paths:**
> - `ui/Nx.UI.Components/Behaviors/`
> - `ui/Nx.UI.Components/Views/` (the dialogs with `Nx.BackdropScrim`, `WorkspaceView`, `AppShellView`)
> - `ui/Nx.UI.ViewModels/` (only a dialog's view model that lacks a close or confirm command, or a busy state)
> - `tests/app/Nx.UI.Tests/`
> - `docs/execution/601-a-dialog-owns-the-keyboard.md`

## Findings

1. Dialogs are panels in `WorkspaceView.axaml` and `AppShellView.axaml` that become visible; focus does not move. Reproduced headless: with the composer focused and the create-group dialog open, typing `xyz` and Enter **sent a message** to the open conversation behind it. After a mouse click on the opener, twelve Tabs never entered the dialog.
2. Escape closes nothing except the photo viewer and the snip overlay, and no dialog confirms with Enter (no `IsDefault`/`IsCancel`, no Escape branch in `WorkspaceView.axaml.cs`).
3. `WorkspaceView.OnWorkspaceKeyDown` stops its shortcuts only for settings, the lock and choose-server. Under any other dialog Ctrl+V attaches the clipboard to the conversation behind it, and the capture and search shortcuts run.

## Decided

- One attached behaviour in `Behaviors/`, set on each dialog's root with its close command and, where the dialog has one, its confirm command. No logic of this kind in the single dialogs.
- Opening: remember what had focus, focus the first text input, or the dialog itself when it has none. On Android and iOS focus the dialog itself, so that the soft keyboard does not jump up.
- While open: Tab and Shift+Tab stay inside, and nothing in what it covers takes focus or a key. Two dialogs over each other: only the top one acts, and closing it gives focus back to the one below.
- Escape runs the close command, exactly as the close button does (busy dialogs keep their rule). It does nothing while an input method is composing, and closes an open drop-down, date picker or flyout before the dialog.
- Enter confirms only from a single-line input whose text is part of what is confirmed (a name, a topic, a description, a new password), and runs the confirm command when it can run. An input that searches, filters or picks never confirms the dialog. In a multi-line input Enter stays a new line; on a focused button it presses that button. A dialog whose confirm deletes, recalls or removes something has no Enter default.
- Closing by any way puts focus back where it was, or into the composer when that is gone and the layout is wide.
- The gates that must not be closed (privacy notice, required password, workspace lock) keep refusing Escape, and Tab stays inside them too.
- The workspace shortcuts do nothing while any dialog is open. This includes Ctrl+V.

## Definition of done

- Headless tests over the real `AppShellView`: a list of all dialogs, and for each one: focus is inside after opening, ten Tabs stay inside, typing plus Enter sends and changes nothing in the conversation behind, Escape closes it, focus returns. A test that finds every element with `Nx.BackdropScrim` in the visual tree fails when one lacks the behaviour.
- Single tests for: Enter with a disabled confirm, Enter in a multi-line input, Escape with a preedit, Escape with an open drop-down, two dialogs, a busy dialog, the three gates, Ctrl+V under a dialog.
- The existing Escape handling of the photo viewer, the snip overlay and the composer still works.
- Each rule fails a test when taken out.

## Constraints

- D11: the Vietnamese input rules in the `avalonia-client` skill. No visual change except the focus mark.
- The behaviour is generic: it knows no dialog by name. No code runs per key press outside an open dialog beyond one check.

## Verification

- `tests/app/Nx.UI.Tests`, `tests/architecture/Nx.Architecture.Tests`, build of `app/Nx.Desktop`.

## Out of scope

- The Back button of Android (prompt 602, which builds on this). New shortcuts. Screen-reader texts.
