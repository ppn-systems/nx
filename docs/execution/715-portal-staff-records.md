# 715 — Employees in the portal: list, record page, link to an account

> **Type:** feat
> **Scope:** `wasm`, staff records
> **Depends on:** 712 (merged). In parallel: 709 (pipelines on the server), which lands soon, and 711 (pipelines), which also works in `wasm/`. Both touch `Strings.resx` and `Strings.en.resx`, `MainLayout.razor`, `NavItem.cs`, `AdminPermissions.cs`, `AdminSession.cs`, `MemberReading.cs`, `MemberSearchBox.razor`, `smoke.mjs`, the portal's `README.md`, `DeadMemberAllowList.cs`, and the tests `NavAreaTests`, `ChannelsNavigationTests`, `PageBusyTests` and `DialogBehaviorTests`: add your lines beside, and when 711 lands first, merge `master` and run everything again. If 714 is open too, it shares the resx files, the allow-list and the skill. 718 follows you on the same page; 716 and 717 come after 718.
> **Declared paths:**
> - `wasm/`
> - `tests/wasm/`
> - `tests/architecture/Nx.Architecture.Tests/DeadMemberAllowList.cs`
> - `.agents/skills/admin-portal/SKILL.md`

## Context

The owner on 2026-12-30: the page "Thành viên" must manage the complete information of employees, not only sign-in data. A record may exist without an Nx account, and only whom the owner grants sees records. 712 built the server and the socket client (`ISocketSession.StaffRecords`). D9, D12 and D17 apply.

**The cut** (one pull request would be too large): 715 is the way in, the list, creating and linking, the record page with what is neither protected nor a repeated row, and every legal text. 718 is the rest of that page. Between the two a record can be neither completed nor deleted: say in the PR that the portal is better deployed after 718.

## Findings

All verified, on `master` at dc4c975b and `feat/712-staff-records` at 517c0cfa.

Server and client of 712:

- `ListAsync` gives 50 records a page, searched and ordered by the server. `StaffRecordQuery.Employment` is `All` unless set. `ContractExpiringDays` includes contracts that have already expired and leaves out who has left; 0 is off. A row says only `IsLinked`, not which account. No reply carries the server's date, which is the UTC date.
- `GetAsync` gives the linked account's and the manager's id and name, and `Missing`, the same fields as on the list row.
- `FindByAccountsAsync` (`0x10A4`) takes at most 100 account ids; more is a malformed packet, not `Invalid`. It returns pairs and leaves out accounts without a record. 5 000 accounts are 50 requests; the server takes 60 at once.
- `CreateAsync` takes an id and a name and answers `Ok` for an id that exists, without changing it. Every write answers a status without the new version, so read the record again after each. Creating for an account is therefore three steps (create, read, link), and the last can fail alone.
- Every change to any part of a record raises its version; a save that changes nothing answers `Ok` and raises nothing. Texts are stored trimmed.
- `Conflict` has two meanings: a taken employee code or an account that already has a record; and, under the organization's legal hold, any value emptied, **unlinking included**. `NotFound` is a deleted record, an erased account or a deleted manager.

Portal:

