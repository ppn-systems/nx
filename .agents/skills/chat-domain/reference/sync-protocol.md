# Sync protocol: acks, cursors, catch-up, gaps

All app commands travel as Nalix packets. Names below are logical; opcode numbers,
packet classes and serializer layout are owned by the protocol catalog. Requests use
client `RequestAsync` and server `ReplyAsync`; unsolicited events use server
`SendAsync`/multicast and client `On<T>()` subscriptions (dispose the handles).

## Vocabulary

- `room_seq` (`n`): one value per committed timeline change in a room; gapless.
- `room.last_seq` (head): latest `n` in the room.
- `cursor`: client's per-room `last_applied_seq`, persisted in the local cache with the
  data it covers (write both in one local transaction, or the cache can claim data it
  lacks).
- `seq`: a message's position (its creation `n`). `mod_seq`: `n` of its latest change.

## Packet set (v1)

| Packet | Dir | Purpose | Retry-safe |
| :--- | :--- | :--- | :--- |
| `SendMessage{room_id, client_msg_id, thread_root_seq?, body, mentions[], mention_all, attachment_ids[]}` | C→S req | Create message | yes (`client_msg_id`) |
| `SendAck{client_msg_id, id, seq, created_at}` | S→C reply | Durable ack; also advances cursor if `seq == cursor+1` | — |
| `EditMessage{room_id, seq, body, mentions[], expected_mod_seq?}` | C→S req | Edit | yes (same body = no-op) |
| `RecallMessage{room_id, seq}` | C→S req | Recall / moderator remove | yes |
| `React{room_id, seq, emoji, on}` | C→S req | Add/remove reaction (set semantics) | yes |
| `Pin{room_id, seq, on}` | C→S req | Pin/unpin | yes |
| `MarkRead{room_id, seq}` / `MarkThreadRead{room_id, root_seq, seq}` | C→S req | Advance read state (monotonic) | yes |
| `Typing{room_id, thread_root_seq?, on}` | C→S fire-and-forget | Ephemeral | n/a |
| `SyncRooms{}` | C→S req | Authoritative room list + heads + read state | yes |
| `SyncRoom{room_id, since, limit}` | C→S req | Delta since cursor | yes |
| `History{room_id, thread_root_seq?, before_seq, limit}` | C→S req | Keyset backfill | yes |
| `RoomEvent{room_id, n, kind, payload}` | S→C push | Timeline change (message/edit/recall/reaction/pin/thread-summary) | — |
| `RoomListEvent{room_id, change}` | S→C push (`m:` group) | Joined/left/renamed/archived/read-state from own other device | — |
| `TypingEvent` / `PresenceEvent` | S→C push | Ephemeral | — |

Mark request packet classes `[PacketIdempotent]` where the table says retry-safe (it is
documentation-only in Nalix; correctness comes from the server logic). Keep payloads
small; reaction aggregates and attachment metadata travel inside `RoomEvent` /
`SyncRoom` rows, never presigned URLs.

## Server guarantees

1. `SendAck` is sent only after commit. Ack ⇒ durable.
2. Same `client_msg_id` ⇒ same ack, forever (until purge).
3. For each room, `RoomEvent`s are emitted in `n` order (per-room single-writer queue).
4. The sending connection is excluded from its own `RoomEvent` (`MulticastExceptAsync`);
   its other devices receive it via the room group.
5. Every committed change is reachable via `SyncRoom(since)`.
6. No guarantee that every push is delivered. Clients must tolerate loss.

## Client per-room state machine

```
Live ──push n == cursor+1──▶ apply, cursor = n
Live ──push n <= cursor────▶ drop (duplicate)
Live ──push n > cursor+1───▶ Buffering (hold pushes, start 1.5 s timer — TBD value)
Buffering ──missing n arrives & contiguous──▶ apply run, back to Live
Buffering ──timer──▶ Syncing: SyncRoom(since=cursor) ; apply ; drain buffer where n > cursor
Syncing ──hasMore=true──▶ mark gap (cursor ... prev_edge) for lazy backfill; cursor = head
```

