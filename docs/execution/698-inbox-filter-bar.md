# 698 — The filter bar of the customer inbox (app)

- **Type:** feature, part of "the CRM has to hold up against Pancake" (owner, 2026-12-29)
- **Scope:** the omnichannel conversation list of the app filters on the server, with the calls of 697. The internal chat list does not change.
- **Depends on:** 697 (server and socket client) and 700 (the CRM section, which takes the customers out of this pane), both merged. The owner wants the inbox to stay plain: "messaging is the main thing here"
- **Declared paths:** `ui/Nx.UI.{Core,ViewModels,Components,Showcase}/`, `app/Nx.Shell/Services/{Omnichannel,Session}/`, `tests/app/Nx.UI.Tests/`, `tests/architecture/Nx.Architecture.Tests/DeadMemberAllowList.cs`

## Findings

- `ConversationListView.axaml` has one filter line for both sections: the tabs All and Unread, the labels button, the more button. `ConversationSidebarFilter.FilterRooms` filters what the device holds, which for customers is the newest 200 (`OmnichannelRoomSessionService.ConversationSyncLimit`). An older unread or tagged conversation is missing without a word.
- `IConversationSocketClient.ListInboxAsync` and `GetInboxCountsAsync` give the filtered pages and the counts. Nothing in the app calls them.
- `MakeOmnichannelConversationKnownAsync` and `WorkspaceViewModel.OpenCustomerConversationAsync` already open a conversation the list does not hold.
- `CustomerListViewModel` solves the same problems for the customers screen: a page that is replaced by a newer wish, pushes between a request and its answer, a clock, reads at most once in two seconds, failure with a retry. Share what is the same instead of writing it twice.

## Decided

1. **The line**, in the customer section only: tabs `Tất cả`, `Chưa đọc`, `Chưa trả lời`, the last two with their count, then one filter button. The labels button goes there; its tags and "manage tags" move into the filter panel. The internal section keeps its line as it is.
2. **The panel** behind the button, in this order: phone (either, has one, has none); in charge (anyone, me, nobody with its count, a colleague); tags; dates (today, 7 days, 30 days, or from a day to a day). One tap applies; there is no "apply" button. One "clear" for all of it. Steps and tasks are not here: the CRM section filters by them. A member without the assign permission gets no colleague choice.
3. The button shows that something is chosen and how many choices, not their names. Every text is short, without parentheses, in both resx files. No amounts of money.
4. **Every filter asks the server.** When all chosen filters can be decided from what the device holds (unread, in charge, tags, dates), the matching rows of the device show at once and the answer replaces them. Without an answer they stay, with a strip that says so and a retry; when nothing can be shown, the empty state says it and offers the retry.
5. **Dates** are whole days on the device's calendar: `from` is the local midnight that starts the first day, `to` the local midnight after the last day, over a change of summer time too. The server leaves `to` itself out.
6. **Order** is the server's: newest first, and the longest waiting first with `Chưa trả lời`. Pinned rows do not jump ahead in a filtered list.
7. **Pages:** 50 rows, the next one when the end comes near, no conversation twice, a page of an older wish never lands.
8. **Live:** a pushed conversation updates its row. When it no longer matches by what the device can decide, it leaves; whatever only the server can decide (not answered, phone) is read again, at most once in two seconds. The conversation on screen stays in the list until another one is opened, or an agent who answers would lose the row under their hand. Counts are read when the section opens, after a reconnect and after pushes, at most once in ten seconds, and not while the section or the window is out of view.
9. Results stay with the filter: they do not enter the unfiltered list, the unread totals or the local store. Opening one goes the way 688 opens a customer.
10. The search box narrows the rows shown, as today. The Back key on the phone and "clear filters" of the empty state take the new filters away as well. Changing the section or signing out clears them.
11. The bound of 10 tags is kept on the client: an eleventh choice is refused with a word, never sent. No accounts are sent. Update the three entries of 698 in `ClientGuardCoverageTests` and the 697 entries from `DeadMemberAllowList` that are used now.
12. The offline Showcase answers the filters from its own data, so that the pictures are real.
13. A permission lost while a filter is on closes it, and nothing of the rows remains.

## Definition of done

- View-model tests: each filter reaches the request; three combined; older wish; push between request and answer; a row that stops matching, and the one on screen that stays; paging; failure with and without device rows; dates at a summer-time change; the bounds; a lost permission; section change.
- Session tests: mapping, names, no write to the store.
- Headless tests: the line at the list's own width and at 320 px in both languages with counts of three digits (99+ above 99), touch height 44 on the phone, keyboard, accessible names, Back.
- Pictures in one PR comment, light and dark, desktop 1440 and phone 390: the line, the panel, a filtered list, nothing found, no answer.
- Each production line of the rules above fails a test when taken out.

## Verification

`Nx.UI.Tests` folder by folder, `Nx.Architecture.Tests`, build of `app/Nx.Desktop`.
