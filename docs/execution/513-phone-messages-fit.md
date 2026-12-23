# 513 — Messages fit the phone screen, and a failed status looks failed

> **Type:** fix
> **Scope:** Avalonia client, message list and message details; UI tests
> **Depends on:** nothing open
> **Declared paths:**
> - `ui/Nx.UI.Components/Views/Timeline/**`
> - `ui/Nx.UI.Components/Views/Workspace/MessageDetailsDialogView.axaml`
> - `ui/Nx.UI.Components/Controls/AttachmentPreviewControl.axaml`, `ui/Nx.UI.Components/Controls/AttachmentPreviewControl.axaml.cs`
> - `ui/Nx.UI.Components/Controls/QuoteReplyCardControl.axaml`
> - `ui/Nx.UI.Components/Controls/LabelTagIconControl.axaml`, `ui/Nx.UI.Components/Controls/LabelTagIconControl.axaml.cs`, `ui/Nx.UI.Components/Themes/ThemeResources.axaml` (label colours only)
> - `ui/Nx.UI.ViewModels/Workspace/Timeline/MessageDetailsModalViewModel.cs`, `ui/Nx.UI.ViewModels/Workspace/Timeline/MessageTimelineViewModel.cs`, `ui/Nx.UI.ViewModels/Workspace/Rooms/RoomPresenceViewModel.cs` (the "seen by" text of the details dialog only)
> - `tests/app/Nx.UI.Tests/**`

Read the `avalonia-client`, `csharp-conventions` and `testing` skills first.

## Findings

Read on `master` at `07668f89`; line numbers are from there.

1. **Phone room view.** Wide bubbles, pictures and file names are cut at the right edge (seen in the renders of PR 663, old look and new look). Likely causes, to be confirmed by measuring the bounds, not by reading:
   - `Views/Timeline/OutgoingMessageRow.axaml` and `IncomingMessageRow.axaml` keep the hover buttons (`MessageActionsBar`, three buttons of 28) in an `Auto` column. They are hidden with `Opacity` 0 (`MessageListView.axaml`, style `hover-actions`), so they take about 100 px of width from every bubble, also on a phone.
   - `AttachmentPreviewControl.axaml:13` has `MinWidth="260"`, `MessageListView.axaml:66` has `MinWidth="320"`. With the avatar column, the paddings and the hidden buttons this does not fit 360 px.
2. **Message details.** `MessageDetailsDialogView.axaml` shows the delivery status in the link colour, also for a message that failed.
3. `MessageDetailsModalViewModel.SeenByText` is filled on every change and bound by no view.
4. **Two tests stop early.** `tests/app/Nx.UI.Tests/Workspace/HeadlessWorkspaceViewTests.cs:40` and `:419` pass an async body without a result to `session.Dispatch(`. The overload that is chosen does not wait for the body, so everything after the first real pause may never run and a failed assertion there is lost. A search for bodies without a `return` also names `Composer/ComposerFilePickerInvocationTests.cs:159`, `SharedMedia/PhotoViewerAndScreenSnipTests.cs:223` and `:376`, and `Timeline/ThumbnailDecodingTests.cs:346`; check each, some may be fine.
5. Label colour 7 (`#3949AB`) has less than 3:1 contrast on the dark surface. It is written twice: `ThemeResources.axaml:218` and `LabelTagIconControl.axaml.cs:27`.

## Tasks

1. No part of a message is wider than the list on a phone. Cover 360 and 390 px, both directions, for: long text without spaces, long text, a picture, a video, a file with a long name, a quote, reactions, a system card, a failed message with its retry line. File names are shortened with an ellipsis; nothing is clipped.
2. The actions of a message must stay reachable on a phone. Find out first how a touch user opens them today and say it in the PR. Width reserved for buttons nobody sees is given to the bubble; if the actions are then unreachable by touch, or already are, a long press on the bubble opens the same menu. A desktop bubble does not move or change width when the pointer enters it.
3. A failed status and its reason use the error colour of the theme; every other status keeps a calm colour. Bind a class to a property, no colour in the view model.
4. "Seen by" in the details dialog: show it in its own row when it is not empty, with the existing text. If it only repeats the status, remove the property and what fills it instead. Say which and why.
5. Make the test bodies of finding 4 run to their end (return a value, so the awaited overload is chosen). They may then fail for real. Fix the cause: a wrong expectation in the test, or a defect in the app if it is inside the declared paths; otherwise describe it in the PR as a blocked issue per `prompt-execute`. Do not weaken an assertion to get green. If a guard for this pattern is cheap and exact, add it to the UI tests; if not, leave it out.
6. Every label colour has at least 3:1 against the light and the dark surface it is drawn on, with a test that computes it. One place holds the colours; the fallback list in the control goes if the resource is always there. The numbers stored on the server stay as they are.

## Constraints

- Appearance and layout only: no server, contract, socket or storage change.
- The list stays virtualized, and scrolling a long room gets no extra layout pass per row. No size handler per row if a layout panel or a style can do it.
- Desktop at 1280 px looks as before.
- PR 669 is open and edits `Views/Composer/**`; do not touch that folder.
- Colours come from theme resources. New text goes into both resx files; the paths are then `ui/Nx.UI.Core/Localization/**`, approved for that purpose only.

## Definition of done

- [ ] A headless test measures every message kind of task 1 at 360 and 390 px and fails on `master`
- [ ] A headless test opens the message menu by touch in the phone layout
- [ ] Tests for tasks 3, 4 and 6 that fail when the change is reverted
- [ ] The two `HeadlessWorkspaceViewTests` run to their last line, and the PR says what that brought to light
- [ ] Pictures of a phone room before and after, light and dark, looked at by you and linked in the PR
- [ ] Every command below exits `0`

## Verification

Build `app/Nx.Desktop`; build and test `tests/app/Nx.UI.Tests` and `tests/architecture/Nx.Architecture.Tests`, one after the other, with the cloud switches of `AGENTS.md`.

## Out of scope

The composer, the photo viewer, the conversation list, the admin portal.
