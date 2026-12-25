# 641 — Moving between the sections is smooth

- **Type:** perf (client)
- **Scope:** `ui/Nx.UI.ViewModels`, `ui/Nx.UI.Components`
- **Depends on:** nothing. 639 and 640 run at the same time and edit `ConversationListView.axaml`, `WorkspaceView.axaml` and `ControlStyles.axaml` in other places; keep the edits small.
- **Declared paths:** `ui/Nx.UI.ViewModels/Workspace/Sections/`, `ui/Nx.UI.ViewModels/Workspace/Rooms/`, `ui/Nx.UI.ViewModels/Workspace/Conversations/`, `ui/Nx.UI.ViewModels/Workspace/Timeline/`, `ui/Nx.UI.ViewModels/Workspace/Omnichannel/CustomerInfoViewModel.cs`, `ui/Nx.UI.ViewModels/Workspace/WorkspaceViewModel*.cs`, `ui/Nx.UI.ViewModels/Workspace/WorkspaceNavigationViewModel.cs`, `ui/Nx.UI.ViewModels/Collections/`, `ui/Nx.UI.Components/Views/WorkspaceView.axaml(.cs)`, `ui/Nx.UI.Components/Views/ConversationListView.axaml(.cs)`, `ui/Nx.UI.Components/Views/Timeline/`, `ui/Nx.UI.Components/Views/ConversationTimelineView.axaml(.cs)`, `ui/Nx.UI.Components/Views/Workspace/`, `ui/Nx.UI.Components/Controls/AvatarBadgeControl.axaml(.cs)`, `ui/Nx.UI.Components/Media/`, `ui/Nx.UI.Components/Themes/`, `tests/app/`

## Findings

The owner sees a hitch at each move between "Nội bộ" and "Đa kênh", in both directions. Read in the code, not measured yet:

- `SectionSwitcher.SwitchAsync` sets `ActiveSection` first, which lays out the whole workspace, then rebuilds tabs and list, then always opens the **first** conversation of the section. All of it runs in one go on the UI thread before a frame is drawn, and the conversation the member had open there is lost.
- `ConversationListViewModel.RefreshConversationList` reuses row view models only from the list on screen. No row is in both sections, so each switch makes every row new, and asks again for each picture.
- `ObservableRangeList.SynchronizeTo` then removes and inserts row by row, one notification each: with 300 and 300 rows that is 600 changes for one switch.
- `RoomOpener.SelectAsync` builds the timeline of the opened room up to three times (disk, server, members), then the details, and scrolls to the end twice.
- The new row containers decode their pictures again (`AvatarBadgeControl`).
- The app has no transition at all: content jumps from one state to the next.

## Decided

1. **Measure first.** A headless scene with the real `WorkspaceView`: 300 internal and 300 customer conversations with pictures, 200 messages in the opened rooms. Record for a switch, the first time and the later times: UI-thread time until the first frame of the new section, the longest single block, list notifications, rows created, timeline rebuilds. Put the numbers before and after in the PR. What the numbers show to be cheap is left alone, also when it is listed above; a cause that is not listed is fixed when it lies in the declared paths.
2. **The section comes back as it was left.** Each section remembers its open conversation, filter tab and list position for as long as the app runs. Coming back shows that conversation when it still exists and is still reachable; if not, the first one, as today. The first visit behaves as today. On a phone the list shows, as today. A push that opens a conversation goes before what is remembered. A room that was removed, closed or taken away is never brought back.
3. The new section's list is on screen in the first frame; the conversation follows. While it loads, the header and timeline of the **old** section's room are never shown under the new section, nor can a message be typed into the wrong room.
4. Rows are kept per section and not made again. A change that arrives for a section off screen is there when it is shown. Rows of rooms that are gone are let go.
5. A list with little in common with the next one is replaced with one notification; the small changes of an ordinary push keep the present way, which keeps selection and scroll.
6. A timeline rebuild that would change nothing raises nothing, and an open room scrolls to its end once.
7. Read receipts do not change: a conversation counts as read under the same rule as before. Coming back to a section marks its open conversation read just as opening it does, and only when it is really shown.
8. **Motion, small and quiet.** One place in `Themes/` names the durations and the easing. Used for: the content of the list and the conversation on a section switch (a fade of about 120 ms, a shift of at most 8 px), the marker of the active section in the rail and the phone bar, hover and selection colour of rows and buttons (about 100 ms), opening of dialogs and flyouts of our own (about 150 ms), and the details pane if it stays smooth. Only opacity, colour and render transforms are animated, never sizes or anything that causes layout. Nothing waits for an animation: input works at once, and a second switch during the first ends well. Messages that arrive are not animated, and neither are rows while the list scrolls.
9. If Windows, macOS, Android or iOS is set to reduce motion and Avalonia tells it, the app follows; if Avalonia does not tell it, the PR says so and nothing is invented.

## Definition of done

- The PR has the table of point 1. For a later switch in the scene the time until the first frame is at most half of before, or the PR shows what is left and why it cannot be less.
- Tests that count work instead of time: rows created on the second switch (none), list notifications of a switch, timeline rebuild notifications for an unchanged room (none), scroll requests per opening.
- Tests for each sentence of points 2, 3 and 7 through the view models, and for the open conversation and the list position through the real view.
- Switching ten times fast ends on the last chosen section with its own conversation, header and draft.
- Drafts survive the switch, also a text still being composed with an IME.
- Views left off screen hold no more than before: a test shows that a removed room's row can be collected.

## Constraints

- No wall-clock limit in a test: runners are slow. The numbers belong in the PR.
- `VirtualizingStackPanel` stays, for the list and the messages.
- `ClientColorGuardTests`, `LayerDependencyTests`, `DeadCodeGuardTests` and the existing workspace, read-marker, draft and push tests stay green; none is weakened.

## Verification

`Nx.UI.Tests` and `Nx.Architecture.Tests` in full, and the showcase looked at in a headless run, light and dark.

## Out of scope

The head buttons and the search box (640), the receive-status row (639), the contacts page beyond what the switch needs.
