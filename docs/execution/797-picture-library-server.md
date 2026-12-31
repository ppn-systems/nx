# 797 — Server: list every stored file, and hand out links

> **Type:** feat
> **Scope:** `storage`
> **Depends on:** the texts of 795 and 800 (the coordinator merges them first). Parallel: 796 (migration 0069), 753 (migration 0068, audit numbers 100 to 102), 794 (portal look), 799 (purge).
> **Declared paths:**
> - `server/**` in the folders for storage, identity and roles, audit and handlers; `server/Nx.Infrastructure/Migrations/Scripts/0070_*.sql`
> - `contracts/Nx.Contracts.Storage/**`, `contracts/Nx.Contracts.Identity/**`, `contracts/Nx.Contracts.Common/**` where opcodes stand, `socket/Nx.Socket/**`
> - `wasm/Nx.Web.ViewModels/`: permissions, permission catalog, audit text and detail; `wasm/Nx.Web/Resources/Strings*.resx`
> - `tests/**`

## Context

The owner decided on 2026-12-31 that administrators get a library in the portal ("Thư viện tệp") of every file kept in the object storage, to see what is kept and to delete files to free storage. In a last decision the same day the owner chose that **files of private channels and of 1-1 messages are never opened there**: the library shows only who sent one, when, its kind and its size, and can delete it. This text replaces the earlier versions of this prompt. D12 in `AGENTS.md` is amended by 795 to:

> never shows the text of a message or a conversation, with one exception to showing its content: the file library, where whoever the owner grants it opens the files of public channels and of conversations with customers, profile pictures and logos, and sees of a file of a private channel or of a 1-1 message only its sender, time, kind and size, never its name and never the file; with a second right deletes files of messages, those included; never the text beside a file; every list, every link given out and every deletion is audited (amended 2026-12-31)

This prompt lists and opens. Deletion follows in 798 (rooms) and 803 (conversations with customers), the page in 801.

## Findings

Read at `d07f8a00`; check each against master.

- `storage_object` has one row for each file: uploader (NULL only for purpose 5), room (NULL outside rooms), purpose, key, name, type, size, width, height, status, times (`0001_baseline.sql:625`). Purposes: 1 and 2 pictures of a person, 3 of a room, 4 chat attachment (`room_id` NULL when an agent uploaded it for a customer or a quick reply), 5 media of customers, 6 export of personal data, 7 logo, 8 file of a staff record. Status 2 is what can be downloaded. So the list belongs on this table; message, conversation and place are looked up for the rows of one page through the indexes on the attachment's object id (`ix_message_attachment_object`, `ix_omni_message_attachment_object`).
- A forward has its own row with the same `object_key`; its id is the client's message id, so an id is no order in time. An outbound message may use an object of purpose 5. A quick reply holds ids in an array.
- Indexes exist by uploader and time, and by commit time for purposes 4 and 5 (0045, 0046); none by size or room. The figures of the storage page count each key once (`StorageUsageSql.cs:28-78`).
- Types and sizes in pixels are declared by the sending app and can be wrong or 0.
- There are no small copies and no image library on the server. Every link opens the original.
- Wire times are milliseconds, `created_at` has microseconds: a cursor in milliseconds loses rows.
- `PacketRateLimit(60, 20)` means 60 a second, per connection. That is no limit on taking everything.
- One link may take 3 s at the Sidecar (`SidecarStoredObjectWriter.cs:32`); a storage handler ends at 5 s (`StorageHandlers.cs:148`, pinned by `StorageLinkTimeLimitTests`).
- Precedents: links to staff files with their audit row (`IssueStaffFileLinkAsync`, `StaffFileService.cs:285-318`), the storage figures with a shared query and cache (`StorageUsageHandlers.cs:47-48`, `StorageFiguresCache.cs:24-52`), owner-only granting on the server (`RoleAuthorizationPolicy.IsStaffRole`, `Permissions.IsStaffRecordNode`) and in the portal (`PermissionCatalog.cs:95-99`), hiding audit details from who may not read them (`AuditLogSql.cs:20-33`).
- A member's export takes only audit rows whose actor or target is that member (`DataSubjectSql.Export.cs:53-58`).
- `DeadMemberGuardTests` refuses a property nobody reads.

## Decided

1. **Rights:** `compliance.file.read` ("Xem thư viện tệp") and `compliance.file.delete` ("Xóa tệp trong thư viện", works only together with read). Explicit only: no wildcard, inheritance or copy gives them. The Owner role has both; only a standing owner gives them to others, checked on the server and shown so in the portal. The Administrator role has neither. The reader's text says that this opens files of public channels and of conversations with customers, and that files of private channels and 1-1 messages show only sender, time, kind and size.
2. **Audit**, ids and numbers only, written before the answer; no row, no answer: **103** list page shown (filters as ids, count, how many from 1-1), **104** links for tiles given (one row for each sender in the batch, with the sender as target when it is a member), **105** file opened, **106** file downloaded (target the sending member), **108** figures shown, also when they come from the cache. 107 is kept for 798. Say plainly in the text that 104 gives links to the originals. Whoever reads the log without this right sees the action, the person and the time, not the filter or whose files.
   **Closed files.** One policy method on the server decides by place whether a file may be opened. Closed are: a file of a 1-1 room, of a private channel, of a room whose kind is not known any more, and a chat attachment (purpose 4) whose place cannot be found. The kind of the room now decides, not the kind at the time of sending. The answer for a closed file never carries its name, its size in pixels, whether there is text beside it, or where else it is used; the place is only "1-1 message" or "private channel", for a 1-1 never the other person. The name of a private channel is given only when the portal's page of chat rooms already gives it to the same reader. The same bytes forwarded into a public channel have their own row and open there.
