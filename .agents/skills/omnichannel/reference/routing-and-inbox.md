# Conversations, routing & inbox tools

## Inbox model

- **Inbox** = one channel account (one Zalo personal account or one Facebook Page) + its member agents + routing settings. (Teams spanning inboxes: TBD v2.)
- Agents see conversations only from inboxes they belong to. Roles (org-scoped): `agent`, `supervisor` (all inboxes in org, reassign, view reports), `org_admin` (connect channel accounts, routing settings). Every handler declares its permission (`[PacketPermission]`) and the handler additionally checks inbox membership server-side.
- Client 3-pane layout: inbox/filter list → conversation list (Mine / Unassigned / All, state filters, tag filters) → thread + contact profile pane.

## Conversation states

| State | Meaning | Counts toward agent load | Transitions |
| :--- | :--- | :--- | :--- |
| `open` | Needs agent attention | Only while `waiting_since` is set (customer message not yet answered); the state itself no longer matters | → pending, snoozed, resolved |
| `pending` | Waiting on customer / parked | Only while `waiting_since` is set (customer message not yet answered); the state itself no longer matters | → open (customer replies or agent), resolved |
| `snoozed` | Hidden until `snooze_until` | Only while `waiting_since` is set (customer message not yet answered); the state itself no longer matters | → open (timer or customer reply) |
| `resolved` | Done | Only while `waiting_since` is set (customer message not yet answered); the state itself no longer matters | → open (customer replies, or agent reopens) |

- Customer inbound on `resolved`/`pending`/`snoozed` → `open`. On reopen of a resolved conversation: keep previous assignee if they are still available and under capacity, else return to queue (per-inbox setting, default: keep if available).
- Every transition writes an activity row (system message in the thread: "Assigned to X by Y", "Resolved by Z") — visible to agents only, never sent outward (same rule as notes).
- Optimistic concurrency: commands carry the conversation `version`; stale → reject with current state (two agents clicking "take" at once).

## Assignment & auto-distribution

UX reference: Pancake-style auto distribution (per channel account). Settings live in `omni_routing_settings` / `omni_routing_agent` / `omni_routing_cycle` / `omni_agent_status` (baseline schema), all `organization_id`-first with forced RLS. Wire: opcodes `0x4020`–`0x402A` (Get/Set settings, List/Set agent availability, Take, Reset cycle); server code in `Nx.Application/Omnichannel/Routing`, store `PostgresOmniRoutingStore`.

- **Modes** (`RoutingMode`): `Manual` (queue; supervisors assign), `SelfClaim` (agents `Take`; optional `AutoAssignFirstReplier` claims on first reply), `RoundRobin` (weighted, persisted cycle), `LoadBalanced` (lowest unreplied load: conversations assigned to the agent whose latest customer message is unanswered, tie → oldest `last_assigned_at`).
- **Weighted cycle:** each pool agent has `Weight` 1–100; the cycle expands to `weight` slots (optionally shuffled per refill with `Random.Shared`, never `System.Security.Cryptography` in `server/`), is consumed one slot per assignment and persisted so it survives restarts. Saving settings keeps the remaining cycle unless `ApplyNewWeightsNow` / Reset is requested.
- **Availability** (`AgentAvailability`): `Available`, `Away` (agent self-service), `Locked` (admin only). Only `Available` agents are candidates. Self-service cannot lift a `Locked` status.
- **Online policy:** `IgnoreOnline`, `OnlineOnly`, `PreferOnline` (online candidates first, fall back to all). Presence = at least one live Nalix connection (`IOmniPresence`).
- **Max unreplied cap** per agent (`MaxUnrepliedPerAgent`, 0 = unlimited): counted from conversations with `waiting_since` set, regardless of `state`; enforced again inside the assignment transaction.
- **Returning customers** (`KeepReturningCustomerAgent`): a reopened conversation under automatic routing is cleared of assignees but remembers `previous_assignee_member_ids`; the sticky agent gets it back if still eligible, ignoring the cap.
- **Working hours:** `UseWorkingHours` + `WorkingDays` (minutes of day, overnight ranges supported) + `UtcOffsetMinutes`; outside hours `OffHoursPolicy` = `AssignAnyway` / `OnlineOnly` / `Queue`.
- **Escalation:** after `EscalateUnreadAfterMinutes` of unread waiting, up to `EscalationMaxExtraAgents` extra agents are added; the original assignee is kept (`escalation_count`, `last_escalated_at`).
- **Visibility** (`VisibilityMode`, enforced server-side in list/sync/reply/note/state/mark-read and realtime fan-out): `All`, `AssignedAndUnassigned`, `AssignedOnly`. Holders of `omnichannel.conversation.assign` always see everything. Invisible conversations answer `NotFound`.
- **Atomicity:** one transaction per assignment under `pg_advisory_xact_lock(hashtextextended('omni-route:' || org || ':' || account, 0))`, re-checking the conversation (`FOR UPDATE`) so concurrent attempts yield exactly one assignee.
- **Triggers:** inbound worker after a created inbound message, plus a 15 s sweep per organization (`OmnichannelRoutingWorker`) that drains the unassigned queue (oldest `waiting_since` first) and runs escalation.
- Logs and push payloads carry ids and counts only, never message text.

