# Parity checklist and lessons

## Parity vs the owner's existing Tenant Registry chat (must be ≥ at v1)

| Tenant Registry chat capability | Nx v1 mapping | Status rule |
| :--- | :--- | :--- |
| Direct chat | `dm` room, pair-unique | Required |
| Group chat | `channel_private` | Required |
| Auto-groups by class / campus / team | Managed channels (`managed_source`), membership synced from the org directory; users cannot leave | Required; sync source TBD (Tenant Registry directory feed vs. Nx admin import) |
| Mentions | `@user` + `@all` with notification matrix | Required (Nx adds `@all` policy) |
| Drafts | Server-synced drafts per room, debounced | Required (Nx adds cross-device) |
| Photo attachments | Files, images, video via presigned object storage, thumbnails | Required (superset) |
| Read-only "oversee" with audited reads | Overseer role, invisible, every read audited before return | Required; stricter (attachments, search, revisions audited) |
| 3-pane inbox UI | Client concern (room list · timeline · details) | Required in the client skill; domain supplies room list + unread + mentions |
| Data migration from Tenant Registry chat | Bulk import via binary `COPY`, assigning `room_seq` in original order | TBD: whether v1 migrates history |

## v1 feature checklist (internal chat)

- [ ] 1-1 DM (pair-unique, lazy creation, read-only when peer deactivated)
- [ ] Public channels (browse/join within org) and private channels (invite)
- [ ] Inline quote-replies (`reply_to_message_id` / `ReplyToMessageId` in main timeline, Zalo/Telegram style)
- [ ] Emoji reactions (set semantics, limits)
- [ ] Edit (window, revision kept) and recall/unsend (window, tombstone)
- [ ] Read receipts (DM seen, small-room seen-by) + typing indicators
- [ ] Mentions `@user` / `@all` with notification rules and mention badges
- [ ] Files / images / video (metadata here, bytes via presigned URLs)
- [ ] Message search with Vietnamese diacritic-insensitive matching, ACL-filtered
- [ ] Pinned messages (per-room list, system message)
- [ ] Unread counts (capped) and mention counts (exact), multi-device read sync
- [ ] Reliable delivery: idempotent send, ack, per-room cursors, gap detection, outbox
- [ ] Drafts synced across devices
- [ ] Oversee mode + privileged-read audit
- [ ] Retention policy, purge job, legal hold
- [ ] Push (FCM/APNs/desktop) without message text

"Stronger than Tenant Registry later" candidates (not v1): message forwarding, saved
messages/bookmarks, scheduled send, polls, custom emoji, keyword notifications, link
previews (server-side fetch with SSRF guard), per-member "delete for me", read-only
announcement channels with acknowledgements, message translation.

## Lessons distilled from existing systems

| Source | Observation | Nx rule |
| :--- | :--- | :--- |
| Matrix `/sync` | `since`/`next_batch` tokens; timeline can be `limited` with `prev_batch` marking a gap the client fills via `/messages`; clients must dedupe by event id | Per-room cursor + `limited` flag + lazy backfill; dedupe by `(room_id, seq)` / `n <= cursor` |
| Matrix sliding sync / lazy members | Initial sync of every room is the main startup cost | `SyncRooms` returns summaries only; history per room on demand; member lists lazy |
| Matrix edits/redactions as events | Edits are relations; redaction strips content but keeps the event skeleton | Edit/recall consume a seq; recall leaves a tombstone row |
| Zalo / Telegram quote-replies | Replies live inline in the main timeline with a parent message pointer | `reply_to_message_id` (`ReplyToMessageId`) on the message in the same room; no child thread rooms |
| Mattermost `ChannelMembers.LastViewedAt` + `MsgCount` vs `Channels.TotalMsgCount` | Timestamp-based read state; denormalized counts drift and have needed repair work | Seq-based `last_read_seq`; unread computed (capped), only mentions denormalized |
| Mattermost `UpdateAt`/`DeleteAt` on posts | "since" sync by update time is subject to clock skew and same-millisecond ties | Use `mod_seq` from the room counter, never wall-clock, for sync |
| Rocket.Chat `subscription` (`ls`, `unread`, `tmid`) | Per-user-per-room document holds read/unread/notify prefs; counters incremented per message for every subscriber are a write amplifier in big rooms | `room_member` holds prefs + read state; no per-member writes per message except direct mentions |
| Rocket.Chat / Slack `@all` in huge rooms | Mass notifications are a moderation problem | `@all` permission + confirmation + not denormalized |
| All three | Client-generated temp ids reconcile optimistic UI (Mattermost `pending_post_id`, Matrix `txn_id`) | `client_msg_id` UUIDv7 with DB uniqueness, reused on retry |

Re-verify specifics against the current upstream docs before quoting them in design
documents; these are lessons, not compatibility targets.
