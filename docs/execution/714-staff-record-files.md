# 714 — Files of a staff record (server, wire, socket client)

> **Type:** feat
> **Scope:** identity, storage, personal data
> **Depends on:** 712 and 713, both merged. In parallel: 710, 711, 715 and 718 (portal screens) and 716 (reminders: migration `0064`, audit action 95, opcodes from `0x10D0`). You share the golden files, the lists pinned to the migration set, the audit lists, `DeadMemberAllowList`, the portal's resx and, with 716, `docs/pdp-compliance.md` with them: add your lines beside, and merge `master` when told. 717 waits for your contracts: **push the whole wire contract, the socket client and the golden files first**, as a commit of their own that compiles, then go on with the server.
> **Declared paths:**
> - `contracts/Nx.Contracts.Identity/`, `contracts/Nx.Contracts.Storage/`
> - `server/` (staff records, storage, data subjects, audit detail, composition), migration `0063_staff_record_files.sql`
> - `socket/Nx.Socket/`
> - `wasm/`: only the name of the storage purpose, the audit texts and the `Perm_*` texts of the staff nodes; no screen
> - `tests/`
> - `AGENTS.md` (D12 only), `.agents/skills/admin-portal/SKILL.md` (its copy of D12 only), `.agents/skills/identity-and-privacy/SKILL.md`, `docs/pdp-compliance.md`, `docs/deploy/restore.md`, `docs/deploy/README.md` (its rollback section only)

## Context

The owner on 2026-12-30: a staff record keeps its papers (contract, both sides of the ID card, degrees, CV, decisions, health certificate), and every opening and every download of a file is audited. 712 built the record, 713 the way of a file between browser and store. D3, D9, D12 and D17 apply.

In D12 and in its copy in the skill, the sentence of 713 becomes: the portal moves the organization's logo **and the files of staff records**, and no other file, to and from the one storage address. Files of a conversation or a customer stay excluded by name.

**Open, for the owner:** D17 asks for encryption at rest, and the self-host store has none, so scans of ID cards would lie there in clear. The coordinator writes the owner's answer here before dispatch: _(not answered yet)_. It changes nothing you build. While it is missing, open a `blocked` issue for this question alone and go on: no paper can arrive before the screens of 717, which wait for the answer. Neither solve it here nor write around it.

## Findings

712 and 713 were not merged when this was written: read what they became first. The rest was read on `master` at a246ed65.

- Verified: a new member of `StorageObjectPurpose` **opens** the generic requests. In `StorageService`, `RequestUploadAsync` refuses purposes by name, so any member could upload with number 8. `RequestDownloadAsync` gives a committed object of a purpose it does not name to every active member who knows the id. `CompleteUploadAsync` never looks at the purpose.
- Verified: `TryValidateUploadRequest` turns an unreadable content type into `image/png` and an empty name into `image.png` for every purpose but chat files, and allows 10 MB.
- Verified: a member's export leaks in **two** places. `DataSubjectSql.ListExportAttachments` lists every object the member uploaded, with its original name, except data exports. `ListExportAuditEvents` lists every audit row whose actor is the member, and `DataSubjectExportBuilder.WriteAudit` writes its target id and detail: whose record an HR member touched, and that it was a health certificate.
- Verified: `StoragePendingObjectSweeper` drops the row of an upload abandoned for an hour, then tries once to delete the object. Its comment trusts a lifecycle rule that no file of the repository sets for the media bucket: a scan could stay there for ever, known to nobody.
- Verified: the queue `PendingDelete` retries until the store confirms, but only `RetentionPurgeService` works it: not under a legal hold, not at all with `NX_RETENTION_PURGE_ENABLED=false`, otherwise once per pass (60 minutes by default). Its rows count towards the storage limit (`StorageUsageSql.GetAdmissionSum`). The sweeper of abandoned uploads runs in all these cases.
- Verified: `DataSubjectService` shows the order for an audited link: link first, then the audit row, then the reply, and no link when the row fails.
- Verified: for a file a member uploads the Host compares size and **declared** type; nothing reads its content. Only the media satellites look at the bytes, of customer media.
- Verified: that check, `SidecarStoredObjectInspector.HeadAsync`, may take 10 s, while the storage handlers end after 5 s. With a silent Sidecar a copied handler answers with a timeout, not `Unavailable`.
- Verified: `NX_S3_SSE` reaches the two connectors only; a signed PUT asks for no encryption. The self-host store starts without any (`deploy/seaweedfs/entrypoint.sh`). Our docs say that R2 encrypts by itself.
- Verified: no code deletes an organization. Every object key begins with the organization's id.
- Verified: erasing a member queues their avatar, cover, export files and unreferenced quick-reply files; none of these statements touches purpose 8, so erasing an HR member removes no staff file. The row `MemberErased` is written after the scrub, outside its transaction, and names the member.
- Verified: a deployment can go back to an earlier image, by hand or by the health gate. An image without this prompt gives a committed object of purpose 8 to every member who knows its id.

