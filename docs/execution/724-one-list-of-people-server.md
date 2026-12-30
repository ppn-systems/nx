# 724 — One list of people on the server

> **Type:** feat
> **Scope:** identity, staff records: wire, server, socket client
> **Depends on:** 712 and 714, merged. In parallel: 715 (portal; it compiles against your socket client and shares `DeadMemberAllowList.cs`), 710 (app; shares the allow-list) and 722 (nothing shared). 725 waits for you, and after it 718, 716, 717 and 719. **Push the wire contract, the socket client and the golden files first**, as a commit of their own that compiles.
> **Declared paths:**
> - `contracts/Nx.Contracts.Identity/`
> - `server/` (staff records, creating an account, the audit list, erasure of an account, composition), migration `0064_staff_record_email.sql`
> - `socket/Nx.Socket/`
> - `tests/contracts/`, `tests/server/`, `tests/socket/`, `tests/architecture/`, `tests/app/Nx.UI.Tests/Composer/ClientGuardCoverageTests.cs`
> - `docs/pdp-compliance.md`, `.agents/skills/identity-and-privacy/SKILL.md`

## Context

The owner on 2026-12-30, on a picture of the portal's page "Thành viên" with its tabs "Nhân viên" and "Tài khoản": "Are account and employee separate?", then: "Research making it one thing, the account; not signing in is fine too; everything must be together", and: "Entering no password is fine too, that means not signing in."

So there is one list of people and one page per person. A guard who never signs in is an entry like any other, "không đăng nhập". This prompt gives the server what that needs; 725 is the portal. D6, D9, D10 and D17 apply; none is amended.

**Chosen:** the tables `member` (who can sign in) and `staff_record` (who works here) stay, and the server joins them.

**Rejected:** a `member` row for everybody with a new status "no credentials".

- Every account administrator reads that table and would see people whose records only the owner's choice may read. D10 also says that members sign in.
- It does not remove the join: an erased account leaves its record behind, so a record without an account exists anyway.
- Unlocking sets `Active`, so a guard locked and unlocked would turn up in chat search, assignment and routing. A `member` row can never be deleted, a record made by mistake can.

## Findings

Verified on `master` at 4105fca0, unless said otherwise.

- `CreateStaffRecord` (`0x1084`) writes one record, `ProvisionMember` (`0x100C`) one account, each in one transaction. `ProvisionMemberAsync` answers `Invalid` for every password the sign-in rules refuse, the empty one included, before it hashes. An empty password can therefore never become an account through it. Leave that untouched.
- `ProvisionMember` needs `PermissionLevel.TENANT_ADMINISTRATOR` and `organization.member.create`. No role sent means `member`. Role decisions run in `RoleCatalogDecision.WriteAsync` and are written under the permission lock with the catalog's stamp (`PostgresMemberCredentialStore.CreateMemberAsync`). Two requests at once with one e-mail meet the unique index uncaught: the second is a fault, not `Conflict`.
- `StaffRecordSql.List` orders by `(name_folded, id)`. `member.name_search` is made by the same expression, so one order over both is possible. `staff_record` has the index for it, `member` has none.
- `SetStaffRecordAccount` joins an account to a record and parts them again. It locks the account already joined, then the record, and the account to be joined only **after** the record. That is safe today because that member lock is `FOR SHARE` and an erasure reaches only records already joined to its member. `NotFound` for an erased or foreign account, `Conflict` when the account has a record or when a legal hold forbids parting. That is the merge of an account-only entry with a record-only one: nothing new is needed for it.
- `CreateStaffRecord` with an id that exists changes nothing and answers `Ok`, also when the name differs.
- `PostgresStaffRecordStore.InSessionAsync` turns a unique or foreign key violation into a status only for a plain `OpStatus`; a typed result ends in an exception.
- Four protected values are bound to their record's id: SQL cannot move them to another record.
- `staff_record` has no e-mail. A start date, a leaving date or any row ends `removable_as_mistake` for good.
- The administrative list needs `organization.member.read` plus `.update` or `.disable`. `SearchActiveMembers` shows any holder of `organization.member.read` the active accounts with their e-mail, and finds them by it.
- Erasing empties the `member` row and keeps it, without a name, with `erased_at`.
- `ListAuditLog` gives `target_id` to everybody with `compliance.audit.read`. For a staff record that is the record's id, and no reader in `wasm/` uses it. A command that writes an account and its record together leaves two audit rows of one instant, one naming the member and one the record: from then on every "value opened" row of that id names a person. Hiding the id is not enough: the pair itself tells that this account has a record. The list also returns `Detail`, with file ids and, for a deleted record, its leaving date; the member export blanks both (`DataSubjectExportBuilder.WriteAudit`). `StaffRecordService.Audit` says why that must not be.
- The portal computes its checks on accounts itself (`AccountChecks.Matches` and `MembersScreen.ApplyFilter` in `wasm/Nx.Web.ViewModels/Screens/`): not yet in, unseen for 30 or 90 days, role ending within 7 days, elevated. "Elevated" is a role held now whose priority is at least `PermissionCatalog.AdminPriority`, and the portal offers it only with `organization.role.read`.
- On 715's branch at b6d7e9ec: the form of the personal section edits by `with` on the `StaffPersonal` it read, so a new last member with a default value survives its saves. It calls `CreateAsync(id, name, ct)` and builds `new StaffPersonal(name)` in its tests.
- The staff band is free from `0x10A6` to `0x10BF`. The highest migration is `0063`. Tenant policies are 69 and stay: no new table.
- Measured by a reader on PostgreSQL 16 with 5 000 people under forced row-level security, warm: two legs under `UNION ALL`, each with the cursor and its own limit, gave pages in 12 to 25 ms (`ListMembersForAdmin`: 39 to 53). The query had 3 of the 11 missing bits and no filter on roles: measure the final one again.

