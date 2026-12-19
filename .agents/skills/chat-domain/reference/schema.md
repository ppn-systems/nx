# Chat schema (PostgreSQL) and query shapes

Guidance for the Nx chat tables. DDL here is normative in shape (keys, constraints,
indexes); column lists may grow. Identity/auth tables (account and session tables)
belong to the auth domain and are only referenced here.

## Conventions

- IDs: `uuid` primary keys (`id uuid PRIMARY KEY`) generated in the app with
  `Guid.CreateVersion7()` (time-ordered) for all entities, plus per-room monotonic
  `long RoomSeq` (`seq bigint`, 1, 2, 3...) for timeline ordering. Never expose
  `room_seq` alone as an identity; message identity is `id` or `(room_id, seq)`.
- `organization_id uuid NOT NULL` on every table, first column of every secondary index that
  serves a tenant query. Every statement includes `organization_id = @OrganizationId`.
- Times: `timestamptz`, server clock, UTC. Enums: `smallint` with C# enums (no PG enums;
  they are painful to migrate).
- Soft state columns (`recalled_at`, `archived_at`, `left_at`) instead of deletes where
  the seq stream or audit depends on the row.
- Migrations: `NNNN_<slug>.sql` files (four digits, ordinal order) embedded in `Nx.Infrastructure` and applied by `SqlMigrationRunner` (`pg_advisory_lock`; Keccak-256 checksums in `schema_migrations`; forward-only and idempotent; AOT-safe). `0001_baseline.sql` is the squash of the pre-release scripts; the next file is `0002_<slug>.sql`; recorded scripts are never edited; a history without the baseline is refused (`LegacyMigrationHistoryException`). Every schema change updates `tests/server/Nx.Application.Tests/Snapshots/schema-catalog.txt` in the same PR.

## Extensions and text search config

```sql
CREATE EXTENSION IF NOT EXISTS unaccent;
CREATE EXTENSION IF NOT EXISTS pg_trgm;

-- Vietnamese: no stemmer; split on spaces (syllables), strip diacritics, lowercase.
CREATE TEXT SEARCH CONFIGURATION nx_vi (COPY = pg_catalog.simple);
ALTER TEXT SEARCH CONFIGURATION nx_vi
  ALTER MAPPING FOR asciiword, asciihword, hword_asciipart, word, hword, hword_part
  WITH unaccent, simple;

-- unaccent() is STABLE, so it cannot be used in generated columns/indexes directly.
CREATE FUNCTION nx_unaccent(text) RETURNS text
  LANGUAGE sql IMMUTABLE PARALLEL SAFE STRICT
  RETURN public.unaccent('public.unaccent'::regdictionary, $1);
```

Verify on the target PG version that `unaccent.rules` maps `đ/Đ → d/D` (it does in
current contrib; add a custom rules file if a distro ships an old one). Requires PG 14+
for the SQL-standard function body (`RETURN ...`).

## Core tables

