# Paging in the admin portal

Base: master `f3e202738`, read only. Sources: `lists.md` (every list, with lines), `research.md` (31 sources), `measure/` (statements and times), `mock/` (pictures). This file overrules `uiux/design.md` lines 105, 112, 147, 204 and 210 and `uiux/plan.md` line 14 where they say that numbered pages are not used and that no packet is needed.

## 1. The decision in short

1. A list one searches and compares in gets **numbered pages with a total**: people and accounts, customers as a table, chat rooms, members of a room. 50 rows, choice of 20, 50, 100.
2. The **audit log gets "Mới hơn" and "Cũ hơn"**, no numbers. It grows at the top, so a page number means something else a minute later, and nobody looks for page 37; one narrows the dates.
3. **"Tải thêm" stays** for files, the columns of the board, tasks, reminders, announcements, requests and every picker.
4. **Long lists the browser already holds whole** are cut into pages there, with the same component: members of a unit, quick replies, units, channel accounts, duty. No packet.
5. A total is exact up to 10,000 and then says "hơn 10.000". Numbered pages open the first 10,000 rows; the server refuses further ones.
6. One component (`Pager`) and one contract shape (`IPagedRequest`, `IPagedReply`). All packet changes are in one pull request (833). `WireProtocol.Version` stays 1 until the first public release (skill `wire-and-handlers`; `contracts/Nx.Contracts.Common/Wire/WireProtocol.cs:15`), so server, portal and app ship together; section 6 says what an old one meets.

## 2. Each list

| List | Form | Size | Total | Order by head | New filters |
|:--|:--|:--|:--|:--|:--|
| People and accounts (`/members`) | numbers | 50 (20/50/100) | to 10,000 | name, department, start date, last sign-in | department, role |
| Customers, table (`/customers`) | numbers | 50 (20/50/100) | to 10,000, today 1,000 | the five orders of today | none |
| Rooms (`/rooms`) | numbers | 50 (20/50/100) | to 10,000 | name, members, last activity | none; the filters enter the address |
| Members of a room | numbers | 50, fixed | to 10,000 | fixed: role, then name as today | none |
| Audit log | newer, older | 50, fixed | to 10,000 | fixed: newest first | several actions in one request |
| Files | load more | 50 | none | fixed | none |
| Board columns, tasks, customers outside the pipeline, closed deals | load more | as today | as today | as today | none |
| Reminders, past announcements, data requests | load more | as today | none | as today | none |
| Pickers in dialogs | load more | as today | none | none | none |
| Members of a unit, quick replies, units, channel accounts, duty | numbers in the browser (people to add to a unit: only where the browser holds everybody, else load more) | 50; duty 100 | exact | as today | none |
| Roles, tags, proxies, steps, storage, sessions, figures | whole list | - | count | as today | none |

Reasons that are not obvious:
- **Files.** Every page read writes an audit row (`server/Nx.Application/Storage/FileLibraryService.cs:96-108`), the rate is `(2, 5)` (`FileLibraryHandlers.cs:44`), and it is a grid of pictures. Pages would invite leafing, and each leaf is a recorded look.
- **Members of a unit.** Up to 5,000 rows are drawn at once today (`wasm/Nx.Web/Pages/Organization/UnitMembers.razor`, both `foreach`). The browser has them all, so a page costs nothing. The draft of who is in the unit lives in the screen, not in the page, so turning pages loses nothing.
- **No filter by unit in people.** The page of a unit already answers it.
- **No column "role" to order by.** A person has several roles; the filter answers the question.
- **Customers outside the table** change place by themselves while people work, so numbers would move under the reader.

## 3. People, in full

- **Who sees what.** Today three lists exist: whoever reads staff records uses `ListPeople`; whoever may change or lock accounts uses `ListMembersForAdmin`, which answers the first 5,000 accounts and does not say that it cut (`server/Nx.Application/Identity/Members/MemberAdminService.cs:37,105-114`); whoever only reads members uses `SearchOrganizationMembers`, 200 at a time, which the app uses too and which stays as it is. From 833 on `ListPeople` also answers somebody with `organization.member.read` and without `staff.record.read`, with **accounts only**: the name of the account and never that of the record, no record id, no word about records, protection unknown, no list of departments. Name and e-mail are what `SearchOrganizationMembers` already shows the same reader, so nobody learns more than today. A filter or order that needs records is `Forbidden` for them, not ignored: an ignored filter would show a wrong number.
- **Filters in the bar:** working, department, role. In the panel: signing in, contract, missing information, past its time. Department is free text, so its choices come from the server (`Departments`, the most used first, at most 200), not from a fixed list.
- **Rights.** Role filter: the administrative list right and `organization.role.read`. Order by last sign-in: the administrative list right. Otherwise `Forbidden`. A role that has ended does not count.
- **Orders.** Empty values last in both directions. Ties by name, then id, then whether a record exists, so a person is never on two pages.
- **Vietnamese names.** The order is by the full name from the left, as today. Ordering by given name needs a stored column; see section 9.