## Decided

1. **Adding somebody needs no new command that writes both tables.** Without a password the portal sends `CreateStaffRecord`, with one `ProvisionMember`. An account without a record is the same person with missing details. So nothing can be half made, and a password lost on its way is refused instead of making somebody who does not sign in.
2. **`ListPeople` `0x10A6`/`0x10A7`**, 50 a page, by name.
   - **Who is in it:** every record, with its account if it has one, and every account without a record that is not erased. A record whose account was erased is a person who does not sign in.
   - **Name:** the record's, otherwise the account's display name. Order and cursor use that one name. The account's display name comes beside it when there are both; neither is copied to the other.
   - **Row:** record id and account id (empty for none), both names, contact e-mail, code, position, department, leaving date, expiry of the contract that counts, missing fields, and for callers with the administrative right the `AdminMemberWire` of the account. "Does not sign in" is the empty account id. An account without a record lacks **all** fields.
   - **Filters:** search, unaccented, over name, code, position, department, contact e-mail and the account's display name, and the account's e-mail for callers whose rows carry it; works here, left or all; something missing; contract expiring within days; retention over; one choice for sign-in: all, no sign-in, not yet in, locked, unseen 30, unseen 90, role ending, elevated, with exactly the portal's rules of today. An account without a record works here, has not left and matches neither contract nor retention.
   - **One person** by a record id or an account id, under the same rights and without the other filters; an empty page when there is nobody. It replaces `FindStaffRecordsByAccount` later.
   - **Rights:** `staff.record.read`, otherwise a typed `Forbidden`. The caller decides further:

   | Beside `staff.record.read` | People | Of the account |
   |:--|:--|:--|
   | the administrative list right | all | everything |
   | `organization.member.read` only | records, and **active** accounts without a record | id, display name and e-mail |
   | neither | records | id and display name |

   A caller without the administrative right gets `Forbidden`, never an empty page, for a sign-in choice other than all and no sign-in. "Elevated" also needs `organization.role.read`, otherwise `Forbidden`. With `organization.member.read` every account in the rows has its e-mail, a locked one with a record too: a gap would mark it. With neither right there is no account e-mail, and a search by it finds nothing. The page says nothing about what it left out, neither a total nor a mark.
