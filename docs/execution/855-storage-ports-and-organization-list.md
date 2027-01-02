# 855 — The list of organizations from one place, storage ports where the other ports are

> **Type:** refactor
> **Scope:** `server`
> **Depends on:** nothing. 848, 849, 851, 854, 856 and 857 run at the same time; merge `origin/master` when told.
> **Declared paths:**
> - `server/Nx.Abstractions/{Storage,Persistence}/**`
> - `server/Nx.Application/Storage/**`, `server/Nx.Application/Retention/**`, `server/Nx.Application/Identity/StaffRecords/StaffFileService.cs`
> - `server/Nx.Domain/Storage/**`
> - `server/Nx.Infrastructure/Persistence/{Storage,Push,Identity,Retention}/**`, `server/Nx.Infrastructure/Persistence/Omnichannel/Accounts/ChannelRegistrySql.cs` and the store that uses it
> - every `.cs` file under `server/`, `satellites/` and `tests/` that names a moved type or the removed method: only that name, its `using` and its constructor argument
> - `tests/architecture/Nx.Architecture.Tests/**`
> - `.agents/skills/postgres-and-tenancy/**`

**Skills:** `postgres-and-tenancy`, `identity-and-privacy`, `testing`, `csharp-conventions`.

## Context

The owner asked on 2027-01-02 for a second round of refactoring: clear names, one place for one thing, a project that is easy to extend. Seven readers went through the repository at `27fb6de8a`, and a second reader checked every proposal in the code. Workers ask the storage store for the list of organizations, and the port for uploads also holds the deletion queue.

## Work

Lines and numbers are those of `27fb6de8a`; find a member by its name. Where "What is wrong" and "Do" differ, "Do" holds. One commit for each part.

### 1. The list of organizations comes from three unrelated stores (SE08)

**What is wrong.** `SELECT id FROM organization ORDER BY id` is in Push/PushSql.cs:23, Omnichannel/Accounts/ChannelRegistrySql.cs:19 and Storage/StorageSql.cs:136. It is exposed by IPushDeliveryStore:24, IChannelRegistryStore:25 and IStorageObjectStore:87, and is allowed three times in tests/server/Nx.Application.Tests/Persistence/SqlTenantIsolationGuardTests.cs:38-40. The announcement, reminder, follow-up and data-subject workers and the bootstrap ask the storage object store for it (HostWorkers.cs:169, 176, 183; IdentityComposition.cs:296; the parameter `IStorageObjectStore organizations` of DataSubjectWorker).

**Checked by a second reader.** Confirmed: the same read in three SQL classes and three ports, all three on the tenancy allowlist, and workers that depend on the storage store for it. IOrganizationDirectory is free.

**Do.** Add IOrganizationDirectory.ListOrganizationIdsAsync in Nx.Abstractions/Persistence/Identity and PostgresOrganizationDirectory. Remove the three methods, the three SQL constants and two of the three allowlist rows. Use it in the host workers, in the FCM PushWorker:316 and in ZaloConnectorSupervisor:162. As proposed: IOrganizationDirectory.ListOrganizationIdsAsync in Nx.Abstractions/Persistence/Identity and PostgresOrganizationDirectory in Nx.Infrastructure; remove the method from IPushDeliveryStore, IChannelRegistryStore and IStorageObjectStore with their SQL; one allowlist row OrganizationSql.ListOrganizationIds. RetentionSql.ListOrganizationRetentionState stays (it also reads the hold). About 29 files. Do it before SE11, whose interface then no longer has this method.

**Mind.** Low and mechanical, but it touches satellites and about ten test doubles.

### 2. IStorageObjectStore joins the upload path with the deletion queue, and its area has its ports in a folder of its own (SE11)

**What is wrong.** The port has 13 methods. Create, get, commit, clone and attachment facts serve StorageService, chat, members and quick replies. ListExpiredPendingObjects, DeleteExpiredPendingObjects, ListObjectsPendingDeletion, CompleteObjectDeletions, QueueAbandonedStaffUploads, ListAbandonedStaffDeletions and RecordObjectDeletionFailures serve only RetentionPurgeService and StoragePendingObjectSweeper. 20 files name it and four test doubles must implement all of it. IStorageObjectStore, IStorageUsageStore, IFileDeletionStore and IFileLibraryStore are in server/Nx.Abstractions/Storage, while every other store port is under Nx.Abstractions/Persistence/<area>.

**Checked by a second reader.** The split is right: the deletion methods serve only retention and the sweeper. The folder move is the same as SC-12, so it is done there. Besides the in-memory store, three test wrappers of the interface must implement all of it.

**Do.** After SE08: move ListExpiredPendingObjects, DeleteExpiredPendingObjects, ListObjectsPendingDeletion, CompleteObjectDeletions, QueueAbandonedStaffUploads, ListAbandonedStaffDeletions and RecordObjectDeletionFailures to IStorageObjectDeletionQueue in Nx.Abstractions/Persistence/Storage (the folder of SC-12), with PostgresStorageObjectDeletionQueue. InMemoryStorageObjectStore implements both interfaces. StorageSql stays one class. Same pull request as the storage part of SC-12, so usings change once.

**Mind.** Low. StorageSql may stay one class, or its constants move with the smoke catalog entries.

### 3. Four storage stores are the only persistence ports outside Nx.Abstractions.Persistence (SC-12)

