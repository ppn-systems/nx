# 716 — Remind of contracts, papers and retention terms that are due (server, wire, socket client, portal)

> **Type:** feat
> **Scope:** staff records, portal shell and overview
> **Depends on:** 714, 715, 724, 725 and 718, all merged before you start: 718 brings the screens where a contract, a paper, a leaving date and the retention term are entered and a record is deleted. In parallel: 717 (files tab), which shares the portal's resx, `smoke.mjs`, `README.md`, `components.css`, `PageBusyTests`, `PeoplePageWordsTests`, `StaffRecordScreen`, `docs/pdp-compliance.md` and the skill: add your lines beside, and merge `master` when told. 719 follows you both.
> **Declared paths:**
> - `contracts/Nx.Contracts.Identity/`
> - `server/` (staff records, audit detail, composition), migration `0065_staff_record_reminders.sql`
> - `socket/Nx.Socket/`
> - `wasm/`
> - `tests/`
> - `docs/pdp-compliance.md`, `.agents/skills/admin-portal/SKILL.md`
> **After the new look (733, 734):** It also waits for 734. The count uses `.nav__badge`, inline in the strip; no new `img/nav-*` file. Its lines go into the overview's first block ("what needs you"); `OverviewScreen` has one more accessor since 734, and the shell's notice is not shown on the overview.
> **As merged since this was written:** 725 (8f011aa1), 733 (58ca79b6), 734 (a00450d4), 735 (fac4d75f), 737 (746a51e0) and 718 (e6b4d374). Look every line of the portal up again; where a finding differs from the code, follow the code and say so. 736 (PR 983) is about to land and changes the line that the overview shows when all is well (`InOrderKey`) for an organization without a channel account: reminders count as a checked part of "the system" there. The person's page shows its sections in `Staff*Tab.razor` and `StaffRecordScreen.*.cs`; its look is 738's concern, not yours. `check_instructions.py` reports 13 findings on `master` now.

## Context

The owner on 2026-12-30: Nx tells those who may read staff records about contracts and papers that are about to expire, and about a record whose retention term is over. The organization deletes, Nx only reminds. The reminder must reach somebody who does not open the staff pages. D9, D12 and D17 apply.

## Findings

Read on `feat/725-one-list-of-people-portal` at 0706f092, which contains `master` at f1bf9364 (714, 715, 724). 718 was not implemented: what is said of it comes from its prompt. Read the merged code of 725 and 718 first; where it differs, follow the code and say so in the PR.