## Decided

1. **Purpose 8, `StaffRecordFile`, folder `staff-records`.** The generic requests, the finished links of 713 and `CompleteObjectUpload` treat it as they treat a data export: upload `Invalid`, completion and download `NotFound`, also for the member who uploaded it and for the owner.
2. **One table, `staff_record_file`**: record, kind, optional link, name, uploader, time and a version of its own; type and size come from the object. Kinds: contract, ID card front, ID card back, degree, CV, decision, health certificate, other, with 0 for "not given", which is refused. A link names **one** contract row **or** one event of the **same record**, held by the foreign key and checked under the record's lock. Both at once, or a row that is missing, deleted meanwhile or of another record, is `Invalid`, never a fault. Several files of one kind are allowed.
   - **A file has an id of its own.** List, opening, download, change, deletion and audit use it. The object's id leaves the server only in the upload reply and inside a signed link.
3. **Nodes, those of 712, no new one:**
   - list: `staff.record.read`;
   - upload, complete, change, delete: read and `staff.record.manage`;
   - **open and download, of every kind: read and `staff.record.reveal`.** Not the ID card alone: a contract shows ID number, account and salary, a decision the salary, a CV often the ID number, and a card can be filed as "other". A rule by kind would be passed by changing the kind.

   The `Perm_*` texts of `reveal` and `read` say so. The list shows a holder of `read` alone that a file is there, its kind, type, size and date.
4. **Upload.** The request names record, type and size and gets the finished link of 713's method. The completion names object, record, kind, name and link. In one transaction it locks the record, commits the object, inserts the file and writes the audit row, so no committed object is ever without a file. A repeated completion by the same member answers `Ok` with the same file and writes nothing.
   - `NotFound`: another member's object, a deleted record, an upload older than an hour, a repeat after its file was deleted.
   - Without a check of the stored object there is no completion: `Unavailable`. The check gets an inner limit that ends before the handler's, and the object stays pending, so that the completion can be sent again.
5. **Types and size:** PDF, JPEG, PNG, WebP and Word (`.docx`); at most 25 MB; at most 100 files a record, checked again at completion. All of these are constants of the contracts, because the portal reads them. A type that is missing, unreadable or not listed is `Invalid`, never replaced, and so is the 101st file; `Conflict` at the upload request means "storage full" and nothing else.
6. **The storage limit applies as to chat files**: refused when full, counted in the use. "Dung lượng" names the purpose "Hồ sơ nhân viên" / "Staff records".
7. **The file name** is personal data. It lives in `staff_record_file` alone; `storage_object.original_file_name` gets a neutral constant; no log, audit row or error holds it. People name papers after an ID number, a salary or an illness, and `read` alone would show what the mask hides:
   - The list carries a name **only for a caller who holds `manage` or `reveal` beside `read`**, whatever the kind; for anybody else it is empty. So `manage` alone shows the names others typed; the `Perm_*` text says so.
   - The two ID card kinds have no name for anybody: one that is sent is dropped, also when a file is changed into such a kind. For every other kind an empty name is `Invalid`.
