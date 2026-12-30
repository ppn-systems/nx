# 718 — Employees in the portal: contracts, pay, papers, history, leaving and deletion

> **Type:** feat
> **Scope:** `wasm`, staff records
> **Depends on:** 712, 713, 714, 715, 724 and 725, all merged. 716 (reminders) and 717 (files tab) wait for you, and 719 (pictures) for them.
> **Declared paths:**
> - `wasm/`
> - `tests/wasm/`
> - `tests/architecture/Nx.Architecture.Tests/DeadMemberAllowList.cs`
> - `.agents/skills/admin-portal/SKILL.md`
> **After the new look (733, 734):** It runs after 733, beside 734. Use the shared pieces README describes (`.tabs`, `.form-column`, table, `ListState`) and put its style rules into the sheet of the people group.

## Context

The second half of the staff pages the owner approved on 2026-12-30. 715 brought the page of a person and the unprotected sections, 725 the one list of people, adding, sign-in and merging; this prompt makes a record complete. ID number, tax code, bank account and salary are masked and every opening is audited. After leaving, the organization's term runs. No payroll, timekeeping or leave approval. D12 and D17 apply; 712's decisions 4 to 12 say what the server does.

## Findings

Read on `master` at f1bf9364 and on 725's branch at 21adf8ed. 725 is merged as 8f011aa1 and 733 (the new look, which moved the style sheets and changed the pages' markup) as 58ca79b6: look every line up again. 725 replaced the two tabs, `StaffList`, creating and linking of 715.

Server and client (`IStaffRecordSocketClient`):