```sql
CREATE TABLE organization (
  id          uuid PRIMARY KEY,
  slug        text NOT NULL UNIQUE,
  name        text NOT NULL,
  status      smallint NOT NULL,           -- active / suspended / offboarding
  settings    jsonb NOT NULL DEFAULT '{}', -- edit/recall windows, retention, thresholds
  created_at  timestamptz NOT NULL DEFAULT now()
);

CREATE TABLE member (
  organization_id        uuid NOT NULL REFERENCES organization(id),
  id            uuid PRIMARY KEY,
  display_name  text NOT NULL,
  name_search   text GENERATED ALWAYS AS (lower(nx_unaccent(display_name))) STORED,
  email         text,
  organization_role      smallint NOT NULL,          -- member / organization_admin / overseer (flags TBD)
  status        smallint NOT NULL,          -- active / deactivated
  last_seen_at  timestamptz,                -- coarse; written on disconnect / every N min
  created_at    timestamptz NOT NULL DEFAULT now(),
  UNIQUE (organization_id, id)
);
CREATE INDEX ix_member_name_trgm ON member USING gin (name_search gin_trgm_ops);
CREATE INDEX ix_member_organization ON member (organization_id, status);

CREATE TABLE room (
  organization_id         uuid NOT NULL,
  id             uuid PRIMARY KEY,
  kind           smallint NOT NULL,         -- 1 dm, 2 channel_public, 3 channel_private
  name           text,                      -- NULL for dm
  topic          text,
  dm_low         uuid,                      -- min(member a, member b)
  dm_high        uuid,                      -- max(member a, member b)
  last_seq       bigint NOT NULL DEFAULT 0, -- head of the room event stream
  meta_ver       integer NOT NULL DEFAULT 0,-- bump on name/topic/settings change
  member_count   integer NOT NULL DEFAULT 0,
  post_policy    smallint NOT NULL DEFAULT 0, -- all / moderators_only
  managed_source text,                      -- e.g. directory ref for class/campus/team
  legal_hold     boolean NOT NULL DEFAULT false,
  created_by     uuid NOT NULL,
  created_at     timestamptz NOT NULL DEFAULT now(),
  archived_at    timestamptz,
  FOREIGN KEY (organization_id, created_by) REFERENCES member (organization_id, id),
  CHECK ((kind = 1) = (dm_low IS NOT NULL AND dm_high IS NOT NULL)),
  CHECK (dm_low IS NULL OR dm_low <= dm_high)
) WITH (fillfactor = 70);                   -- room row is updated per message: allow HOT
CREATE UNIQUE INDEX ux_room_dm ON room (organization_id, dm_low, dm_high) WHERE kind = 1;
CREATE INDEX ix_room_organization_kind ON room (organization_id, kind) WHERE archived_at IS NULL;
-- Do NOT index last_seq / member_count: it would defeat HOT updates on the hot row.

CREATE TABLE room_member (
  organization_id         uuid NOT NULL,
  room_id        uuid NOT NULL REFERENCES room(id),
  member_id      uuid NOT NULL,
  role           smallint NOT NULL DEFAULT 1, -- 1 member, 2 moderator, 3 owner
  joined_at      timestamptz NOT NULL DEFAULT now(),
  joined_seq     bigint NOT NULL,             -- room.last_seq at join (history floor, TBD)
  last_read_seq  bigint NOT NULL DEFAULT 0,
  mention_count  integer NOT NULL DEFAULT 0,  -- direct @user mentions since last read
  notify_level   smallint NOT NULL DEFAULT 0, -- default / all / mentions / none
  muted_until    timestamptz,
  PRIMARY KEY (room_id, member_id),
  FOREIGN KEY (organization_id, member_id) REFERENCES member (organization_id, id)
) WITH (fillfactor = 80);
CREATE INDEX ix_room_member_by_member ON room_member (organization_id, member_id) INCLUDE (room_id);
```

Leaving a room deletes the `room_member` row (and emits a system message). Membership
history for audit lives in the system messages + audit log, not soft rows.
TBD: whether a new member of a private channel sees history before `joined_seq`
(proposed: yes for channels, configurable per room).

```sql
CREATE TABLE message (
  organization_id           uuid NOT NULL,
  id               uuid PRIMARY KEY,             -- Guid.CreateVersion7()
  room_id          uuid NOT NULL REFERENCES room(id),
  seq              bigint NOT NULL,              -- per-room monotonic RoomSeq (1, 2, 3...)
  mod_seq          bigint NOT NULL,              -- room_seq of the latest change to this row
  sender_id        uuid NOT NULL,
  client_msg_id    uuid,                         -- NULL for system messages
  kind             smallint NOT NULL,            -- 0 user, 1 system
  reply_to_message_id uuid REFERENCES message(id), -- inline quote-reply in same room; NULL = top level
  body             text,                         -- NULL after recall / purge
  body_format      smallint NOT NULL DEFAULT 0,  -- plain+mention tokens; markdown subset TBD
  mention_all      boolean NOT NULL DEFAULT false,
  attachment_count smallint NOT NULL DEFAULT 0,
  edited_at        timestamptz,
  recalled_at      timestamptz,
  recalled_by      uuid,                         -- sender (recall) or moderator (removal)
  pinned_at        timestamptz,
  pinned_by        uuid,
  created_at       timestamptz NOT NULL DEFAULT now(),
  search_tsv       tsvector GENERATED ALWAYS AS
                     (to_tsvector('nx_vi'::regconfig, coalesce(body, ''))) STORED,
  UNIQUE (room_id, seq),
  CHECK (mod_seq >= seq)
);
CREATE UNIQUE INDEX ux_message_idem ON message (organization_id, sender_id, client_msg_id)
  WHERE client_msg_id IS NOT NULL;
CREATE INDEX ix_message_sync     ON message (room_id, mod_seq);
CREATE INDEX ix_message_reply_to ON message (room_id, reply_to_message_id)
  WHERE reply_to_message_id IS NOT NULL;
CREATE INDEX ix_message_pinned   ON message (room_id, seq) WHERE pinned_at IS NOT NULL;
CREATE INDEX ix_message_fts      ON message USING gin (search_tsv);
CREATE INDEX ix_message_created  ON message (organization_id, created_at); -- retention sweeps
```

