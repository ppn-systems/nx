# 653 — One rebuild for a burst of messages

- **Type:** perf (client)
- **Scope:** the timeline and the conversation list when something arrives
- **Depends on:** nothing. Prompts 652 (picture memory) and 654 (start, hidden dialogs) run at the same time; leave picture hydration and views to them.
- **Declared paths:** `ui/Nx.UI.ViewModels/Workspace/`, `ui/Nx.UI.Core/Text/`, `tests/app/`

## Findings

- `TimelineRowIntake` rebuilds the open room's timeline once per arriving message, edit or reaction. The conversation list already joins a burst (`InvalidateList`), the timeline does not: N messages over M rows cost N times M after every reconnect.
- Each rebuild tokenizes every message body again (`TimelineEntryProjector`) and throws the result away for rows that did not change. `RoomSharedMediaViewModel` searches every body for links too, even while the details panel is closed.
- `OmnichannelSessionEvents` refreshes the whole conversation list directly for every assignment or status push.
- `RoomOpener` rebuilds two or three times per opened room, also when the members that arrived are the ones it had.
- Sidebar search folds the accents of every title and preview again on every letter.

## Decided

1. A push marks the timeline as changed, and one rebuild per pass of the dispatcher follows. What the member does stays immediate, and what reads the rows right after a push sees them current.
2. Work on a body is kept until the message or the names it mentions change. Links are looked for when the panel that shows them is open.
3. Customer pushes use the list's existing way to join a burst.
4. Arriving members cause a rebuild only when a name, picture or membership changed.
5. Folded text is kept per string.

## Definition of done

- A table in the PR with rebuilds, list refreshes and tokenized bodies before and after for: 100 messages into an open room of 500 rows, 100 customer pushes over 500 rooms, one opened room, ten letters typed into the search.
- Tests count that work and fail without the change.
- Tests: order, unread line, read receipts, scroll position, notifications and sound behave as before within a burst; a renamed member changes in mentions already on screen; a recalled message disappears in the same pass as its push.

## Constraints

- Remove code rather than add layers. No compatibility path for an earlier build. A test that only pinned what you replace goes; name it in the PR.
- The findings come from reading code, not from measuring. Check each one first; where it proves wrong or worth nothing, leave the code and say so in the PR.
- No delay by a timer: a single message appears in the pass in which it arrives.
- The plausible wrong fix is a cache whose key misses the mention names, or a flush forgotten on a path of the member's own.

## Verification

`Nx.UI.Tests` and `Nx.Architecture.Tests` in full.

## Out of scope

Picture memory (652), views, the socket layer.
