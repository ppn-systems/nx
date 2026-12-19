# Search, retention and oversee

## Message search (PostgreSQL FTS, Vietnamese)

- Index: `message.search_tsv` = `to_tsvector('nx_vi', body)` (generated, GIN). `nx_vi`
  = `simple` parser + `unaccent` + `simple` dictionary: lowercase, diacritics stripped,
  no stemming, no stop words (Vietnamese function words are meaningful in phrases).
- Query: normalize with the same config so accented and unaccented input both match
  ("Hà Nội", "ha noi", "HA NOI" → `ha & noi`).
  - Default: `websearch_to_tsquery('nx_vi', @q)` (supports quotes and `-term`).
  - Vietnamese words are multi-syllable: rank phrase matches higher —
    `phraseto_tsquery('nx_vi', @q)` first, fall back to AND of syllables.
  - As-you-type: last token as prefix (`to_tsquery('nx_vi', 'ha & no:*')`) built from
    sanitized tokens; never interpolate raw input into `to_tsquery`.
- Trade-off accepted: unaccented matching conflates distinct words ("ma/má/mà/mã/mạ").
  Mitigation: when the query contains diacritics, boost rows whose original body also
  contains the exact accented phrase (`body ILIKE` on the small candidate set, or a second
  tsvector with `simple` only — TBD after measuring).
- ACL is part of the query, never post-filtering in C#:

```sql
SELECT m.room_id, m.seq, m.id, m.created_at,
       ts_headline('nx_vi', m.body, q, 'MaxFragments=1') AS snippet  -- verify headline cost
  FROM message m
  JOIN room_member rm ON rm.room_id = m.room_id AND rm.member_id = @Me AND rm.organization_id = @OrganizationId
 CROSS JOIN websearch_to_tsquery('nx_vi', @Q) q
 WHERE m.organization_id = @OrganizationId AND m.search_tsv @@ q
   AND m.recalled_at IS NULL
   AND (@RoomId IS NULL OR m.room_id = @RoomId)
   AND (@FromId IS NULL OR m.sender_id = @FromId)
   AND (@Before IS NULL OR m.created_at < @Before)
 ORDER BY m.created_at DESC        -- recency first; ts_rank only within a page (TBD)
 LIMIT 50;
```

- Filters: room, sender, date range, has:file / has:image (join `attachment`), in thread.
- Public channels the member has not joined: not searched in v1 (TBD).
- `ts_headline` re-parses bodies; compute only for the returned page.
- File search: `attachment.file_name` via `nx_unaccent(lower(file_name))` + `pg_trgm`.
- Directory/people search: `member.name_search` + trigram (`%` / `similarity`), organization-scoped.
- Escalation path (TBD, only if measured need): external engine per shard (e.g.
  OpenSearch/Meilisearch) fed from a change outbox; PostgreSQL stays source of truth.

### Search semantics (as implemented)

