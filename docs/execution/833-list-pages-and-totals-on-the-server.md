# 833 — Page numbers, totals, orders and filters for the portal's long lists

> **Type:** feat
> **Scope:** `contracts`, `server/identity`, `server/chat`, `server/omnichannel`, `socket`
> **Depends on:** none. Runs beside 831 (`wasm/**`), which it does not touch, and beside 828, which also edits `DeadMemberAllowList.cs`: whoever merges second takes master in first. No other prompt that changes `contracts/` or adds a migration may run at the same time.
> **Declared paths:**
> - `contracts/Nx.Contracts.Common/Paging/**`
> - `contracts/Nx.Contracts.Identity/People/**`
> - `contracts/Nx.Contracts.Identity/StaffRecords/{PersonRowWire.cs,C2S/ListPeople.cs,S2C/ListPeopleReply.cs}`
> - `contracts/Nx.Contracts.Identity/Audit/{C2S/ListAuditLog.cs,S2C/ListAuditLogReply.cs}`
> - `contracts/Nx.Contracts.Chat/Administration/**`
> - `contracts/Nx.Contracts.Omnichannel/Customers/C2S/ListCustomerBook.cs`
> - `contracts/Nx.Contracts.Omnichannel/Customers/S2C/ListCustomerBookReply.cs`
> - `tests/contracts/Nx.Contracts.Tests/**`
> - `server/Nx.Domain/Common/**`, `server/Nx.Domain/Identity/Audit/AuditLogQuery.cs`, `server/Nx.Domain/Omnichannel/Customers/**`, `server/Nx.Domain/Chat/Rooms/AdministeredRoomRecord.cs`
> - `server/Nx.Abstractions/Identity/{IAuditLogService.cs,StaffRecords/**}`, `server/Nx.Abstractions/Chat/Rooms/IRoomAdministrationService.cs`, `server/Nx.Abstractions/Omnichannel/ICustomerBookService.cs`
> - `server/Nx.Abstractions/Persistence/Identity/{IAuditLogReader.cs,IStaffRecordStore.cs}`, `server/Nx.Abstractions/Persistence/Chat/Rooms/IRoomAdministrationStore.cs`, `server/Nx.Abstractions/Persistence/Omnichannel/ICustomerBookStore.cs`
> - `server/Nx.Application/Identity/{AuditLogService.cs,StaffRecords/**}`, `server/Nx.Application/Chat/Rooms/RoomAdministrationService.cs`, `server/Nx.Application/Omnichannel/Customers/**`
> - `server/Nx.Handlers/Identity/{AuditLogHandlers.cs,StaffRecordHandlers.cs}`, `server/Nx.Handlers/Chat/ChatRoomAdministrationHandlers.cs`, `server/Nx.Handlers/Omnichannel/OmnichannelCustomerBookHandlers.cs`, `server/Nx.Handlers/Internal/**`
> - `server/Nx.Infrastructure/Persistence/Identity/{Audit,StaffRecords}/**`, `server/Nx.Infrastructure/Persistence/Chat/Rooms/{RoomAdministrationSql,PostgresRoomAdministrationStore}.cs`, `server/Nx.Infrastructure/Persistence/Omnichannel/Customers/**`
> - `server/Nx.Infrastructure/Migrations/Scripts/0072_device_session_member_index.sql`
> - `socket/Nx.Socket/Identity/**`, `socket/Nx.Socket/Chat/Administration/**`, `socket/Nx.Socket/Omnichannel/Customers/**`
> - `tests/server/**`, `tests/socket/**`, `tests/architecture/Nx.Architecture.Tests/DeadCode/DeadMemberAllowList.cs`
> - `.agents/skills/postgres-and-tenancy/SKILL.md`, `.agents/skills/identity-and-privacy/SKILL.md`, `docs/pdp-compliance.md`

**Skills:** `wire-and-handlers`, `postgres-and-tenancy`, `identity-and-privacy`, `testing`, `csharp-conventions`, `agent-instructions`.

## Context

The owner wants pages in the lists of the portal. No list packet can be asked for a page today, only the customer book tells how many there are, and people cannot be ordered or filtered by department or role. This prompt gives the server and the socket all of it in one wire step; the portal follows in 834 and in the prompts of its pages. Owner decisions: D1, D7, D9, D10, D12, D16, D17.

