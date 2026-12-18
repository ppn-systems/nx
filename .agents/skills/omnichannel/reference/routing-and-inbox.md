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

## Assignment & auto-distribution

UX reference: Pancake-style auto distribution (per channel account). Settings live in `omni_routing_settings` / `omni_routing_agent` / `omni_routing_cycle` / `omni_agent_status` (migration `0005`), all `organization_id`-first with forced RLS. Wire: opcodes `0x4020`–`0x402A` (Get/Set settings, List/Set agent availability, Take, Reset cycle); server code in `Nx.Application/Omnichannel/Routing`, store `PostgresOmniRoutingStore`.

- **Modes** (`RoutingMode`): `Manual` (queue; supervisors assign), `SelfClaim` (agents `Take`; optional `AutoAssignFirstReplier` claims on first reply), `RoundRobin` (weighted, persisted cycle), `LoadBalanced` (lowest open load, tie → oldest `last_assigned_at`).
- **Weighted cycle:** each pool agent has `Weight` 1–100; the cycle expands to `weight` slots (optionally shuffled per refill with `Random.Shared`, never `System.Security.Cryptography` in `server/`), is consumed one slot per assignment and persisted so it survives restarts. Saving settings keeps the remaining cycle unless `ApplyNewWeightsNow` / Reset is requested.
- **Availability** (`AgentAvailability`): `Available`, `Away` (agent self-service), `Locked` (admin only). Only `Available` agents are candidates. Self-service cannot lift a `Locked` status.
- **Online policy:** `IgnoreOnline`, `OnlineOnly`, `PreferOnline` (online candidates first, fall back to all). Presence = at least one live Nalix connection (`IOmniPresence`).
- **Max unreplied cap** per agent (`MaxUnrepliedPerAgent`, 0 = unlimited): counted from open conversations with `waiting_since` set; enforced again inside the assignment transaction.
- **Returning customers** (`KeepReturningCustomerAgent`): a reopened conversation under automatic routing is cleared of assignees but remembers `previous_assignee_member_ids`; the sticky agent gets it back if still eligible, ignoring the cap.
- **Working hours:** `UseWorkingHours` + `WorkingDays` (minutes of day, overnight ranges supported) + `UtcOffsetMinutes`; outside hours `OffHoursPolicy` = `AssignAnyway` / `OnlineOnly` / `Queue`.
- **Escalation:** after `EscalateUnreadAfterMinutes` of unread waiting, up to `EscalationMaxExtraAgents` extra agents are added; the original assignee is kept (`escalation_count`, `last_escalated_at`).
- **Visibility** (`VisibilityMode`, enforced server-side in list/sync/reply/note/state/mark-read and realtime fan-out): `All`, `AssignedAndUnassigned`, `AssignedOnly`. Holders of `omnichannel.conversation.assign` always see everything. Invisible conversations answer `NotFound`.
- **Atomicity:** one transaction per assignment under `pg_advisory_xact_lock(hashtextextended('omni-route:' || org || ':' || account, 0))`, re-checking the conversation (`FOR UPDATE`) so concurrent attempts yield exactly one assignee.
- **Triggers:** inbound worker after a created inbound message, plus a 15 s sweep per organization (`OmnichannelRoutingWorker`) that drains the unassigned queue (oldest `waiting_since` first) and runs escalation.
- Logs and push payloads carry ids and counts only, never message text.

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