3. **List:** every object of status 2, newest or biggest first; filters: kind of file (picture, video, audio, document, by type), kind of place (channel, 1-1, customers, profile pictures and logo, staff records, exports, not used by anything), sender, room, from, to, at least so many bytes; page 50, at most 100.
   A row holds object, message when there is one, place (kind, name; a closed file as above; for a conversation its shown name, without phone number), whether the channel is archived or deleted, sender (member, with a mark when erased, or the customer), time, size, width, height, type, file name, whether there is text beside it, whether the same file is also elsewhere, and whether it may be opened. Never that text. A sender who is a member of a customer group chat and not its contact comes without a name and without a provider id, only marked as a member of the group; the name comes with the reply that opens the file. A shown name that is a phone number is masked.
   A file of a staff record and an export of personal data come with kind, size and time only, no name and no person; the list says where they are opened.
   Not in it: files of recalled or expired messages and of what was cleared for all (`seq` up to `cleared_for_all_seq`).
   The cursor of "newest" is the object id, whose exact time the server looks up; of "biggest" it is size and id.
   Names of files are personal content: never in a log, an audit row or a metric.
4. **Figures:** files and bytes for each kind of place and kind of file, the 20 senders and 100 places with most bytes, each file counted once, the time of reading. A 1-1 room is no place of its own there: all 1-1 rooms are counted together; members of customer groups are counted under their conversation without a name. The cache, limit and single run of the storage figures are the pattern; the right is checked before the cache, the key is the organization.
5. **Links:** at most 12 object ids and an intent: tiles, open, download (the last two take one). Each id is answered on its own. The checks and the audit row stand in one transaction, then the links are made, at most 3 at once, under one shared limit of about 3 s; what is not ready is "try again". Purposes 6 and 8 and every closed file are always refused here, for each intent and also for the Owner; nothing is signed and the refusal is audited. What is still visible (recalled, expired, cleared, status) is checked again. **Do not widen `IsDownloadLinkPurpose`.** A room that forbids sharing refuses "download".
6. **Limit on the server:** a member is given at most 1,500 different files in an hour, over all their connections, then "limit reached" with one audit row for the hour; packets at most 2 a second with a burst of 5 for links and list. Constants, no setting.
7. **Migration 0070**, indexes only, on `storage_object`, partial on status 2: by time, by size, by room, by uploader, each with the organization first and the id last. Drop an older index only when the new one serves everything it served. Measure and drop the ones that do not pay.
8. No statement decides by "parameter is null or": one statement for each shape that needs another index (none, room, sender), checked with `plan_cache_mode = force_generic_plan`.

## Tasks

1. Rights, audit, packets (from `0x6010`; check what is free), service, SQL, handlers, socket client. Client members only 801 will read go into `DeadMemberAllowList` with that reason; 801 removes them.
2. Measure on PostgreSQL 18 with 1,000,000 files, 90 % of them pictures in 1-1 rooms, 60,000 of customers, 200 documents: every sort and filter, first and a deep page, and the time of the migration. Table in the PR; a page over 100 ms is a finding to solve.
3. Tests: two organizations everywhere, the lookup by `object_key` too; without the right no answer, no audit row, no link; an administrator cannot pass the node on; each kind of row that must be absent; each purpose with its place; purposes 6 and 8 without name, person or link; a file of a 1-1 room, of a private channel, of a channel made private after sending and one without a place: listed without name, refused for tiles, open and download, for the Owner too; the same bytes in a public channel open; a file used by nothing; a forged type; equal sizes and times 300 µs apart across a page border; no link without its audit row; the hour's limit over two connections; a slow Sidecar still answers in time with its audit; the ordinary link packet refuses as before; the export of a sender names the viewing without what others may not see.

## Constraints

- D3, D6, D7, D9, D10, D17. The generic paths for files do not change.
- No name, text, file name or link in logs.
- Stay strictly inside `Declared paths`; any required edit outside them is a blocker issue, not an ad-hoc change.

## Definition of done

- [ ] Every test of task 3 exists and fails when its rule is reverted; the integration tests ran against PostgreSQL in the session or in CI.
- [ ] The table of task 2 is in the PR.

## Verification

Build and test the projects of `tests/contracts`, `tests/server`, `tests/socket` and `tests/wasm` that cover the change, one after another, then:

```bash
dotnet build tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --no-build --verbosity minimal
```

## Out of scope

- The page, deletion, small copies, playing videos.