3. **`EnsureStaffRecord` `0x10A8`/`0x10A9`:** account id and a record id made by the client. It makes the record of that account and joins it in one transaction, named by the account's display name. When the account has a record already it writes nothing and answers `Ok` with that id, also when two do it at once. `staff.record.read`, `.manage` and `organization.member.read`; an erased or foreign account is `NotFound`, an empty id `Invalid`. A record id that exists and is not this account's is `Conflict`, and nothing is written: the present insert counts it as success. One audit row when a record is made, `StaffRecordCreated` with the record as target and no account id anywhere; none when it was there. Editing the details of somebody without a record begins with it.
4. **`GiveSignIn` `0x10AA`/`0x10AB`:** record id, version, e-mail, display name, password, must change, role grants. It makes the account and joins it to the record in one transaction; the record's version rises. The answer carries status, account id and the needed password length.
   - Rights: those of `ProvisionMember`, its packet level included, and `staff.record.read` and `.manage`. E-mail, password, roles and the seeding of system roles go through the **same code** as `ProvisionMember`, not a copy. The rule on staff roles stays.
   - A password that is empty or made of blanks is `Invalid`.
   - A record that has an account already is `Conflict`, checked before the version, also when the lost first try made it. It does not compare the password: that would let somebody guess another person's. A taken e-mail is `Conflict`; the client reads the record to tell the two apart. Two at once: one account, one `Conflict`, no fault, and the same for `ProvisionMember`.
   - Audit: `MemberProvisioned` and `StaffRecordChanged` with the field `account`.
5. **`MergeStaffRecords` `0x10AC`/`0x10AD`:** two record ids with their versions, for two entries that both have a record. The empty one goes, the other stays and takes over the account, and the contact e-mail where it has none. The answer carries the status and the id of the record that stays; `MutationResult` could not say which.
   - Empty means: `removable_as_mistake`, nothing entered but name and contact e-mail, no row, no file, nobody's manager. When both are empty the second goes.
   - `Conflict` when neither is empty, when both have an account, or under a legal hold; nothing is written. No merge field by field.
   - The same record twice is `Invalid`. `manage` and an administrator's rank, because a record is deleted. Lock members, then records, both in id order; `EnsureStaffRecord` locks its member first as well. Audit as for a deleted record and, on the one that stays, as for a changed one.
6. **Contact e-mail:** column `staff_record.email` (`text NOT NULL DEFAULT ''`), not unique, part of the personal section and of `CreateStaffRecord`, normalized and checked like an account's. It opens nothing: no sign-in, no lookup and no notification reads it. It is independent of the account's e-mail; `GiveSignIn` leaves it as it is.
   - Erasing the account of somebody with a leaving date empties it together with the phone. **For somebody without an account nothing empties phone, contact e-mail or emergency contact by itself:** whoever has `manage` does it on the page, and what is left goes with the record. Under a legal hold emptying it is refused like the others.
   - `CreateStaffRecord` with an id that exists answers `Ok` only for the same name and e-mail, otherwise `Conflict`.
   - The socket client gets a second method for creating with an e-mail, and `StaffPersonal.Email` is its last member with an empty default, so that 715 compiles unchanged.
7. **Audit list** for a caller without `staff.record.read`: a row whose target is a staff record comes with an empty target id **and an empty detail**. Kind, action, time and actor stay. A `StaffRecordChanged` row whose only field is `account` is left out, in the SQL so that pages stay full: beside `MemberProvisioned` it would tell whose record there is. Readers see every row.
8. **Nothing is retired here.** `ListStaffRecords`, `FindStaffRecordsByAccount` and `ListMembersForAdmin` stay: 715 uses them. 725 removes the first two. Share the expressions for "missing", "the contract that counts" and "the term is over" instead of copying them; 716 needs them as well.

## Constraints

- The plausible wrong result: a `member` row, perhaps `Invited` and without a password, for somebody who does not sign in. Units accept `Invited`, so a guard would land in a chat group.
- The second: `ListPeople` opened to account administrators, "with the records left out". They keep the request of today; this one is `Forbidden`, whatever the filter.
- The third: the missing bits of an account taken from its profile (gender, birthday). That is the member's own data, not the employer's.
- The fourth: roles, sessions and contracts computed for all people and cut to 50 afterwards. Do it for the rows of the page, unless a filter needs them.
- No password, e-mail, phone or name in a log or an audit row. Only the SQLSTATE of a `PostgresException` leaves the staff store.
- `wasm/` and `tests/wasm/` are not yours: the portal of `master`, and of 715 once merged, compiles and passes without an edit there.
- Stay strictly inside `Declared paths`; any required edit outside them is a blocker issue, not an ad-hoc change.

## Definition of done

