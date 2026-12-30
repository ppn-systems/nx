# 712 — Staff records (server, wire, socket client)

> **Type:** feat
> **Scope:** identity, personal data, `contracts/Nx.Contracts.Identity`
> **Depends on:** none. In parallel: 709 (migration `0061`, audit actions 80 and 81, one new permission node) and 713 (deployment files). They share the golden files, the lists pinned to the migration set, the permission and audit lists, the portal's resx and perhaps the environment files: add your lines beside, and merge `master` when told. The files (714), screens (715) and reminders (716) wait for your contracts: **push the whole wire contract, the socket client and the golden files first**, as a commit of their own that compiles, then go on with the server.
> **Declared paths:**
> - `contracts/Nx.Contracts.Identity/`
> - `server/` (staff records, permissions and system roles, role policy, audit detail, data subjects, composition, options), migration `0062_staff_records.sql`
> - `socket/Nx.Socket/`
> - `wasm/`: only what a new permission node, the grant rule of decision 3 or a new audit action needs to be named and to agree with the server; no screen
> - `tests/`
> - `deploy/.env.example`, `deploy/docker-compose.yml`, `.github/workflows/deploy.yml`, `scripts/gh-bootstrap-environments.sh`, `docs/deploy/`
> - `AGENTS.md` and `.agents/skills/admin-portal/SKILL.md` (both the D12 list only), `.agents/skills/identity-and-privacy/SKILL.md`, `docs/pdp-compliance.md`

## Context

The owner approved staff records ("hồ sơ nhân viên") in the admin portal on 2026-12-30. An administrator does not see them automatically: the owner grants it. ID number, bank account and salary are encrypted and masked, and every opening is audited. The organization sets how long a record is kept after somebody leaves. The legal minimum is the labour management book of Article 3(2) of Decree 145/2020. Add "staff records, seen only by whom the owner grants it" to the purposes of D12, with the date of the amendment, in `AGENTS.md` and in the first bullet of the `admin-portal` skill alike; 713 adds a sentence about storage beside it. D6, D9, D10 and D17 apply.

## Findings

- Verified: the Administrator role holds `organization.*`, and Owner holds `*`. Only a node named in `Permissions.IsSensitiveExplicitOnly` escapes both.
- Verified: an existing organization gets changed system roles at its next role list, role change or provisioning; at start the Host syncs only the organization of the bootstrap slug. Until then its owner gets `Forbidden` here. Accepted: granting the nodes starts at the role list, and 715 loads the roles first.
- Verified: a non-owner may put into a role, or assign, every node they hold (`RoleAuthorizationPolicy.CallerHoldsAllRolePermissions`). An administrator who once received the staff nodes could hand them on, against "the owner must grant it".
- Verified: a caller who lacks a node cannot act on the account of a member who holds it (`CanActOnMemberPermissions`), so an administrator cannot reset the password of an HR account. This is wanted, but `UpsertOnCatalogAsync` checks only what the role holds after the edit: an administrator can strip the HR role, reset the password, and wait until the owner puts the nodes back.
- Verified: in the portal `MemberBulk.GivableRoles` and `AccountImport` ask `RoleAuthority.CanActOn([slug])` whether a role may be **given**; `RolesScreen` asks `CanGrant` per node, and `CanEdit` asks for the rank only.
- Verified: erasure never deletes a `member` row, it empties it. No `ON DELETE` on a link to `member` ever fires, and a link alone accepts an erased member.
- Verified: a member's export is downloaded by the administrator who asked for it, with `compliance.export`, which Administrator and Compliance Auditor hold.
- Verified: organization units are classes, campuses and teams with a chat room, and they are hard-deleted. They are not departments.
- Verified: `ChaChaSecretBox.Unprotect` answers null alike for a wrong key, a wrong binding and a damaged or empty value. Both existing keys are also held by a connector, and their documented cure is "change it and type again".
- Verified: `SqlMigrationRunner` looks up each script by itself, so `0061` still runs after `0062`.
- Verified: a client bound that fails is a malformed packet, not `Invalid`. `DeadMemberGuardTests` fails on properties nobody reads, on enum members nobody names, and on an allow-list entry that is not needed; `StoreInterfaceCallerGuardTests` on a store method without a caller: nothing "for 714".
- Suspected (public law, not in the repository): since 2025-07-01 a person's tax code is their ID number. Decision 6 follows from it.