Body is plain text with inline mention tokens (format TBD, e.g. `<@member-uuid>` /
`<@all>`); the client renders names from the directory so renames don't rewrite history.
The FTS column then indexes token text — strip tokens before indexing (generate from a
`body_plain` column or use a regexp in the expression) — TBD exact approach.

```sql
CREATE TABLE message_mention (
  organization_id     uuid NOT NULL,
  room_id    uuid NOT NULL,
  seq        bigint NOT NULL,
  member_id  uuid NOT NULL,
  created_at timestamptz NOT NULL,
  PRIMARY KEY (room_id, seq, member_id)
);
CREATE INDEX ix_mention_inbox ON message_mention (organization_id, member_id, created_at DESC);

CREATE TABLE message_reaction (
  organization_id     uuid NOT NULL,
  room_id    uuid NOT NULL,
  seq        bigint NOT NULL,
  emoji      text NOT NULL,                 -- normalized shortcode or Unicode sequence
  member_id  uuid NOT NULL,
  created_at timestamptz NOT NULL DEFAULT now(),
  PRIMARY KEY (room_id, seq, emoji, member_id)
);

CREATE TABLE message_revision (            -- restricted: admins/overseers/retention only
  organization_id     uuid NOT NULL,
  room_id    uuid NOT NULL,
  seq        bigint NOT NULL,
  rev        integer NOT NULL,
  reason     smallint NOT NULL,             -- edit / recall / moderator_remove
  body       text,
  changed_by uuid NOT NULL,
  changed_at timestamptz NOT NULL DEFAULT now(),
  PRIMARY KEY (room_id, seq, rev)
);

CREATE TABLE attachment (
  organization_id       uuid NOT NULL,
  id           uuid PRIMARY KEY,
  uploader_id  uuid NOT NULL,
  room_id      uuid,                        -- bound on send
  seq          bigint,
  storage_key  text NOT NULL,               -- opaque key; never a URL
  file_name    text NOT NULL,
  mime         text NOT NULL,
  size_bytes   bigint NOT NULL,
  sha256       bytea,
  width        integer, height integer, duration_ms integer,
  thumb_key    text,
  status       smallint NOT NULL,           -- pending / ready / quarantined / purged
  created_at   timestamptz NOT NULL DEFAULT now()
);
CREATE INDEX ix_attachment_msg ON attachment (room_id, seq) WHERE room_id IS NOT NULL;
CREATE INDEX ix_attachment_orphan ON attachment (created_at) WHERE room_id IS NULL;

CREATE TABLE draft (
  organization_id              uuid NOT NULL,
  id                  uuid PRIMARY KEY,         -- Guid.CreateVersion7()
  member_id           uuid NOT NULL,
  room_id             uuid NOT NULL,
  reply_to_message_id uuid,                     -- optional quoted message
  body                text NOT NULL,
  updated_at          timestamptz NOT NULL DEFAULT now(),
  UNIQUE (member_id, room_id)
);

CREATE TABLE privileged_read_audit (      -- append-only
  organization_id     uuid NOT NULL,
  id         uuid PRIMARY KEY,              -- UUIDv7
  actor_id   uuid NOT NULL,
  room_id    uuid,
  action     smallint NOT NULL,             -- open_room / history / search / attachment / export / revision_view
  seq_from   bigint, seq_to bigint,
  detail     jsonb,                         -- query hash, attachment id; never message text
  reason     text,
  at         timestamptz NOT NULL DEFAULT now()
);
CREATE INDEX ix_pra_organization_at ON privileged_read_audit (organization_id, at DESC);
-- App role: GRANT INSERT, SELECT only; REVOKE UPDATE, DELETE. Purge by a separate role.

CREATE TABLE notification_outbox (        -- written in the send tx; drained by push worker
  organization_id     uuid NOT NULL,
  id         uuid PRIMARY KEY,
  member_id  uuid NOT NULL,
  room_id    uuid NOT NULL,
  seq        bigint NOT NULL,
  reason     smallint NOT NULL,             -- dm / mention / all / quote_reply / keyword
  attempts   smallint NOT NULL DEFAULT 0,
  due_at     timestamptz NOT NULL DEFAULT now()
);
CREATE INDEX ix_outbox_due ON notification_outbox (due_at);
```