8. **Open and download** are two requests with one path behind them and an audit action each, as the owner asked for both. The difference is what the client says it is for; the link is the same. Order: check, get the link, then in one transaction see that file and committed object are still there and write the audit row, commit, reply. A silent Sidecar gives `Unavailable` and no row; a row that cannot be written gives no link. Each link is one row. The socket client never repeats either request.
9. **Change** covers name, kind and link, contents never; replacing is a new file and then a deletion. It sends the version of the file and answers `Stale`, or `NotFound` when the file is gone. File operations neither read nor raise the version of the record: an upload must not spoil a form open beside it.
10. **"Made by mistake"** (712, decision 12) ends for good when a file is or becomes a contract or a decision. Other kinds do not end it: the record of somebody who never started, with a CV and an ID card, must stay deletable.
11. **What removes a file.** Every removal deletes the file's row and moves its object to `PendingDelete` in the same transaction.
    - Deleting a file: refused with `Conflict` under legal hold, checked in the transaction. Changing stays possible.
    - Deleting the record takes all its files, by the rules of 712. Its audit row carries how many files of each kind went, instead of rows 94.
    - Deleting a contract row or an event keeps the files and clears their link, also for the annexes that go with a contract.
    - Retention: nothing goes by itself.
    - Erasing the linked account: the files stay with the record. Only when the leaving date is set the **CVs** go, for the reason for which 712 empties phone and emergency contact there. One row 94 for each, in the transaction of the scrub, by the member who asked for the erasure. Nothing about them goes into `MemberErased`: it names the member and would tell every reader of the audit log that a record exists (712, decision 15). A leaving date typed after the erasure deletes nothing, because a correction must not destroy papers; the CVs are then deleted by hand.
    - **An abandoned upload of this purpose** was never a paper, so no hold protects it. The sweeper moves the row to `PendingDelete`, tries the store in the same pass and removes the row when the store confirms. Rows whose deletion failed **the sweeper itself** tries again, recognised by purpose 8 and no `committed_at`, so that neither a legal hold nor a switched-off purge keeps a scan or fills the storage limit.
12. **A member's export** holds nothing of these files: not for the person on the record, not for the uploader. The attachments leave purpose 8 out. Audit rows of target kind 14, those of 712 too, stay with action and time, because they are the member's own acts, but without target id and detail. The manifest's note of 712 names files and says this.
13. **Audit**, target kind 14 and the record's id: 90 added, 91 opened, 92 downloaded, 93 changed (names of the fields, old and new kind), 94 deleted. Detail: file id and kind. No `targetMemberId`, no name.
14. **Opcodes** from `0x10C0` to `0x10CF`, in the identity band. The list is a request of its own, newest first; the detail of 712 stays as it is. The uploader's name is empty after their erasure. No realtime event.

## Constraints

- The plausible wrong result: the new operations are right and tested, and the old `RequestObjectDownload` still hands the same id to any member, without audit row.
- The other plausible wrong result: `reveal` asked for the two ID card kinds only, or names hidden for these two only.
- Reuse the quota, the check of the stored object and the link method; no second copy, and no purpose added to the closed list of 713.
- Lock order: member, record, file, object. An upload racing the deletion of its record leaves neither file nor committed object.
- A link is a credential: no log, exception text or audit row holds it.
- `ON DELETE SET NULL` on a key that contains `organization_id` must name its column, or it empties the tenant too.
- "Missing" in the list of 712 is the legal minimum; files do not change it.
- Stay strictly inside `Declared paths`; any required edit outside them is a blocker issue, not an ad-hoc change.

## Definition of done

