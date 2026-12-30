# 715 — Employees in the portal: list, record page, link to an account

> **Type:** feat
> **Scope:** `wasm`, staff records
> **Depends on:** 712 (merged). In parallel: 711 (pipelines), 713 (file transfer) and 714 (files, server). Shared: the portal's resx files, `AdminSession`, the README, the smoke script, the `admin-portal` skill, and with 714 also the golden files, bounds and allow-lists while decision 4 needs the server; add your lines beside, and merge `master` when told. 718 follows you on the same page; 716 and 717 come after 718.
> **Declared paths:**
> - `wasm/`
> - `tests/`
> - `.agents/skills/admin-portal/SKILL.md`
> - only for the two additions of decision 4, and only for what 712 did not bring: `contracts/Nx.Contracts.Identity/`, `server/` (the read side of staff records), `socket/Nx.Socket/`

## Context

The owner on 2026-12-30: the page "Thành viên" must manage the complete information of employees, not only sign-in data. A record may exist without an Nx account, and only whom the owner grants sees records. 712 built the server. D9, D12 and D17 apply.

**The cut** (one pull request would be too large): 715 is the way in, the list, creating and linking, the record page with what is neither protected nor a repeated row, and every legal text. 718 is the rest of that page. Between the two a record can be neither completed nor deleted: say in the PR that the portal is better deployed after 718.

## Findings

- Verified: the two sources cannot become one list. `ListMembersForAdminAsync` brings all accounts at once (at most 5 000), filtered in the browser. Records come 50 a page, searched and ordered by the server. Merged, a gap would look like a fact.
- Verified: without `organization.member.update` or `.disable` the accounts come from `MemberSearch`: active members only, one page, name and e-mail. `MemberSearchBox` uses the same search and shows the name alone. Accounts waiting for their first sign-in and locked ones are found by neither, although 712 lets both be linked.
- Verified on `feat/712-staff-records` at 028dfead, not merged yet, so read the merged contract first:
  - `StaffRecordSnapshot` has the linked account's id and name, and the manager's id and name. It does **not** say what is missing: `StaffMissingFields` is on the list row only. No reply leads from an account to its record; a row says only `IsLinked`.
  - `CreateAsync` takes an id and a name. Every write answers a status without the new version, so read the record again after each. Creating for an account is therefore three steps (create, read, link), and the last can fail alone.
  - The filter `ContractExpiringDays` includes contracts that have already expired. No reply carries the server's date.
- Verified: every plain member holds `organization.member.read` and enters the portal today. `PermissionSet.HasAdminAccess` asks `AdminPermissions.AccessNodes`, and the entry "members" asks `MemberRead`: somebody who holds only `staff.record.read` is turned away at sign-in.
- Trap, verified: `Members.razor` lets every change to an address with the path `members` pass without a question (`AccountChecks.IsListAddress`), and its `Dispose` aborts a running bulk action or import. With two tabs behind that path, a click on the other tab or on the navigation entry kills an import silently.
- Verified: `MainLayout.Redirect` has one branch per guarded address and none for `members` or below. A `NavigationLock` also holds back such a redirect, and `AdminSession.OnPermissionsChanged` leaves the state `SignedIn`.
- Verified: the administrative list contains erased accounts, and an erasure cuts the link to a record.
- Verified: `NavItem.SeesInboxSettings` counts any other access node next to `ConversationRead`. A new access node would open tags, quick replies and availability to somebody who may only read customers.
- Verified: `MembersScreen.LoadAsync` lists the roles last, and that request syncs an old stored Owner role. It tells nobody: the session keeps its permissions until it is resumed, where `SessionResumeFlow` composes them anew. Loading the page again is enough.
- Verified: the owner of the smoke organization will hold the staff nodes, and many places of `smoke.mjs` open `nav a[href="members"]` and wait for `#members-table`. `AccountChecks.Address(All)`, `Overview.razor` and the way back in `Member.razor` also mean the accounts when they say `members`.
- Verified: `CustomerDetailsScreen.SaveAsync` replaces the form by the present values on `Stale`: what was typed is lost. Do not copy that.
- Verified: both public legal pages contain sentences that become false; decision 12 names them. `LegalPagesTests` pins section ids and phrases and notices no contradiction. `Dsr_Erase_Effect_*` and `Dsr_Export_Includes_*` say nothing about records.

## Decided

1. **Who sees what.** `staff.record.read` is a way into the portal and opens the entry "members"; `manage` and `reveal` without it open nothing. It does not count in `SeesInboxSettings`.
   - Without it the page is today's page: no tab, no request to the record client, no word that a record exists.
   - With it, but without `organization.member.read`: only the employees, no request for accounts.
   - Without `manage`: no control the server would refuse.
   - `members/records/…` without `staff.record.read` leads, like `customers/…`, to the first page the person may open: no request, no message. The same when the right is lost on the page, after the data is dropped.
