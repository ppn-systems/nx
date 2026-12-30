# 725 — One list of people in the portal

> **Type:** feat
> **Scope:** `wasm`, accounts and staff records
> **Depends on:** 715 and 724, both merged. **718 waits for you**, and after it 716, 717 and 719. In parallel: the test and CI prompts 726 to 730, of which 728 deletes tests and may touch a file of `tests/wasm/`: merge `origin/master` when told.
> **Declared paths:**
> - `wasm/`
> - `tests/wasm/`
> - Only to remove what decision 11 names: `contracts/Nx.Contracts.Identity/`, `server/Nx.Abstractions/`, `server/Nx.Application/Identity/`, `server/Nx.Infrastructure/Persistence/Identity/`, `server/Nx.Handlers/`, `server/Nx.Domain/Identity/StaffRecordPolicy.cs`, `server/Nx.Domain/Identity/StaffRecords.cs`, `socket/Nx.Socket/`, `tests/contracts/`, `tests/server/`, `tests/socket/`, `tests/app/Nx.UI.Tests/Composer/ClientGuardCoverageTests.cs`
> - `tests/architecture/Nx.Architecture.Tests/DeadMemberAllowList.cs`
> - `.agents/skills/admin-portal/SKILL.md`

## Context

The owner on 2026-12-30, on a picture of the page "Thành viên" with its tabs "Nhân viên" and "Tài khoản": "Are account and employee separate?", then: "Research making it one thing, the account; not signing in is fine too; everything must be together", and: "Entering no password is fine too, that means not signing in."

The page gets one list and one page per person. No tab for a second kind, no "create a record", no "link" somebody has to understand. This replaces decisions 2, 4, 5 and 6 of 715, and of 7 what happens to an account without a record; the rest of 715 stays. 724 gives the server side. D10, D12 and D17 apply; none is amended.

## Findings

Verified on 715 as merged (b4e416d6) and 724 as merged (3c3a5083). Read the merged code of both first; where it differs, follow the code and say so in the PR.

- 724: `ListPeople` needs `staff.record.read` and leaves out by itself what the caller may not see; a sign-in choice the caller may not use is `Forbidden`. `EnsureStaffRecord` makes the record of an account, or names the one there. `GiveSignIn` makes the account of a record. `MergeStaffRecords` drops the empty one of two records. `SetStaffRecordAccount` joins an account without a record to a record without an account, and parts them.
- **Trap, the worst one:** `MemberProvisionDialog.SubmitAsync` empties the typed password before it awaits the answer and stays open after a refusal. As soon as "empty" means "does not sign in", a taken e-mail and a second press would silently make somebody without an account.
- `CreateStaffRecord` with an id that exists is `Ok` only with the same name and e-mail, else `Conflict`. `StaffCreateFlow.RenameAsync` of 715 runs only after `Ok`, so after a lost answer and a changed name it is never reached now: decision 3 replaces it.
- A page of `ListPeople` carries the accounts on it as administrative rows, and the cursor is one name with one id: send back what the answer gave, never build one from a row.
- Without a role `ProvisionMember` gives `member`, and a caller without `organization.role.read` sees no roles. A display name has at most 80 characters, a record's name 128.
- `ProvisionMember` is not repeatable: after a lost answer the second try is `Conflict` on the e-mail. Creating a record is, with the same id, name and e-mail.
- `MembersScreen` holds the whole administrative list (at most 5 000). The dialogs, `MemberBulk`, `AccountImport`, `RoleAuthority` and the rule on the last owner work on it, the caller's own row included. `MemberBulk.Selectable`, `Selected` and `HiddenCount` read its `Members` and `Visible`.
- `StaffListScreen.LoadAsync` empties the rows and starts at page one: after every lock, edit or reconnect somebody on page three would lose their place.
- `OverviewScreen` counts "not yet in" over all enabled accounts, whatever the leaving date. The list behind it must show the same number, though it shows who works here by default.
- The five values of `check=` are promised never to be renamed; `ReturnAddress` remembers `members?check=`.
- `MemberPageScreen` serves `members/{id}`; `Member.razor` leads a reader to the record when there is one. `StaffRecord.razor` keeps one screen from one record to the next. Its tabs take one parameter, the `StaffRecordScreen`, whose writes need a record id and a version.
- The administrative list contains erased accounts, `ListPeople` does not. `members/{id}` has the state "erased".
- `StaffRecordPicker` searches records only, so somebody with an account alone, often the owner, cannot be chosen as a manager.
- `smoke.mjs`: `openAccounts` and several other places use `view=accounts` or its tab; `bulkAndImport` and many steps read `#members-table`, `td.member-name`, `td.member-status`, `td.member-roles`, `#members-filter`, `#members-check` and `#members-select-all`. `td.member-name` is compared by its whole text.
- `ProvisionMember` and `GiveSignIn` refuse whoever is below an administrator's rank whatever the nodes, by the packet level and not by a typed `Forbidden`. The server tells the rank: `IsOrganizationAdmin` in `SignInWithPasswordOutcome` and `SessionAuthOutcome`, and `IRoleSocketClient.SubscribeOrganizationAdminChanged`. `AdminSession` reads none of them yet.
- `StaffPersonalTab` of 715 has no field for the contact e-mail of 724.
- `StaffFile` screens do not exist yet, so nothing here touches files.

