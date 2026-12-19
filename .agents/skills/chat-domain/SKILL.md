---
name: chat-domain
description: >-
  Use when designing, implementing, reviewing or debugging the Nx internal-chat domain:
  organizations, members, rooms (DM, public/private channel), messages (with inline
  quote-replies), the per-room sequence (room_seq), client_msg_id idempotency, acks, reconnect catch-up and
  gap detection, edit/recall, reactions, mentions and notification rules, read receipts
  and unread counts, typing/presence, pins, attachment metadata, Vietnamese-aware message
  search, retention/purge, audited "oversee" reads, in-node fan-out, large channels, or
  the chat PostgreSQL schema and queries (Npgsql, hand-written SQL and readers). Not for omnichannel
  (Zalo/Facebook) conversations, auth, or storage presign mechanics.
---

# Nx Chat Domain

Domain model and delivery semantics for Nx internal chat. Nx has no code yet: everything
below is a rule for code to be written. Root namespace `Nx`; chat domain lives under
`Nx.Chat.*` (intended layout, not existing paths). Packet names are logical; opcode
numbers are assigned by whoever owns the protocol catalog.

## Model (hierarchy)

`Organization` → `Member` → `Room` (`dm` | `channel_public` | `channel_private`) → `Message`.
Replies are **inline quote-replies** in the same room's main timeline
(`reply_to_message_id` / `ReplyToMessageId`, Zalo/Telegram style) — no child thread
rooms. All entities use `Guid` (`Guid.CreateVersion7()`) primary keys and carry `organization_id`.

## Non-negotiables

- **Organization isolation is absolute.** Every table has `organization_id`; every query filters by
  `organization_id` *and* the specific key. No query, cache key, group name or search may span
  organizations. A member can only ever be resolved inside their own organization.
- **Server-assigned order.** Order is the per-room `room_seq` (bigint), allocated in the
  same transaction as the write: `UPDATE room SET last_seq = last_seq + 1 ... RETURNING
  last_seq`. Never order by timestamps, never let a client pick a seq, never use a
  global sequence (holes on rollback; contention across rooms).
- **Every timeline change consumes one room_seq** (new message, edit, recall, reaction
  change, pin/unpin). New message: `seq = mod_seq = n`. Mutation:
  `mod_seq = n` on the affected row(s). The room event stream is therefore **gapless**
  (rollback also rolls back the counter), which is what makes gap detection exact.
- **Per-verb C2S write packets and typed replies.** Every write is an individual per-verb
  C2S packet (`SendMessage`, `EditMessage`, `RecallMessage`, `SetReaction`/`RemoveReaction`,
  `MarkRoomRead`, etc.) — never a multiplexed `ChatCommand`. Status-only writes return
  minimal `MutationResult` (`Status`, `RequestOpCode`); writes returning created `Guid`
  IDs or `long RoomSeq` return dedicated `*Reply` packets (`SendMessageReply`,
  `OpenRoomReply`).
- **Idempotent send.** Client generates `client_msg_id` (UUIDv7) once per logical
  message and reuses it on every retry. `UNIQUE (organization_id, sender_id, client_msg_id)`.
  Duplicate → return the original ack (same `id`, `seq`, `created_at`), never a second
  row. The send packet class is marked `[PacketIdempotent]` (documentation-only in
  Nalix; it does not enforce anything — the DB constraint does).
- **Commit, then fan out.** Never push an event before its transaction commits. Realtime
  delivery is best-effort; correctness comes from cursor catch-up, so losing a push on a
  crash is acceptable, losing a committed row is not.
- **Catch-up after every (re)connect**, including a successful Nalix session resume
  (`ConnectWithResumeAsync` restores the session, it does not replay missed pushes).
- **Cursors are per room** (`last_applied_seq`). Client applies push `n` only if
  `n == cursor + 1`; `n <= cursor` is a duplicate (drop); `n > cursor + 1` is a gap →
  buffer briefly, then `SyncRoom(since = cursor)`. See `reference/sync-protocol.md`.
- **Ephemeral stays in memory.** Typing and presence live only in the owning node's
  memory with TTLs. Never write typing to the DB; persist only coarse `last_seen_at`.
- **Typing (prompt 170).** `SetTyping` (`0x2080`) is a pure ephemeral signal: the server
  keeps no state and fans a `RoomTypingEvent` (`0x2804`) to the `r:` group only when
  `MemberCount <= 50` (`ChatReceiptPolicy.TypingMaxRoomMembers`); throttling is Nalix
  `[PacketRateLimit]` only, receivers expire an entry 6 s after the last `true`.