`SendAck` with `seq == cursor+1` advances the cursor like a push; with `seq > cursor+1`
it is buffered like a push (the ack can outrun earlier pushes from other senders).

## SyncRoom semantics

- Server returns rows with `mod_seq > since` ordered by `mod_seq`, up to `limit`
  (default 200, max 500 — TBD), plus `head` (= `room.last_seq` at read time) and
  `hasMore`.
- Not limited (`hasMore=false`): client upserts rows by `(room_id, seq)`, sets `cursor = head`.
- Limited (more than `limit` changes): server returns the **newest** page of top-level
  messages (`seq` desc) plus `hasMore=true`; client discards nothing it has, records a
  gap marker between its old data and the returned page, sets `cursor = head`, and
  backfills the gap via `History` only when the user scrolls into it (Matrix `/sync`
  `limited` + `prev_batch` lesson). Edits/reactions to old messages inside the gap are
  picked up when that range is re-fetched; for messages already cached outside the gap,
  re-validate with `SyncRoom` over the cached range on open (TBD: a cheap
  "changed seqs since" query returning only `(seq, mod_seq)` for large rooms).
- Rows are full current state (state-based sync): a recalled message arrives as a
  tombstone (`recalled_at`, no body, no attachments), never as a "delete" without row.
- Reaction aggregates are recomputed per returned row; client replaces, not merges.
- `hasMore` has three meanings by packet: `SyncRoomReply.HasMore` = more than `limit` changes existed, `Messages` is the newest page and the client replaces its local copy; `SyncConversationReply.HasMore` (Omnichannel) = more messages remain after this page, ask again from the last `Seq`; `GetRoomHistoryReply.HasMore` = older messages exist.

## Reconnect / app start

1. Transport: `ConnectWithResumeAsync()`, falling back to `HandshakeAsync()` when it
   returns `false`; then app-level auth if the session is new.
2. Server joins the connection to `m:` and `r:` groups **before** answering `SyncRooms`
   (so no event can fall between snapshot and subscription; any overlap is deduped by
   `n <= cursor`).
3. `SyncRooms` → for each room: `head`, `meta_ver`, `last_read_seq`, unread, mentions.
   Client drops rooms no longer listed (left/removed), adds new ones.
4. For rooms with `head > cursor`: `SyncRoom` in priority order — open room first, then
   rooms with mentions, then most-recent activity; bounded concurrency (TBD 4). Rooms
   never opened on this device need no history, only the summary (lazy, like Matrix
   sliding sync).
5. Flush the local outbox (pending sends) with their original `client_msg_id`s.

## Client outbox

- States: `pending` (has `client_msg_id`, local temp seq displayed at bottom) → `sent`
  (ack received: replace with server `seq`) → `failed` (non-retryable error: permission,
  archived, too large) with manual retry/delete.
- Retry on reconnect and on transient errors with backoff; never mint a new
  `client_msg_id` for a retry. Request timeout does not mean failure (server may have
  committed) — retry with the same id.
- Pending messages persist across app restarts (local cache).
- Edits/reactions queued offline are sent in order after the send of their target is
  acked; drop a queued edit if the target was recalled meanwhile.

## Multi-device

- Own message from device A appears on device B via `RoomEvent` (B is in `r:` group).
- Read state: `MarkRead` on A → server pushes `RoomListEvent{read_state}` to `m:` group
  so B clears badges; push providers get a silent badge update (no text).
- Drafts sync per device via the draft table (debounced), last-write-wins by `updated_at`.

## Errors (domain-level reasons, mapped to protocol error codes by the protocol owner)

`not_member`, `room_archived`, `post_forbidden` (policy/readonly/oversee), `edit_window_expired`,
`recall_window_expired`, `not_author`, `message_recalled`, `attachment_invalid`
(not ready / not owner / already bound / wrong organization), `too_large`, `rate_limited`,
`mention_all_forbidden`. Clients treat all except `rate_limited`/transport errors as
non-retryable.
