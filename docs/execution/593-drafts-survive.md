# 593: what is typed is not lost and an old draft does not come back

**Type:** fix (client)
**Scope:** when the draft of the open conversation is stored and when the composer is filled from it.
**Depends on:** prompt 585, which changes the composer. Start from an `origin/master` that contains `[exec/585]`.
**Declared paths:**
- `ui/Nx.UI.ViewModels/Workspace/Composer/`, `ui/Nx.UI.ViewModels/Workspace/Rooms/RoomOpener.cs`, `ui/Nx.UI.ViewModels/Workspace/Sections/SectionSwitcher.cs`
- `ui/Nx.UI.ViewModels/Workspace/State/`, `ui/Nx.UI.Storage/` (only the kept messages)
- `ui/Nx.UI.Components/Behaviors/ComposerKeyboardBehavior.cs`
- `ui/Nx.UI.ViewModels/Workspace/WorkspaceViewModel*.cs`, `ui/Nx.UI.ViewModels/Shell/AppShellViewModel*.cs`
- `app/Nx.Shell/ShellApplication.cs` and the class it uses to end the app
- `tests/app/Nx.UI.Tests/`
- `docs/execution/593-drafts-survive.md`

## Findings

1. The draft of the open room is stored only when the member leaves the room and after a reconnect (`ComposerDrafts.SaveActive`, called by `LeaveActiveRoom` and `WorkspaceLoader`). Closing the app, a phone that ends the app in the background, going back to the list on a phone and the end of a session store nothing. A half-written message is gone.
2. Worse: a draft that was stored earlier and then rewritten or erased in the open room comes back after the restart, ready to be sent, also to a customer.
3. `WorkspaceViewModel.DisposeAsync` clears the memory store only. Quitting the desktop app does not even get there: the shutdown disposes the shell and no workspace.
4. `RoomOpener.SelectAsync` skips the store step when the room is already open, yet always calls `Drafts.Restore`. A click on the toast of the open conversation ("screenshot attached", or a new message while scrolled up) therefore replaces the typed text, the quote and the note mode with the stored draft or with nothing. The sidebar and the push tap are guarded; the toast is not (prompt 555 left it out of scope).

Left over from the review of prompt 585 (PR 759):

5. A file above the size limit of the kept messages is not written, and its caption with it. The draft is discarded at the send. If the app ends during the upload, the caption is gone.
6. `ComposerSender.Withdraw` puts back the list's preview as it was at that press. Press A, press B, A is refused as too late, the member clears the composer, B is refused as too late: the list previews A, which exists nowhere.
7. `SendMessageCommand` has no `CanExecute`, so the branch of `ComposerKeyboardBehavior` that leaves Enter to the input never runs in the composer; `ComposerEnterKeyHeadlessTests` proves it only with a command the composer does not have. The remark at `KeptMessages.Expired` says the time counts from the end of the send; it counts from the press.
8. A message that still waits behind another one is handed to the session although its room was left or deleted meanwhile.

## Decided

- The open draft is stored: when the workspace goes out of view, on the way back to the list, when the app ends in the ordinary way, on sign-out and on the end of a session, and a short time after the last change of the text (about one second, against a crash).
- An emptied composer removes the stored draft, at the same moments.
- A send, a change of the room and a sign-out cancel the waiting store. A sent text is never stored again, in any order of events.
- The end of the app waits for the write, at most two seconds, then ends anyway.
- The delayed store does not rebuild the conversation list on every pause in typing; the list shows the draft mark as it does today.
- `RoomOpener.SelectAsync` for the room that is already open keeps text, quote, mode and attachments. Everything else it does stays (the toast still goes to the end of the conversation).
- Point 5: the text of such a message is kept without its file. After a restart it is offered as text the member can take back; it is never sent as if it were complete.
- Point 6: after a withdrawal the preview comes from what the room really holds.
- Point 7: Enter that cannot send (blocked, too long, open placeholders) stays handled and writes no line break. Remove the branch and the test that do nothing, and correct the remark. Enter during a running send keeps sending.
- Point 8: a waiting message whose room is gone is dropped, not sent.
- With the setting for drafts switched off nothing is stored, as today, and point 4 still holds.

## Definition of done

- [ ] For each moment above a test through the real local store: type, let it happen, open a new workspace on the same store, and the text, the quote and the mode are there. An emptied composer stays empty.
- [ ] Type, send at once, let all timers run: no draft is stored.
- [ ] The desktop shutdown path waits for the store: a test on the class that ends the app, with a slow and with a hanging store.
- [ ] A toast of the open room keeps the typed text, the quote, the note mode and the attachments; a toast of another room behaves as before.
- [ ] Points 5, 6 and 8 each have a test that is red on `origin/master`.
- [ ] Each rule fails a test when it is taken out; list the breaks you tried.

## Constraints

- `AGENTS.md` D11, D13. Skills `avalonia-client`, `testing`. A draft is message text: never in a log.
- After a sign-out nothing is written into a store that was closed or wiped.

## Verification

`tests/app/Nx.UI.Tests`, `tests/architecture/Nx.Architecture.Tests`, build of `app/Nx.Desktop`.

## Out of scope

- Attachments in a stored draft; drafts shared between devices.