2. **Two tabs, "Nhân viên" and "Tài khoản",** only for somebody with read; then `members` opens the employees. `members?view=accounts` and every `members?check=…` open the accounts. A link or choice that means the accounts uses `view=accounts` when the viewer holds read and stays `members` otherwise, so the assertion on `Address(All)` in `AccountCheckScreenTests` stays true for the second case. The accounts tab is today's list with bulk actions, import and dialogs unchanged.
   - Leaving the accounts tab while `LeavingLosesWork` asks as leaving the page does; another `check` within the tab does not ask. Gaining read shows the tabs but never swaps the open view.
3. **Employees:** name (link), code, position, department, contract expiry, marks for "thiếu thông tin", "sắp hết hạn", "đã hết hạn", "đã nghỉ" and "chưa có tài khoản". Unaccented search; filters: works here (default), left, all; something missing; contract expired or expiring within 30 or 60 days. The filter for the retention term comes with 718. "Load more", never "all loaded" while there is more. Filters stand in the address as fixed keywords, so that a reload and the way back keep them; 716 has a page of its own and does not link to them. The typed text and names never do. "Today" is the UTC date, as on the server: from the reply if it carries one, otherwise from `TimeProvider`, never the local date.
4. **Two additions to what 712 sends**, where the merged contract still lacks them; if it has both, touch nothing outside `wasm`, `tests` and the skill. No migration.
   - **What is missing** in the reply for one record, from the expression the list uses.
   - **Accounts and their records:** pairs of account id and record id for `staff.record.read`, at most 5 000, with a flag when cut. Opcodes: the first free pair in 712's range `0x1080`–`0x10BF`.

   With the pairs the accounts tab, for a reader, marks "chưa có hồ sơ", links to the record and, on the administrative list, filters by it. A cut answer, or a failed one, is "unknown", never "none": no mark, no "Tạo hồ sơ", but a retry. An erased account has no mark, matches no such filter and offers neither creating nor linking.
5. **Creating** (`manage`) asks for the name only and then opens the record. The id is made once per open form, so that a repeat makes no second record. Creating an account creates no record.
   - Before it creates, the form searches all records, also of those who left, for that name and shows what it finds.
   - From an account there are two choices: "Gắn vào hồ sơ đã có", a search over all records starting with the account's name, where a record with an account cannot be chosen, and "Tạo hồ sơ mới", starting with that name. Nothing else is taken over.
   - When the record was created and the link refused, open the record and say so, with the link offered again. Never start over with a new id.
6. **Linking from a record.** Whoever may read the administrative list (`MemberReading.CanReadAdminList`) picks from it: name, e-mail and status, waiting and locked accounts included, erased ones not, those with a record not to be chosen. Whoever has only `organization.member.read` picks through the member search, with the e-mail beside the name, and reads there that locked accounts and those never signed in are not found. **Unlinking** asks first and says that record and account both stay. "This account already has a record" and "this code is taken" are sentences of their own.
7. **One page per person.** `members/records/{id}` with tabs in the address: "Thông tin cá nhân", "Công việc", "Đăng nhập và thiết bị". Each tab is a component and the tabs are listed in one place, so that 717 and 718 add beside.
   - The last tab is today's content of `Member.razor`, moved into a component and not copied: facts, actions, devices, activity, each under the rights of today. Without an account it offers the link; with an account the viewer cannot find it says so.
   - `members/{memberId}` and `…/sessions` lead a reader to that tab of the linked record. Without a record, without read, or with an unknown answer they stay as they are; only a certain "none" adds the choices of decision 5, for `manage`. The state "erased" stays.
   - No empty tab and no "coming soon" for what 718 brings.
8. **Missing data** is named at the top of the page in plain words, each with a link to its tab where that exists. An item is what the server says is missing; the portal computes none.
9. **Editing** is per section, one form at a time. Dates are calendar dates, never through a time zone. The direct manager is picked by searching the employees; oneself is not offered.
   - **`Stale`:** read again and keep what was typed. When the stored fields of this section are still what the form was opened on, send once more with the new version, because every change to any part of a record raises it. When they already are what was typed, an answer was lost: it is saved. Otherwise show the present value beside each field that differs, and the next save is the user's decision.
   - A reconnect or an update never throws away a form; leaving the page with one asks, but only while signed in and still holding `staff.record.read`: otherwise the question would hold back the redirect with the data on the screen.