- Verified, 712's rules: "left" is `leaving_date <= today`, inline in `StaffRecordSql.ListPeople`; "the contract that counts" there as the fragment `ContractExpiryExpression`. "The term is over" is the fragment `TermOverExpression` there and `StaffRecordPolicy.IsRetentionOver`, which decides the deletion: `leaving date + months < today`, so the day itself is not over yet. A private constant of a `*Sql` class must be contained in a statement of the same class (`SqlSmokeCatalogTests`), so your statements stand in `StaffRecordSql`. `ListPeople` takes only the expiry of the contract that counts, and today as `$4`, which `TermOverExpression` names too; you need type, signing date and expiry of the same row. `MissingExpression` shows how a fragment gets today from the statement (`d.today`).
- Verified, what is ready: `IdentityOpCode` keeps `0x10D0`–`0x10DF` for you, the last audit action is 94, `AuditTargetKind.StaffRecord` is 14, and the member export leaves id and detail out of every audit row with that target. No other part of the reminders exists.
- Verified, pins: the tenant policies in `OrganizationRenameMigrationIntegrationTests` are 69 with `0063` and become 70. The migration lists in `BaselineSchemaMigrationTests` and `SqlMigrationRunnerHistoryIntegrationTests` end with `0064`. `ExpectedBoundedFieldCount` keeps the value you find on `master`: it counts strings and arrays from the client, and your three requests need none.
- Verified, pins in the portal: `NavAreaTests` and `ChannelsNavigationTests` list every page for `*`, and `phoneFlow` in `smoke.mjs` has a list of expected pages. `OverviewScreenTests`, `ChannelHealthPortalTests` and `AccountCheckScreenTests` build an `OverviewScreen`. `PageBusyTests`, `PageLoadingTests`, `ReconnectingPageTests`, `PortalPageInputTests` and `AccountCheckPageTests` register `ChannelAccountsScreen` by hand and need your instance too where a page injects it; `CrmHarness`, `DealStagesPageTests` and `ChannelHealthPortalTests` render `MainLayout` and need it always. The pattern for the audit texts in `PeoplePageWordsTests` ends at 94: take 95 in, and keep the words it forbids ("hồ sơ" among them) out of its texts. The steps for a new page, its icon included, are in `wasm/Nx.Web/README.md`.
- Verified, the handlers of staff records: a typed read has no `[RequirePermission]` but a reason in `WireHandlerParityTests`; a write that answers `MutationResult` has it. The service checks the rank.
- Verified: `MainLayout` shows a number on the area "channels" and a notice on every page, both from one instance that serves the whole app (`ChannelAccountsScreen`, synchronized on `Session.Changed`, read again by a timer). The number is written for `area.Key == "channels"` alone.
- Trap, verified: `MainLayout` calls `SyncAsync` in every session state, and with a temporary password the server refuses everything but the password change and signing out. `SyncAsync` returns early while the client is the same object, and the password change keeps the connection. `AdminSession.ChannelAccounts` is therefore null in `MustChangePassword`; `StaffRecords`, which 715 added, is a plain `_session?.StaffRecords`. Copying `SyncAsync` on it leaves a new HR employee without number and notice until the hourly read, and misses a gained `manage`.
- Verified: the row of pages under the areas (`strip`) shows no number today. `NavArea.s_areas` lists the pages of an area; an entry missing there is in no menu.
- Verified: `/overview` is where a member lands, for everybody whom `OverviewScreen.CanOpen` lets in. What needs attention stands there first.
- Trap: a source of the overview's verdict is named in many places of `OverviewScreen`: `CanOpen`, `HasBlocks`, `Attention`, `IsChecking`, `CanRetryVerdict`, `Verdict`, `LoadAsync`, `RetryVerdictAsync`, `SyncRightsAsync`. Added to `Attention` alone, the page says "Mọi thứ đang ổn" while the source is loading or has failed.
- Verified: the server stores no time zone of an organization. 712 counts days by the server's UTC date.
- Verified: a push needs a subject (`ck_notification_outbox_subject`), a new reason with texts in `Nx.FCM`, and a target the installed apps know (`PushTarget`). Its recipients would be the holders of a node, and roles with inheritance are compiled in C# (`RoleHierarchyCompiler`), not in SQL. The app has no staff screen to open.
- Verified: `organization.legal_hold` is set by an operator in SQL (`docs/deploy/restore.md`); nobody in the portal is told. Under it 712 refuses to delete a record.
- Verified: the server tells an administrator's rank at sign-in and with each change of rights (`IsOrganizationAdmin` in `SessionPrincipalWire` and `MemberPermissionsChangedEvent`, from `EffectivePermissionSet.IsOrganizationAdminOrOwner`). Since 725 `AdminSession.IsOrganizationAdmin` holds it and follows each change. Decision 10 of 718 uses it to offer the deletion: take that same check, no second flag.
- Trap: the filter "contract expiring within N days" of the list of people (725) and the mark "sắp hết hạn" of 715 (60 days, `StaffMarks.ExpiringDays`) know neither your lead times nor hidden items. Leave both as they are; link to your own page, or the numbers disagree.
- Verified: `StaffDates.Today` of the portal is the UTC date of the browser's clock.

## Decided

1. **Computed on read. No worker, no push, no realtime event, nothing in the app.** What is due follows from the dates, so nothing can be sent twice, missed while the Host is down or left over after a correction. The price: somebody who never opens the portal is not reminded. The reminders page and the PR both say so.
2. **Three kinds**, at most one item of each per record:
   - contract: the contract that counts by 712's rule, of a person who has not left;
   - paper: the expiry of the ID card or passport (`paper_expiry`, also where its kind is not given), of a person who has not left;
   - retention: from the first day on which 712 would allow the deletion because the term is over; that day is its due date. None without a term, and none under the legal hold, because nobody could act on it; decision 8 tells why the list is empty.

   Use 712's own expressions for "left", "the contract that counts" and "the term is over", as the fragments that `ListPeople` uses too, not copies.