### Ticks across pages
- Kept when page, size or order changes. Dropped when a filter or the search changes, also by Back, because then one no longer sees why somebody is in; and when one leaves the list.
- A tick is an account, by its id. Who does not sign in, oneself, and whom one may not change have a box that is off, as today (`MemberBulk.BlockReason`, `MemberSelectBox`).
- The box in the head takes only this page. Then one line offers "Chọn tất cả trong 312 người khớp bộ lọc", only when the total is at most 500 and not on a phone.
- That press reads the same filters **by cursor**, at most 5 times 100, and freezes the ids. By page number somebody could be jumped over when a colleague is added or removed between two reads; by cursor nobody who stays is. Nobody who joins later is added. If a read fails, or more than 500 come, nothing is chosen and the line says so. Afterwards it says what it did: "Đã chọn 290 người; 22 không chọn được", with the reasons.
- Two administrators: before the run the ticked accounts are read again, 100 at a time (`AccountIds`). If somebody can no longer be changed, or is gone, the question comes again with the new number, as today (`MemberBulk.ConfirmAsync`). Today that reading is `ListMembersForAdmin`; an account behind its first 5,000 would be missing there and the question would come for ever. The server checks each account again in any case.
- The bar says how many are on other pages: "Đã chọn 31 người (12 ở trang khác)". The question before acting names the number; for locking more than 50 one types the number.
- Never for deleting. No ticks on customers and files beyond what files have today.

## 4. The foot

`1–50 trong 5.120 người` · `Hàng mỗi trang 50` · `‹ Trước 1 … 4 [5] 6 … 103 Tiếp ›` · `Đến trang`

- At most 7 items, first and last always among them. From 10 pages on there is "Đến trang"; a number outside goes to the nearest page.
- Up to 20 entries: only "12 người". One page: no page buttons.
- 900 to 1439 px: arrows without words, no "Đến trang". Below 1100 px the words before the size go too (still read out). So the foot is one line at every width from 900 px; measured at 900, 1000, 1280, 1366, 1439 and 1440.
- Phone: the range above, then `‹ Trước · Trang 3/103 · Tiếp ›`, 44 px high. Pressing "Trang 3/103" asks for a number. No size. The number beside the title is hidden, since the foot says it.
- At the end of 10,000: "Chỉ xem được 10.000 khách đầu. Hãy lọc hẹp hơn để thấy phần còn lại."
- Audit: "Hơn 10.000 hoạt động", "Về mới nhất", "Mới hơn", "Cũ hơn". No range: new entries would make it wrong.
- While a page loads the old rows stay, dimmed, and the foot stays pressable: the last press wins. On failure the old page stays with "Thử lại", and the number shown is the page shown.
- Page past the end (the last row of the last page was removed, or a colleague removed many): the server answers no rows and the true total; the portal goes to the last page there is, replacing the address. If that one is empty too, to page 1, and there it stops. A total of 0 is the empty state, never a correction.
- Rows that shift: when somebody is added or removed between two presses, a row at the edge of a page can be seen twice or be passed over. That is the price of numbers and is accepted for reading. Acting is by id and never by place; "all who match" and the export read by cursor.
- Reading aloud: `nav` with a name, `aria-current="page"`, the range in `role="status"`, focus to the head of the list after a change. Heads that order are buttons inside `th aria-sort`. On a phone the head is out of sight and its buttons out of the tab order; the order is chosen in the filter panel.

## 5. Address, Back, coming back

- `page`, `size`, `sort`, `dir` beside the filters, fixed words and numbers only, defaults left out. The role is an id. Anything unknown counts as the default. A page further than 10,000 rows allow (`10.000 / size`) is brought back to the last one before the server is asked, which would refuse it; the same when a larger size is chosen.
- **Never in the address:** search text and the department (free text). While one of them is set, the page is not written either: page 7 of another question would be a wrong link.
- Turning a page adds an entry to the history, so Back goes to the page before. A correction replaces the entry.
- A page that asks before one leaves it (people today, units with R5) lets a change of its own page through without asking, as `Members.razor:352-359` does for filters.
- Filter, search and order lead to page 1. A new size keeps the first visible row: row 101 at 50 is page 3, at 100 page 2.
- Back from a record: same page, same place, focus on the row. What is not in the address is kept in memory until one leaves the list, locks or signs out.
- Audit: `before=<entry id>` or `after=<entry id>`.

