# 529 — Delete profile pictures nobody uses any more

> **Type:** fix
> **Scope:** storage
> **Depends on:** none (master holds #688 and #692)
> **Declared paths:**
> - `docs/execution/529-unused-profile-pictures.md`
> - `server/Nx.Application/Retention/**`, `server/Nx.Abstractions/Persistence/Retention/**`, `server/Nx.Infrastructure/Persistence/Retention/**`
> - `server/Nx.Infrastructure/Persistence/SqlEnumValues.cs`
> - `server/Nx.Infrastructure/Migrations/Scripts/0043_unused_profile_pictures.sql`
> - `server/Nx.Infrastructure/Persistence/Identity/{MemberSql,PostgresMemberCredentialStore}.cs`, `server/Nx.Infrastructure/Persistence/Chat/{RoomModerationSql,PostgresRoomModerationStore}.cs`, `server/Nx.Infrastructure/Persistence/Omnichannel/{ContactAvatarSql,PostgresContactAvatarStore}.cs`
> - the store interfaces and services of those three writes (`server/Nx.Abstractions/Persistence/**`, `MemberAccountService.cs`, `RoomModerationService.cs`), only as far as task 2 needs
> - `tests/server/**`

## Findings

1. `organization.logo_object_id` is the only picture whose replaced file is deleted: `PostgresOrganizationStore.SetOrganizationLogoAsync` locks the row, checks the new object with a lock and queues the old one.
2. A replaced member picture (`member.avatar_object_id`), cover (`member.cover_object_id`) or room picture (`room.avatar_object_id`) stays `Committed` for ever: `MemberSql.UpdateMemberProfile` and `RoomModerationSql.UpdateRoomProfile` only overwrite the id. So does any picture that was uploaded and then never set, an organization logo included.
3. A replaced contact picture (`ContactAvatarSql.SetContactAvatar`, purpose `OmniMedia`) stays as well. `DataSubjectSql.QueueUnreferencedOmniMedia` already holds the right test for "nothing references it".
4. Since #692 these files count towards the organization's storage limit, and nobody can remove them.
5. The delete queue exists and is safe: `PendingDelete` rows are removed by `RetentionPurgeService.DeleteQueuedObjectsAsync` (hourly, 100 per organization), shared blobs are kept, legal hold is respected. This prompt only feeds it.
6. `MemberAccountService.UpdateProfileAsync` and `RoomModerationService.UpdateRoomProfileAsync` check the chosen object in one transaction and store its id in another. That is harmless today; with a cleaner running it could leave a member pointing at a deleted file.

## Tasks

1. **Sweep.** A new step of `PurgeOrganizationAsync`, before the queued objects are deleted, queues objects that are `Committed`, have purpose `UserAvatar`, `UserCover`, `RoomAvatar` or `OrganizationLogo`, were committed more than 24 hours ago (a named constant: the time between an upload and its use), and whose id is in none of `member.avatar_object_id`, `member.cover_object_id`, `room.avatar_object_id`, `organization.logo_object_id`, whatever the purpose. Batches and the batch cap as in the neighbouring steps; organization legal hold excluded in SQL.
   - Two statements in one transaction: the first picks unused rows and locks them (`FOR UPDATE SKIP LOCKED`, limit), the second repeats the "unused" test and queues them. One statement is not enough: its snapshot can be older than an assignment that committed before the lock was taken.
   - The limit must apply to unused rows, not to candidates, or a large organization whose pictures are all in use never gets past the first batch.
2. **Assignment.** Storing an avatar, a cover or a room picture locks the chosen object (`FOR SHARE` or stronger, still `Committed`, right purpose) in the same transaction as the update; when it is gone nothing changes and the caller gets the status it gets today for an unusable object. An id that does not change needs no lock. Take the object lock and the owner row in one fixed order in every writer, the sweep included, and state the order in the PR.
3. **Contact pictures.** `SetContactAvatarAsync` queues the replaced object in the same transaction if nothing references it (reuse the existing statement, do not write a second one). It runs in a connector: check that its database role may do so.
4. **Migration `0043`.** A partial index that serves the sweep, so that an organization with a million chat files does not have its storage rows scanned every hour. Update the pinned migration tests and the schema snapshot.
5. Pictures already unused today are found by the same sweep. No separate data migration.

## Definition of done

- PostgreSQL tests: a replaced avatar, cover and room picture, and an uploaded logo that was never set, are queued after 24 hours and not before; a picture in use is never queued, not even one used under another purpose; a chat attachment, customer media and a data export are never touched; legal hold; a second organization is untouched; more pictures in use than one batch do not hide an unused one.
- A PostgreSQL test for the race in both orders: assignment first, sweep first. It fails when the second "unused" test or the lock of task 2 is removed.
- A contact picture: replaced is queued, one that a merged contact or a message still references is not.
- `EXPLAIN (ANALYZE, BUFFERS)` of the sweep in the PR, for an organization with 1 million chat files and 5,000 pictures, with and without unused ones.
- The PR says what a client sees that still holds an old picture id (room list, member list, stored rows) after the file is gone: it must fall back to initials without an error message. If it does not, report it; do not change the app here.
- The PR says what happens to a profile saved from a second device that still sends the replaced picture id.

## Constraints

- Skills: `postgres-and-tenancy`, `identity-and-privacy`, `csharp-conventions`, `testing`; `omnichannel` for task 3.
- No new packet, no audit entry, no log with a member, room or file name: counts only, as in the neighbouring steps.
- Prompt 527 (announcements) is being written in parallel and owns migration `0042`. Leave the gap if it is not on master yet; the pinned lists must match what master holds at your push.

## Verification

Build every project you changed; build and test `Nx.Application.Tests`, `Nx.Host.Tests`, `Nx.Connector.Zalo.Tests`, `Nx.Architecture.Tests`. Run the PostgreSQL tests against a local PostgreSQL if you can, otherwise say that they ran only in CI.

## Out of scope

- Chat files uploaded and never sent, quick-reply files, customer media whose message was dropped.
- The number of files deleted per hour.
- Any change under `app/`, `ui/`, `wasm/`, `socket/` or `contracts/`.