## Findings

Read at `f3e202738`.

- Verified: `ListPeople`, `ListAuditLog`, `ListAdministeredRooms`, `ListAdministeredRoomMembers` have no caller in the app; `ListCustomerBook` has one (`CustomerBookSessionService` in `app/Nx.Shell`), which reads by cursor.
- Verified: `StaffRecordService.ListPeopleAsync` refuses without `staff.record.read`. Accounts are then listed by `ListMembersForAdmin`, which answers the first 5,000 and does not say that it cut (`MemberAdminService`).
- Verified: `StaffRecordSql.ListPeople` joins two legs, records and accounts without one, each with its own `LIMIT`. A page number needs the limit over both together.
- Verified: one call of the audit list names one action. The portal asks once per action and merges (`AuditFeed`); its largest ready-made question has six.
- Verified: `CustomerBookService.ListAsync` counts only without a cursor, up to `CustomerBookRules.CountCap` = 1,000.
- Verified by measuring on PostgreSQL 16 with 5,600 accounts of 2 sessions each, 5,800 records, 100,000 contacts, 2,000 rooms, 800,000 audit rows: `PeopleSignInFilter.NotYetIn` takes 4,000–4,500 ms and `Unseen30Days` 720–975 ms **today**; the packet's time-out is 5,000 ms. `device_session` has no index that finds the sessions of a member. With `(organization_id, member_id)`: 104 and 33 ms.
- Verified the same way: a page of people with its total 16–34 ms in every order, provided the last sign-in is read once, grouped by member; one look-up per person takes about 2,900 ms. Counting 7 days of audit takes 156–175 ms, and 3 ms when the counted inner select is ordered by `created_at DESC`.
- Verified: `contracts/Nx.Contracts.Identity/StaffRecords` and its `C2S` stand in `FolderSizeTests` with exact numbers that may only fall, so no file may be added there.
- Verified: `C2SBoundsTests` handles an array of an enum with one `Max…` constant.
- Verified: the portal and its tests build `PeopleQuery`, `PeoplePage`, `PersonRow`, `AuditLogFilter`, `AdministeredRoomsOutcome` and `AdministeredRoomMembersOutcome` by position, and mock the socket interfaces by parameter.
- Verified: `docs/pdp-compliance.md`, "One list of people", describes who sees what in `ListPeople`; it has to name the reader of accounts only.
- Verified: the reason for `HandleListPeopleAsync` in `WireHandlerParityTests` says that the service requires `staff.record.read`; it has to change. `identity-and-privacy` does not name the packet; add a sentence there only if a rule is missing.
- Verified: a role test in `StaffRecordServiceIntegrationTests` expects `Forbidden` from `ListPeopleAsync` without `staff.record.read`; it changes for a caller with `organization.member.read` and stays for one with neither.
- Verified: the portal asks `ListPeople` only with `staff.record.read` (`PeopleListScreen`, `StaffRecordScreen`), so the new answer reaches no page of today.
- Verified: without a page each packet has its own default and cap: people 50 fixed, customers at most 50, rooms 50, members of a room 100 for no number, and the audit log refuses a limit below 1.
- Verified: `MemberBulk.ConfirmAsync` reads the whole account list again before it acts. Behind its first 5,000 an account would be missing, so the portal needs to read chosen accounts by id.

## Tasks