- The two sources cannot become one list. `ListMembersForAdminAsync` brings all accounts at once (at most 5 000), filtered in the browser. Merged with pages of records, a gap would look like a fact.
- Without `organization.member.update` or `.disable` the accounts come from `MemberSearch`: active members only, name and e-mail. `MemberSearchBox` uses the same search and shows the name alone. Accounts waiting for their first sign-in and locked ones are found by neither, although the server lets both be linked.
- Every plain member holds `organization.member.read` and enters the portal today. `PermissionSet.HasAdminAccess` asks `AdminPermissions.AccessNodes`, and the entry "members" asks `MemberRead`: somebody who holds only `staff.record.read` is turned away at sign-in.
- `NavItem.SeesInboxSettings` counts any other access node next to `ConversationRead`. A new access node would open tags, quick replies and availability to somebody who may only read customers.
- Trap: `Members.razor` lets every change to an address with the path `members` pass without a question (`AccountChecks.IsListAddress`), and its `Dispose` aborts a running bulk action or import. With two tabs behind that path, a click on the other tab or on the navigation entry kills an import silently.
- `MainLayout.Redirect` has one branch per guarded address and none for `members` or below. A `NavigationLock` also holds back such a redirect, and `AdminSession.OnPermissionsChanged` leaves the state `SignedIn`.
- The administrative list contains erased accounts, and an erasure cuts the link to a record.
- `MembersScreen.LoadAsync` lists the roles last, and that request brings an old stored Owner role up to date. It tells nobody: the session keeps its permissions until it is resumed. Loading the page again is enough.
- 712 hides staff roles in the role editor, the bulk dialog and the import (`RoleAuthority.IsOwnerOnlyRole`, `CanGive`). `MemberRolesDialog` and `ProvisionMemberDialog` still offer every role. The server counts a staff role the member **keeps** as given: whoever is not an owner gets `Forbidden` for every save that leaves it ticked. Taking it away needs authority over the member, so only a caller who holds the same nodes and a higher rank can (`RoleAuthority.CanActOn`); the ordinary administrator gets `Forbidden` for every save on such a member. A save without any role is `Invalid`.
- `PermissionSet` lets `*` cover the staff nodes, while the real server sends names only. So a portal test that signs in with `["*"]` becomes a reader of records: `AccountCheckPageTests` opens `members` that way and expects the accounts, `MemberPageRenderTests` opens `members/{id}`. Give those tests the nodes they mean, without the staff ones, and keep every assertion; readers get tests of their own.
- The owner of the smoke organization holds the staff nodes, and many places of `smoke.mjs` open `nav a[href="members"]` and wait for `#members-table`. `AccountChecks.Address(All)`, `Overview.razor` and the way back in `Member.razor` also mean the accounts when they say `members`.
- `CustomerDetailsScreen.SaveAsync` replaces the form by the present values on `Stale`: what was typed is lost. Do not copy that.
- Both public legal pages contain sentences that become false; decision 12 names them. `LegalPagesTests` pins section ids and phrases and notices no contradiction. `Dsr_Erase_Effect_*` and `Dsr_Export_Includes_*` say nothing about records.

## Decided

1. **Who sees what.** `staff.record.read` is a way into the portal and opens the entry "members"; `manage` and `reveal` without it open nothing. It does not count in `SeesInboxSettings`.
   - Without it the page is today's page: no tab, no request to the record client, no word that a record exists.
   - With it, but without `organization.member.read`: only the employees, no request for accounts.
   - Without `manage`: no control the server would refuse.
   - `members/records/…` without `staff.record.read` leads, like `customers/…`, to the first page the person may open: no request, no message. The same when the right is lost on the page, after the data is dropped.
2. **Two tabs, "Nhân viên" and "Tài khoản",** only for somebody with read; then `members` opens the employees. `members?view=accounts` and every `members?check=…` open the accounts. A link or choice that means the accounts uses `view=accounts` when the viewer holds read and stays `members` otherwise, so the assertion on `Address(All)` in `AccountCheckScreenTests` stays true for the second case. The accounts tab is today's list with bulk actions, import and dialogs unchanged but for decisions 4, 12 and 13.
   - Leaving the accounts tab while `LeavingLosesWork` asks as leaving the page does; another `check` within the tab does not ask. Gaining read shows the tabs but never swaps the open view.
3. **Employees:** name (link), code, position, department, contract expiry, marks for "thiếu thông tin", "sắp hết hạn", "đã hết hạn", "đã nghỉ" and "chưa có tài khoản". Unaccented search; filters: works here (default), left, all; something missing; contract expired or expiring within 30 or 60 days. Who has left has no mark for a contract; a leaving date still to come is not "đã nghỉ". The filter for the retention term comes with 718. "Load more", never "all loaded" while there is more. Filters stand in the address as fixed keywords, so that a reload and the way back keep them. The typed text and names never do. "Today" is the UTC date from `TimeProvider`, never the local date.
4. **Accounts and their records.** The accounts tab, for a reader, asks for the loaded accounts in parts of 100, one after the other. It marks "chưa có hồ sơ", links to the record and, on the administrative list, filters by it. An account whose part is not answered or failed is "unknown", never "none": no mark, no "Tạo hồ sơ", but a retry, and the filter says that it is incomplete. An erased account has no mark, matches no such filter and offers neither creating nor linking.
5. **Creating** (`manage`) asks for the name only and then opens the record. The id is made once per open form, so that a repeat makes no second record. Creating an account creates no record.
   - Before it creates, the form searches all records, also of those who left, for that name and shows what it finds.
   - From an account there are two choices: "Gắn vào hồ sơ đã có", a search over all records starting with the account's name, where a record with an account cannot be chosen, and "Tạo hồ sơ mới", starting with that name. Nothing else is taken over.
   - When the record was created and the link refused, open the record and say so, with the link offered again. Never start over with a new id.