## Decided

1. **A record is its own thing**, beside `member`, with an optional link: at most one record per account, an account of the same organization that is not erased. Creating, locking or editing an account never changes a record, and no value is copied between them. Name is the only field a record must have.
2. **Three nodes, all explicit-only:** `staff.record.read` (everything but the protected values), `staff.record.manage`, `staff.record.reveal`. Manage and reveal work only together with read. The Owner role lists all three; **no other system role gets any**. Handlers take the lowest `PermissionLevel`. The node alone decides, also for one's own record and the owner's: a record has no rank. In the portal's catalog they are sensitive, explicit-only, in the group `people`.
3. **Only a standing owner grants them.** Below, a staff role is one that carries one of these nodes, directly or inherited. A caller who is not a standing owner, whether they hold the nodes or not:
   - cannot save a role that would become a staff role, nor save, rename, strip or delete one that is a staff role **as stored**;
   - cannot assign or provision a staff role. A role a member keeps in the same request counts as assigned.

   Taking the role from a member still needs only authority over that member. Put the rule into `CallerHoldsAllRolePermissions`, check the stored role in the upsert too, and leave the rule about acting on a member alone.

   The portal agrees: `CanEdit`, `CanGrantRole`, the node boxes, `GivableRoles` and the import ask the grant rule as well as the rank; `CanActOn` for a target member stays unchanged, although `CanGrant` feeds it today. New texts say "only an owner can grant or change this" where `Roles_Blocked_NotHeld`, `Roles_Locked_Priority` or `Roles_Locked_Permissions` would be false, and `Roles_Error_Forbidden` covers the case.
4. **Fields:**
   - personal: name, gender, birth date, nationality, residence, phone, emergency contact (name, relation, phone);
   - papers: kind (ID card or passport), number, issue date, issue place, expiry;
   - work: employee code (unique in the organization when given), position, department, start date, qualification, skill grade, direct manager;
   - pay and insurance: social insurance (not answered, no, yes with its first date), tax code, bank, account number;
   - leaving: date and reason.

   Gender is `MemberGender`; the kind of paper and the answer on social insurance are enums; the rest is text or a date. At most 128 characters for a name, 32 for a code or number, 1 000 for an event's text and the leaving reason, 200 for any other text, each as a `Max` constant. Department is text, not an organization unit. The direct manager is another record, because a manager may have no account; not oneself, and no code follows the chain further than one step.
5. **Repeated facts are rows** with an id, added, corrected and deleted with `staff.record.manage`. In brackets what a row must have:
   - contracts: [type: indefinite, fixed term, probation, other], number, [signing date], expiry; an annex is a row with [its contract], number and [signing date] and no expiry of its own, and goes when its contract is deleted;
   - pay: [effective date], salary, pay grade, at least one of the two;
   - events: [kind: training, discipline, accident, occupational disease], [date], [text];
   - years: [the year, once per record], days off and overtime hours, in tenths.

   Type and kind are enums with 0 for "not given", which a save refuses. The salary of today is the latest pay row that has one and is in effect, never a second column.
6. **Four protected values:** ID or passport number, tax code, account number, and every salary. The tax code joins the owner's three because it would otherwise show the ID number.
   - Encrypted through `ChaChaSecretBox` with a label of its own, bound to organization, record, the row for pay, and a fixed field name. Never bound to the member or to anything that can change. A salary is encrypted at a fixed width, because the length shows. "Not entered" is SQL `NULL`, never an encrypted empty text.
   - List, detail and history say only "entered" or "not entered": no last digits. Saving says keep, set or clear, so that a mask is never written back.
   - **Reveal** names one record and one of ID number, tax code, account number or salary (all pay rows at once). In this order: no key, or a check value (7) that does not open: `Unavailable`, no audit row. Nothing entered: `NotFound`, no audit row. Otherwise read the encrypted value and write the audit row in one transaction, commit, decrypt, send. A value that still does not open (damaged, or from an earlier key) answers `Unavailable`, logs an error with ids only, and its audit row stays; among several salaries only that row is marked unreadable. The socket client never repeats this request.