1. **Shape.** In `Nx.Contracts.Common/Paging`: `IPagedRequest` (`int Page`, `int Limit`) and `IPagedReply` (`int Total`, `bool TotalIsMore`). In `Nx.Domain/Common`: one `PageWindow` that turns page, limit and "has a cursor" into mode, offset and limit, or refuses. Rules: `Page` counts from 1, `0` is reading by cursor as today; limit `≤ 0` is 50, above 100 is 100 (for pages; by cursor each packet keeps the default and cap of the findings); refused as `Invalid`: a negative page, a page together with any cursor field, `(long)Page * limit > 10,000`. A page past the end is `Ok`, no rows, the true total. Every numbered answer carries the total; counting stops at 10,001, then `Total = 10,000` and `TotalIsMore`.
2. **People.** `ListPeople` gets `Page`, `Limit`, `Sort`, `Descending`, `Department` (bound as `Search`), `RoleId`, `AccountIds`. `PeopleSort` lies in `Nx.Contracts.Identity/People`: `Name`, `Department`, `StartDate`, `LastSignIn`. The reply gets `Total`, `TotalIsMore`, `Departments` (distinct, the most used first, at most 200, filled on numbered pages); `PersonRowWire` gets `StartDate`.
   - `Limit`, `Department` and `RoleId` work by cursor too: the portal collects everybody who matches that way, since page numbers could jump over somebody while others are added. Only the order is for numbered pages; by cursor another than the default is `Invalid`.
   - `AccountIds` (at most 100): these accounts, in the order of the name, and nothing else. Beside it any filter, page, cursor or single id is `Invalid`. An account that is gone or that the caller may not see is absent.
   - Empty values last in both directions; ties by name, id, leg. `LastSignIn` orders by the same moment the row shows.
   - `Department` compares the stored text exactly, apart from case and outer spaces; `Departments` names each only once under the same comparison. `RoleId` counts only a grant that has not ended.
   - `RoleId` needs the right to the administrative list and `organization.role.read`; `LastSignIn` needs the right to the administrative list. Else `Forbidden`.
   - Somebody with `organization.member.read` and without `staff.record.read` now gets an answer, in both modes: accounts only, those with a record included, with the account's name, also as the key of the order and in the cursor, with empty `RecordId` and every record field empty, protection unknown, no departments. Search looks at the account's name, and e-mail as far as they may see it, and never at a record. `MissingOnly`, `ContractExpiringDays`, `RetentionOverOnly`, `Employment` other than `All`, `NoSignIn`, `RecordId`, `AfterRecordId`, `Department`, and the orders `Department` and `StartDate` are `Forbidden` for them. Active accounts only without the right to the administrative list, as elsewhere.
   - Without either right: `Forbidden`, as today.
3. **Audit log.** `Action` becomes `Actions` (at most 16, no undefined value, empty for all). `AfterId` asks for the entries directly newer than that one, answered newest first; together with `BeforeId` it is `Invalid`. `HasMore` speaks of the direction asked. Every answer carries the total under the same conditions without the cursor, including the rules on staff records and the file library.
4. **Rooms.** `ListAdministeredRooms` gets `Page`, `Sort` (`AdministeredRoomSort`: `Name`, `Members`, `LastActivity`, in `Nx.Contracts.Chat/Administration`) and `Descending`; `ListAdministeredRoomMembers` gets `Page`. Both replies get the totals. Choose the ids of the page first and read the rest for those only.
5. **Customer book.** `ListCustomerBook` gets `Page`. Numbered: count to 10,000. By cursor nothing changes, the cap of 1,000 included.
6. **Migration 0072:** `CREATE INDEX IF NOT EXISTS ix_device_session_member ON device_session (organization_id, member_id)`. Do not add `last_seen_at`: it is written often, and an index on it makes each such write dearer.
7. **Socket.** Existing signatures and positions stay: a new member of a positional record is an `init` property in its body, so neither construction nor deconstruction changes; new questions are new methods. Needed: `PeopleQuery` with the new fields, `PeoplePage` with total and departments, `PersonRow` with the start date; a method for the audit log that takes `Actions`, `BeforeId` or `AfterId` and answers a record with the total, while the old one sends its single action through `Actions`; numbered reading of rooms and of members of a room; `Page` in the customer book. Use one small type for the total everywhere.
   What no production code reads yet gets an entry in `DeadMemberAllowList` whose reason names the page that will read it: people (R3), rooms (R8), audit log (R9), customers (R6).