3. **Lead time is fixed**, no setting: 30 days for a paper; for a contract at most 30 days, for probation at most 7, and never more than a quarter of the days from signing to expiry (rounded down, at least 1). Otherwise a one-month seasonal contract is due from its first day, and the number never falls.
4. **An expiry date is the last valid day.** On that day the item is "expires today", from the next day on "expired". An item never goes by age, only when a new contract or date is entered, the person leaves, or the record is deleted.
5. **"Tạm ẩn"** instead of "done", for one item and for the whole organization. It must never silence an item until it is too late to act:
   - more than 7 days before the due date: it comes back 7 days before that date;
   - in the last 7 days and on the due date: it cannot be hidden (`Conflict`);
   - expired, and always for retention: it comes back after 90 days. Nothing is hidden for ever.

   Hidden means: the stored due date is still the present one, and today is before the stored day of return. A new date therefore brings a new reminder without any cleaning up. The client sends record, kind and the due date it saw; the server recomputes, and answers `Stale` when that item is not due or has another date. It locks the record first, so that a deletion at the same moment gives `NotFound`. Hiding can be taken back. Hiding what is hidden and showing what is shown answer `Ok` and change nothing, the day of return included, without an audit row. Neither raises the record's version, or a colleague's open form would answer `Stale`.
6. **Who may:** counts and list need `staff.record.read`; hiding and showing again need `staff.record.manage`, and for a retention item also the administrator's rank that 712 asks for the deletion. Otherwise somebody who cannot delete could hide the item from everybody who can.
7. **One small table**, key organization, record and kind, with the due date and the day of return; it goes with its record. No member id in it, so erasure and export have nothing to do. **Audit action 95**, target kind 14: hidden (until when) or shown again, with the kind and the record's id, never `targetMemberId`.
8. **Wire**, opcodes from `0x10D0`, three operations:
   - counts: per kind the items due and not hidden, how many of these are over (expired, or a term that is over), and how many are hidden. Also, once somebody has left, whether retention is silent because no term is set or, with a term, because of the legal hold;
   - the due list: due date first, keyset-paged, 50 a page, by kind if wanted, without or only the hidden ones. A row has record id, name, code, kind, probation or not, due date, the day of return if hidden, and otherwise the day of return if this caller hid it now, 0 when they cannot;
   - hide or show again.

   Counts and list carry the server's date, and both come from the same SQL predicate. The portal computes "còn N ngày" from that date, never from `StaffDates.Today`, and does not repeat the rules of 3 and 5. Who may decide on retention it takes from 718's check for the deletion (manage and rank).
9. **In the portal:**
   - **Page** `staff-reminders`, "Việc cần nhắc", in the area of people, beside the one list "Nhân viên". Each row says in words what is due and when, and opens the person's page on the tab of 718 where it can be settled. "Tạm ẩn" names the day of return before it is pressed. A retention row says that the organization decides and Nx deletes nothing, and, to somebody who may not decide, that an administrator must. Beside the switch for hidden items stands their number ("3 mục đang tạm ẩn"). Without the right, `MainLayout.Redirect` leads away.
   - **On that page, one sentence each:** "Nx chỉ nhắc trong trang quản trị này, không nhắc trong ứng dụng"; without a term, "Chưa đặt thời hạn lưu thông tin nhân viên, nên Nx không nhắc được", with a link to where 718 sets it and no number proposed; under the legal hold, that no record may be deleted at present and these reminders come back afterwards.
   - **Number** on that area and on the page's entry, on every page, for everybody with `staff.record.read`: all items due and not hidden.
   - **Overview:** one line per kind with its count and a link to the page; the line about the missing term only for those who may decide on retention. The counts are a full source of the verdict, so somebody with `staff.record.read` alone gets the overview too, and lands there.
   - **Notice on every page** only when something is over and the reader can act on it: contracts and papers for `staff.record.manage`, retention for those who may decide on it. It names the count and links to the page. A notice about each contract 30 days ahead would stand there all year.
10. **One instance for the shell holds counts only.** It reads them only in the state `SignedIn` (so also once a temporary password is changed), after a reconnect and a change of rights or rank, when the overview or the page opens, and every hour, because a portal can stay open for days. It also reads after each write in this tab that can change them: contract rows, papers, leaving date, retention term, deletion, hiding. Connect these writes of 718 through one signal; `StaffRecordScreen.Changed` is raised on every load and is not it. Losing the node, signing out and another account empty it, and a late answer brings nothing back. Names live in the page's own state and go when it is left. No name in the address, the page title, a toast or browser storage.

## Constraints

