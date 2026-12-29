# 700 — A CRM section of its own in the app

- **Type:** feature and move (owner, 2026-12-29: "messaging is the main thing here, add a CRM tab and move the CRM management there")
- **Scope:** the app gets a fourth working section, CRM. The inbox goes back to being for messages. No server or wire change.
- **Depends on:** 688 (the customers list), merged
- **Declared paths:** `ui/Nx.UI.{Core,ViewModels,Components,Showcase}/`, `app/Nx.Shell/Services/{Omnichannel,Session}/`, `tests/app/Nx.UI.Tests/`, `.agents/skills/omnichannel/SKILL.md`

## Findings

- 688 put the customers list behind a switch `Hội thoại | Khách hàng` inside the conversation list pane (`CustomerViewSwitch` in `ConversationListView.axaml`), and the whole care card (steps, need, amount, outcome, tasks, history) stands in the details pane beside every chat. The owner finds this crowded.
- Kommo has pipelines and communication as separate entries of its main menu; HubSpot has contacts, deals and tasks under one CRM entry. Both keep the record and the conversation linked, not mixed.
- `WorkspaceSection` has InternalChat, Omnichannel, Contacts, PersonalMe. The rail is `RailSectionSwitcherView`, the phone's bar `MobileTabBarView`; `SectionSwitcher` remembers what each section was left with; `AppShellView.Back` and `.Keyboard` know the sections.
- `CustomerCareViewModel` follows the active room. `ICustomerCareClient` works by contact.
- `CustomerStageTotalSnapshot` gives the number and the sum of each step; `ListCustomers` pages the customers of one step.

## Decided

1. **`WorkspaceSection.Crm`**, on the rail after the inbox and in the phone's bar between Support and Me, named `CRM`. Shown to whoever may read customer conversations and has a care client. Its badge is the number of overdue tasks of the member, 99+ at most. Five tabs have to fit a phone of 320 px.
2. **The section has two views** with one switch at the top: `Bảng` and `Danh sách`. Desktop opens on the board, the phone on the list; the choice is remembered on the device for as long as the member is signed in. The filter line of 688 (Tất cả, Quá hẹn, Hôm nay, Chưa hẹn, and the filter button) stands above both.
3. **Board** (desktop and tablet widths; a phone shows one step at a time with the steps as a scrolling line above): one column per active step in its order, with name, colour and number of customers. The sum of a step stays in the filter menu as in 688, not on the board. A card has picture, name, channel, the next task and who is in charge: no amount. Each column pages by itself. Cards move by dragging, and by a menu and the keyboard, to another step; the move shows at once and goes back with a word when the server refuses. The customers with only a task and no deal have no column: the list has them, and the board says how many in one quiet line that opens it.
4. **The record.** Choosing a customer opens their record inside the section, never the chat: on the desktop beside the board or list, on the phone as its own page. It holds the care card of today, complete (steps, need and amount, outcome, tasks, history), the phone number, tags, person in charge, channels, export and merge as today, and one clear button `Nhắn tin` that opens the conversation in the inbox. `CustomerCareViewModel` follows a contact there; do not write a second card.
5. **The inbox is for messages.** `CustomerViewSwitch` goes. The details pane of a customer conversation keeps name, phone, tags, person in charge, channels, files and notes as today; of the care it keeps one line: the step with its dot, the next task, and a tap opens the record in the CRM section. Without a deal and a task the line is `Bắt đầu chăm sóc`. The dots and bells on the conversation rows stay: they are information, not controls. A task that comes due while chatting still tells the agent as today, and its notification opens the conversation as today.
6. Going from the record to the chat and back keeps the place: the view, the filters, the scroll position and the open record.
7. Losing the right to read empties the section and leaves it. Signing out, the locked state and the withheld state behave as in the inbox.
8. Everything 688 decided about reads, pushes, clocks and failures holds. The code moves; it is not copied. Delete what the move leaves unused, with its strings and tests.
9. Texts are short, without parentheses, in both resx files. The word `đơn` only for a won one. The blue palette of the app stays.
10. The omnichannel skill gets one line: sales care is managed in the CRM section, the inbox shows it in one line.

## Definition of done

- View-model tests for the section, the board (order, move, refusal, push during a move, paging, a step archived while shown), the record by contact, the line in the inbox, the way there and back.
- Headless tests: rail and phone bar (320, 390, tablet), Back and keyboard on every page of the section, dragging, accessible names, touch height 44.
- 200 customers on the board scroll without building every card; say how it was measured.
- Pictures in one PR comment, light and dark: desktop 1440 board, list, board with a record; phone 390 list, one step, record; the inbox with the one line, before and after.
- Each production line of the rules above fails a test when taken out.

## Verification

`Nx.UI.Tests` folder by folder, `Nx.Architecture.Tests`, build of `app/Nx.Desktop`.