- [ ] A table of caller (owner, administrator, auditor, HR role with each combination of the three nodes, plain member) against every operation. Read with manage and without reveal gets `Forbidden` for opening and downloading every kind, also after changing the kind. Read alone gets an empty name for every kind, read with manage or with reveal the name.
- [ ] Every generic storage request and both requests of 713, with purpose 8, the object id or the file id of a staff file, by the uploader, the owner and a plain member: the answers of decision 1, no row and no audit row. One theory runs over **all** purposes, so that number 9 cannot open silently.
- [ ] Two organizations for every new statement; a read and a write of the table as `nx_runtime`. A link to a row of another record, to a row deleted meanwhile, or to two rows is `Invalid`, at completion and at a change.
- [ ] Upload: each allowed type; missing, unreadable, foreign and `text/html` type; empty name, and an ID card sent with a name; 25 MB and one byte more; the 101st file, also when two uploads race for the place; full storage; stored size or type that differs; completed twice (`Ok`, one file, one row 90); completed by another member, after an hour, after the record or the file was deleted (`NotFound`). A silent Sidecar at completion gives `Unavailable` before the handler's limit, no file, no audit row, the object still pending; a second completion then answers `Ok`.
- [ ] Opening writes exactly one row 91, downloading one row 92. No row and no link: silent Sidecar, file deleted during the wait. No link when the row fails.
- [ ] Each case of decision 11: deleting a file and a record with and without hold, a contract row with an annex, an event, the erasure with and without a leaving date, with one typed afterwards, and repeated, the erasure of the uploader. Where files go, their objects are in `PendingDelete`, and the audit rows are as decided: counts per kind for a record, one row 94 per CV, nothing in `MemberErased`.
- [ ] An abandoned upload, under a legal hold and with the purge worker off: gone after one sweep, and its size no longer counts; when the first deletion fails, gone after a later sweep under the same conditions. A file a manager deleted before the hold began still waits for its end.
- [ ] A sentinel file name appears in no log, audit row, export (person and uploader) or `storage_object`. The export of an HR member who added, opened and deleted a health certificate holds neither record id, file id nor kind.
- [ ] Two changes with one version: one `Ok`, one `Stale`; the version of the record is the same before and after every file operation.
- [ ] A record with a CV is still "made by mistake"; after its kind becomes contract, and after that file is deleted, it is not.
- [ ] A mapping test names every field of every packet in both directions, and one asserts `[PacketEncryption(true)]` on every new handler. Golden files, bounds rows in `C2SBoundsDomainTieTests`, `SqlEnumValues` with its pin test, migration lists and policy count, `Audit_*` and `Storage_Purpose_*` texts updated in both languages.
- [ ] What `DeadMemberGuardTests` reports is in `DeadMemberAllowList` with the reason "used by the files tab of a later prompt", not the reason of 712: 718 clears that one while you may still be open. No other entry is added.
- [ ] `docs/pdp-compliance.md` says plainly: the ID number is encrypted by Nx in the database, **its picture is not encrypted by Nx**; R2 encrypts by itself, the self-host store not at all, so whoever has its disk or the storage key can read the scans; Nx checks the declared type, not the content, and scans for no virus; a removed file leaves the store at the next purge pass, not at once, after a legal hold ends, and **never while `NX_RETENTION_PURGE_ENABLED=false`**; the audit shows that a link was given, not how often it was used in its 5 minutes, and "opened" is what the client said, for who can open can also save; health certificates and papers of accidents and occupational disease are sensitive data; what each removal does, and that CVs stay when no leaving date was entered before the erasure; that ID card, degree and health certificate remaining after an erasure is a question for counsel; that removing an organization is manual work, with its key prefix. The sentence under "Sensitive data" that the whole platform runs with encryption at rest is corrected to match.
- [ ] `docs/deploy/restore.md` says that a database restored to before a deletion shows files whose objects are gone, and that bucket versioning keeps deleted scans until its own term ends. The rollback section of `docs/deploy/README.md` says that no image older than this one may run once staff files exist, and why.
- [ ] The bullet on files in the skill `identity-and-privacy`, which knows only rooms and conversations, also names staff files: a link only through their own audited operations and with `staff.record.reveal`, the name only in `staff_record_file` and only for `manage` or `reveal`, never through the generic storage requests.
- [ ] `python3 .agents/check_instructions.py` reports nothing new.
- [ ] Every Verification command ends with 0 warnings and 0 errors.

## Verification

Build and test `Nx.Contracts.Tests`, `Nx.Application.Tests`, `Nx.Host.Tests`, `Nx.Socket.Tests`, `Nx.Sidecar.Tests`, `Nx.UI.Tests`, `Nx.Web.Tests` and `Nx.Architecture.Tests`; build `app/Nx.Desktop` and `wasm/Nx.Web`. Integration tests on a local PostgreSQL if Docker is missing. Say in the PR what the session could not run.

## Out of scope

- Every screen, choosing, previewing and saving a file in the browser (717); the sentence about CVs in the erase dialog, and the kinds of papers, the sensitive ones named, on the public privacy and deletion pages (717, because no CV can exist before its upload; 715 writes these texts for 712 alone); reminders for missing or expiring papers (716); encrypting files in Nx or switching on encryption of the store; a lifecycle rule for the bucket; virus scanning; reading text from scans; several files at once or as an archive; files in the member's own export; deletion by itself after the retention term.