10. **In memory only.** Dropped on leaving the page, signing out, another account and loss of `staff.record.read` (`CrmPage` watches only its own right); an answer that arrives afterwards brings nothing back. No name in the page title, address, toast, console or browser storage. No export and no print view. Add this to the skill beside the rule for the CRM.
11. **An owner whose role is older than the nodes** sees the page of today. When the loaded roles give an own role `staff.record.read` and the session does not have it, a line says that employee records are now available, with a button that loads the page again.
12. **Texts** (vi first):
    - erase dialog: an employment record, if there is one, is not deleted with the account; the link is cut, and phone and emergency contact go when the person has left. Export dialog: an employment record, if there is one, is not in the file and is shown by the organization on request. Both stand there for everybody and never say whether one exists.
    - Privacy page, sentences to change: "available only to Staff whose accounts an Organization has created" (employees without an account belong to "Staff"); "the Operator does not seek sensitive data", which stays true of messages only; the closed list of purposes; and in the section on backups, that completed deletions are applied again after a restore. A deleted employment record is in no erasure journal and comes back; use the words of `docs/pdp-compliance.md`. To add: the categories of 712, accidents and occupational disease among them, as sensitive; who sees them; the term the Organization sets.
    - Deletion page: the same sentence on backups; the two places that speak of a Staff member who has an Nx account also tell an employee without one whom to ask; what stays after an account is erased.
    - No legal claim that `docs/pdp-compliance.md` does not make.

## Constraints

- The plausible wrong result: everything works for the owner, and an administrator without the nodes gets a `Forbidden` line, a changed address or a hint. Test that caller first.
- The other plausible wrong result: a second record for the same person, by an account of a cut list shown as "chưa có hồ sơ", by a record made first and an account made later, or by a repeat after a refused link.
- Protected values appear here only as "đã nhập" or "chưa nhập", if at all.
- A retention setting does not go to `Settings.razor`: 713 edits that page and other rights open it. 718 places it.
- Stay strictly inside `Declared paths`; any required edit outside them is a blocker issue, not an ad-hoc change.

## Definition of done

- [ ] A table of caller (none, read, read and manage, read without `member.read`, manage alone, administrator without nodes) against entry, tabs, controls and requests sent; `omnichannel.conversation.read` with `staff.record.read` opens no tags, quick replies or availability. For the administrator the record client receives no call, and the rendered page and its addresses equal today's.
- [ ] `members/records/{id}` opened directly without the right, the right lost there with a form open, and signing out with a form open: no request, no question, no word of a record.
- [ ] An import is running: the other tab and the navigation entry ask, "stay" keeps the run, another `check` does not ask.
- [ ] Old links `members?check=…`, `members/{id}`, `members/{id}/sessions` and the overview's figures reach the same content as before, with and without a linked record.
- [ ] Paging, search and each filter; an old answer does not overwrite a new question; "today" at 02:00 in Vietnam. A cut or failed read of the pairs shows neither mark nor creating, in the list and on `members/{id}`; an erased account shows neither with a good answer.
- [ ] A record made alone, then an account that never signed in, linked once from the record and once from the account: one record at the end. A locked account, and two accounts of one name told apart. Without the administrative list: the sentence on who is not found.
- [ ] Created, link refused: the record is open, and a second try creates nothing.
- [ ] `Stale`: other part changed (one repeat, saved), same field changed (typed text kept, present value shown, nothing sent), `Stale` again on the repeat (no third request), and saved with a lost answer.
- [ ] If decision 4 needed the server: a caller table with `Forbidden` for the default administrator, two organizations, the read as `nx_runtime`, the limit with its flag, `[PacketEncryption(true)]`, and list and detail naming the same missing fields.
- [ ] After each way of dropping, a held answer brings nobody back.
- [ ] The line of decision 11 appears for a stale owner only, and is gone after the resume.
- [ ] The address, page title and both browser stores hold no name or code of an employee and no search text after a walk through list, record and form.
- [ ] `smoke.mjs` creates a record alone, one for an account, links, unlinks, edits, reloads on the record, and shows the page to an administrator without nodes; screenshots of list and record at 360 and 1280 px, light and dark. `SMOKE PASSED`.
- [ ] The erase and export dialogs say in both languages, and both legal pages say, what decision 12 lists, and none of its false sentences is left.
- [ ] Entries of `DeadMemberAllowList` for 712 that this prompt uses are gone; the others of 712 name 718. Those of 714 stay as they are.
- [ ] `python3 .agents/check_instructions.py` reports nothing new.
- [ ] Every Verification command ends with 0 warnings and 0 errors.

## Verification

Build and test `Nx.Web.Tests` and `Nx.Architecture.Tests`; build `wasm/Nx.Web`; one whole `node wasm/Nx.Web/e2e/smoke.mjs`. With decision 4 on the server also `Nx.Contracts.Tests`, `Nx.Application.Tests`, `Nx.Host.Tests`, `Nx.Socket.Tests` and `Nx.UI.Tests`, and a build of `app/Nx.Desktop`. Say in the PR what the session could not run, that the Host must be deployed before the portal, and that the notice members accept at sign-in (`PrivacyNotice_Body`) does not mention employment data and needs the owner's decision.

## Out of scope

- Papers, tax code, bank account, pay, contracts, events, years, leaving, reveal, retention term, deletion (718); files (714, 717); reminders (716).
- Creating records from a file or for many accounts at once, creating an account out of a record, a record for the employee to read, screens in the app, a new version of the notice members accept at sign-in, pictures of employees (719).