8. **Texts.** In `postgres-and-tenancy` the sentence "Page by key or sequence, never by `OFFSET`" gets its one exception: numbered lists of the portal through `PageWindow`, inside the first 10,000 rows. `chat-rules` keeps its own rule for messages. `docs/pdp-compliance.md` names what a reader of accounts only gets.
9. **Tests**, against PostgreSQL where SQL is the subject:
   - for people in all four orders and both directions, with many people of one name and empty values: the union of all pages holds everybody exactly once, in order;
   - the total equals the number of rows over all pages for: a reader of records, a reader of accounts only, a member with a narrow view of customers, a reader of the audit log without the right to staff records, and one without the file library;
   - two organizations: no row, no total and no department of the other;
   - each `Forbidden` of task 2; an answer to a reader of accounts has no record id and no record field, for an account that has a record;
   - rows that shift: read page 1, remove one of its people, read page 2, and the total is right; remove the last person of the last page, and that page answers no rows with the total that is left. By cursor, with people added and removed between two reads, everybody who stays comes once;
   - `AccountIds`: an account of the other organization and a locked one for a reader without the administrative right are absent; 101 are refused;
   - the last allowed row of 10,000 and the first refused one; page with cursor; page past the end; 10,001 entries answer 10,000 and "more" (lower the cap in the test rather than writing so many rows, if that is a parameter);
   - audit: six actions in one request equal the merge of six requests; `AfterId` of the first row of page two gives page one back;
   - a contract test: a packet that has a property `Page` implements `IPagedRequest`, and its reply implements `IPagedReply`.
10. **Measure** the final statements at the sizes in the findings and put the table into the pull request, with the PostgreSQL version and "before" values for the two slow filters. `measure/seed.sql` on the branch `pictures/834-portal-paging` builds the data; if the branch is missing, write your own.

## Constraints

- D9: every new statement is bound to the organization, the count too. `SqlTenantIsolationGuardTests` and `SqlSmokeCatalog` get the new statements.
- D17: search text, department and names appear in no log line, no `ToString` and no audit row.
- Wrong: counting with a shorter condition than the rows use. "312" above 290 people also tells a member about customers hidden from them.
- Wrong: ignoring a filter the caller has no right to. The number would then be taken for the answer to it.
- Wrong: `count(*) OVER ()`. It reads all rows for each page and answers nothing past the end.
- Wrong: a new packet for the departments. The folder may not grow, and the page would ask twice.
- `WireProtocol.Version` stays as it is (`wire-and-handlers`).
- `wasm/**`, `app/**` and `ui/**` build without a change. If one does not, a signature was changed instead of extended.
- Stay strictly inside `Declared paths`; any required edit outside them is a blocker issue, not an ad-hoc change.

## Definition of done

- [ ] The tests of task 9 pass, and the paging tests fail when the tie-break by id is taken out of the order
- [ ] `c2s-bounds.v1.txt` grows by exactly three lines, `ListPeople.AccountIds`, `ListPeople.Department` and `ListAuditLog.Actions`, and `ExpectedBoundedFieldCount` is 165; no opcode is added
- [ ] `ListPeople` with `NotYetIn` and with `Unseen30Days` takes less than 300 ms, every numbered page of people, rooms and audit less than 150 ms, and of customers less than 500 ms, at the sizes in the findings; the table is in the pull request
- [ ] `SELECT` on `pg_indexes` after all migrations shows `ix_device_session_member`; both migration lists and `schema-catalog.txt` hold it
- [ ] `git diff --stat origin/master...HEAD -- wasm app ui` (three dots: 831 may have merged meanwhile) is empty, and `Nx.Web.Tests` passes
- [ ] Every entry added to `DeadMemberAllowList` names the page that removes it
- [ ] The pull request says in its first lines: server, portal and app have to be released together; an older app fails on the list of customers, an open portal tab on five lists, because the version of the protocol does not change
- [ ] Every command of Verification ends with 0 warnings and 0 errors

## Verification

```bash
dotnet build server/Nx.Host/Nx.Host.csproj -c Release
dotnet test tests/contracts/Nx.Contracts.Tests/Nx.Contracts.Tests.csproj -c Release --verbosity minimal
dotnet test tests/server/Nx.Application.Tests/Nx.Application.Tests.csproj -c Release --verbosity minimal
dotnet test tests/server/Nx.Host.Tests/Nx.Host.Tests.csproj -c Release --verbosity minimal
dotnet test tests/socket/Nx.Socket.Tests/Nx.Socket.Tests.csproj -c Release --verbosity minimal
dotnet test tests/wasm/Nx.Web.Tests/Nx.Web.Tests.csproj -c Release --verbosity minimal
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
```

## Out of scope

- Anything a person sees in the portal: 834 and the prompts of the pages.
- Totals or page numbers for files, reminders, requests, announcements, tasks and the board.
- `ListMembersForAdmin` and its limit of 5,000; names elsewhere still use it, and work on many accounts does until R3.
- Ordering by given name.
- Removing cursor fields that the portal will no longer need.
