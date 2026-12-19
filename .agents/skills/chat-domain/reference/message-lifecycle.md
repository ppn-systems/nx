# Message lifecycle and per-member state

Rules for everything that happens to a message after send, plus per-member state
(receipts, unread, notifications) and ephemeral signals. Every mutation below = one
`room_seq` (lock + bump `room.last_seq`, set `mod_seq`, commit, fan out).

## Rooms and membership

| Kind | Who can see/join | Membership | Notes |
| :--- | :--- | :--- | :--- |
| `dm` | the two members | fixed at creation, immutable | Created lazily on first open; no leave (only hide). Deactivated peer → read-only. |
| `channel_public` | every active organization member can browse and join | self-join/leave | Discoverable in organization directory. |
| `channel_private` | members only (invisible to others, except overseers) | invite by owner/moderator | |
| managed channel | any of the above with `managed_source` | synced from directory (class/campus/team) | Users cannot leave; sync job adds/removes; manual adds TBD. |

- Room roles: `owner` (settings, delete/archive, role grants), `moderator` (remove
  others' messages, pin, `@all` in large rooms, invite/kick), `member`.
- Organization roles: `organization_admin` (manage members/rooms, never implicitly reads private rooms),
  `overseer` (read-only audited access; see search-retention-oversee). Reading a private
  room you are not in requires overseer, not admin.
- Archived room: read-only for everyone; no sends, edits, reactions.
- Kick/leave: delete `room_member`, emit system message, remove live connections from the
  `r:` group, push `RoomListEvent{left}` to the member's `m:` group. Re-check membership
  inside send/mutation transactions or invalidate the cache synchronously on kick.

## Edit

- Author only, plain-text messages only (no attachment, not system/internal-note, not
  recalled, room not archived). No edit window in v1.
- No `message_revision` in v1: the previous body is not kept. The update sets `body`,
  `edited_at` and `mod_seq` in one transaction, consuming one `room_seq` (lock order: room
  row, then message row `FOR UPDATE`). A same-body edit is a no-op (no seq, no push).
- After commit the room timeline push carries `RoomTimelineEventKind.MessageEdited` with a
  full message snapshot including `ModSeq`; clients ignore a snapshot whose `ModSeq` is lower
  than the one they hold, and offline clients converge via `SyncRoom(sinceModSeq)`.
- Mentions are not re-evaluated by an edit in v1. Clients show "(edited)".

## Recall (unsend, "thu hồi") and moderator removal

- Author recall within `ChatDomainPolicy.AuthorRecallWindow` (24 h, a constant in v1).
  Room moderators/owners and organization admins holding `chat.message.delete_any` may remove any
  message of a non-Direct room at any time; that path writes an audit row
  (`ChatMessageRemovedByModerator`, ids and `moderator_remove` only, never message text).
  `chat.message.delete_any` is held by the Owner (wildcard) and Administrator (`chat.*`) system roles only; the Supervisor,
  Member and every other system role do not hold it; a room Moderator with the Member system role cannot remove others'
  messages unless the organization assigns a custom role holding the permission (system-role rows are never rewritten
  except by the `EnsureSystemRole` sync of `is_system` rows to `SystemRoleCatalog`; custom roles are never touched).
- Effect, in one transaction: `body = NULL`, `recalled_at/by`, clear pin, unbind the
  attachment and retire its `storage_object` (`status = Recalled` = 4, so downloads are denied;
  and `purge_requested_at` records the recall time), delete mention rows and pending notifications,
  recompute `mention_count` for the members whose mention rows were deleted (same transaction). The purge job promotes the
  object to the delete queue 1 hour after the recall and deletes the blob. No `message_revision` in v1: the body is erased, not retained.
  The row stays as a tombstone so the seq stream and quote-reply references stay intact.
- The push is `RoomTimelineEventKind.MessageRecalled` with a snapshot whose body and
  attachment are blank; clients drop local copies and render "message recalled".
- Recalling a quoted message keeps replies; the quote snippet shows "message recalled".
- Push notifications already delivered cannot be unsent; since pushes carry no text
  this leaks nothing.
- "Delete for me" (per-member hide) — TBD v1.

## Reactions

- One reaction per member per message (replace semantics). Six-emoji allowlist: 👍 ❤️ 😆 😮 😭 😡
  (`ReactionEmoji.Allowed`); anything else is `Invalid`.
- `SetReaction` (`0x2074`, requires `chat.message.post`) and `RemoveReaction` (`0x2076`) are
  idempotent per-verb C2S writes returning `MutationResult`. An effective change allocates a room
  seq, bumps `message.mod_seq` and publishes `RoomTimelineEventKind.MessageReactionsChanged` after
  commit; a no-op or denied request rolls the seq back.
- Search results and the audited oversee read carry the same aggregates (search viewer-aware, oversee
  viewer-neutral with `ReactedByMe = false`, both capped at 100 reactors per chip).
- Pushed snapshots are viewer-neutral; the client derives "mine" from `ReactionWire.ReactorIds`
  (capped at 100, so a chip with `Count > ReactorIds.Length` keeps the previous flag).
- Allowed in read-only rooms; refused (`Conflict`) for archived rooms and recalled, system or
  expired messages. Recall and retention purge delete the reactions.
- Reactions never notify and never raise unread.

## Pins

- Moderators/owners in channels; both members in DMs. Pin sets `pinned_at/by` on the row
  (bumps `mod_seq`) and emits a system message ("X pinned a message"). Cap pins per room
  (TBD 50). Pinned list = `ix_message_pinned` scan.

## Inline quote-replies

- Reply = message in the same room's main timeline with `reply_to_message_id` /
  `ReplyToMessageId` set (Zalo/Telegram style) — no child thread rooms.
- Target message must exist in the same `(organization_id, room_id)`; quoting a recalled message
  is allowed (quote preview renders "message recalled" and never leaks recalled content).
- Quote-replies are regular timeline messages: they consume `room_seq`, increment room
  unread, and require no separate thread-follow or thread-unread state.

## Mentions and notifications

- Mentions travel structured: `SendMessage.MentionIds[]` (member ids) plus a `MentionAll` flag.
  The server never parses the body for `@Name` text and does not check that a token exists in it
  (D3); the client sends only ids whose `@DisplayName` token is still in the final text. The composer
  refuses a send above 50 distinct mentions (`ChatDomainPolicy.MaxMentionsPerMessage`) and shows
  `MentionLimitExceededFormat`; the server answers `Invalid`.
- Validation on send, all scoped by `organization_id` (fail closed):
  - an unknown or other-organization id fails the whole send with `Invalid` and writes nothing;
  - a disabled member is dropped and the send succeeds;
  - an organization member who is not a member of this room is skipped by the store: no `message_mention`
    row, no outbox row, no badge, and the id is absent from the echoed `MessageWire.MentionIds`
    (D4, silent drop; a leave race must not fail a send);
  - the sender is never mentioned or notified (a self id is dropped);
  - duplicate ids apply once.
- `@all` (D2): only in channels (DM => `Invalid`). `RoomAuthorizer.CanMentionAll` needs the
  `chat.mention.all` permission; at `ChatDomainPolicy.LargeChannelMemberThreshold` (500) members
  or more, only a room Moderator/Owner, or an organization Admin/Owner who is a room member, may use it
  (else `Forbidden`). The client does not duplicate the threshold or the permission list.
- `@all` is stored once on the message (`mention_all`), never fanned into per-member
  `message_mention` rows and never bumps `room_member.mention_count`; the per-member `@all`
  badge is computed (capped at 100) in `SyncRooms` from `seq > last_read_seq`.
- Client badge (D5): `ConversationRoomItem.MentionCount` = direct `mention_count` +
  capped `@all` count, one merged badge (`99+` cap). A live message that mentions the caller
  (`MentionsMe`, `RoomSeq > LastSeq`, room not active at the bottom) increments it locally, also
  in a muted room; `RoomListChangedEvent`/`SyncRooms` remain the only source of the server value.
  A delta replay of history (`RoomSeq <= LastSeq`) never double counts.
- Edits do not re-parse mentions in v1: an edited message keeps its original structured mentions
  and the timeline highlights only tokens that still appear in the edited text.
- Effective notification per recipient (sender never notified), `NotificationPolicy.EvaluateReason`:

| Event | `notify_level=all` | `mentions` | `none` | muted room |
| :--- | :--- | :--- | :--- | :--- |
| DM message | push | push | — | badge only |
| Channel message | push | badge only | — | badge only |
| `@user` | push | push | push | badge + mention count, no push |
| `@all` | push | push | — | badge only |
| Quote-reply to your message | push | push | badge only | badge only |

- Defaults: `Default` (stored as `0`) resolves to `all` for DM and private channels and to `mentions` for public
  channels; a member changes it per room with `SetRoomNotifyLevel` (`0x2090`).
  The caller's other sessions converge on `RoomListChangeKind.MetadataUpdated` through one coalesced `SyncRooms`
  (client merges only pin, mute, hide and level); timed mutes are evaluated against the clock on the client.
- Push only when the member has no foreground-active connection (presence ≠ active) or
  per device policy; desktop shows OS notification from the live connection instead.
- Payload (D6): `{v, kind, organization, room, seq, reason}` only, ids and a numeric reason with fixed
  localized title/body per reason. Never message text, sender or member names, room names, file
  names. Client fetches and renders locally.
- Known follow-ups, not built: client-visible `NotifyLevel` (D9), mention re-parse on edit,
  per-room `@all` policy, `mention_count` correction on recall or retention purge, a
  "mentioned me" filter/inbox.

## Read receipts and unread

- `MarkRoomRead{room_id, seq}` (per-verb packet returning `MutationResult`): client sends
  when the newest visible message has been on screen ≥ ~1 s, debounced (≤ 1 per room per
  2 s). Server clamps to head, applies `GREATEST`, recomputes `mention_count`, pushes
  own-device sync to `m:` group.
- Receipt visibility: DM → peer's `last_read_seq` ("seen"); channels ≤ threshold →
  "seen by" computed on demand from `room_member.last_read_seq >= seq`; channels above
  threshold → no seen-by. Receipt pushes to others are coalesced per room (≤ 1 per 2 s).
- Oversee sessions never move any read state.
- Unread badge: capped count (99+) of top-level, non-system, non-recalled messages from
  others with `seq > last_read_seq`. "Mark unread" from a message = set
  `last_read_seq = seq - 1` (the only allowed regression; explicit packet, TBD v1).

## Typing and presence (ephemeral, in memory on the organization's node)

- Typing: client sends `Typing{on}` at most every 3 s while composing, `off` on send/clear/
  blur. Server keeps `(room, member) → expires_at` (TTL 6 s), relays to the `r:`
  group except sender, rate-limited per member. Disabled above the large-channel threshold
  (TBD: show "several people are typing" from count only).
- Presence: derived from live connections per member (`active` / `away` (client idle
  signal) / `offline`); manual DND/invisible TBD. Push changes only to members sharing a
  room or viewing the directory entry (subscribe-on-view), coalesced. Persist
  `member.last_seen_at` on last disconnect and at most every 5 min — never per event.
- Both behind `IPresenceStore` / `ITypingRelay` seams so a backplane can replace the
  in-memory store later.

## Drafts

- Stored per `(member, room)` (with optional `reply_to_message_id`); client saves after ~2 s
  idle, on room switch and on app background; empty body deletes. Not sent over typing
  path. Max size = message limit.

## Attachments (metadata side only)

- Upload: client obtains an upload ticket (Nalix request) → uploads bytes directly to
  object storage via presigned PUT → confirms → server verifies object (size, mime sniff,
  hash if provided), generates thumbnails/poster frames asynchronously, sets `ready`.
- Send binds ready attachments owned by the sender in the same organization to the message
  (exactly once). Unbound `pending` attachments older than 24 h (TBD) are purged.
- Download: request per attachment → server checks membership (or audited oversee) for
  `attachment.room_id` → returns presigned GET with short TTL (TBD 5 min) and
  `Content-Disposition`. Never cache URLs in messages or DB.
- Images/video: store width/height/duration for layout without download; thumbnails are
  separate private objects with the same ACL.
- Limits (TBD): max size per file per plan (SaaS) / config (self-host); executable types
  blocked or quarantined.
