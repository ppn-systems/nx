# Offline cache, sync, outbox, media cache

Server-side semantics come from the `chat-domain` skill. That covers message ids, room sequence
numbers, edit/recall, read receipts, and the sync packet shapes. This file covers only the client
mechanics. If the two disagree, `chat-domain` wins; update this file.

## Local store

- One SQLite database per scope: `scopes/<scopeKey>/workspace.db`.
  - Desktop/mobile: use an AOT-compatible SQLite provider. Verify the trim/AOT status of the
    chosen package (e.g. Microsoft.Data.Sqlite + SQLitePCLRaw bundle).
- Hand-written SQL, no ORM. Schema steps (`LocalStoreSchema.Steps`) are applied at scope open by
  `LocalStoreMigrator` in one transaction, starting from `PRAGMA user_version`; a database newer than the app is refused (`LocalStoreSchemaTooNewException`).
- WAL mode. Exactly one writer per DB (the scope's `SyncEngine` writer queue). Readers run
  off-thread.
- **Indicative tables** (adapt to `chat-domain`):
  - `rooms(room_id PK, kind, name, topic, is_private, muted, last_seq, last_read_seq, unread, mentions, updated_at)`
  - `messages(room_id, seq, msg_id, client_msg_id, sender_id, thread_root_id, body, body_format, edited_at, recalled, created_at, PRIMARY KEY(room_id, seq))`
    plus a unique index on `msg_id`
  - `reactions(msg_id, emoji, user_id)`, `attachments(file_id, msg_id, kind, w, h, size, mime, thumb_file_id)`
  - `members(user_id PK, display_name, display_name_folded, avatar_file_id, ...)`. This is the
    organization directory cache only.
  - `sync_cursors(room_id PK, seq)`, `gaps(room_id, from_seq, to_seq)`
  - `outbox(client_msg_id PK, room_id, payload, state, attempts, created_at, last_error)`
  - `drafts(room_id PK, text, reply_to, updated_at)`
  - `kv(key PK, value)` holds the global sync cursor, the room-list cursor, and settings.
- **Search:** local search covers cached messages only. It uses a folded column (NFD,
  strip marks, `đ→d`, lowercase) so it matches the server's `unaccent` behavior. Full search
  goes to the server via packet. Merge results and label them "cached" vs "server".

## Sync model (client side)

1. **Connect:** `ConnectWithResumeAsync()`.
   - Resume ok: the server may replay missed pushes, but still verify cursors.
   - Fresh handshake: re-authenticate (`OnReauthenticateAsync`), then do a full cursor sync.
2. **Room list delta:** request changes since the `kv.roomlist_cursor`. Apply new, updated, and
   removed rooms and the unread/mention counters.
3. **Per-room cursor catch-up:**
   - Do the open room first, then rooms ordered by last activity.
   - Request events after `sync_cursors.seq`, page by page.
   - If the server says "too far behind" (TBD threshold), record a gap instead of pulling
     everything. The gap is filled lazily when scrolled into view.
4. **Live stream:** subscribe to room events with `On<T>()` before connecting (Nalix order:
   subscribe → connect → handshake).
   - Every event carries `(room_id, seq)`.
   - If `seq == cursor+1`, apply and advance.
   - If `seq > cursor+1`, apply, record a gap, and schedule catch-up.
   - If `seq <= cursor` (a duplicate), ignore it.
5. **Ordering:** apply events per room in seq order inside one DB transaction per batch. Then
   emit one UI diff per batch.

- Never trust local counters over server counters after a sync response. Server counters
  overwrite.
- Edits and recalls are events with their own seq. A recall clears `body` and attachments
  locally. A recalled message's media is deleted from the disk cache.

## Outbox (optimistic send)

- Generate `client_msg_id` = UUIDv7 on the client. Insert it into `outbox` and render the
  message immediately with a "sending" state.
- Send via `RequestAsync`. Retry is allowed only because the server dedupes on
  `client_msg_id`. Mark the packet `[PacketIdempotent]` (see the protocol skill).
- **States:**
  - `pending → sent` when the ack carries `msg_id` and `seq`. Replace the optimistic item in
    place and delete the outbox row.
  - `pending → failed` after N attempts or a non-retryable error. Show "retry / delete".
- **Reconnect:** resend `pending` rows in creation order per room, one in flight per room.
  This preserves order.
- **Echo dedupe:** if a live event with a known `client_msg_id` arrives before the ack, treat it
  as the ack.
- **Attachments:**
  1. Presign via packet.
  2. Upload with progress.
  3. Confirm via packet. This returns the `file_id`.
  4. Then send the message referencing the `file_id`.
  - Persist upload state so an app kill resumes or restarts the upload. Mobile cannot finish
    large uploads in the background in v1 (TBD background transfer APIs).

## Read receipts and typing

- **Read position:** when the newest visible message advances and the window is
  focused/foreground, send a debounced (~1 s) read marker `(room_id, seq)`. Update
  `last_read_seq` locally, and only forward (never backward).
- **Typing:** send "typing" at most every 3–5 s while the composer has non-empty, changed text.
  Send "stopped" on send or clear. Remote typing indicators expire client-side after ~6 s
  without a refresh.
- **Oversee mode:** never send read markers (the server audits oversee reads separately).

## Media cache

- Per scope: `<appData>/media/<scopeKey>/<objectId:N>`, keyed by object id (`MediaDiskCache`).
- Files are authenticated-encrypted at rest with a key derived from the scope's database key (`MediaFileCipher`); no decoder or OS handler can open them directly.
- Eviction by total size per scope (default 1 GiB) and idle age (default 90 days), never on sign-out. Exclude files the user explicitly saved.
- The presigned URL is never persisted as the key. Re-request on 403/expiry.

## Retention and local data (Law 91/2025, Decree 356/2025)

- The local cache is personal data on a device and stays encrypted at rest (SQLite database and media cache). **Signing out, switching or removing a server does not delete it** (owner rule); only the session token is removed. Deleting local data is a separate, owner-approved feature (none exists today).
- Honor server-side retention: when the server reports messages deleted or expired, delete them
  locally too.
- **Logs:** no message bodies, no tokens, no emails. Use scope keys and ids only.
- **Crash reports:** the same scrubbing, plus opt-in.
