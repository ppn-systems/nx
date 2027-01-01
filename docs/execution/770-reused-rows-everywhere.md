# 770 — Contacts, groups, customers and members reuse their rows

**Skills:** `avalonia-client`, `testing`.
**Depends on:** 767, 768, 769 and 825 (merged). 803 (files of customer conversations; `server/`, `contracts/`, `socket/`, `ui/Nx.UI.ViewModels/Workspace/State`) runs at the same time.

## Why

The owner finds the app not smooth on phones (2026-12-31). Since 767 the messages and the chat list keep their built rows and change only the data. The other long lists still build each row that comes into view, and some build every row at once.

## Findings (at `d9688e4a`; read, not run)

- The list and the panel exist: `RowListBox` with `RowStackPanel` in `ui/Nx.UI.Components/Controls/Lists`. Their rules (what a pooled row lets go of, focus, screen reader, lock, closed account) are tested in `tests/app/Nx.UI.Tests/Performance/RowReuseHeadlessTests.cs`.
- Stock `VirtualizingStackPanel` with `CacheLength="0.5"`: `FriendsTabView.axaml:190`, `CustomerBookView.axaml:203`, `CustomerColumnView.axaml:80`, `ClosedDealsColumnView.axaml:61`.
- Plain `ItemsControl`, all rows built at once: the groups (`GroupsTabView.axaml:165`; in a trial 300 groups cost 1.4 s, 188 MB and 8748 visuals) and the members of a room (`MembersPaneView.axaml:25`), which stands with other content in the `ScrollViewer` of `ConversationDetailsView.axaml:206`.
- `FriendsListViewModel.cs:331` calls `ReplaceAll` when one friend changed, which resets the whole list; `JoinedGroupsViewModel.cs:191` makes new items and replaces all of them at every refresh. `ObservableRangeList` already has `SynchronizeTo` and `SynchronizeOrReplaceTo`.
- `ContactsFriendsListViewTests.cs:36` asks for the exact stock panel type.
- `CardDrag` takes the `ListBox` of a pipeline column, and the drag starts on a row.

## Decided

1. The five lists of customers, contacts and groups use `RowListBox` and `RowStackPanel`. Extend the list only by what these rows need; messages and chats behave as before.
2. The members of a room: the same list, built by what is visible in the surrounding scroll area. If that cannot be done without a second scroll bar or a changed look, leave this list, say why in the pull request, and keep the rest.
3. Contacts and groups change only the rows that changed: an item stays the same object while its person or room is the same, and the list is synchronized instead of replaced. A search or a filter that changes most rows may replace.
4. Another plain `ItemsControl` only where its real length can pass about 50 (friend requests, search hits in a chat, add members, share). Count first, list each one in the pull request with its greatest length, and change only those that pass it and need no more than the list control.
5. No look, text, order, gesture or key changes. A row stays as high as before.

## Tasks

1. Groups first, then contacts, customers (both widths), pipeline columns, members.
2. Item identity and synchronization of decided 3.
3. The rules of a pooled row for each new kind of row: context menu, flyout of the "..." button, hover, selection, drag and the picture never pass to the next item; nothing of a customer, a contact or a member is in a pooled row after the item left, after another account was chosen, or while the shell is locked.

## Declared paths

`ui/Nx.UI.Components/Controls/Lists/**`, `ui/Nx.UI.Components/Views/Contacts/**`, `ui/Nx.UI.Components/Views/Customers/**`, `ui/Nx.UI.Components/Views/Details/**`, `ui/Nx.UI.ViewModels/Workspace/Contacts/**`, `ui/Nx.UI.ViewModels/Workspace/Rooms/Members/**`, a view named under decided 4, `tests/app/**`.

## Constraints

- No test asserts milliseconds. No bench code stays in the repository.
- Keyboard: Tab and the arrow keys reach rows below the screen as today, and the focus comes back to the row after a menu.
- Times on a shared machine only compare; give counts and allocations.

## Definition of done

- [ ] Counts as tests, after a warm-up, at 390x844: 300 groups build at most 40 rows; scrolling 500 contacts and 500 customers to the end and back builds at most 40 row trees each; one changed friend changes at most one row and resets nothing
- [ ] A test for each rule of task 3, over every new kind of row; row height after reuse equals that of a fresh row
- [ ] The existing tests of contacts, customers, pipelines (drag included), members and phone layout pass as written; `ContactsFriendsListViewTests` proves fewer containers than items instead of a type
- [ ] Before and after in the pull request: row trees and KB per new row for each list
- [ ] Pictures before and after are equal at 360 and 1320 px in both themes, with invented data
- [ ] All parts of `Nx.UI.Tests` and the architecture tests pass; a full run of `ci.yml`, started by hand on the branch, is green