- **Prefix matching:** each whitespace-separated query token has non-alphanumerics stripped
  and becomes `tok:*`, AND-joined into one `to_tsquery('nx_vi', …)`. A query with no usable
  token matches nothing. Token cleaning uses an explicit character class
  (`0-9A-Za-z`, combining marks, Latin-1 Supplement/Extended-A/B and Latin Extended Additional),
  so it does not depend on the database locale. The attachment file-name `LIKE` escapes
  `%`, `_` and `\` so they match literally.
- **Normalization:** the service trims, NFC-normalizes and caps the query at 200 characters;
  `unaccent` in `nx_vi` also folds NFD input. Query text is never logged.
- **Keyset paging:** newest first, ordered by `(date_trunc('milliseconds', created_at), id)`.
  `SearchRoomMessages.BeforeUnixMs` + `BeforeMessageId` carry the last hit of the previous
  page; there is no offset and no `HasMore` field (a short page means the end).
- **Scope:** `RoomId == Guid.Empty` searches every room the caller is a member of
  (membership join + `organization_id` in the query). It requires a non-empty query and
  does not match attachment file names (room-scoped search still does). Mentions of all hits
  are loaded in one batched query.
- **Client jump:** the client cache is a 200-message window, so jumping to a hit outside it
  loads a history window around the hit's `RoomSeq` before highlighting.

### Video playback (v1)

Videos are downloaded (50 MB attachment cap) and opened in the OS default player through
Avalonia `ILauncher`; mobile heads fall back to the Save dialog. The plaintext temp copy
lives under the scope's own client storage folder, `scopes/<scopeKey>/video-open/`, with owner-only
permissions on Unix (`0700` folders, `0600` files). Signing out of a scope sweeps only that
scope's folder; app start sweeps every scope's. Sign-out deletes nothing else locally.

## Retention, soft delete, purge

Lifecycle of content:

```
live ──recall/moderator remove──▶ tombstone (body NULL; revision row restricted)
live/tombstone ──retention expiry (organization policy)──▶ purged (row body/revisions/attachments removed)
room archived ──▶ read-only; still subject to retention
organization offboarding ──▶ export (if contracted) ──▶ full purge of organization rows + objects
```

- Retention policy per organization (TBD defaults: keep indefinitely unless the organization sets N days;
  separate, shorter retention for `message_revision` and for attachments possible).
  Per-room override TBD. `room.legal_hold = true` suspends purge for that room.
- Purge job (shipped, `RetentionPurgeService` on a Host timer): per organization, batched, bounded `statement_timeout`, skipped for
  organizations under `organization.legal_hold` and rooms under `room.legal_hold`. Messages are **tombstoned, never deleted**:
  `body` and `attachment_*` columns are cleared, `message_mention` rows are deleted, `id`, `seq`, `mod_seq` and reply links stay so
  the stream keeps its sequence (`mod_seq` is not bumped). Disappearing messages are tombstoned 1 h after `expires_at`; history that
  every member has cleared (`MIN(room_member.cleared_before_seq)`, rooms with `allow_new_member_history = false`) is tombstoned only
  when `NX_RETENTION_PURGE_CLEARED_HISTORY=true`, tracked by the server-side watermark `room.purged_below_seq`. The watermark is
  not returned by `SyncRooms` yet, so clients do not drop purged ranges from it. The purge recomputes `room_member.mention_count` (the `MarkRoomRead` predicate) for the
  members whose mention rows it deletes; rows locked by a concurrent writer are skipped and healed by the next `MarkRoomRead`.
  Tombstoned messages are not deleted, so any table that relies on `ON DELETE CASCADE` from `message` (the planned
  `message_reaction`) is NOT cleaned by the purge and needs an explicit delete.
- Attachment objects of tombstoned messages go through a durable queue: `storage_object.status = 3 (PendingDelete)` with attempt
  counters and exponential backoff (2^n minutes, capped at 6 h). The row is deleted only after `IStoredObjectInspector.DeleteAsync`
  confirms the object is gone; objects still referenced by another message are not queued. Recalled attachments follow the same
  queue: `Recalled (4)` objects (`purge_requested_at` = recall time) are promoted to `PendingDelete (3)` once
  `RetentionPurgeService.RecalledAttachmentGrace` (1 h) has passed, unless the organization or room is under legal hold.
- Member erasure request (Law 91/2025 data-subject rights): the member profile is scrubbed and flagged with
  `member.erased_at`; **messages are never deleted or rewritten**. Chat reads join that flag and set
  `MessageWire.SenderErased` (false on write-returning paths, since the writer is not erased), and clients render the
  localized "Deleted user" author label. See `vietnam-pdp-compliance.md` section 3 for scope and residual data.
- Object deletion is async with retries; a DB row is marked `purged` only after the
  storage delete succeeds or is confirmed missing.
- Backups: purge cannot reach backups; document backup retention so total retention =
  policy + backup window (needed for the processing-records obligation).

## Oversee mode (read-only privileged access)

Purpose: authorized staff (e.g. school leadership, compliance) read conversations they
are not members of — but strictly audited.

- Grant: organization role `overseer` assigned by organization admin; scope (all rooms / specific room
  kinds / managed channels of certain units — TBD scope model). DMs included only if
  the organization policy explicitly allows it (TBD, default off).
- Every privileged operation writes `privileged_read_audit` **before** returning data,
  in the same request; audit failure → request fails:
  open room, history page (`seq_from..seq_to`), search (query hash + room filter, never
  raw query text if it may contain personal data — TBD), attachment presign, view of
  revisions/recalled content, export.
- Invisible and inert: no `room_member` row, not in `r:` groups (no live push of
  others' typing/receipts — oversee views pull and may poll `SyncRoom`), no read
  receipts, no unread, no typing, no presence change, cannot send/react/pin/edit.
  Packets from an oversee view to mutation handlers are rejected server-side by role,
  not just hidden in the UI.
- Audit log is append-only (DB grants), retained per organization compliance policy (TBD, longer
  than messages), viewable by organization admins; overseers cannot see their own audit entries
  deleted or edited. Exportable for inspections.
- Transparency to members (banner / policy notice): TBD with legal; recommend an organization-level
  notice in the client's about/privacy screen at minimum.
- Organization admins who are not overseers get no message access through admin tools; room
  management screens show metadata only.

## Export (TBD scope v1)

Organization-admin export of rooms for legal requests: produced asynchronously to a private
bucket, presigned download, audited as `export`, includes revisions only if requested
and authorized.