### Channel account manager

Each channel account has at most one optional manager (`omni_channel_account.manager_member_id`, composite foreign key to `member` so it cannot cross organizations). It is set, replaced or cleared with `SetChannelAccountManager` (`0x400A`, `omnichannel.channel_account.manage`, replies `MutationResult`; `Guid.Empty` clears). The manager must be an active member of the same organization. The appointment grants no permission node: it only lets that member call `SetConversationAssignees` (`0x4018`) for conversations of that one account (the handler requires `conversation.read`; the service decides, `Forbidden` otherwise, including for unknown conversations). It does not change visibility modes, state/tag/take permissions, re-login, reconnect, the state reason, or the `omni-acct-mgr` realtime group. Disabling the member clears the appointment in the same transaction (a trigger; re-enabling does not restore it). Applied changes are audited (`AuditAction` 17 `ChannelAccountManagerSet`, 18 `ChannelAccountManagerCleared`, `AuditTargetKind.ChannelAccount`), and `ChannelAccountWire.ManagerMemberId` reaches every reader through the existing `ChannelAccountStatusChangedEvent`.

## Tags

- Org-scoped tag catalog in `omni_tag` (`name` 1–40 chars after trim, `color_argb`, `sort_order`, `archived`); unique on the folded name `lower(unaccent(name))` among **non-archived** tags, so `Khách VIP` and `khach vip` conflict. At most 200 active tags per org.
- Conversation tags live in the join table `omni_conversation_tag(org, conversation, tag)`, never as an array on `omni_conversation` (rename/archive and the tag filter must stay consistent). Conversation-level only in v1 (no contact tags).
- Archiving keeps a tag attached to conversations (clients render it greyed) and frees its name; an archived tag cannot be newly applied, and restoring can conflict on the name.
- Permissions: manage the catalog (upsert, archive, reorder) with `omnichannel.conversation.assign`; list with `omnichannel.conversation.read`; set or bulk tag with `omnichannel.conversation.handle` **and** visibility of every conversation (prompt 15 visibility modes). Bulk is ≤ 100 conversations × ≤ 10 added and ≤ 10 removed tags, one transaction, fail-closed: one invisible/unknown conversation or tag changes nothing.
- Realtime after commit: `TagsChangedEvent` (full catalog incl. archived) to every inbox reader, and `ConversationChangedEvent` (with `TagIds`) per changed conversation through the per-connection visibility filter.
- Tags never go to providers (not synced with Zalo labels — `GetLabelsAsync`/`UpdateLabelsAsync` stay unused). Logs carry ids and counts, never tag names.

## Internal notes

- Message kind `note` in the conversation timeline, visually distinct; authored by agents, may @mention other agents (mentions notify through internal-chat notification rules).
- Hard rule: the outbound pipeline accepts only `OutboundMessage`; notes are a different type and table discriminator with a DB check constraint `direction = 'internal'`. Add a test that a note can never produce a provider call.
- Notes are editable/deletable by author (audited), visible to all agents with inbox access.

## Quick replies (canned responses)

