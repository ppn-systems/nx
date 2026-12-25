# 642 — A message row builds only what it shows

- **Type:** perf (client)
- **Scope:** `ui/Nx.UI.Components`
- **Depends on:** nothing. PR #831 (641, the section switch) is in review at the same time; it touches `ConversationTimelineView.axaml(.cs)` and `ControlStyles.axaml` in a few lines. Stay out of those two files where you can.
- **Declared paths:** `ui/Nx.UI.Components/Views/Timeline/`, `ui/Nx.UI.Components/Views/MessageEntryTemplateSelector.cs`, `ui/Nx.UI.Components/Views/ConversationTimelineView.axaml(.cs)` (only if it cannot be avoided), `ui/Nx.UI.Components/Controls/` (`AttachmentPreviewControl`, `QuoteReplyCardControl`, `ReactionBarControl`, `ReactionPickerControl`, `RichMessageTextControl`, `DeliveryTickIconControl`, `AvatarBadgeControl`, and a new small control for lazy content), `ui/Nx.UI.Components/Behaviors/`, `ui/Nx.UI.ViewModels/Workspace/Timeline/MessageEntryViewModel*.cs` and `MessageTimelineViewModel*.cs` (only for a flag or a call the view needs), `tests/app/`

## Findings

- PR #831 measured the switch between the sections. After its change the list shows first, and what is left is one block of 300 to 600 ms on the UI thread in a headless run: filling the conversation, 200 messages of which about a dozen are on screen. The owner sees that as a hitch at every room that is opened, not only at a section switch.
- `IncomingMessageRow.axaml` and `OutgoingMessageRow.axaml` build everything a message could have and hide it: quote card, poll card host, attachment preview, recalled and placeholder lines, pin, star, edited text, reaction bar, the reaction picker with its six buttons, the quick-react button, and `MessageActionsBar` with more than sixty elements and its flyout. A plain text message shows a name, a text and a time.
- `MessageEntryTemplateSelector` is an `IDataTemplate`, not an `IRecyclingDataTemplate`: a container that is used again for another message throws its whole tree away and builds a new one, also while scrolling.
- The list opens at its end. If the panel first realizes the rows at the top and then those at the bottom, each opening pays twice.

These are read in the code. Which of them costs what is not known.

## Decided

1. **Measure first**, in a headless scene with 200 messages of mixed kinds (text, quotes, pictures, files, polls, reactions, notes, recalled): for one opening of a room and for scrolling through it, the longest UI-thread block, the number of rows realized, the controls created per plain text row, and the share of the action bar, the reaction picker, the attachment preview and the text control. Before and after go in the PR, with master as the base. What proves cheap stays as it is.
2. **Parts that are not shown are not built.** What depends on the message (quote, poll, attachment, reactions, recalled, placeholder, marks) is built when the message has it, and appears when a change brings it: a reaction, a pin, an edit, a recall, a poll vote, a finished download.
3. **What belongs to the pointer is built when it is needed.** The action bar, its flyout and the reaction picker come into being for a row when the pointer enters it, when keyboard focus gets there, or on a phone at the long press. They look, sit and behave as today, the first time too: no jump of the row, no missed first click, no flicker when the pointer crosses rows. Rows do not grow or shrink when a bar appears.
4. Keyboard and screen reader lose nothing: every action reachable today by Tab, menu key or a screen reader stays reachable by the same way.
5. A container that is used again for a message of the same kind keeps its tree, if that can be done without a trace of the message before: text, picture, progress, highlight, hover, open flyout, selection, animation. If it cannot be done safely, it is left out and the PR says why.
6. Opening a room realizes the rows at the end once.
7. Texts, colours, sizes and spacing do not change.

## Definition of done

- The table of point 1. For a plain text conversation at least half of the controls per row are gone, and the longest block when a room is opened is at most half of before, or the PR shows what is left and where it goes.
- Tests that count work, never time: the controls a plain text row creates, the rows realized when a room opens, no action bar before the pointer comes.
- For each part of point 2 a test through the real list that the part appears when the change arrives and goes when it is taken back.
- For point 3: hover, keyboard focus and long press each open the actions through the real view, and the first click works.
- If trees are reused: a test that takes a row from one message to another for each kind of content and finds nothing left of the first, also when a picture of the first message arrives late.
- The existing timeline tests stay green and are not weakened. A test that looked up a hidden control may first bring it into being the way a user does.

## Constraints

- Privacy: in a room that blocks sharing, the bar, the menus and the copying offer exactly what they offer today, also when they are built late.
- No timer and no "load after a while" that makes content jump under the reader. The scroll position holds when a part appears above the visible rows, as today.
- `VirtualizingStackPanel` stays.

## Verification

`Nx.UI.Tests` and `Nx.Architecture.Tests` in full; the showcase looked at in a headless run, light and dark, wide and 360 px.

## Out of scope

The section switch (641), the number of messages loaded, the server.