- `RevealAsync` is sent once, without a retry; the server limits the rate (`[PacketRateLimit(20, 60)]`; read Nalix's documentation for its meaning). `NotFound` means nothing is entered or the record is gone. `Unavailable` means no key, a wrong key, or a damaged value; the last is in the log all the same. `Salary` opens all pay rows, each with `Readable`.
- A record says `Protection` (`Available`, `NoKey`, `WrongKey`, and `Unknown` as 0), `RemovableAsMistake` and `RetentionOver`. A start date, a leaving date, any row, or a file that is a contract or a decision (714) ends `RemovableAsMistake` for good.
- What a row must have: contract: type and signing date; annex: its contract and signing date, type `NotGiven`, no expiry; pay: date, and a salary or a grade; event: kind, date and text; year: 1900 to 2999, once per record. A row never changes between contract and annex, and an annex never moves to another contract. Social insurance "yes" needs its first date, the other answers refuse one. Days off and overtime are numbers without a "not given": 0 is a real answer there. A leaving reason needs a date. Dates outside 1900 to 2999 are `Invalid`.
- The row limits (100 contracts with annexes, 100 pay rows, 150 events, 80 years) and the largest figures stand in `StaffRecordPolicy` (`server/Nx.Domain`), not in the contract; the contract's `Max…` constants are text lengths plus `WireBounds.TextSlack`. The portal cannot reference `Nx.Domain`, `Nx.Web.Tests` does.
- `Conflict` on a row means the limit, a year already there, or a legal hold; on papers, pay and insurance, leaving or a deleted row, a legal hold; on deleting a record, a term not over, no term, no leaving date or a legal hold alike.
- Under a legal hold the server also counts as emptied: the first date of social insurance when "yes" becomes another answer, and an expiry taken out of a contract. A leaving date taken back is refused too.
- `GetRetentionAsync` takes read, `SetRetentionAsync` and `DeleteAsync` take manage and an administrator's rank. **The server tells that rank:** `SignInWithPasswordOutcome` and `SessionAuthOutcome` carry `IsOrganizationAdmin`, and `IRoleSocketClient.SubscribeOrganizationAdminChanged` each change. Since 725 `AdminSession.IsOrganizationAdmin` holds it and follows it; `StaffRecordScreen` gets it as `isAdmin`. `RoleAuthority.Priority` is no substitute: it needs the administrative list.
- `Working`, the default of `StaffListFilter`, and the contract filter leave out who has left, so the retention filter of `ListPeople` with the default filter finds nobody.

Portal after 725:

- Tabs are listed in `StaffRecordTabs.All`, their addresses in `StaffAddresses`. `StaffMissing` holds null as the tab of ID number, contract, social insurance and salary. The page of a person is `PersonPage.razor`; `StaffRecord.razor` and `Member.razor` only open it.
- `StaffRecordScreen` holds the forms of two sections and the one for giving a sign-in. `IsEditing`, `Cancel`, `Forget`, the `NotFound` branch of `LoadAsync` and, in `PersonPage.razor`, `HasUnfinishedWork` and `LeavingLosesForm` know no others. `OnAccessChanged` there reacts to a lost `staff.record.read`; its `FollowRights` clears the password of the sign-in form alone, nothing for a lost `manage` or `reveal`. The screen's `SaveAsync<T>` reads and writes one type and sends again by itself after `Stale`; papers and pay are read and saved as different types, and decision 7 forbids the repeat for protected values.
- For an account without a record `Record` has an empty `RecordId` and the server's `Protection`. `EnsureRecordAsync` is called inside that private `SaveAsync<T>` only, so rows, papers, pay and leaving do not get it by themselves. When the record turns out to be there with other values, it is `Stale`. As soon as `IsEditing` and `IsBusy` are false, `FollowAccount` goes to the address of the record, which makes a new screen: a new form or dialog that `IsEditing` does not know is lost there.
- The record does not say whether its account is locked. `PersonRow.Account` does, only for a caller with the administrative list right; the screen reads that row but keeps only the e-mail.
- `PeoplePageWordsTests` keeps the words of 725's decision 9 out of the components it lists: add your components there.
- `AdminPermissions` has no constant for `staff.record.reveal`. `StaffListFilter` has no field and no keyword for the retention term, and `PeopleListScreen` never sends `RetentionOverOnly`. For `check` an address without `work` already means all.
- `HasUnfinishedWork` of `Members.razor`, which holds the list (`PeopleList.razor`), must know each dialog on it: one you add there (the retention term) must be reported, or a silent update closes it.
- `CustomerRecordScreen` keeps the phone number in memory and only hides it. That is not a model here: a protected value is not on the page until it is asked for.
- No file in `wwwroot/js` tells .NET that the browser tab was hidden; `update.js` listens to `visibilitychange` for itself. `BrowserSessionVault.SubscribeChanges` with its `StorageListener`, and `session.js`, show how a script calls into .NET and how the subscription ends. `CrmAccessTests` wants every script in `index.html`; its scan for browser stores reads the CRM's files only.
- `PageBusyTests` builds a record with null papers, pay and leaving, and it and `StaffFake` one with `Protection` 0, as does the fake's page of people: give them real ones. The list of `StaffFake` applies the search and the ids, no filter.
- `startHost` of `smoke.mjs` knows no `NX_STAFF_RECORD_KEY`. Its `restart(extra)` starts the same Host with other settings, and an empty value counts as not set.

## Decided

1. **Places.** Papers ("Giấy tờ") on the first tab beside the personal data. New tabs "Hợp đồng", "Lương và bảo hiểm" and "Quá trình", the last with training, discipline, accidents, occupational disease, days off and overtime per year, and leaving. The links of the missing-data line now reach every item. All tabs also open for an account without a record, with everything "chưa nhập"; the first save on any of them goes through `EnsureStaffRecord` (`EnsureRecordAsync`), as 725 does it. Opening a tab makes nothing.
2. **Masked** means "đã nhập" or "chưa nhập", never dots of the real length or last digits.
3. **Reveal** ("Hiện") exists only with `staff.record.reveal` and where something is entered, for one value, or for all salaries at once. Beside it stands that each opening is written to the activity log.
   - One press is one request. A repeat after a timeout, a reconnect or a second press while waiting is never automatic.
   - The value disappears after 30 seconds, and at once when the tab of the page changes, the browser tab is hidden, the page is left, a form opens on it, the connection is lost, or a right is lost. An answer that arrives after one of these is dropped. Seeing it again asks again and writes a second row: nothing is kept for later.
   - It exists as text in the page only: in no attribute, address, title, toast, console, browser store or clipboard button.
4. **Editing a protected value** starts empty with "giữ nguyên", "đổi" and "xóa", also after a reveal; an empty field means keep. The inputs have `autocomplete="off"` and no `name`, so that the browser does not offer them later. `manage` without `reveal` may replace what it cannot see. What was typed leaves memory on `Ok`, cancel, leaving, signing out and a lost right. After `Stale` or a failure it stays in the open form until the user decides.
5. **Protection not available:** no key, "máy chủ chưa bật bảo vệ cho số giấy tờ, tài khoản và lương", with the hint that the operator sets it up; a key that does not open, a sentence of its own that says not to type the values again. In every state but `Available` these inputs and "Hiện" are absent and everything else can be saved. One salary that cannot be read is marked in its row, the others show.
6. **Rows** (contracts with their annexes, pay, events, years) are added and corrected in a dialog and deleted after a question; deleting a contract names its annexes. The type of a contract and the kind of an event start at "Chọn…" and are not sent as 0; for the paper and social insurance 0 is the answer "chưa nhập". An empty salary field is no salary, never 0; an empty field for days or hours is asked for before sending, and a typed 0 is sent. Days and hours take a comma or a point, one decimal. The limits stand in one place of the portal, a test holds them equal to `StaffRecordPolicy`, and at the limit the button says why. A year that is there already is said before sending.
   - The record does not say which contract or salary counts today, so the page lists the rows by date and calls none the present one. The portal does not rebuild 712's rule.
7. **`Stale`** as in 715, with one difference: a write that sets or clears a protected value, or deletes anything, is never repeated on its own. The portal cannot see whether the value changed meanwhile, and says so.
   - A row gets its id once per open dialog. After `Stale` or a lost answer on an added row, read again: if a row with this id is there with what was typed, it is saved; otherwise the next save uses the same id. A new id would add the contract twice. For a salary the page sees only that one is entered, so the user decides.
   - A deleted row or record that is no longer there after a lost answer counts as deleted.
8. **Leaving** takes date and reason; clearing both is "đã quay lại làm". When the person can sign in, the form says that the account stays open, with a link to the sign-in tab to lock it; without an account, or with a locked one, it says nothing of it. The page learns that an account is locked only for whom the server says so; for everybody else the sentence is: "if this person has an account, it stays open until somebody locks it". **Without an account** it also says that phone, contact e-mail and emergency contact stay until somebody empties them, and once the date is saved it offers to do that in one save of the personal section; nothing is emptied unasked, and a legal hold refuses it. With an account they go when the account is erased. Nx locks no account by itself. A correction is offered as "sửa ngày", not as a second leaving.
9. **Retention term**: a line on the list of people, only for `staff.record.read`, "chưa đặt" or the months, with a dialog to change it; and on the list the filter for those whose term is over, which 715 left out. Choosing it also shows who has left; choosing "works here" afterwards takes it off, and an address with its keyword alone means the same as the choice. The dialog proposes no number and says that nothing is deleted by itself.
10. **Deleting a record** asks once more, names the person and says that it cannot be undone. **With an account:** "the details are deleted; the person stays in the list and can still sign in" (a locked one: without the last part; when the page cannot know, the sentence of decision 8). When a leaving date is entered it adds that the date goes too, so that the person stands among those who work here again until the account is locked. **Without one:** "the person disappears from the list". A reader to whom the list does not show accounts without details reads that sentence in every case. Without a record there is nothing to delete and no such control. When the record says neither `RemovableAsMistake` nor `RetentionOver`, the page explains beforehand why it cannot be deleted: no leaving date, no term set, or the leaving date and the term. `Conflict` after that says that a legal hold may be the reason, or that the record changed. The portal does not promise a day of its own.
    - Changing the term and deleting are offered only with `manage` and the administrator's rank the server reports, followed when it changes. Somebody with `manage` alone reads that an administrator must do it; so does a `Forbidden` that comes all the same.
11. Under a legal hold a refused row or a refused emptying says so in the same way, also for the two cases in the findings that look like corrections; other corrections go on.

## Constraints

- The plausible wrong result: values that vanish from the screen and stay in the view model, the form or a held answer. Assert on the screen's state, not only on the markup.
- The other plausible wrong result: a mask such as "••••" sent back as a new number. A save of papers in which only the issue place changed must say keep.
- The third: the countdown restarts on every render, or stops while the browser throttles a hidden tab. Compare with the time of the answer.
- Texts are for a shop manager: no "mã hóa", "khóa đối xứng", node name or status code.
- No server change. A read or a flag that is missing in the merged contract is a blocker issue.
- Stay strictly inside `Declared paths`; any required edit outside them is a blocker issue, not an ad-hoc change.

## Definition of done

- [ ] A table of caller (read; read and manage; read and reveal; all three; all three with the administrator's rank) against every control of the page and of the list, each for a person with an account and a record, without an account, and without a record; the rank gained and lost while the page is open.
- [ ] Each way of hiding of decision 3, with a controlled clock and with an answer held back: the value is neither in the markup nor in the screen's state, and the client received one call.
- [ ] A reveal that times out sends nothing again after the reconnect.
- [ ] Each protected field: keep, set and clear reach the client as such; typing, then cancelling, then opening again shows an empty field.
- [ ] No key, a key that does not open, one unreadable salary: texts and absent controls, the rest saved.
- [ ] Add, correct and delete of every kind of row; an annex goes with its contract; the limit; a year entered twice; an unchosen type or kind and an empty figure are not sent as 0, a typed 0 is; "7,5" and "7.5" are the same.
- [ ] `Stale` on a protected write and on a deletion sends nothing by itself; the typed number is still in the form, and gone after cancel, leaving, signing out and a lost right. Leaving with any of the new forms open asks, as 715's do.
- [ ] An added contract, annex, event and year whose answer was lost, saved again: one row at the end.
- [ ] Deletion: allowed, with and without an account (each with its text and what the list shows afterwards), no leaving date, before the term, without a term, legal hold, `Forbidden`, already gone.
- [ ] A test compares the portal's limits with `StaffRecordPolicy`, the longest term included.
- [ ] Leaving: set, corrected, cleared with its reason, refused under a legal hold; without an account, the contact data emptied on request, kept when declined, and refused under a legal hold; no call to the member client, and the link leads to the sign-in tab.
- [ ] Every item of the missing-data line links to the tab that holds it.
- [ ] The retention filter sends `RetentionOverOnly` without `Working`, also from an address with its keyword alone, which stands there as a fixed keyword.
- [ ] `smoke.mjs` gives the Host a key made at random for the run, enters a sentinel for each protected value, reveals it, waits until it is gone, and finds it, a salary both plain and as the page writes it, in no browser store, address, console line or rendered page afterwards; the audit page shows one row per opening, which names who opened and not whose record it was. After a restart with an empty key the record page says so and still saves the rest; then the key is given back. No screenshot shows an open value. `SMOKE PASSED`.
- [ ] No entry of `DeadMemberAllowList` names 718 any more. A member no screen needs keeps its entry with that as the reason; no column or notice is added for the guard. Entries of 714 for files stay for 717.
- [ ] The skill names the reveal rule beside the rules of 715 and 725; `python3 .agents/check_instructions.py` reports nothing new.
- [ ] The builds end with 0 warnings and 0 errors, and no test of the two projects fails.

## Verification

Build and test `Nx.Web.Tests` and `Nx.Architecture.Tests`; build `wasm/Nx.Web`; one whole `node wasm/Nx.Web/e2e/smoke.mjs`. Say in the PR what the session could not run.

## Out of scope

- Files of a record, and the sentence about them in the deletion questions (717), reminders and their banner (716), pictures (719), a printed or exported labour book, import, bulk changes, copying a value to the clipboard, changing the server's rules, turning a term into automatic deletion.