- Scope: org-wide (`omnichannel.quick_reply.manage`, ≤ 500) and personal (`omnichannel.conversation.handle`, ≤ 200 per member). The server forces `OwnerMemberId` to the caller and ignores the wire value; personal replies are listed only to their owner and a foreign id reads as not found. Scope cannot change after creation.
- Fields: `shortcut` (trim, drop one leading `/`, lower-case; 1–32 of `[a-z0-9_-]`; unique per scope — per owner for personal, so `/chao` and `chao` are the same), `title` (1–80), `body` (≤ 4000) with the variables `{{contact.name}}`, `{{contact.first_name}}`, `{{agent.name}}`, `{{account.name}}` — any other `{{…}}` token is invalid (`QuickReplyTemplateRenderer.TryValidate` is the single source of truth), optional colored `topic` (org-wide, ordered; deleting a topic keeps the replies and nulls `topic_id`).
- Attachments (≤ 5): committed `storage_object`s of the same org with an `image/*` content type; a body may be empty when an image is present. Outbound image sending arrives with the media prompt.
- `SendImmediately` is a client-side hint only (submit the rendered template without editing). The server never auto-sends a quick reply; sending stays a normal `SendReply`. On Messenger outside 24 h the result is still subject to the window/`HUMAN_AGENT` rules (agent must press send).
- Composer: `/` trigger with prefix + `unaccent` fuzzy search on the folded title (Vietnamese users type without diacritics); variables are rendered client-side by `QuickReplyTemplateRenderer.Render`.
- Realtime: `QuickRepliesChangedEvent(scope)` — org scope to every inbox reader, personal scope only to the owner's connections. Not synced with Zalo quick messages (`GetQuickMessagesAsync` etc. unused). Logs never carry bodies.

## Filters & search

`QueryConversations` (`0x4050`, `omnichannel.conversation.read`; typed reply, so the service — not `[RequirePermission]` — enforces the permission and answers `Forbidden`) returns one keyset-paged page of `ConversationWire` (with `HasPhone` and `LastOutboundAtUnixMs` filled). The criteria in `ConversationQueryWire` combine with AND; each is neutral when empty:

- **Channel accounts** (≤ 20) and **states**; **assignee** `Me` / `Unassigned` / `Member`; **tags** ANY (default) or ALL (`TagMatchAll`, ≤ 20).
- **Unread only**: `last_seq > coalesce(read.last_read_seq, 0)` for the caller.
- **Reply**: `Unreplied` = `waiting_since IS NOT NULL` (customer message not answered by an agent or from the phone); `ReadNotReplied` = unreplied **and** the caller's read position is at the head. `ReadNotReplied` is a strict subset of `Unreplied` and depends on who asks.
- **Phone**: has / has no phone (`phone_digits <> ''`), where the phone is agent-entered or auto-detected.
- **Time range** on `last_message_at` (`From <= To`, inclusive).
- **Text** (≤ 100 chars): customer name (unaccented trigram + substring), phone digits (only when the text holds ≥ 4 digits), or message text of any direction including internal notes (agent-only, so agents may search them). The text is folded by the database (`nx_unaccent(lower(...))`), LIKE metacharacters are escaped, and it is only ever a parameter. Unlike Pancake, search combines with every filter.
- The inbox **visibility mode** predicate applies to every query for callers without `omnichannel.conversation.assign`.

**Sort and paging** (never `OFFSET`): `LastMessageDesc` keysets on `(last_message_at, id) <` the cursor; `WaitingLongest` keysets on `(waiting_since, id) >` and implies `waiting_since IS NOT NULL` (longest-waiting customer first). The wire cursor key is Unix milliseconds, so the SQL sort key is truncated to the millisecond and ties break on the conversation id; the reply carries the next cursor and `HasMore`. Limit 1–100 (default 50). A row inserted between pages sorts before the cursor (newest-first) or after the last row (waiting-longest) and never duplicates or skips a row.

`BulkMarkConversationsRead` (`0x4056`) accepts ≤ 100 ids; unknown or invisible ids are skipped (not an error) and `Updated` counts the conversations whose read position actually moved. Logs carry ids and counts only — never search text, names or phones.

## Typing, read state, unread

- Agent typing → `SendTypingAsync` throttled (≥ 3 s between calls); best-effort.
- Customer messages marked seen on the provider only when an agent opens the conversation (`MarkSeenAsync`), never on mere receipt.
- Per-agent unread counts per conversation stored server-side; mobile push contains only conversation id + inbox id + count, never text or contact name.

## Packet surface (intended, names illustrative; opcodes TBD)

`Omni.Inbox`: ListConversations (paged, filters), GetConversation, Subscribe/Unsubscribe inbox stream. `Omni.Conversation`: Send, Recall, Assign, Take, SetState, Snooze, AddTag/RemoveTag, AddNote/EditNote. `Omni.Contact`: Get, Update, Search, Merge, Unmerge. `Omni.Channel` (org_admin): BeginConnect, PollConnect, Disconnect, Acknowledge ToS warning, Status. `Omni.QuickReply`: CRUD. Mark retry-safe commands with `[PacketIdempotent]` only when they carry a client idempotency key (Send with `client_message_id`, Assign).
