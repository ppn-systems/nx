# 688 — The customers screen: who needs care now

- **Type:** feature, app (desktop and phone)
- **Scope:** the list of customers in care (686) as a second view of the omnichannel section, with filters, totals and one-tap opening of the conversation. No board (690), no reports, no server change.
- **Depends on:** 680 (customer care card) and 686 (list on the server), both merged
- **Declared paths:** `ui/Nx.UI.ViewModels/Workspace/` (a folder `Customers/`, plus the wiring in `Sections/`, `SessionEvents/`, `WorkspaceViewModel*.cs`, `WorkspaceNavigationViewModel.cs`), `ui/Nx.UI.ViewModels/Abstractions/`, `ui/Nx.UI.Components/Views/` (conversation list, a folder `Customers/`), `ui/Nx.UI.Components/{Themes,Controls,Behaviors}/`, `ui/Nx.UI.Core/{Models,Resources}/`, `ui/Nx.UI.Showcase/`, `socket/Nx.Socket.Sessions/`, `app/Nx.Shell/`, `tests/app/`, `tests/socket/`, `tests/architecture/Nx.Architecture.Tests/DeadMemberAllowList.cs`

## Findings

- `ICustomerSocketClient` has `ListCustomersAsync` (filter, step, mine, page key, at most 50) and `GetCustomerTotalsAsync`; nothing in the app calls them, `DeadMemberAllowList` holds their members.
- The omnichannel section has the conversation list on the left and the timeline with the details on the right; the card of 680 stands in the details. The phone shows one of them at a time and has four tabs.
- Deal, step and follow-up pushes already reach the app (`CustomerCareViewModel`, list rows).

## Decided

1. **Place:** no new rail icon and no fifth phone tab. Above the omnichannel list stands a two-part switch "Hội thoại" / "Khách hàng"; it is there only with `omnichannel.conversation.read`. "Khách hàng" replaces the conversation list by the customer list; a tap on a customer opens the conversation on the right (phone: on top, Back returns to the same place in the list). The choice holds until the app closes.
2. **Filters:** one line of chips with counts from the totals: Tất cả, Quá hẹn, Hôm nay, Chưa hẹn; a chip with 0 stays. Beside them one button opens: step (all, or one of the organization's steps with its count and sum), and "Chỉ của tôi", on for an agent and off for somebody who assigns. An active step or a changed "mine" shows on that button.
3. **Row:** picture or initials, name, channel mark, step in its colour, no amount (owner decision 2026-12-29: a row shows none, on screen or to a screen reader; sums per step stay inside the menu of the filter button), the next task with its time in the words of the card (Quá hẹn 2 ngày, Hôm nay 15:00) or "Chưa hẹn", and the assigned member's picture when it is not the reader. Two lines, no phone number. Overdue is red and said to a screen reader, not only coloured.
4. **From the row** without opening: "Xong việc" and "Dời hẹn" for the open task, through the write paths of 680 (right click on the desktop, long press on the phone, keyboard menu key). No other action.
5. **Fresh:** pages of 50 while scrolling; the first page and the totals are read again when the view opens, after a reconnect, when a filter changes, at midnight and when a due time passes (one timer). A push of a deal or a task changes the row in place at once and asks for new totals at most once in 2 seconds; a row that no longer fits the filter leaves, one that newly fits is read with the next refresh. An answer to an older filter never lands. The scroll position and the selected row stay.
6. The end of the day is the device's local one; the client sends it with every call, also on a day with a time change.
7. **States:** loading, nothing in care (one line on how a customer gets here), nothing for this filter, no connection (the last rows stay, with the strip the conversation list uses), refused.
8. **Speed:** the list is virtualized; 500 rows scroll without creating a view per row, and closing the view ends timers and subscriptions. Nothing of it is written to the device.
9. Words: "khách", "bước", "việc", "có đơn" as in 680; short, no parentheses; vi and en. The blue palette stays.

## Definition of done

- View model tests for every point of 1 to 7, the late answers and the time change included; each wiring line fails a test when it is taken out.
- Headless view tests: chips, row texts, screen reader names, opening and going back on phone width, the row menu by keyboard.
- Showcase data so the screen works offline.
- `DeadMemberAllowList` loses what is now read.
- Pictures in one PR comment: desktop light and dark, phone; full list, one filter, empty, the filter button open.

## Verification

`Nx.UI.Tests` in parts, `Nx.Socket.Tests`, `Nx.Socket.Sessions` tests, `Nx.Architecture.Tests`.