- D9: `organization_id` in every key and statement, forced row-level security and grants on the new table. Take the schema snapshot anew instead of merging it by hand.
- The plausible wrong result: "handled" as a flag on the record. It hides the next contract too, and an expiry nobody dealt with.
- Counting in the portal by paging the list, or a zero shown when the counts could not be read. Unknown is not zero: no number, and the overview says it is incomplete.
- Texts in both languages, Vietnamese first, with the words of 725 ("thông tin nhân viên", never "hồ sơ"), in words a shop manager uses: "Hợp đồng sắp hết hạn", "Đã hết thời hạn lưu thông tin nhân viên".
- Stay strictly inside `Declared paths`; any required edit outside them is a blocker issue, not an ad-hoc change.

## Definition of done

- [ ] PostgreSQL tests of each kind on the day before the lead begins, its first day, the due day and the day after; a one-year and a one-month contract, a probation of 60 and of 6 days; two contracts signed on one day; an annex; a contract without expiry; a person who left; no term, a changed term, legal hold on and off, each with the reason the counts give. For retention: on every tested date a record is in the list exactly when 712's deletion for the term answers `Ok` to a caller with the rank, the end of a month included.
- [ ] Hiding: 20 days ahead it comes back 7 days before the due date; 7 days ahead and on the due date `Conflict`; when over, after 90 days; the day of return in the row is the one stored. A new expiry, another leaving date and a changed retention term bring it back at once; taking back works; a stale date gives `Stale` and writes nothing; one audit row for each change and none for a repetition, with no name in it; the record's version is unchanged.
- [ ] Counts equal what paging the list finds, per kind, hidden and not hidden. `EXPLAIN (ANALYZE, BUFFERS)` of both with 5 000 records in the PR.
- [ ] Two organizations for every new statement, and one read and one write as `nx_runtime`; hiding another organization's record gives `NotFound`. Deleting a record that has a hidden item works, and so does `MergeStaffRecords` (724): the record that stays keeps its row; one left on the empty record that goes (a paper's expiry hidden, then emptied) goes with it.
- [ ] A table of caller (owner, administrator, HR role with read, HR role with read and manage below and at an administrator's rank, plain member) against the three operations, hiding of a retention item apart, and against the notice. A rank gained or lost while the portal is open changes the notice and the retention rows. The administrator without the nodes gets `Forbidden`, and their portal sends no request for the counts.
- [ ] Signing in with a temporary password sends no request for the counts; after the change the number appears without a reconnect.
- [ ] Portal tests: the number on another page than the list of people; the notice only when something is over; the overview's verdict while the counts load, after they failed, with none and with some; somebody with `staff.record.read` alone lands on the overview; the sentences for no term and legal hold, and neither while nobody has left; the hourly read with a fake clock; losing the node empties number, notice and page.
- [ ] Each write of decision 10 reads the counts once more, and a new contract saved on 718's tab lowers the number without a reload.
- [ ] Days left are right when the browser's date is one day ahead of the server's.
- [ ] `smoke.mjs`: a contract that expired, entered on 718's tab, is told by number, notice and overview line; hiding it removes all three without a reload. On a phone the menu reaches the page (`phoneFlow` expects it). The run ends with `SMOKE PASSED`.
- [ ] Golden files, parity, the pins of the findings, and for action 95 the names and sentences in both languages, `AuditText.KnownActions` and the known keys of the portal's `AuditDetail` updated. `DeadMemberAllowList` gets no new row.
- [ ] `docs/pdp-compliance.md` says in the section on staff records how a term that is over is told, that a hidden reminder comes back, and that without a term nothing is. `wasm/Nx.Web/README.md` names the page in its area. The `admin-portal` skill says in one line that the shell keeps staff counts, never names. `python3 .agents/check_instructions.py` reports nothing new (9 findings on `master` at f1bf9364).
- [ ] Every Verification command ends with 0 warnings and 0 errors.

## Verification

Build and test `Nx.Contracts.Tests`, `Nx.Application.Tests`, `Nx.Host.Tests`, `Nx.Socket.Tests`, `Nx.Web.Tests` and `Nx.Architecture.Tests`; build `app/Nx.Desktop` and `wasm/Nx.Web`; one whole `node wasm/Nx.Web/e2e/smoke.mjs`; `python3 .agents/check_instructions.py`. Without Docker, run the integration tests on a local PostgreSQL (the `testing` skill says how), and say so.

## Out of scope

- Push, e-mail or a line in the app; lead times as a setting; dates of files (714 stores none for a health certificate); birthdays; missing fields, which 712's list shows; deleting a record from the due list; automatic deletion.