## 6. Contract shape

`contracts/Nx.Contracts.Common/Paging/`:

```csharp
public interface IPagedRequest { int Page { get; } int Limit { get; } }        // Page from 1; 0 = by cursor, as today
public interface IPagedReply  { int Total { get; } bool TotalIsMore { get; } } // TotalIsMore: at least Total + 1
```

| Packet | New fields |
|:--|:--|
| `ListPeople` 0x10A6 | `Page`, `Limit`, `Sort` (`PeopleSort`), `Descending`, `Department`, `RoleId`, `AccountIds[]` (at most 100: these accounts and nothing else) |
| `ListPeopleReply`, `PersonRowWire` | `Total`, `TotalIsMore`, `Departments[]`; row: `StartDate` |
| `ListAuditLog` 0x1030 | `Action` becomes `Actions[]` (at most 16), `AfterId` |
| `ListAuditLogReply` | `Total`, `TotalIsMore` |
| `ListAdministeredRooms` 0x20A0 | `Page`, `Sort` (`AdministeredRoomSort`), `Descending`; reply: both totals |
| `ListAdministeredRoomMembers` 0x20A2 | `Page`; reply: both totals |
| `ListCustomerBook` 0x40F2 | `Page`; the reply has both totals already |

No new packet, no new opcode. Cursor fields stay: pickers, the app and the export use them. Filters, department and role included, work in both ways of reading; only the order is for pages alone. Common rules on the server for pages, one helper: default 50, at most 100; negative page, page together with a cursor, unknown order, or `page × size > 10,000` is `Invalid`; the total uses exactly the conditions of the rows, rights included.

**An old portal or app against the new server.** The five requests change shape while the number of the protocol does not, so an old one still connects and then fails on exactly these five.
- App: only the list of customers (`CustomerBookSessionService.LoadPageAsync`). Chat, inbox, one customer and the export are not touched. Installed apps (the newest tag in the repository is v0.1.5) fail there until they are updated, so the release that carries 833 is a release of server, portal and app.
- Portal: an open tab fails on people, audit, rooms, their members and customers until it is loaded again.
What the person sees then was not tried.

## 7. How fast

Real statements of the repository with all migrations applied, in one organization of 5,600 accounts, 5,800 records, 100,000 contacts, 2,000 rooms of 20 members, 800,000 audit rows. PostgreSQL 16 on this machine, everything in memory, one connection, `nx_app` with row-level security, median of 3, other jobs running beside it.

| Question | Time |
|:--|:--|
| People today, first page | 7–10 ms |
| People, page 1 with total / page 100 / by department / by start date | 16 / 22 / 34 / 21 ms |
| People, filter department / role / search without hit | 10 / 10 / 21 ms |
| People by last sign-in: one look-up per person / one grouped read | 2,715–3,047 / 20 ms |
| Customers, row 9,950: last message, name, added / last purchase / times bought | 3–7 / 114–152 / 117–195 ms |
| Customers, member with a narrow view: page 1 / page 200 / count to 10,000 | 131–182 / 298–420 / 177–290 ms |
| Rooms, page 40 by name / by activity / by members / count | 59–83 / 50–62 / 52–57 / 32–35 ms |
| Audit, any page / count over all / count of 7 days as written / with the order of the index | 0.1–0.8 / 1 / 156–175 / 3 ms |

A second run for the review, with 200,000 audit rows, gave the same picture; the largest differences: last purchase at row 9,950 173 ms, rooms 85 ms. New in it:

| Question | Time |
|:--|:--|
| Room members, row 4,950 of 5,600 / count | 11 / 2 ms |
| Audit, newer entries (most of it is my search for the starting row) / count for a reader without staff records | 21–43 / 2 ms |
| People by cursor, 100 rows of one department / 100 accounts by id with roles and sessions | 15 / 9 ms |

All 6,200 people read in 125 pages came exactly once by name, department and start date. Without the id at the end of the order up to 1,329 of them never came. So the tie-break is not a detail.

Inside 10,000 rows `OFFSET` is fast enough. Behind it grows in a straight line, so the limit is the server's. The rule "never by `OFFSET`" in the skill `postgres-and-tenancy` is changed to allow exactly this.

**A fault on master today.** The filter "chưa vào lần nào" takes 4,000–4,500 ms at this size; the packet gives up at 5,000 ms (`server/Nx.Handlers/Identity/StaffRecordHandlers.cs`, `ListPeople`). "30 ngày chưa vào" takes 720–975 ms. `device_session` has only an index of live sessions per device (`0001_baseline.sql:140-142`). With an index on `(organization_id, member_id)`: 104 and 33 ms. That is migration 0072. `last_seen_at` is left out of the index because it is written often. The review measured 98 and 22–32 ms with the index.