## Decided

1. **Whose page changes.** Somebody with `staff.record.read` gets the list of people. Everybody else keeps the page of today: same requests, same table, same search, same order, and no request of the staff client. The only difference for them is words: title, menu entry, button and empty texts say "Nhân viên" and "Thêm nhân viên" for everybody. That says nothing about records.
2. **One list** at `members`, over `ListPeople`, 50 at a time with "Tải thêm". Columns: selection; name (link); work (code, position, department); e-mail; sign-in, a badge with last seen below; roles; what needs attention (missing data, contract with its date, left); the row's menu. E-mail is the account's, otherwise the contact e-mail. The number of devices stands on the person's page.
   - Without the administrative right: no roles, last seen, menu of account actions or selection, and the sign-in column says only "Không đăng nhập" or nothing. With `organization.member.read` alone a fixed line says that locked accounts without details are not listed; without it, that only people with details are shown, and the e-mail is the contact e-mail only. Both lines come from the caller's rights, never from what is missing, and stand under the matches of "Thêm nhân viên" too.
   - **Filters:** 715's, and one choice for sign-in: "Tất cả", "Không đăng nhập", "Chờ đăng nhập lần đầu", "Đã khóa", unseen 30 or 90 days, a role that ends, elevated. It replaces the two choices for status and check. Addresses keep the five values of `check=` and gain `no-sign-in` and `locked`. **A `check` without `work` means all**, so that the overview's figure and its list agree. A value the caller may not use counts as "all" and is not sent; "elevated" also needs `organization.role.read`. `view=accounts` disappears.
   - A reload, a lock, an edit and a reconnect keep the rows until the answer is there and read as many pages as were shown.
   - Unseen accounts were ordered by longest unseen; here the order is always the name. Say it in the PR.