**What is wrong.** server/Nx.Abstractions/Storage holds IStorageObjectStore, IFileLibraryStore, IFileDeletionStore and IStorageUsageStore together with the services IStorageService, IFileLibraryService, IFileDeletionService, IStorageUsageService. Every other store interface is under Nx.Abstractions/Persistence/<feature>, and the implementations of these four already are in server/Nx.Infrastructure/Persistence/Storage. The folder has 17 files, among the fullest of the project. Same kind: IOrganizationUnitStore is alone in Persistence/OrganizationUnits, while its records are in Nx.Domain/Identity/Organizations, its service in Identity/Organizations and its sibling IOrganizationStore in Persistence/Identity. IPushDeliveryStore shows the right form in Persistence/Push.

**Checked by a second reader.** The four store ports are the only ones outside Persistence; true. Splitting Persistence/Identity (14 files, limit 25) has no proven gain and adds many usings.

**Do.** Move IStorageObjectStore, IFileLibraryStore, IFileDeletionStore and IStorageUsageStore with their row types to server/Nx.Abstractions/Persistence/Storage. Move IOrganizationUnitStore to Persistence/Identity beside IOrganizationStore, and PostgresOrganizationUnitStore with its SQL to Nx.Infrastructure/Persistence/Identity/Organizations together with PostgresOrganizationStore and OrganizationSql, with matching namespaces. Do not split Persistence/Identity further. Do it together with the split of SE11 and before SC-04 touches the same files.

**Mind.** Usings only. The row map server.tsv of the split prompts and FolderSizeTests may need a line. 39 is the storage part (32) plus the organization unit store (7); splitting Persistence/Identity adds usings in more files.

### 4. StorageService: staff-file methods are a second service inside IStorageService, and the rules per purpose are spread over the class (SC-08)

**What is wrong.** server/Nx.Abstractions/Storage/IStorageService.cs has eight methods. RequestStaffFileUploadLinkAsync, VerifyStaffFileUploadAsync and IssueStaffFileLinkAsync are called only by StaffFileService (one production caller each), must not be reached by the packets of StorageHandlers, and skip the normal list; the comment at StorageService.cs:133-136 says the caller must check. Each of the other paths therefore needs an explicit 'not StaffRecordFile' test: lines 82, 325, 631. StorageService.cs names StorageObjectPurpose 20 times: lines 82, 133-138, 194, 200, 216, 223-226, 255, 261, 274-277, 327, 440, 495, 527, 592-613. A new purpose means finding them all, in addition to 16 places in StorageDomainPolicy.cs; a missed one opens or closes a right. VerifyStaffFileUploadAsync and CompleteUploadAsync repeat the pending-row test, IssueStaffFileLinkAsync and RequestDownloadLinkAsync the link issue.

**Checked by a second reader.** Part 1 is proven: three methods with one caller that no packet may reach, and 'not StaffRecordFile' tests elsewhere. But IStaffFileStorage is one letter group away from the existing IStaffFileStore. Part 2 as a full table would mix checks with a tested order and differing answers (OmniMedia Forbidden, DataExport Invalid) and adds risk in security code.

**Do.** Part 1: IStaffFileTransfer/StaffFileTransfer (Nx.Abstractions.Storage, Nx.Application.Storage) with the upload link, verify and download link of staff files. Shared pending-row check, stored-object check and link issue go to an internal StorageTransfer used by both. UnavailableStorageService keeps five methods, and an UnavailableStaffFileTransfer answers the rest. Part 2 reduced: first a test table of today's answer for all eight purposes on the ticket, link, download and download-link paths. Then only the two yes/no rules IsUploadLinkPurpose and IsDownloadLinkPurpose become complete switches in StorageDomainPolicy. Leave the order of checks, sizes and types alone.

**Mind.** Security paths: refusals have tested orders (for example the closed list before every other check). Write the table of today's answers for all eight purposes as a test first. OmniMedia answers Forbidden while DataExport answers Invalid; keep that.

## Constraints

- Behaviour stays as it is, except where a part says that a fault is repaired. A repaired fault gets a test that fails without the repair.
- No packet, opcode, stored value, text a person reads, environment variable or applied migration changes unless a part says so.
- Wrong: a wrapper, alias or second name that keeps the old form alive beside the new one.
- Wrong: widening a part because more could be improved. Write further ideas in the pull request.
- A part whose evidence no longer holds is left out, and the pull request says why.
- No test is deleted or weakened unless a part says so. Instructions in `.agents/skills` that become wrong are corrected in the same pull request.
- SQL texts do not change; the smoke catalog and the tenant guard keep covering every statement.
- Files of private channels, of 1-1 messages and of staff records: every answer to a request stays as it is. The table of answers in the last part is written and green before anything moves.
- Stay strictly inside `Declared paths`; any required edit outside them is a blocker issue, not an ad-hoc change.

## Definition of done

- [ ] Each part is done as written, or the pull request names what was left out and why
- [ ] The table of answers for all eight purposes was committed before the move and is unchanged after it
- [ ] The test projects of every changed project and the architecture tests pass on the final code; the pull request names what only CI can run
- [ ] No new member, type or file is unused, and no old name is left: `git grep` for each name that went finds nothing outside `docs/execution/`

## Verification

Build each changed project and run its test project with `-c Release`, one command at a time, then `tests/architecture/Nx.Architecture.Tests`. Without Docker add `--filter "Category!=Integration"` and say so.

## Out of scope

- The other parts of this round; they have prompts of their own. Everything under `wasm/` and `tests/wasm/` unless a part names a file there.
