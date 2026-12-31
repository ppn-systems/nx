# 798 — Server: an administrator deletes files of chat messages

> **Type:** feat
> **Scope:** `storage`
> **Depends on:** 796 (a message can lose its file), 797 (rights, list, audit, packets), 799 (purge); all merged.
> **Declared paths:**
> - `server/**` in the folders for storage, chat, retention, identity and audit, handlers and host composition
> - `contracts/Nx.Contracts.Storage/**`, `contracts/Nx.Contracts.Identity/**`, `socket/Nx.Socket/**`
> - `wasm/Nx.Web.ViewModels/Screens/` (audit text and detail), `wasm/Nx.Web/Resources/Strings*.resx`
> - `docs/pdp-compliance.md`, `tests/**`

## Context

Administrators get "Thư viện tệp" in the portal to see what is kept and to free storage. The owner decided on 2026-12-31 (D12): whoever holds the second right deletes files of messages, also those of private channels and 1-1 messages, which nobody can open there. The text beside a file stays. This prompt is the server part for chat rooms. The page follows in 802, files of conversations with customers in 803.

## Findings

Read at `e19c72ef` and the branches of 796 and 797; check each against master.

- A recall is the pattern: one transaction that takes the room's next number, locks the message, changes it, marks the object `Recalled`, writes the audit row (`PostgresMessageMutationStore.cs:112-290`, `MessageMutationSql.cs:77`). The service pushes the changed message after the commit (`RoomMessageActionService.cs:140-150`).
- `Recalled` cannot be downloaded any more. An hour later the purge puts the object into its queue, but **only when no message holds its id** (`RetentionSql.cs:155-180`, line 166). 796 keeps `attachment_object_id` on the message so that a device can drop its copy. Left as it is, no deleted file would ever leave the storage.
- Several rows can share one `object_key` (a forward has its own row, written before its message, `MessageAttachmentResolver.cs:148-162`). The blob goes with the last row. Two sends at once can also leave one object id in two messages.
- What 796 left: the columns and their index are in migration 0069; retention resets the removal and takes rows whose object id is already empty; a removed file's message does not count as holding the file in the library; search, lists and reply previews treat the row as removed. A device finds its own copy through the row it has stored, so clearing `attachment_object_id` after the hour is safe for a device that comes back later. **The server does not refuse a forward or a new send that names the object of a removed file; only the client does.**
- Holds: `organization.legal_hold` and `room.legal_hold`, nothing else. The room's number locks the room's row, not the organization's.
- Rank between members: `RoleAuthorizationPolicy.HasStrictPriorityAuthority`, `IsStandingOwner`.
- `StorageUsageService.cs:123-124` forgets the caches of figures and quota after a deletion.

## Decided

1. **Right:** `compliance.file.delete` together with `compliance.file.read`, both checked on the server.
2. **Request:** 1 to 20 object ids and whether forwarded copies go too (off by default). Next free storage opcodes.
3. **What can be deleted:** a committed chat attachment of a message that can still be seen, in any kind of room, archived ones too. Everything else (profile pictures, logos, customers' files, staff records, exports, files nothing uses) is refused as not allowed; an unknown id, another organization's id and a file that is already gone answer the same "not found".
4. **Rank:** one's own file, and a file of a member whose rank is strictly lower than the caller's; a standing owner deletes everyone's. The file of an erased member needs no rank.
5. **Hold:** nothing is deleted while the organization or the room is under legal hold. The organization's row is locked `FOR SHARE` in the same transaction, so a hold that is being set is seen.
6. **One transaction for each file:** the message gets `attachment_removed_at` and `attachment_removed_by`, a new `mod_seq`, and stays otherwise as it is (text, reactions, `edited_at`); the object becomes `Recalled`; audit action **107** with the sender as target and ids and size as detail, never a name. When two messages hold the same object, both lose it. Repeating a request changes nothing and writes no second audit row.
7. **Push:** the existing "message changed" event with the whole message, to those who may see the message. No new event, no push notification.
8. **Purge:** a message whose file was removed no longer holds the object. When the purge queues the object it also clears `attachment_object_id` of those messages. The hour's grace and the holds stay.
9. **Copies:** when asked for, every other committed row with the same `object_key` that sits on a visible message of a room goes too, each by the rules 3 to 6 on its own, at most 50 in one request. After the last one the server looks again for new rows. A copy at a customer is never touched here.
10. **Answer:** for each id its own status (deleted, not found, not allowed, under hold, not reached); for the whole request the number of copies deleted, the bytes that will be freed (files whose last row is gone) and one flag "some files are still kept elsewhere", without saying where or whose. The handler ends in time: what it did not reach is answered "not reached" and may be asked again.
11. **Limit:** at most 2,000 files in an hour for one member over all connections, one audit row when it is reached; the limiter of 797 is the pattern. Packets 1 a second, burst 3.
12. A send or a forward that names an object which is no longer committed is refused in the transaction that writes the message, also when it was checked before the deletion.
13. After a deletion the caches of the library, the storage figures and the quota are forgotten for that organization.

## Tasks

1. Contract, service, store, handler, socket client, audit sentence and detail in the portal (both languages). Client members only 802 reads go into `DeadMemberAllowList` with that reason.
2. Change the purge (decided 8) and look at every other statement that reads `message.attachment_object_id` (lists of files in a room, forwarding, erasure, export, retention, `StorageSql.cs:50` and `:92`): name in the PR what each does with a removed file.
3. `docs/pdp-compliance.md`: who may delete, what stays, that a link given before works a few minutes more, that a device that is offline drops its copy when it connects again, and that copies saved by people stay.
4. Tests against PostgreSQL: a public channel, a private channel, a 1-1 room and an archived room; the text, reactions and `edited_at` stay and the message cannot be edited; each kind of file that is refused; two organizations, the lookup by `object_key` too; each right missing; rank below, equal, above, owner, own file, erased sender; a hold on the organization and on the room, and one that is set while the deletion runs; repeated and simultaneous requests; an object in two messages; copies off, on, over the cap, one under hold, one of higher rank, one at a customer; a forward that is being sent while its source is deleted; the purge removes the row and the blob afterwards and does not while another row has the same key; no change without its audit row; the push reaches members and leaves out those who cleared the message; the limit over two connections; a slow database still answers in time.

## Constraints

- D3, D6, D7, D9, D10, D13, D17. No name, text or file name in logs or audit rows. No migration: if one is needed, open a blocker.
- Recall and retention behave as before for messages that kept their file.
- Stay strictly inside `Declared paths`; any required edit outside them is a blocker issue, not an ad-hoc change.

## Definition of done

- [ ] Every test of task 4 exists and fails when its rule is reverted; the integration tests ran against PostgreSQL in the session or in CI.
- [ ] A deleted file with one row is gone from the store after the purge ran, shown by a test through the real statements.

## Verification

Build and test the projects of `tests/contracts`, `tests/server`, `tests/socket` and `tests/wasm` that cover the change, one after another, then:

```bash
dotnet build tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --no-build --verbosity minimal
```

## Out of scope

- The page (801, 802), files of customers and quick replies (803), deleting profile pictures or logos.