- [ ] `ListPeople` on PostgreSQL, two organizations with exact ids: account with record, record alone, account alone, locked, never signed in, erased with and without a kept record, somebody who left. Paging through every filter finds exactly what one full read finds, each person once; two people of one name; a name typed without accents.
- [ ] A table of caller (no staff node, read, read with `organization.member.read`, read with the administrative right, owner) against every filter, "elevated" without `organization.role.read`, the search by an account's e-mail (found with `organization.member.read`, not with neither right), the read of one person, and each field of the row. For somebody with `organization.member.read` alone, a locked account without a record appears in no answer; a locked account with a record reads like an active one, e-mail included.
- [ ] A test holds the sign-in choices to the portal's rules at their limits: exactly 30 days, a live session, a role ending in 7 days, a disabled account never signed in.
- [ ] `EnsureStaffRecord`: new, repeated with the same and with another record id, a record id of somebody else, an empty one, twice at once, erased, foreign, each right missing. One record and one audit row at the end.
- [ ] `GiveSignIn`: the person signs in with it over the socket. Empty, blank and short password, taken e-mail in either order, stale version, an account already there, a role above the caller, a staff role from somebody who is not a standing owner, a role catalog changed meanwhile, two at once. After each refusal there is neither account nor link.
- [ ] A caller with the staff nodes and `organization.member.create` but below an administrator's level is refused by `GiveSignIn` and can still create a record.
- [ ] After `CreateStaffRecord` with an e-mail there is no new `member` row, and signing in with that e-mail, with an empty and with any password, fails like an unknown one.
- [ ] `MergeStaffRecords`: each condition of "empty" broken alone, either order, account on either side and on both, legal hold, stale, below the rank. The answer names the record that stays, also when both were empty. The account signs in afterwards as before.
- [ ] A fault between the two writes of `EnsureStaffRecord`, `GiveSignIn` and `MergeStaffRecords` leaves nothing behind. `EnsureStaffRecord` and `MergeStaffRecords`, each at the same time as an erasure of the account and as `SetStaffRecordAccount` on the same account and record, end without a deadlock and without a link to an erased account. `GiveSignIn` takes the permission lock before any row, as an erasure does; at the same time as an erasure of the account the record had before, the record ends with the new account or with none.
- [ ] Contact e-mail: saved, trimmed, invalid, emptied, under a legal hold, emptied by an erasure after a leaving date and kept without one. A save as 715 sends it leaves it.
- [ ] The audit list for an administrator without the nodes has neither id nor detail of a staff record, and after `GiveSignIn` it reads as after a plain `ProvisionMember`; pages are full with rows left out between them. A reader sees all of it.
- [ ] One read and one write as `nx_runtime`. `EXPLAIN (ANALYZE, BUFFERS)` of the final list with 5 000 people, first and middle page, search, and the costliest filter, in the PR.
- [ ] Round trip, parity list, the three golden files, `ExpectedBoundedFieldCount`, `C2SBoundsDomainTieTests`, `ClientGuardCoverageTests`, both migration lists and the schema snapshot are up to date. New entries of `DeadMemberAllowList` name 725.
- [ ] `docs/pdp-compliance.md`, section "Staff records": the contact e-mail and when it goes, that for somebody without an account a person has to empty the contact data, that such a person has no credential, and what the audit list hides or leaves out for whoever may not read records. The `identity-and-privacy` skill names the e-mail beside phone and emergency contact and says in one line that an empty password makes no `member` row.
- [ ] `python3 .agents/check_instructions.py` reports nothing new; every Verification command ends with 0 warnings and 0 errors.

## Verification

Build and test `Nx.Contracts.Tests`, `Nx.Application.Tests`, `Nx.Host.Tests`, `Nx.Socket.Tests`, `Nx.Architecture.Tests`, `Nx.UI.Tests` and `Nx.Web.Tests`; build `wasm/Nx.Web` and `app/Nx.Desktop`. Without Docker, run the integration tests on a local PostgreSQL (the `testing` skill says how), and say so. Merge `master` before you ask for review, and build the portal again if 715 has landed.

## Out of scope

- Anything in the portal (725) and in the app; a picture id in the row (719); reminders (716).
- Merging two filled records or two accounts, people from a file, taking sign-in away other than by locking or erasing, a unit or chat group for somebody without an account, a new member status, a new permission node.
