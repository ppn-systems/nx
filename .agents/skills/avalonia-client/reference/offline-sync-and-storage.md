# Offline cache, sync, outbox, media cache

Server-side semantics come from the `chat-domain` skill. That covers message ids, room sequence
numbers, edit/recall, read receipts, and the sync packet shapes. This file covers only the client
mechanics. If the two disagree, `chat-domain` wins; update this file.

## Local store

- One SQLite database per scope: `<appData>/PPNSystems/Nx/scopes/<scopeKey>/workspace.db`.
  - Provider: `Microsoft.Data.Sqlite` (+ SQLitePCLRaw bundle), AOT/trim-safe, hand-written SQL.
  - Encrypted at rest with a random per-scope 256-bit key kept in the OS secure store; the DB
    file and scope folder are owner-only (`0600`/`0700` on Unix, per-user profile ACL on Windows).
  - **Kept across sign-out** (see Retention below) so reopening the app shows rooms and messages
    from disk in < 10 ms, also offline.
  - Store each room's `highest_mod_seq`. On open, render local first, then call
    `SyncRoomAsync(roomId, sinceModSeq: highest_mod_seq)` and upsert the delta by `message_id`.
    When the reply has `Limited = true` the server returned only the newest page: replace that
    room's local messages with the page (older local rows may hold missed edits/recalls).
- Hand-written SQL, no ORM. Migrations are numbered SQL scripts embedded as resources and
  applied at scope open. Store `user_version`.
- WAL mode. Exactly one writer per DB (the scope's `SyncEngine` writer queue). Readers run
  off-thread.
- **v1 tables:** `rooms`, `messages`, `members`, `labels`, `drafts`, `saved_attachments`,
  `room_sync_state(room_id PK, highest_mod_seq)`, `kv`. Every row is implicitly scoped by the DB file.
- **Indicative tables for later** (adapt to `chat-domain`):
  - `rooms(room_id PK, kind, name, topic, is_private, muted, last_seq, last_read_seq, unread, mentions, updated_at)`
  - `messages(room_id, seq, msg_id, client_msg_id, sender_id, thread_root_id, body, body_format, edited_at, recalled, created_at, PRIMARY KEY(room_id, seq))`
    plus a unique index on `msg_id`
  - `reactions(msg_id, emoji, user_id)`, `attachments(file_id, msg_id, kind, w, h, size, mime, thumb_file_id)`
  - `members(user_id PK, display_name, display_name_folded, avatar_file_id, ...)`. This is the
    org directory cache only.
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

- Per scope: `<appData>/PPNSystems/Nx/media/<scopeKey>/<objectId:N>` (variants, when added:
  `<objectId:N>_<variant>`).
- Read path: disk first, in the background, 0 network requests; the attachment shows
  "Đã có trên máy". Only a missing object is downloaded, once per object id (single-flight),
  written atomically (temp file + move), then served from disk. Applies to image messages and to
  every `AvatarObjectId` (rooms, members, friends).
- LRU eviction by total bytes (TBD defaults: desktop 1 GB, mobile 300 MB). Exclude files the
  user explicitly saved.
- The presigned URL is never persisted as the key. Re-request on 403/expiry.
- Encrypt at rest on mobile via OS data protection: iOS file protection class, Android app
  sandbox plus a Keystore-wrapped key if required. TBD whether desktop media needs app-level
  encryption beyond the OS user profile.

## Retention and wipe (Law 91/2025, Decree 356/2025)

- The local cache is personal data on a device, protected at rest (encrypted DB, owner-only
  files, OS data protection on mobile).
- **Sign-out keeps the scope's data** so the same account can sign back in; only the session token
  is deleted.
- Wipe the scope folder, its media folder, and its secure-store entries (DB key included) on an
  explicit "remove account data from this device", account disable, org admin remote wipe, or
  server removal.
- Honor server-side retention: when the server reports messages deleted or expired, delete them
  locally too.
- **Logs:** no message bodies, no tokens, no emails. Use scope keys and ids only.
- **Crash reports:** the same scrubbing, plus opt-in.
