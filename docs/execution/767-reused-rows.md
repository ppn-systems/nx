# 767 — Message and chat rows are reused instead of rebuilt

> **Type:** perf
> **Scope:** `ui`
> **Depends on:** 764 and 765 (merged). In parallel: 763 (start of the app; owns `AppShellView`, `ViewModels/Shell`, `Workspace/Loading`, `Workspace/State`), 769 (CRM; owns `Views/Customers/`), 786 (deletes client tests). 770 uses this list for contacts and customers later
> **Declared paths:**
> - `ui/Nx.UI.Components/Controls/` (new list, panel and helper; `LazyPart.cs`; `ThumbnailImage.cs` if a pooled row must drop its picture)
> - `ui/Nx.UI.Components/Views/Timeline/`, `Views/ConversationTimelineView.axaml.cs`, `Views/ConversationListView.axaml` and `.axaml.cs`
> - a licence notice for the copied code where the repository keeps such notices (search first; `THIRD-PARTY-NOTICES` or a neighbour), `.editorconfig` only if the header guard has a documented way for third-party files
> - `tests/app/`

## Context

The owner finds scrolling not smooth on phones (2026-12-31). The stock panel of Avalonia detaches a row that leaves the view and builds the next one, so a frame of a scroll builds whole message trees. A trial kept built rows and changed only their data. Headless with software drawing, so only the ratios count:

| | Stock panel | CacheLength 0.5 (on master since 764) | Rows reused |
|:--|--:|--:|--:|
| 50 messages one by one at the end | 6.5-7.2 s, about 1 GB | 2.4-2.7 s, about 550 MB | 0.6 s, about 70 MB |
| Worst frame of a message scroll | 77-200 ms | about 84 ms | 11-15 ms |

Compare your result with master, not with the first column.

## The trial

`git fetch origin trial/smoothness` and read `trial/scrolling.patch` with `git show`. It is a study, not a base: never merge that branch. It does not apply to master any more, it has environment switches and `#pragma warning disable`, and it touches contacts and customers, which are 770's. Write the code clean and take the ideas: a list that keeps a built row per kind and changes only `DataContext`; a panel, copied from Avalonia's `VirtualizingStackPanel` (MIT, the version in `Directory.Packages.props`), that hides pooled rows instead of detaching them.

## Tasks

1. The list and the panel for `MessageListView` and the chat list of `ConversationListView`. The copied files keep Avalonia's copyright and licence text and say from which version they come and what was changed, so that they can be compared at an upgrade. Copy only what is used.
2. After new data the inner controls are measured again. Without that the trial used stale heights and looped (80 s, 14 GB). A row's height after reuse equals that of the same item built fresh, for every row kind.
3. A new message at the end is not a jump for the panel. Near the end the list scrolls by distance. That gains nothing with the stock panel, so do not offer it as a gain of its own.
4. One way "to the end" for `MessageListView` (:283) and `ConversationTimelineView` (:73); today they differ by the padding.
5. The chat list: `CacheLength` 0.5 and its context menu built on demand, as 764 did for the contacts. Keyboard, focus return and `MenuBehavior.ClosesOnChoice` stay.

### Rules for a pooled row; each needs a test

- It lets go of its content when its item leaves the list, when the room changes, and when the account closes or the shell locks. A recalled, expired, cleared or deleted text or picture is not in the tree afterwards (D17 and the rule for disappearing messages). A bound on the pool alone is not enough.
- It cannot be reached by a screen reader, Tab, a search of the tree by the app's code, or a hit test, and it never keeps the focus. A row that has the focus is not taken away.
- It drops its decoded picture, because it is not detached any more.
- Selection, hold gesture, open menu, text selection, hover and pressed state never pass to the next item.
- `GetRealizedContainers` and `ContainerFromIndex` give live rows only. `MessageListView.axaml.cs` (:129, :156, :220) uses them for the gaps of the history and for the reader's place: a pooled gap row must not start a load, and a pooled message must not become the anchor.

If the loop of heights or the rules of the focus cannot be solved, stop with a `blocked` issue; do not deliver half of it.

## Definition of done

- Counts as tests, after a warm-up: scrolling 500 messages to the start and back builds at most 40 row trees, 300 chats at most 30; one new message at the end builds at most 1, fifty one by one at most 10; the pool holds at most one screen of rows for each kind. If a limit is not right for a reason you can explain, state yours and the reason in the PR. No test asserts milliseconds.
- A test for each rule above, and the height test of task 2 over every row kind of the timeline and of the chat list, on phone and desktop width.
- The tests for scroll position, older messages, jump to a quoted message, disappearing messages, the phone keyboard, row names, oversee, inbox filter and inbox errors pass as written. If one asks for the exact stock panel type, change it to prove fewer containers than items and name it in the PR.
- A bench of before and after for the two lists, allocations and counts, in the PR text; no bench code in the repository.
- UI tests (in parts, one after another) and `tests/architecture/Nx.Architecture.Tests` pass. Pictures before and after are equal at 360 and 1320 in both themes.
- A draft pull request with green `CI gate`.