- **Read receipts (prompt 170).** They reuse `room_member.last_read_seq` (no new table
  or cursor). Rooms with `MemberCount <= 20` push `RoomReadReceiptEvent` (`0x2805`) on
  every advance and `GetRoomReadStates` (`0x2082`) returns member ids ("Seen by A, B +N");
  larger rooms never push and return an aggregate (positions only, no ids; "Seen by N" in
  message details). One organization switch `organization.chat_receipts_enabled` governs typing and
  receipts together (no per-member opt-out; the member's own cursor always advances).
  Administrators change the switch from the portal `/settings` page (`SetChatReceiptsEnabled`
  `0x1052`, audited).
- **Push payloads never contain message text** (or file names, or sender-written room
  names). Only ids + a generic reason; the client fetches content after wake.
- **Privileged reads are audited before data is returned.** Oversee mode is read-only,
  invisible (no receipts, typing, unread, membership), and every read appends an audit
  row in the same unit of work; if the audit write fails the read fails.
- **Attachment bytes never transit Nalix or PostgreSQL.** DB stores metadata only;
  bytes go client ↔ object storage via short-lived presigned URLs issued after an ACL
  check on the owning room.
- **No EF Core, no reflection mapping.** Npgsql + hand-written SQL with hand-written `NpgsqlDataReader` mappers
  (`server/Nx.Infrastructure/Persistence/*/*DataReaderMapper.cs`); all SQL parameterized; `NpgsqlDataSource` singleton.

## Decisions (with rationale)

| Decision | Rationale |
| :--- | :--- |
| One counter per room (`room.last_seq`) serialized by the room row lock | Gapless per-room stream; commit order == seq order; chat write rates per room are low. |
| Inline quote-replies (`reply_to_message_id` / `ReplyToMessageId`) in the main timeline | Zalo/Telegram style; one timeline and one cursor per room with no child thread rooms or separate thread sync/unread state. |
| `Guid` (`Guid.CreateVersion7()`) PK on all entities + per-room monotonic `long RoomSeq` (1, 2, 3...) | Time-ordered, globally unique PKs safe to expose; `(room_id, seq)` unique index serves hot-path range scans. |
| Individual per-verb C2S write packets (`SendMessage`, `EditMessage`, `RecallMessage`, `SetReaction`/`RemoveReaction`, `MarkRoomRead`, etc.) | Explicit typed contracts and opcode routing; never a multiplexed `ChatCommand`. |
| `MutationResult` (`Status`, `RequestOpCode`) vs dedicated `*Reply` packets | Minimal `MutationResult` for status-only writes; dedicated `SendMessageReply` / `OpenRoomReply` when returning created `Guid` IDs or `long RoomSeq`. |
| DM = room with `(dm_low, dm_high)` + partial unique index | Exactly one DM per pair; create = insert-on-conflict then select. |
| "Group chat" = private channel | One model. Auto-groups = **managed channels** (membership synced from directory, users cannot leave). |
| Read state = `room_member.last_read_seq` (monotonic, `GREATEST`) | Mattermost `LastViewedAt`/Rocket.Chat `ls` lesson, but seq-based so it is exact. |
| Unread = capped count (`99+`) computed from index; mentions denormalized | Exact counts in big rooms are expensive; mention badges must be exact. `@all` is not denormalized per member (see message-lifecycle). |
| Edit and recall create `message_revision` rows (restricted) | Members see current state; admins/overseers + retention see history. |
| Sync is state-based (`mod_seq > since`) not event-replay | Converges after any gap in one query; intermediate edits need not be replayed. |
| Large gap → `hasMore=true` (a "limited" sync) + newest page, backfill lazily | Matrix `/sync` lesson: never block reconnect on huge history. |
| Fan-out via Nalix in-memory groups on the organization's node | Single node per organization; no backplane. Keep `IChatFanout` / `IPresenceStore` seams for a future Valkey backplane. |
| FTS with custom config `nx_vi` (simple + unaccent) | No Vietnamese stemmer exists; syllables are space-separated; diacritic-insensitive match is the requirement. |

## Anti-patterns (reject in review)

- Ordering or paging by `created_at`; using `OFFSET` for history (use `seq` keyset).
- Allocating seq in memory, from `nextval`, or before checking idempotency outside a tx.
- Fan-out inside the DB transaction, or before commit.
- Per-keystroke DB writes (typing, drafts) — drafts are debounced and saved on idle/leave.
- Parsing mentions from display text server-side; mentions arrive as structured member ids.
- Incrementing a counter on every member row for `@all` in a large channel.
- Recall implemented as hard `DELETE` of the row (breaks seq stream and audit) or as a
  flag that still ships the body to clients.
- Search without the membership/oversee ACL join, or with `ILIKE '%x%'` on message bodies.
- Read receipts broadcast for every read in large channels.
- Storing presigned URLs in the DB or in message payloads (they expire; issue on demand).
- Push notification payload containing body, preview, file name or channel name.
- Any table, cache or index without `organization_id` as the leading tenant key.
- Multiplexing writes through a generic `ChatCommand` packet, or returning `MutationResult` when the client needs created `Guid` IDs or `long RoomSeq`.
- Modelling replies as child thread rooms instead of inline `reply_to_message_id` quote-replies.

## Fan-out rules (Nalix, verified APIs)

- Groups via `IConnectionGroupRegistry` (`AddToGroupAsync`, `RemoveFromGroupAsync`,
  `RemoveFromAllGroupsAsync`, `GetGroupMembers`; in-memory impl `InMemoryGroupStore`).
  Fan-out via `IConnectionHub`/`IConnectionBroadcaster.MulticastAsync<TState,TSender>` and
  `MulticastExceptAsync` (exclude the sending connection; it already got the ack). The
  pre-serialized `ReadOnlyMemory<byte>` overloads are obsolete (`NALIX_NET001`) — don't use.
- Group names: `r:{organizationId}:{roomId}` (room timeline/typing) and `m:{organizationId}:{memberId}`
  (all devices of a member: room-list changes, own read-state sync, mention badges).
- On authenticated connect: join `m:` group and `r:` groups for the member's rooms;
  on membership change: add/remove that member's live connections. Never join oversee
  sessions to `r:` groups (they pull, they are not pushed typing/receipts).
- Pushes for one room are emitted through a per-room single-writer queue in seq order
  (commit order already equals seq order; this prevents continuation races).
- Requests use `ReplyAsync`; unsolicited events use `SendAsync`/multicast (see Nalix
  dispatch rules). Never capture `IPacketContext` in the fan-out queue.

## Large channels (threshold TBD: default 500 members, organization-configurable)

Above threshold: no typing broadcast; read receipts only for own state (no "seen by");
`@all` requires room-moderator role + client confirmation; member list lazy/paginated;
unread capped; fan-out batched through the room queue; announcement mode (post policy
`moderators_only`) available for any channel.

## Detail reference — load when needed

| Trigger | Reference |
| :--- | :--- |
| Tables, columns, indexes, constraints, partitioning, Npgsql query shapes, send/read transactions | `reference/schema.md` |
| Packet set, ack, cursors, reconnect, gap detection, limited sync, backfill, client outbox, multi-device | `reference/sync-protocol.md` |
| Edit/recall windows, reactions, pins, mentions + notification rules, receipts/unread, typing/presence, drafts, attachments | `reference/message-lifecycle.md` |
| Search (FTS + unaccent), retention/soft-delete/purge, legal hold, oversee mode and audit | `reference/search-retention-oversee.md` |
| v1 feature checklist, lessons from Rocket.Chat/Mattermost/Matrix | `reference/parity-and-lessons.md` |

## Open (TBD)

- Decided (v1): edit has no window; author recall window is 24 h (`ChatDomainPolicy.AuthorRecallWindow`),
  moderators/admins with `DeleteAny` have none and are audited. Owner confirmation of the 24 h value pending.
- Decided (v1): no edit history (`message_revision` is not created); recall erases the body in the same
  transaction. Legal review under Law 91/2025 pending if retention is ever required.
- TBD: partitioning strategy for `message` (none / range by UUIDv7 id / hash by organization).
- PostgreSQL row-level security (`ENABLE ROW LEVEL SECURITY; FORCE ROW LEVEL SECURITY` on `organization_id = current_setting('nx.organization_id')::uuid`) is active in addition to app-level `organization_id` filtering.
- TBD: "delete for me" (per-member hide) in v1 or later; self-DM ("notes to self").
- TBD: whether oversee is disclosed to members (room banner / organization policy notice).
- TBD: max message length (proposed 8 KB UTF-8), max attachments per message (proposed 10).