## 8. What each coming prompt gets

Put these sentences into the prompts word for word.

- **R1 (831), running:** nothing.
- **R2 (832):** nothing. 834 follows it.
- **R3 (people):** "The list is numbered with `Pager` and `PageState` (834) and reads `ListPeople` by `Page` (833), for readers of staff records and for readers of accounts alike; `ListMembersForAdmin` no longer fills this page. Heads name, start date and sign-in order the list through `SortHead`, department through the panel; the bar holds working, department and role, the rest goes into the panel. Ticks, 'all who match' (at most 500, five reads of 100 by cursor, ids frozen) and the typed number for locking more than 50 follow section 3 of the paging design. `MemberBulk` keeps the rows it ticked itself and reads them again by `AccountIds`, before the run and where it does so during it, not by `ListMembersForAdmin`. What the screen takes from the whole list today needs its own source: one's own roles (`RoleAuthority`), the number of active owners, and the accounts a file is compared with. Remove the entries of 833 in `DeadMemberAllowList` that name this prompt. In the plan, 'no total in words while the server sends none' is void." Paths to add: `tests/architecture/**/DeadMemberAllowList.cs`, `.agents/skills/admin-portal/SKILL.md` (the sentence on the two lists).
- **R4 (one person):** "Going back to the list opens the same page, place and row; histories inside a record use 'Xem thêm', never numbers."
- **R5 (roles, groups, reminders):** "Members of a unit and units keep the browser pages of 834; the draft and its save bar count people on all pages. The new question on leaving does not come for a change of `page` or `size` of the same unit. Reminders keep 'Tải thêm'."
- **R6 (customers):** "The table is numbered with `Page` (833), 50 a page; a live change refreshes the page shown and never moves to another. Columns of the board, tasks, customers outside the pipeline and closed deals keep 'Tải thêm'. Search text never enters the address, and with it the page does not either."
- **R7 (channels):** "Quick replies keep the browser pages of 834; channel accounts and duty get the same `Pager` over what the browser holds (duty 100 a page), no packet."
- **R8 (organization):** "Rooms and members of a room are numbered with `Page` (833); rooms order by name, members and last activity; filters, order and page stand in the address, the search text does not. Files, announcements and data requests keep 'Tải thêm'. Remove the entries of 833 in `DeadMemberAllowList` that name this prompt." Path to add: that file.
- **R9 (overview, audit, sign-in):** "The audit log asks once with `Actions` (833) instead of once per action and merging in `AuditFeed`; its foot is 'Mới hơn', 'Cũ hơn', 'Về mới nhất' with the total. The old `ListAuditLogAsync` with its tuple and `AuditLogFilter.Action` go once the overview and a person's activity use the new one. Remove the entries of 833 in `DeadMemberAllowList` that name this prompt." Paths to add: that file, `socket/Nx.Socket/Identity/**`, `tests/socket/**`, `Screens/People/MemberActivityScreen.cs`.

Order: 833 now, beside 831 and 828 (running too; 828 and 833 both edit `DeadMemberAllowList.cs`, at different lines: the second to merge takes the other in first). 834 after 832 (it does not need 833). R3 first among the pages, because people is the list the owner looks at; it needs 833 and 834, as do R6, R8 and R9. R5 and R7 need 834 only.

Before 834 is sent out, `design.md` and `mock/` of this folder have to be on a branch `pictures/834-portal-paging`, as was done for 831. This job was not allowed to push.

## 9. Questions for the owner

1. **Order by given name ("tên")?** People in Vietnam often look under "Khoa", not "Bùi". It needs a stored column and a rule for compound names. Proposed: later, if asked for; search finds both today.
2. **A second administrator for acts on more than 300 accounts?** Proposed: no; the limit of 500, the typed number and the audit log are enough for now.

## 10. Not checked

- No .NET build and no test was run, also not by the review. The statement texts measured are mine, built from those of the repository; 833 measures its own.
- What an old app or an open tab shows when it meets the new server; the library throws on a packet that is too short, more is not known.
- PostgreSQL 18, reads from disk, many users at once, growth beyond the sizes above.
- Size of an answer with 100 people or 200 departments on the wire. A test reads a far larger record over the socket today (150 entries of 1,000 characters, `StaffRecordWebSocketIntegrationTests.ReadTheLargestAsync`). By its documentation the rate limit is requests per second and burst: 60 and 60 for people, 20 and 10 for rooms, 30 and 60 for audit, 60 and 10 for customers, so leafing by hand does not reach it.
- The live screens of other products (public pages only, see `research.md`), and a real screen reader.
- The pictures are still: loading, failure and the page question on a phone are described, not drawn.