7. **A new optional secret `NX_STAFF_RECORD_KEY`**, given to the Host alone, in the form of the other two keys and different from every other key.
   - Without it records work, and setting or revealing a protected value answers `Unavailable`. Clear text is never stored. Replies say whether protection is available, so the portal can tell "no key" from "cannot be opened with this key".
   - A changed key must not mix silently: each organization keeps one small encrypted check value, made with its first protected value. When the present key does not open it, setting and revealing answer `Unavailable` and log an error without data.
   - `docs/deploy/restore.md` says that the owner keeps a copy of the key, that these values are lost without it, and how an operator removes the check value to start again. Rotation is not part of this.
8. **The list** is keyset-paged, 50 a page: name, code, position, department, start and leaving date, linked or not, the contract's expiry and what is missing. Search is unaccented over name, code, position and department. Filters: working or left, something missing, contract expiring within N days or already expired, retention over.
   - Missing means the legal minimum: name, gender, birth date, nationality, residence, ID number, qualification, position, contract, start date, social insurance answered, salary. Skill grade is left out, because many jobs have none. Row and filter use one expression, without decrypting.
   - The contract that counts is the one signed last, annexes aside; on the same day the later expiry, none counting as latest, then the id. A person who left is never "expiring".
9. **One version per record.** Every write, rows included, sends the version it read; otherwise `Stale`. A save covers one section, so that the audit names the changed fields. A record's id is made by the client, and creating it twice makes one.
10. **Dates** travel as an `int` `yyyymmdd`, 0 for none, checked to be real dates, and are `date` in the database. Unix milliseconds would move a birthday between time zones. "Today" is the server's UTC date.
11. **Retention term:** a setting of the organization in whole months from the leaving date, in a table of its own, not set by default. Nx never proposes a number and deletes nothing by itself.
12. **Deleting a record** needs `staff.record.manage` and an administrator's rank, as erasure does; changing the retention term too. Allowed when the term after leaving is over, or for a record made by mistake. Refused with `Conflict` otherwise and when no term is set. Records that name it as manager lose that link.
   - "Made by mistake" is a stored mark, not a look at the present fields: a start date, a leaving date or any row, once saved, ends it for good.
   - The leaving date can be corrected, or cleared for somebody who returns. It can be typed far back, so the audit row of a deletion carries the leaving date and the term applied.
   - Under the organization's legal hold, checked in the same transaction, no record or row is deleted and no value emptied: `Conflict`. Corrections stay possible.
13. **Erasing an account** cuts the link in the transaction of `ScrubMemberAsync` and keeps the record: the employer must keep the labour book. That reason does not cover phone and emergency contact: if the leaving date is set, they are emptied there too. Tax code and bank account are not in the labour book either; they stay, protected, because final pay and tax may be open, and `docs/pdp-compliance.md` lists that as a question for counsel. The record's version goes up. Every writer locks the member first, then the record.
14. **A member's export** holds nothing of the record. The note in its manifest says that an employment record may exist and that the employer shows it on request.
15. **Audit:** `AuditTargetKind` 14; actions from 82: record created, changed (names of fields, or the kind of row and whether it was added, corrected or deleted), value revealed (which one), record deleted (12), retention term changed. They carry the record's id and never `targetMemberId`: everybody who reads the audit log would learn whose salary was opened. Do not resolve the name in `AuditLogSql`.
16. **Opcodes** `0x1080`–`0x10BF`. Say in the class comment that `0x10C0`–`0x10CF` is for 714 and `0x10D0`–`0x10DF` for 716, without constants. No realtime event.

## Constraints

- D9: `organization_id` in every key and statement, forced row-level security and grants on every new table.
- The plausible wrong result: nodes under `organization.` or copied from `compliance.erase`, which Administrator holds too. The tests of the owner pass and every administrator reads salaries.
- The other plausible wrong result: a member's erasure that forgets the record, or deletes it. No existing test notices either.
- `AdminMemberWire`, `MemberProfileWire` and `OrganizationMemberWire` get no field. The first fills the largest reply already, the others reach every member.
- Limit the rows per kind so that the largest detail stays under 1 MiB, and prove it over a WebSocket.
- A generated `ToString` of a record prints its values: hide the protected ones in every command, outcome and snapshot, and blank them in the request packet once read, as `ResetMemberPassword` does. A `PostgresException` quotes row values: log its `SqlState` only.
- Whoever merges second with 709: the count of tenant policies is 59 plus the tables of both migrations. Two equal edits merge cleanly and are wrong. Take the schema snapshot anew instead of merging it by hand, and leave a gap when 709 does not use 81.
- Stay strictly inside `Declared paths`; any required edit outside them is a blocker issue, not an ad-hoc change.