## Send transaction (shape)

```
1. Authorize from in-memory membership cache (member in room, not archived, post_policy).
2. SELECT id, seq, created_at FROM message
     WHERE organization_id=@OrganizationId AND sender_id=@Me AND client_msg_id=@ClientMsgId;   -- hit → return ack
3. BEGIN
   UPDATE room SET last_seq = last_seq + 1
     WHERE organization_id=@OrganizationId AND id=@RoomId AND archived_at IS NULL RETURNING last_seq;  -- row lock
   -- re-check membership inside the tx if the cache can be stale (kick race)
   INSERT INTO message (..., seq, mod_seq, ...) VALUES (..., @Seq, @Seq, ...);
   UPDATE attachment SET room_id=@RoomId, seq=@Seq
     WHERE organization_id=@OrganizationId AND id = ANY(@AttIds) AND uploader_id=@Me
       AND status=ready AND room_id IS NULL;          -- affected rows must equal count
   INSERT INTO message_mention ...;                    -- direct mentions only
   UPDATE room_member SET mention_count = mention_count + 1
     WHERE room_id=@RoomId AND member_id = ANY(@Mentioned) AND member_id <> @Me;
   -- quote-reply: if @ReplyToMessageId IS NOT NULL, verify it exists in (@OrganizationId, @RoomId).
   INSERT INTO notification_outbox ...;                -- offline/eligible recipients
   COMMIT
   on 23505 (ux_message_idem): ROLLBACK, re-run step 2, return that ack.
4. Enqueue the event on the room's single-writer fan-out queue.
```

`SendMessage` returns `SendMessageReply` (`MessageId`, `RoomSeq`, `CreatedAt`);
`OpenRoom` returns `OpenRoomReply`. Status-only per-verb mutations (`EditMessage`,
`RecallMessage`, `SetReaction`/`RemoveReaction`, `MarkRoomRead`, etc.) follow the same transaction
pattern (lock+bump `room.last_seq`, update target row(s) setting `mod_seq = @Seq`, write
revision rows, commit, fan out) and return minimal `MutationResult` (`Status`,
`RequestOpCode`).

## Read-state and room list