6. **Linking from a record.** Whoever may read the administrative list (`MemberReading.CanReadAdminList`) picks from it: name, e-mail and status, waiting and locked accounts included, erased ones not, those with a record not to be chosen. Whoever has only `organization.member.read` picks through the member search, with the e-mail beside the name, and reads there that locked accounts and those never signed in are not found. **Unlinking** asks first and says that record and account both stay.
   - Each refusal has its own sentence: "this account already has a record", "this code is taken", and that a legal hold lets nothing be emptied or unlinked. When a save both changed the code and emptied a field, name both causes.
7. **One page per person.** `members/records/{id}` with tabs in the address: "Thông tin cá nhân", "Công việc", "Đăng nhập và thiết bị". Each tab is a component and the tabs are listed in one place, so that 717 and 718 add beside.
   - The last tab is today's content of `Member.razor`, moved into a component and not copied: facts, actions, devices, activity, each under the rights of today. Without an account it offers the link; with an account the viewer cannot find it says so.
   - `members/{memberId}` and `…/sessions` lead a reader to that tab of the linked record. Without a record, without read, or with an unknown answer they stay as they are; only a certain "none" adds the choices of decision 5, for `manage`. The state "erased" stays.
   - No empty tab and no "coming soon" for what 718 brings.
8. **Missing data** is named at the top of the page in plain words from `Missing`, each with a link to its tab where that exists. The portal computes none.
9. **Editing** is per section, one form at a time. Dates are calendar dates, never through a time zone. The direct manager is picked by searching the employees; oneself is not offered.
   - **`Stale`:** read again and keep what was typed. When the stored fields of this section are still what the form was opened on, send once more with the new version. When they already are what was typed (trimmed), an answer was lost: it is saved. Otherwise show the present value beside each field that differs, and the next save is the user's decision.
   - A reconnect or an update never throws away a form; leaving the page with one asks, but only while signed in and still holding `staff.record.read`: otherwise the question would hold back the redirect with the data on the screen.
10. **In memory only.** Dropped on leaving the page, signing out, another account and loss of `staff.record.read` (`CrmPage` watches only its own right); an answer that arrives afterwards brings nothing back. No name in the page title, address, toast, console or browser storage. No export and no print view. Add this to the skill beside the rule for the CRM.
11. **An owner whose role is older than the nodes** sees the page of today. When the loaded roles give an own role `staff.record.read` and the session does not have it, a line says that employee records are now available, with a button that loads the page again.
12. **Texts** (vi first):
    - erase dialog: an employment record, if there is one, is not deleted with the account; the link is cut, and phone and emergency contact go when the person has left. Export dialog: an employment record, if there is one, is not in the file and is shown by the organization on request. Both stand there for everybody and never say whether one exists.
    - Privacy page, sentences to change: the definition of "Staff" and "available only to Staff whose accounts an Organization has created", because employees without an account belong to "Staff"; "the Operator does not seek sensitive data", which stays true of messages only; the closed list of purposes; and in the section on backups, that completed deletions are applied again after a restore. A deleted employment record is in no erasure journal and comes back; use the words of `docs/pdp-compliance.md`, section "Staff records". To add: its categories, accidents and occupational disease among them, as sensitive; who sees them; the term the Organization sets.
    - Deletion page: the same sentence on backups; the two places that speak of a Staff member who has an Nx account also tell an employee without one whom to ask; what stays after an account is erased.
    - No legal claim that `docs/pdp-compliance.md` does not make.
13. **Role choices.** The member roles and new-account dialogs hide the staff roles from a caller who is not a standing owner, by the rule of 712 (`IsOwnerOnlyRole`). A staff role the member already holds stays visible, because hidden it would be sent along and every save refused. A caller with authority over the member (`CanActOn`) can take it away, and while it is ticked the dialog says that only an owner can save. A caller without that authority reads the same sentence and can send nothing for this member.

## Constraints