## Definition of done

- [ ] A table of caller (owner, administrator, auditor, HR role with each combination of the nodes, plain member) against every operation. The default administrator gets `Forbidden` everywhere.
- [ ] An administrator, with all three nodes and with none, gets `Forbidden` creating, inheriting, assigning and provisioning a staff role, and taking a node out of the HR role or out of a parent it inherits; the owner gets `Ok`. One test walks strip, reset password, restore, and the first two steps fail.
- [ ] For an administrator with all three nodes the portal's role editor, bulk dialog and import preview offer no staff role or node, and no text says they lack a permission they hold. `CanActOn` answers for target members as before.
- [ ] An organization whose stored Owner role predates the nodes: `Forbidden`, and after the role list and a new sign-in `Ok`.
- [ ] Two organizations for every new statement; at least one read and one write of every new table as `nx_runtime`.
- [ ] Protected values: the raw columns hold no clear text; a value moved to another field, row, record or organization does not open; missing, malformed and changed key, a damaged value and a value from an earlier key behave as in decisions 6 and 7, audit row or none included; "keep" leaves the stored bytes unchanged.
- [ ] A reveal writes exactly one audit row, and when that row cannot be written no value leaves the server. Sentinel values of all four kinds and a name appear in no list, detail, log, audit detail or member export.
- [ ] Erasing a linked member, once or repeatedly, changes the record only as decision 13 says, with and without a leaving date; linking an erased or foreign member is refused, also in a race with the erasure.
- [ ] Deletion: before and after the term, no term, made by mistake, a record whose only contract row or leaving date was removed again (`Conflict`), manager link, and its audit row. Under a legal hold: record, row, emptied value.
- [ ] Each missing field alone marks the record, and paging through each filter finds exactly the rows a full count finds, two contracts signed on one day included. `EXPLAIN (ANALYZE, BUFFERS)` of the list with 5 000 records in the PR.
- [ ] Two writers with the same version: one `Ok`, one `Stale`. Duplicate code and second record for one account: `Conflict`.
- [ ] A mapping test names every field of every packet in both directions, and one asserts `[PacketEncryption(true)]` on every handler of the new class; no guard covers either.
- [ ] The key is in every environment file and reaches only the Host; the deploy check refuses a malformed or reused key without printing it.
- [ ] Golden files, bounds with rows in `C2SBoundsDomainTieTests`, parity, role matrix, permission catalog and audit texts updated. The `Perm_Risk_*` texts say that only an owner can grant the node and should give it only to an account whose holder has set their own password; they do not say that nobody but the owner can act on such an account.
- [ ] Every property and enum member that `DeadMemberGuardTests` reports has a reason in `DeadMemberAllowList`, "used by the staff record screens of a later prompt"; no other entry is added.
- [ ] `docs/pdp-compliance.md` has a section in the form of the others. It says too that proof of an opening goes with the audit log's own retention, that a record deleted here comes back with an older backup, that the key lies on the same server and protects dumps rather than a taken host, that accidents and occupational disease are sensitive data, that an erased account may leave an employment record behind, which without a term stays without limit, and that an administrator who set an account's first password can still know it when the owner grants the nodes.
- [ ] Every Verification command ends with 0 warnings and 0 errors.

## Verification

Build and test `Nx.Contracts.Tests`, `Nx.Application.Tests`, `Nx.Host.Tests`, `Nx.Socket.Tests`, `Nx.UI.Tests`, `Nx.Web.Tests` and `Nx.Architecture.Tests`; build `app/Nx.Desktop` and `wasm/Nx.Web`; one whole `node wasm/Nx.Web/e2e/smoke.mjs`; `bash deploy/remote-deploy.test.sh`, `bash deploy/resolve-features.test.sh` and `bash tests/deploy/run.sh`. Integration tests on a local PostgreSQL if Docker is missing. Say in the PR what the session could not run, the smoke run included.

## Out of scope

- Files of a record (714), every screen, the way into the portal for somebody who holds only these nodes, the texts of the erase and export dialogs, and the staff data and purposes on the public privacy page (715), reminders (716).
- A new `DataSubjectRequestKind`, a printed or exported labour book, import from a file, finding a duplicate ID number, key rotation, a longer retention of audit rows, automatic deletion, payroll, timekeeping, leave approval.
