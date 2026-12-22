# 370 — Compact composer: fewer buttons, and Send works while the IME is composing

> **Type:** fix
> **Scope:** `ui`: message composer (compact layout and IME)
> **Depends on:** none (runs in parallel with 360, 362 and 371)
> **Declared paths:**
> - `ui/Nx.UI.Components/Views/ConversationTimelineView.axaml`, `ui/Nx.UI.Components/Views/ConversationTimelineView.axaml.cs`
> - `ui/Nx.UI.Components/Behaviors/ComposerKeyboardBehavior.cs`, and new files in `ui/Nx.UI.Components/Behaviors/`
> - `ui/Nx.UI.ViewModels/Workspace/WorkspaceViewModel.cs`, `ui/Nx.UI.ViewModels/Workspace/WorkspaceViewModel.Composer.cs`
> - `ui/Nx.UI.ViewModels/Composer/*`
> - `tests/app/Nx.UI.Tests/**`
> - `.agents/skills/avalonia-client/reference/message-list-and-composer.md`

## Context

Owner request (2026-12-22), from using the compact (phone) layout:

1. The file button beside the text box is not needed. A photo button and the "more" button are enough; files are sent from the "more" panel.
2. Once a message is being typed, the "more" button must disappear too. Only Send stays.
3. After typing a Vietnamese word, the Send button appears only after pressing Space.

## Findings

- Verified: `ConversationTimelineView.axaml` has a compact-only panel ("Mobile Right Inline Controls") with `MobileMoreToolsButton` (always visible), a paperclip bound to `PickAndSendFileCommand`, a photo button, and Send. The last three switch on `CanSendMessage`.
- Verified: `MobileToolsGrid` already has a Document tool bound to `PickAndSendFileCommand`, so removing the paperclip loses nothing.
- Verified: `CanSendMessage` reads only `ComposerText`. With an IME that uses preedit (iOS and macOS Vietnamese keyboards, Windows IMM), the word being typed is in `TextPresenter.PreeditText` and reaches `TextBox.Text` only when it is committed, which Space does. This is the cause of item 3, and it also keeps the desktop Send button disabled.
- Verified, in the Avalonia 12.1.6 source:
  - Android writes composing text straight into `Text`, so it has no preedit.
  - `TextBox` detaches its input client when it loses focus, which clears `PreeditText` without committing it. A focusable Send button therefore drops the word when it is pressed.
  - On iOS `ITextInputMethodImpl.Reset()` does nothing, and the native responder keeps its own copy of the marked text. It inserts that copy when UIKit unmarks it. Copying the preedit into `Text` without ending that session can insert the word a second time, into the emptied composer.
  - On iOS a new responder is created each time an input client is set, so moving focus away and back ends the session.
- Verified: the view already observes `TextPresenter.PreeditTextProperty` and calls `SyncComposing()`, which today informs only the mention picker.
- Verified: `CanSendMessage` is false for text that is too long or has too many mentions. The compact panel then shows the attachment buttons again although text is present.

## Tasks

1. ViewModel:
   - Add the current preedit text as a property that the view sets.
   - Add `HasComposerContent`: non-blank text, non-blank preedit or a pending attachment.
   - Add `CanSubmitComposer`: the rules of `CanSendMessage` applied to the text as it will be after the preedit is committed (length, mention limit, blocked room, notes with attachments). Share one evaluation; do not write the rules twice.
   - Raise change notifications for both, and clear the preedit value on room change.
2. Compact panel:
   - Delete the paperclip button.
   - "More" and photo are visible only while `HasComposerContent` is false. Send is visible only while it is true, and enabled by `CanSubmitComposer`.
   - When content appears while the tool panel is open, close the tool panel. The sticker panel stays open, because picking an emoji adds content.
   - The photo icon uses `Nx.TextSecondary` like its neighbours, not the literal `#F59E0B`.
3. Send with an active preedit, in both the compact and the desktop button:
   - Pressing Send must not move focus out of the composer before the preedit is read, and must keep the on-screen keyboard open.
   - Commit first, then send: insert the preedit at the caret (replacing the selection), end the native composition so that it cannot insert the word again, then run `SendMessageCommand`.
   - Put this in one helper beside `ComposerKeyboardBehavior.IsComposing`; the view only calls it.
4. Keyboard behaviour does not change: Enter during composition still commits and does not send, and Backspace is still never handled.
5. Tests in `Nx.UI.Tests`, headless where a control is involved:
   - `CompactComposer_Empty_ShowsMoreAndPhotoOnly`, `CompactComposer_WithText_ShowsOnlySend`, `CompactComposer_WithPreeditOnly_ShowsEnabledSend`
   - `CompactComposer_TextTooLong_ShowsDisabledSend`
   - `CompactComposer_TypingClosesToolPanel`
   - `Send_WithPreedit_SendsCommittedTextOnce_AndLeavesComposerEmpty`, with the caret at the end and in the middle of existing text
   - `DesktopSend_WithPreeditOnly_IsEnabled`
   - `EnterWhileComposing_DoesNotSend` if no existing test covers it
6. Update the IME rules in `message-list-and-composer.md`: Send state must include the preedit, and how Send commits it.

## Constraints

- `avalonia-client`, `testing`, `do-not-do`: compiled bindings only, no reflection, localized accessible names stay on every icon button.
- Never write `Text` while a preedit is active except in the commit step of task 3.
- Do not change the Avalonia version and do not add a package.
- Plausible wrong fixes: showing Send for preedit without committing it (the last word is lost); inserting the preedit without ending the native session (the word is sent twice on iOS); committing on every preedit change (breaks Telex tone placement); a timer that polls the text box.
- Tests that only pin source text are deleted, not updated. List each deleted test with a reason in the PR.
- Stay strictly inside `Declared paths`; any required edit outside them is a blocker issue, not an ad-hoc change.

## Definition of done

- [ ] The compact input row has no control bound to `PickAndSendFileCommand`; the tool panel still has one.
- [ ] The tests named in task 5 pass.
- [ ] The PR shows, or describes from rendered headless frames at 360 and 540 px, the three states: empty, preedit only, text.
- [ ] The PR lists cases A to F of the IME matrix per head as "not run on a device", unless they were really run.
- [ ] Every `Verification` command exits `0` with `0 Warning(s), 0 Error(s)`.

## Verification

```pwsh
dotnet build ui/Nx.UI.Components/Nx.UI.Components.csproj -c Release
dotnet build app/Nx.Desktop/Nx.Desktop.csproj -c Release
dotnet test tests/app/Nx.UI.Tests/Nx.UI.Tests.csproj -c Release --verbosity minimal
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
```

## Out of scope

- An in-app photo grid, a send-quality choice, voice input, and the desktop toolbar above the composer.
