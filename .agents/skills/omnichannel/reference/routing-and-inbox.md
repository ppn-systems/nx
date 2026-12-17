# Conversations, routing & inbox tools

## Inbox model

- **Inbox** = one channel account (one Zalo personal account or one Facebook Page) + its member agents + routing settings. (Teams spanning inboxes: TBD v2.)
- Agents see conversations only from inboxes they belong to. Roles (org-scoped): `agent`, `supervisor` (all inboxes in org, reassign, view reports), `org_admin` (connect channel accounts, routing settings). Every handler declares its permission (`[PacketPermission]`) and the handler additionally checks inbox membership server-side.
- Client 3-pane layout: inbox/filter list → conversation list (Mine / Unassigned / All, state filters, tag filters) → thread + contact profile pane.

## Conversation states

| State | Meaning | Counts toward agent load | Transitions |
| :--- | :--- | :--- | :--- |
| `open` | Needs agent attention | Yes (if assigned) | → pending, snoozed, resolved |
| `pending` | Waiting on customer / parked | No | → open (customer replies or agent), resolved |
| `snoozed` | Hidden until `snooze_until` | No | → open (timer or customer reply) |
| `resolved` | Done | No | → open (customer replies, or agent reopens) |

- Customer inbound on `resolved`/`pending`/`snoozed` → `open`. On reopen of a resolved conversation: keep previous assignee if they are still available and under capacity, else return to queue (per-inbox setting, default: keep if available).
- Every transition writes an activity row (system message in the thread: "Assigned to X by Y", "Resolved by Z") — visible to agents only, never sent outward (same rule as notes).
- Optimistic concurrency: commands carry the conversation `version`; stale → reject with current state (two agents clicking "take" at once).

## Assignment

- Manual: agent "take" (self-assign from Unassigned) or supervisor assign/reassign. Assignment commands are idempotent (`assign(conv, agent)` when already assigned to that agent → no-op success).
- Auto-distribution runs on: new unassigned conversation, reopen to queue, agent becoming available (drain queue), assignee going offline beyond grace (TBD: auto-reassign after N minutes offline, default off).
- Queue order: oldest `waiting_since` first (longest waiting).

### Eligibility (all must hold)

1. Member of the inbox and has `agent` role active.
2. Availability = `online` (explicit agent toggle "accepting conversations") **and** at least one live Nalix session (presence). `away`/`busy`/`offline` are skipped.
3. Current load < capacity. Load = count of assigned conversations in `open`. Capacity: agent override > inbox default > org default; `0`/null = unlimited.

### Algorithms (per inbox setting)

| Mode | Pick | Notes |
| :--- | :--- | :--- |
| `manual` | none; goes to Unassigned | Agents take. |
| `round_robin` | eligible agent with the oldest `last_assigned_at` in this inbox | Rotation persisted in DB (survives restart); equivalent to Rocket.Chat "Load Rotation". |
| `load_balanced` | eligible agent with the lowest current load; tie → oldest `last_assigned_at` | Equivalent to Rocket.Chat "Load Balancing" / Chatwoot balanced assignment. |

- Implementation: single SQL statement per assignment under a per-inbox advisory lock (`pg_advisory_xact_lock(inbox_key)`), selecting candidate and updating conversation + `last_assigned_at` atomically. Single node per org means no cross-node race; the lock covers concurrent workers on that node.
- No eligible agent → stay in queue; notify supervisors if waiting > threshold (TBD default).
- Seam: `IRoutingStrategy { ValueTask<AgentId?> PickAsync(InboxId, ConversationId, CancellationToken) }` so a future "external/skills-based" strategy plugs in.

## Tags

- Org-scoped tag catalog (`name`, `color`, `archived`); unique on `(org_id, lower(unaccent(name)))`.
- Apply to conversations (and optionally contacts — TBD v1). Tag changes write activity rows.
- Filtering by tag in the conversation list; tags never sent to providers (do not sync with Zalo labels — Zalo.Net has `GetLabelsAsync`/`UpdateLabelsAsync`, intentionally unused).

## Internal notes

- Message kind `note` in the conversation timeline, visually distinct; authored by agents, may @mention other agents (mentions notify through internal-chat notification rules).
- Hard rule: the outbound pipeline accepts only `OutboundMessage`; notes are a different type and table discriminator with a DB check constraint `direction = 'internal'`. Add a test that a note can never produce a provider call.
- Notes are editable/deletable by author (audited), visible to all agents with inbox access.

## Quick replies (canned responses)

- Scope: org-wide (admin-managed) and personal (agent-owned). Fields: `shortcut` (e.g. `/chao`), `title`, `body` with variables (`{{contact.name}}`, `{{agent.name}}`) — TBD variable set; optional attachment references (S3 objects).
- Composer: `/` trigger with prefix + `unaccent` fuzzy search (Vietnamese users type without diacritics).
- Insert into composer for editing; never auto-send. On Messenger outside 24 h the result is still subject to the window/`HUMAN_AGENT` rules (agent must press send).
- Not synced with Zalo quick messages (`GetQuickMessagesAsync` etc. unused).

## Typing, read state, unread

- Agent typing → `SendTypingAsync` throttled (≥ 3 s between calls); best-effort.
- Customer messages marked seen on the provider only when an agent opens the conversation (`MarkSeenAsync`), never on mere receipt.
- Per-agent unread counts per conversation stored server-side; mobile push contains only conversation id + inbox id + count, never text or contact name.

## Packet surface (intended, names illustrative; opcodes TBD)

`Omni.Inbox`: ListConversations (paged, filters), GetConversation, Subscribe/Unsubscribe inbox stream. `Omni.Conversation`: Send, Recall, Assign, Take, SetState, Snooze, AddTag/RemoveTag, AddNote/EditNote. `Omni.Contact`: Get, Update, Search, Merge, Unmerge. `Omni.Channel` (org_admin): BeginConnect, PollConnect, Disconnect, Acknowledge ToS warning, Status. `Omni.QuickReply`: CRUD. Mark retry-safe commands with `[PacketIdempotent]` only when they carry a client idempotency key (Send with `client_message_id`, Assign).