3. **"Thêm nhân viên", one form without a tick:** name, e-mail, password. **The password decides.** Below it stands: "Để trống nếu người này không đăng nhập vào Nx. Email khi đó chỉ để liên lạc."
   - **Empty:** the person is made without an account (`CreateStaffRecord`), e-mail optional. Only length 0 is empty; blanks are refused with a sentence.
   - **Typed:** an account (`ProvisionMember`), nothing else. E-mail is required, name at most 80 characters, and now the form shows the roles, "Thành viên" already chosen, and "phải đổi mật khẩu". Whoever cannot read roles sees none; the server gives "Thành viên".
   - **The button says what will happen,** where both ways are open (`manage`, `organization.member.create` and the administrator's rank): "Thêm, không đăng nhập" or "Thêm và cho đăng nhập", because a password manager can fill the field by itself.
   - **After a refusal or a lost answer the choice stays.** Whoever had typed a password cannot send an empty one: they type it again or press "Không đăng nhập" on purpose. After a lost answer the search below runs again before anything is sent.
   - **When the first try did make the person** (a repeat without a password is `Conflict` because name or e-mail was changed meanwhile; or a password was typed after it), read the record with the form's id and go on with it: save the typed name and e-mail there under 715's rule for `Stale`, and give sign-in with `GiveSignIn`. Never a second person.
   - Before it sends, the form searches people of that name, those who left included, and shows them. Somebody who is there without sign-in is offered as "Cho đăng nhập", not as a second entry. Somebody whose leaving date has passed is shown with "đã nghỉ từ ngày …" and only their page is offered: whoever comes back has the leaving date cleared first (718, "đã quay lại làm"), or they stay out of the list and an erasure would empty their contact data.
   - With `manage`, but without `organization.member.create` or below the administrator's rank: no password field, the button "Thêm", and a sentence that an administrator can add sign-in later. With `create` and without `manage`: the form of today, all fields shown and the password required, the button "Thêm", and no help line, because it would hint at records.
   - The rank comes from the server and is followed when it changes. A refusal that comes all the same says that an administrator must do it; without a password the person can still be added.
   - Afterwards the person's page opens, where the details are entered.
4. **One page per person.** `members/{accountId}` shows a reader the same page as `members/records/{id}`, with the same tabs, also when there is no record: every value reads "chưa nhập" and the line on missing data names all of it.
   - **The first save** calls `EnsureStaffRecord`, then saves what was typed and replaces the address. Opening or cancelling makes nothing. If a record turns out to be there, its values go through 715's rule for `Stale`. If the save fails after the record was made, the form stays and the next try uses that record.
   - The heading shows the record's name. When the name in the app differs, the sign-in tab says so. Neither overwrites the other.
   - **E-mail:** the personal section shows and edits "Email liên hệ", under 715's rules for `Stale` and the legal hold; the sign-in tab shows "Email đăng nhập". When both exist and differ, the page says so; when only the account's is there and known, the contact field says that it is used.
   - For somebody who is not a reader, and for an erased account, `members/{id}` is as today.
5. **Sign-in tab without an account:** "Người này không đăng nhập" and, with both rights and the rank, "Cho đăng nhập": name in the app (the record's; longer than 80 has to be shortened), e-mail (the contact e-mail), password, roles. After `Conflict` read the person again: with an account now, show it, and say that the first password typed counts and can be reset; otherwise the e-mail is taken. For somebody who has left it says so first and asks once more.
   - There is no way here to take sign-in away but lock and erase. "Đã khóa" and "không đăng nhập" are two states and never one word.
6. **Merging:** "Gộp với người khác…" in the page's menu, for `manage`. Choose the other person in the same search, by name, code, position and e-mail. The question shows both side by side and says that it cannot be undone when an entry goes.
   - Account alone with record alone: `SetStaffRecordAccount`. Two records: `MergeStaffRecords`. Two accounts cannot be chosen, with the reason.
   - Read both before asking and say what the page can see: both have an account; both have details (one can be deleted first, but only when it says `RemovableAsMistake` or `RetentionOver`, otherwise Nx cannot merge them); an administrator must do it. A `Conflict` after that has one sentence: a legal hold, or the entry to go is somebody's direct manager. `Stale`: somebody changed one.
   - Afterwards open the person whose id the answer names. After a lost answer, or `NotFound` or `Stale` on a repeat, read both: one gone, and the account, if there was one, on the other, means it is done.
   - **The way back:** "Tài khoản này không phải của người này" in the same menu parts account and record. Its question says that both stay as two entries.
7. **Direct manager:** the picker searches people. Somebody without a record can be chosen; their record is made when the form is saved, not when they are picked.
8. **Several at once** as today, for viewers with the administrative right. A row without an account has no box, and no reason either: its sign-in column says it. "Chọn tất cả" covers the rows shown and names their number. The import stays what it is, accounts only, each line with an e-mail and a password.
9. **Words.** "Hồ sơ", "gắn" and "liên kết" are in no text these pages show, headings, empty, loading and not-found texts included, and "thành viên" is not the word for the people listed. The activity log says it the same way (82 to 86, 90 to 94, both languages): "đã thêm thông tin của một nhân viên", still naming nobody. The names of the three permissions keep "hồ sơ nhân viên": they must differ from the rights on accounts. The notice of 715 for an owner whose role is older than the nodes stays.
   - The erase dialog, for everybody: details of employment, if there are any, stay, and phone, contact e-mail and emergency contact go when the person has left. For a reader it adds that the person then stays in the list as "không đăng nhập".
   - Both legal pages: the contact e-mail of an employee, also of one without an account, beside phone and emergency contact, and that without an account the organization empties them itself. No claim that `docs/pdp-compliance.md` does not make.
10. **In memory only**, as decided in 715, now also for the list of people and an open form with its password. Losing `staff.record.read` puts the page of today in the place of the list, without a trace of the names.
11. **What nobody calls any more goes**, on both sides in this one PR: `ListStaffRecords` (`0x1080`/`0x1081`), `FindStaffRecordsByAccount` (`0x10A4`/`0x10A5`), the client's creating without an e-mail, with their store methods, statements, bounds, tests and types (`StaffAccountLink`, and what 724 does not use of `StaffListFilter`, `StaffListRow` and `StaffListPage`); the four values stay as "retired" comments. In the portal: the tabs, the lookup of accounts and records, `StaffAccountPicker`, `StaffLinking`, the refused link in the address, and their texts in both languages. No behaviour of the server changes. A test of the old list that proves a filter of the new one is moved, not dropped.

## Constraints

- The plausible wrong result: a guard is made because a password was lost on the way: emptied by the dialog, dropped by a re-render, or trimmed.
- The second: it looks right for the owner, and an administrator without the nodes gets another order, another count, a `Forbidden` line or a hint. `MembersScreen*Tests`, `MemberSearchPlacesTests`, `MemberBulkTests` and `AccountImportTests` stay unchanged but for words; they are the proof.
- The third: the two old lists merged in the browser. Filters and pages are the server's, or a gap looks like a fact.
- The fourth: an empty record for everybody whose page was opened.
- An e-mail without a password is never dropped silently and never called an account.
- No server behaviour is added. What 724 lacks is a blocker issue.
- Stay strictly inside `Declared paths`; any required edit outside them is a blocker issue, not an ad-hoc change.

## Definition of done

- [ ] A table of caller (administrator without staff nodes; plain member; read; read with `organization.member.read`; read with the administrative right, with and without `organization.role.read`; the same with `manage`; with `manage` and `create`, below and at the administrator's rank; owner) against columns, filters, buttons, menu and requests sent. For the first two the staff client receives no call, and list, order, search, counts and addresses equal those before this prompt.
- [ ] Adding: empty password, with and without e-mail, sends one `CreateStaffRecord` and no `ProvisionMember`; a typed one the reverse. Blanks, an e-mail missing beside a password, an invalid e-mail and a name of 81 characters beside a password send nothing and say why.
- [ ] After `Conflict`, a too short password, a timeout and a reconnect the next press without typing sends **nothing**; after the deliberate "Không đăng nhập" it makes the person.
- [ ] A lost answer, then sent again: one person, with and without a password; also when name or e-mail was changed in between, with the last values, and when a password was typed only then.
- [ ] A refusal by the packet level, not a typed `Forbidden`, on both ways to an account: the sentence of decision 3, and the person can still be added without a password. The rank lost and gained while the form is open.
- [ ] A contact e-mail corrected and emptied on the person's page. Somebody who left: the match offers their page only, and "Cho đăng nhập" there asks once more.
- [ ] Where both ways are open, the button's text and the fields shown follow the password, also when it is set by script as a password manager does. With `create` alone and with `manage` alone the button is "Thêm" and nothing changes.
- [ ] `members/{id}` of an account without a record: tabs and missing data; opening, editing and cancelling send no `EnsureStaffRecord`; the first save sends one, and a second section none. With a record made by somebody else meanwhile nothing of theirs is overwritten.
- [ ] "Cho đăng nhập" with each refusal, and after a lost answer; the badge changes in the list. Without `create`, or without `manage`, it is not there.
- [ ] Merge of account and record from either side, of two records with an empty one from either side, each refusal, and a lost answer sent again; then the way back. Two accounts cannot be chosen.
- [ ] The figure "not yet in" of the overview equals the list behind it, with one of those accounts belonging to somebody who left.
- [ ] On page three: lock, edit, role change and reconnect keep the rows and the place; an old answer does not overwrite a new question.
- [ ] Bulk: rows without an account cannot be selected; the last owner and the caller's own row are guarded as before; a running import asks before leaving and not when a filter changes.
- [ ] A manager without a record is chosen: nothing is sent until the save, then record and manager are there.
- [ ] No typed password is left in the screen's state after success, cancel, leaving, signing out and a lost right. No name, code, e-mail or search text in address, title, toast, console or browser store.
- [ ] A test over both resx files finds none of the words of decision 9 in any text these pages use or in the sentences of the activity log.
- [ ] `smoke.mjs`: the owner adds somebody without a password, and the database has no `member` row for them; gives them sign-in, and they sign in; edits an account without details; merges two entries; an administrator without the nodes, with records in the database, sees the page of before. `bulkAndImport` runs on the one table. Screenshots of list, form (both states) and person at 360 and 1280 px, light and dark. `SMOKE PASSED` and `LEGAL PAGES PASSED`.
- [ ] The golden files, parity list, bounds and `DeadMemberAllowList` have lost what decision 11 removes; entries that named 725 are gone; the others of 712 name 718.
- [ ] The skill says in one bullet: one list of people, an empty password means no account, and who does not read records keeps the page of accounts and asks nothing. `python3 .agents/check_instructions.py` reports nothing new.
- [ ] Every Verification command ends with 0 warnings and 0 errors.

## Verification

Build and test `Nx.Contracts.Tests`, `Nx.Application.Tests`, `Nx.Host.Tests`, `Nx.Socket.Tests`, `Nx.UI.Tests`, `Nx.Web.Tests` and `Nx.Architecture.Tests`; build `app/Nx.Desktop` and `wasm/Nx.Web`; `node wasm/Nx.Web/e2e/legal-pages.mjs` and one whole `node wasm/Nx.Web/e2e/smoke.mjs`. Say in the PR what the session could not run, that Host and portal are deployed together, and that the portal is still better deployed after 718.

## Out of scope

- Papers, pay, contracts, history, leaving, retention and deletion (718); reminders (716); files (717); pictures (719).
- People without an account from a file; merging two filled entries; a choice of everybody a filter matches beyond the rows shown; screens in the app.
