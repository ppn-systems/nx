# 500 — The message details dialog tells the same delivery state as the message

> **Type:** fix
> **Scope:** client chat and inbox
> **Depends on:** 497 (on `master`; it changes the same view model)
> **Declared paths:**
> - `ui/Nx.UI.ViewModels/Workspace/Timeline/**`
> - `ui/Nx.UI.Components/Views/Workspace/MessageDetailsDialogView.axaml`
> - `ui/Nx.UI.Core/Resources/**`, `ui/Nx.UI.Core/Localization/**`
> - `tests/app/**`

Read the `avalonia-client`, `omnichannel` and `testing` skills first.

## Findings

1. `MessageDetailsModalViewModel.Show` knows three answers: seen, not confirmed (only when the failure reason is an unknown outcome), and "Delivered" for everything else. A reply to a customer that failed with a known reason, a message sent in part, one that is still being sent and one that never got an answer (`MessageDeliveryState.Failed`, `PartiallySent`, `Sending`, `NotConfirmed`) are therefore shown as "Đã nhận".
2. The line under the message has the right mapping (`TimelineEntryProjector.FormatBottomDeliveryLabel`), and since 484 also the reason of a failure. So the dialog contradicts the message it describes.
3. `Sent` is shown as "Đã nhận" in the dialog and "Đã gửi" under the message. The server only confirms that it stored or handed over the message.

Confirm each with a failing test first.

## Tasks

1. One mapping from delivery state and failure reason to text serves the line under the message and the dialog. No second copy.
2. For a failed or partly sent reply the dialog also shows the reason in the words used in the timeline.
3. A dialog that is open while the state changes shows the new state.
4. A message received from somebody else has no delivery state of ours: show none, unless the current behaviour there is right for a reason you find; then say it in the PR.
5. Remove texts that nothing uses any more, in both languages.

## Constraints

- No change to when a state or reason is set. No server, contract or socket change.
- Every text in `vi-VN` and `en-US`.

## Definition of done

- [ ] A test over every `MessageDeliveryState` and every failure reason shows that both places give the same text; a new state without a text fails it
- [ ] Tests for the open dialog that changes, for a received message, and for an internal and a customer room
- [ ] The PR lists which new tests fail on `master`
- [ ] Every command below exits `0`

## Verification

Build and test `tests/app/Nx.UI.Tests` and `tests/architecture/Nx.Architecture.Tests`, and build `app/Nx.Desktop`, as `AGENTS.md` describes.

## Out of scope

- The pill and ticks of the timeline; push notifications.