- The plausible wrong result: everything works for the owner, and an administrator without the nodes gets a `Forbidden` line, a changed address or a hint. Test that caller first.
- The other plausible wrong result: a second record for the same person, by an account shown as "chưa có hồ sơ" although its part was not answered, by a record made first and an account made later, or by a repeat after a refused link.
- Protected values appear here only as "đã nhập" or "chưa nhập", if at all.
- A retention setting does not go to `Settings.razor`, which other rights open. 718 places it.
- Stay strictly inside `Declared paths`; any required edit outside them is a blocker issue, not an ad-hoc change.

## Definition of done

- [ ] A table of caller (none, read, read and manage, read without `member.read`, manage alone, administrator without nodes) against entry, tabs, controls and requests sent; `omnichannel.conversation.read` with `staff.record.read` opens no tags, quick replies or availability. For the administrator the record client receives no call, and the rendered page and its addresses equal today's, apart from the dialogs of decisions 12 and 13.
- [ ] `members/records/{id}` opened directly without the right, the right lost there with a form open, and signing out with a form open: no request, no question, no word of a record.
- [ ] An import is running: the other tab and the navigation entry ask, "stay" keeps the run, another `check` does not ask.
- [ ] Old links `members?check=…`, `members/{id}`, `members/{id}/sessions` and the overview's figures reach the same content as before, with and without a linked record.
- [ ] Paging, search and each filter; an old answer does not overwrite a new question; "today" at 02:00 in Vietnam.
- [ ] 250 accounts are asked for in three requests of at most 100. When the second fails, its accounts show neither mark nor creating, the others do, and the retry completes them; the same on `members/{id}`. An erased account shows neither with a good answer.
- [ ] A record made alone, then an account that never signed in, linked once from the record and once from the account: one record at the end. A locked account, and two accounts of one name told apart. Without the administrative list: the sentence on who is not found.
- [ ] Created, link refused: the record is open, and a second try creates nothing.
- [ ] Each `Conflict` of decision 6 has its sentence: linking, unlinking, a taken code, an emptied field.
- [ ] `Stale`: other part changed (one repeat, saved), same field changed (typed text kept, present value shown, nothing sent), `Stale` again on the repeat (no third request), and saved with a lost answer.
- [ ] After each way of dropping, a held answer brings nobody back.
- [ ] The line of decision 11 appears for a stale owner only, and is gone after the resume.
- [ ] Both dialogs of decision 13: an administrator holding all three nodes is offered no staff role, nor one that inherits a node; the owner is offered all. On a member who holds one beside another role, that administrator can take it away, and leaving it sends nothing; an administrator without the nodes can send nothing for that member.
- [ ] The address, page title and both browser stores hold no name or code of an employee and no search text after a walk through list, record and form.
- [ ] `smoke.mjs` creates a record alone, one for an account, links, unlinks, edits, reloads on the record, and shows the page to an administrator without nodes; screenshots of list and record at 360 and 1280 px, light and dark. `SMOKE PASSED`.
- [ ] The erase and export dialogs say in both languages, and both legal pages say, what decision 12 lists, and none of its false sentences is left.
- [ ] Entries of `DeadMemberAllowList` for 712 that this prompt uses are gone; the others of 712 name 718 in their reason. Those of other prompts stay as they are.
- [ ] The `admin-portal` skill holds the rule of decision 10, and `python3 .agents/check_instructions.py` reports nothing new.
- [ ] The builds end with 0 warnings and 0 errors, no test of the two projects fails, and the two browser scripts end with `LEGAL PAGES PASSED` and `SMOKE PASSED`.

## Verification

```bash
dotnet build wasm/Nx.Web/Nx.Web.csproj -c Release
dotnet build tests/wasm/Nx.Web.Tests/Nx.Web.Tests.csproj -c Release
dotnet test tests/wasm/Nx.Web.Tests/Nx.Web.Tests.csproj -c Release --no-build --verbosity minimal
dotnet build tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --no-build --verbosity minimal
node wasm/Nx.Web/e2e/legal-pages.mjs
node wasm/Nx.Web/e2e/smoke.mjs
```

Say in the PR what the session could not run, that the Host must be deployed before the portal, and that the notice members accept at sign-in (`PrivacyNotice_Body`) does not mention employment data and needs the owner's decision.

## Out of scope

- Contracts, server and socket client.
- Papers, tax code, bank account, pay, contracts, events, years, leaving, reveal, retention term, deletion (718); files (714, 717); reminders (716).
- Creating records from a file or for many accounts at once, creating an account out of a record, a record for the employee to read, screens in the app, a new version of the notice members accept at sign-in, pictures of employees (719).
