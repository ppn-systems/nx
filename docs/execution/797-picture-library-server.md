# 797 — Server: list the pictures members sent, and hand out links to them

> **Type:** feat
> **Scope:** `storage`
> **Depends on:** the texts of 795 and 800 (the coordinator merges 800 first). Parallel: 796 (migration 0069), 753 (migration 0068, audit numbers 100 to 102), 794 (portal look), 799 (purge).
> **Declared paths:**
> - `server/**` in the folders for storage, identity and roles, audit and handlers; `server/Nx.Infrastructure/Migrations/Scripts/0070_*.sql`
> - `contracts/Nx.Contracts.Storage/**`, `contracts/Nx.Contracts.Identity/**`, `contracts/Nx.Contracts.Common/**` where opcodes stand, `socket/Nx.Socket/**`
> - `wasm/Nx.Web.ViewModels/`: permissions, permission catalog, audit text and detail; `wasm/Nx.Web/Resources/Strings*.resx`
> - `tests/**`

## Context

The owner decided on 2026-12-31 that administrators get a picture library in the portal ("Thư viện ảnh"): the pictures members sent, with who, when and where, and deleting them to free storage. He was asked about 1-1 messages and chose to include them. D12 in `AGENTS.md` is amended by 795 to:

> never shows the text of a message or a conversation's content, with one exception: the picture library, where whoever the owner grants it sees the pictures members sent in channels, in 1-1 messages and to customers, with sender, time and place, and with a second right deletes them; never a caption and never a picture a customer sent; every list, every link given out and every deletion is audited (amended 2026-12-31)

This prompt covers channels and 1-1 messages. Pictures sent to customers follow in 803, deletion in 798, the page in 801.

## Findings

Read at `d07f8a00`; check each against master.

- The list belongs on `message`: it holds object, type, size, width, height, sender, room, time (`0001_baseline.sql:294-329`). A forward has its own row and its own `storage_object` with the same `object_key`. Content types are stored in lower case.
- There are no small copies and no image library on the server. Every link opens the original.
- Wire times are milliseconds, `created_at` has microseconds: a cursor in milliseconds loses rows.
- `PacketRateLimit(60, 20)` means 60 a second, per connection. That is no limit on taking everything.
- One link may take 3 s at the Sidecar (`SidecarStoredObjectWriter.cs:32`); a storage handler ends at 5 s (`StorageHandlers.cs:148`, pinned by `StorageLinkTimeLimitTests`).
- Precedents: links to staff files with their audit row (`IssueStaffFileLinkAsync`, `StaffFileService.cs:285-318`), the storage figures with a shared query and cache (`StorageUsageHandlers.cs:47-48`, `StorageFiguresCache.cs:24-52`), owner-only granting on the server (`RoleAuthorizationPolicy.IsStaffRole`, `Permissions.IsStaffRecordNode`) and in the portal (`PermissionCatalog.cs:95-99`), hiding audit details from who may not read them (`AuditLogSql.cs:20-33`).
- A member's export takes only audit rows whose actor or target is that member (`DataSubjectSql.Export.cs:53-58`).
- `DeadMemberGuardTests` refuses a property nobody reads.

## Decided

1. **Rights:** `compliance.picture.read` ("Xem thư viện ảnh") and `compliance.picture.delete` ("Xóa ảnh trong thư viện", works only together with read). Explicit only: no wildcard, inheritance or copy gives them. The Owner role has both; only a standing owner gives them to others, checked on the server and shown so in the portal. The Administrator role has neither. The reader's text says that this shows private pictures, 1-1 messages included.
2. **Audit**, ids and numbers only, written before the answer; no row, no answer: **103** list page shown (filters as ids, count, how many from 1-1), **104** links to pictures given (one row for each sender in the batch, with the sender as target), **105** picture opened, **106** picture downloaded (target the sender), **108** figures shown, also when they come from the cache. 107 is kept for 798. Say plainly in the text that 104 gives links to the originals. Whoever reads the log without the picture right sees the action, the person and the time, not the filter or whose pictures.
3. **List:** newest or biggest first; filters sender, room, kind of place (channel, 1-1), from, to, at least so many bytes; page 50, at most 100. A row holds message, object, place (kind, name; for a 1-1 the other person), whether the channel is archived or deleted, sender with a mark when erased, time, size, width, height, type, whether there is text and whether the same file is also elsewhere. Never the text or the file name.
   Not in it: recalled, expired, not committed, and what was cleared for all (`seq` up to `cleared_for_all_seq`).
   The cursor of "newest" is the message id, whose exact time the server looks up; of "biggest" it is size and id.
4. **Figures:** pictures and bytes in channels and in 1-1, the 20 senders and 100 places with most bytes, each file counted once, the time of reading. The cache, limit and single run of the storage figures are the pattern; the right is checked before the cache, the key is the organization.
5. **Links:** at most 12 message ids and an intent: tiles, open, download (the last two take one). Each id is answered on its own. The checks and the audit row stand in one transaction, then the links are made, at most 3 at once, under one shared limit of about 3 s; what is not ready is "try again". The file name goes out only with open and download, never into a log or audit row. **Do not widen `IsDownloadLinkPurpose`.** A room that forbids sharing refuses "download".
6. **Limit on the server:** a member is given at most 1,500 different pictures in an hour, over all their connections, then "limit reached" with one audit row for the hour; packets at most 2 a second with a burst of 5 for links and list. Constants, no setting.
7. **Migration 0070**, indexes only, partial on rows with a picture: by time, by size, by room, by sender, each with the organization first and the id last. Measure and drop the ones that do not pay.
8. No statement decides by "parameter is null or": one statement for each shape that needs another index (none, room, sender), checked with `plan_cache_mode = force_generic_plan`.

## Tasks

1. Rights, audit, packets (from `0x6010`; check what is free), service, SQL, handlers, socket client. Client members only 801 will read go into `DeadMemberAllowList` with that reason; 801 removes them.
2. Measure on PostgreSQL 18 with 1,000,000 messages with a picture, 90 % in 1-1 rooms: every sort and filter, first and a deep page, and the time of the migration. Table in the PR; a page over 100 ms is a finding to solve.
3. Tests: two organizations everywhere, the lookup by `object_key` too; without the right no answer, no audit row, no link; an administrator cannot pass the node on; each kind of row that must be absent; equal sizes and times 300 µs apart across a page border; no link without its audit row; the hour's limit over two connections; a slow Sidecar still answers in time with its audit; the ordinary link packet refuses as before; the export of a sender names the viewing without what others may not see.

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

- The page, deletion, pictures sent to or by customers, videos and documents, small copies.