```sql
-- MarkRoomRead (clamped, monotonic)
UPDATE room_member rm
   SET last_read_seq = GREATEST(rm.last_read_seq, LEAST(@Seq, r.last_seq)),
       mention_count = (SELECT count(*) FROM message_mention mm
                         WHERE mm.room_id = rm.room_id AND mm.member_id = rm.member_id
                           AND mm.seq > GREATEST(rm.last_read_seq, LEAST(@Seq, r.last_seq)))
  FROM room r
 WHERE rm.organization_id=@OrganizationId AND rm.room_id=@RoomId AND rm.member_id=@Me AND r.id = rm.room_id
RETURNING rm.last_read_seq, rm.mention_count;

-- Room list with capped unread (LIMIT 100 → "99+")
SELECT rm.room_id, r.kind, r.name, r.last_seq, r.meta_ver, rm.last_read_seq, rm.mention_count,
       (SELECT count(*) FROM (SELECT 1 FROM message m
          WHERE m.room_id = rm.room_id AND m.seq > rm.last_read_seq
            AND m.kind = 0
            AND m.recalled_at IS NULL AND m.sender_id <> rm.member_id
          LIMIT 100) x) AS unread_capped,
       (SELECT count(*) FROM (SELECT 1 FROM message m
          WHERE m.room_id = rm.room_id AND m.seq > rm.last_read_seq
            AND m.mention_all AND m.sender_id <> rm.member_id LIMIT 100) y) AS all_mentions
  FROM room_member rm JOIN room r ON r.id = rm.room_id
 WHERE rm.organization_id = @OrganizationId AND rm.member_id = @Me;
```

If room-list latency becomes a problem, cache `(room_id, last_seq)` in memory (the node
owns the organization) and compute unread only for rooms where `last_seq > last_read_seq`.

## History and sync queries (keyset only)

```sql
-- Backfill older page
SELECT ... FROM message WHERE room_id=@RoomId AND organization_id=@OrganizationId
   AND seq < @BeforeSeq ORDER BY seq DESC LIMIT @Limit;
-- Delta since cursor (new + changed rows, state-based)
SELECT ... FROM message WHERE room_id=@RoomId AND organization_id=@OrganizationId
   AND mod_seq > @Since ORDER BY mod_seq LIMIT @Limit + 1;   -- +1 detects "limited"
-- Reactions for returned rows
SELECT seq, emoji, count(*), bool_or(member_id=@Me) FROM message_reaction
 WHERE room_id=@RoomId AND seq = ANY(@Seqs) GROUP BY seq, emoji;
CREATE TABLE message_reaction (           -- migration 0009; one reaction per member per message (replace semantics)
  organization_id uuid NOT NULL,
  room_id    uuid NOT NULL,
  message_id uuid NOT NULL,
  member_id  uuid NOT NULL,
  emoji      text NOT NULL CHECK (char_length(emoji) BETWEEN 1 AND 16),  -- allowlist enforced in code
  created_at timestamptz NOT NULL,
  PRIMARY KEY (organization_id, message_id, member_id),
  FOREIGN KEY (organization_id, room_id, message_id) REFERENCES message (organization_id, room_id, id) ON DELETE CASCADE
);
-- Forced RLS on organization_id. Aggregate per message: GROUP BY emoji -> count, bool_or(member_id = $viewer),
-- (array_agg(member_id ORDER BY created_at, member_id))[1:100] as ReactorIds. Rows are deleted on recall and by retention purge.
```

## Partitioning — TBD

Options (decide before the first SaaS shard exceeds ~50 M messages):
1. **None** (default for v1 and self-host). Keys already allow later migration.
2. **Range by `id` (UUIDv7 boundaries = months)**: cheap retention by dropping partitions;
   but PK/unique constraints must include `id`, so `(room_id, seq)` and the idempotency
   key become non-unique per partition (uniqueness then relies on the counter + app check).
3. **Hash by `organization_id`**: balances big SaaS shards; does not help retention.
Retention per organization differs, so dropping time partitions only works for organizations sharing a
policy; per-organization batched deletes are always required as a fallback.

## Npgsql rules

- One `NpgsqlDataSource` per process (built once; for trimmed/AOT builds evaluate
  `NpgsqlSlimDataSourceBuilder` and enable only needed features — verify in Npgsql docs).
- Map rows with hand-written `NpgsqlDataReader` mappers into `readonly record struct`/sealed records; no `dynamic`, no `SELECT *`.
- Pass arrays as `uuid[]`/`bigint[]` parameters (`= ANY(@Ids)`), never string-concatenate.
- Bulk import/backfill (data migration): binary `COPY` via Npgsql, not row-by-row inserts.
- Set `statement_timeout` per command class (sync/history short; purge long, separate role).
