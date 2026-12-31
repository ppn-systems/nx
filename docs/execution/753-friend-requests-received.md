# 753 — Friend requests a Zalo account receives: stored, shown to clients, answered by an agent

> **Type:** feat
> **Scope:** `contracts/omnichannel`, `satellites/connector-zalo`, `server/omnichannel`, `wasm`
> **Depends on:** 775 runs beside this one and turns the defaults of the other Zalo switches; keep your lines apart in `.env.example`, `docker-compose.yml`, `secrets-and-variables.md` and `zalo-personal.md`. 750 and 751 (merged), `Zalo.Net` 1.1.4 (on nuget.org). The app part is 754
> **Declared paths:**
> - `AGENTS.md` (D16 only), `.agents/skills/omnichannel/`, `docs/pdp-compliance.md`, `docs/deploy/secrets-and-variables.md`
> - `Directory.Packages.props` (`Zalo.Net` only)
> - `contracts/Nx.Contracts.Omnichannel/`, `contracts/Nx.Contracts.Identity/` (audit actions), `contracts/Nx.Contracts.Common/` (`WireProtocol.Version` if the rules ask for it)
> - `satellites/Nx.Connector.Zalo/`, `satellites/Nx.Satellites.Runtime/` (only what the friend events need)
> - `server/Nx.Domain/`, `server/Nx.Application/`, `server/Nx.Application.Abstractions/`, `server/Nx.Infrastructure/`, `server/Nx.Handlers/`, `server/Nx.Host/`: omnichannel, audit, data subject and composition files
> - `socket/Nx.Socket/Omnichannel/`, `socket/Nx.Socket/Abstractions/`
> - `deploy/.env.example`, `deploy/docker-compose.yml`, `.github/workflows/deploy.yml`, `scripts/gh-bootstrap-environments.sh` (the one variable)
> - `wasm/` (audit texts, the overview's routine list)
> - `tests/`

## Context

The owner showed another product on 2026-12-31 and asked that a friend request sent to the shop's Zalo account appears in the inbox the same way: the person in the list with the mark "Người lạ", in the conversation the line "Bạn nhận được lời mời kết bạn: …" and a card with "Từ chối" and "Đồng ý". They lifted the old ban on answering ("đừng có cấm"). An agent answers, one request at a time. Nothing answers by itself.

Nothing about Zalo's real frames was confirmed on an account. The code must stay right when a field is missing. The owner tries it afterwards on a spare account; do not contact Zalo.

## Instructions to change

- D16: replace "manual friend requests and find-by-phone" by "manual friend requests and find-by-phone, showing the friend requests an account receives and accepting or declining them, always by an agent and one at a time", and add "automatic answers to friend requests" to Forbidden. Correct the count of features if it is written.
- `omnichannel/SKILL.md`, Zalo scope: a bullet with the rules below. `zalo-personal.md`: take "Accepting or rejecting incoming friend requests" off the calls never used (recommendations and request status stay there), add limits, permission, switch and what is not verified.

## Findings (to be checked again on the master you start from)

- 1.1.4: `IZaloClient.FriendEventReceived` gives `ZaloFriendEvent(Kind, UserId, FromUid?, ToUid?, IsSelf?, Greeting, ControlId?, TimestampMs?)`, kinds Requested, Withdrawn, Rejected, Added, Removed. Accept, reject, send and undo throw `ZaloApiException`: **with** a `Code` Zalo refused, **without** one the outcome is unknown. Accept and reject are sent at most once.
- `InboundPlacementPolicy.Decide` puts every row older than the first stored one before it, silently: no unread, no routing, no deal. A card stamped with the time of receipt would silence the person's real first message.
- `PostgresInboundMessageStore.TryApplyAsync` calls `EnsureContactAsync` before it looks for the conversation, and names a contact without a name by its provider id, which clients then see.
- Seen, reaction, history and quote code skip a row whose `provider_message_id` is NULL. A made-up id would be sent to Zalo.
- A first direct message opens a deal, sets the waiting time, counts for care figures and is routed. The sweep retries only conversations with `waiting_since`.
- `ZaloFriendCommandHandler`: one call per account at a time, never repeated. `ZaloFriendErrorMap` treats a network failure as transient and writes Failed. `ExpireStale` names its command kinds. The block pause reads the ledger rows with status Blocked, of all kinds.
- `ZaloAccountRuntime` drops an event it cannot store, because the listener replays messages. Nobody knows that it replays friend events.
- Erasure and export do not touch `omni_channel_friend_request`.
- An older Host dead-letters an inbound event without a message id, for good. The Host must be deployed before the connector.

## Tasks

### 1. Data (one migration, the next free number)

`omni_friend_invite`, modelled on `0066_omni_poll.sql` (foreign key to the message with cascade, row-level security, grants, change cursor, one notification `nx_omni_friend_invite` with organization, conversation and seq):

- key `organization_id, conversation_id, seq`; `state` 1 waiting, 2 accepting, 3 declining, 4 accepted, 5 declined, 6 no longer open; `note` 0 none, 1 outcome not known, 2 refused by the provider; `answer_request_id` null; control id and time if the event had them; `requested_at`, `closed_at`, `version`.
- At most one row with `state <= 3` per conversation (partial unique index). No name, greeting or provider id.

`omni_conversation.is_stranger boolean not null default false`: false means "friend or not known". Nx never says "stranger" without a reason.

`omni_channel_friend_request` gets the kinds 4 accept and 5 decline, with `conversation_id` and `seq` for them; `provider_user_id` stays NULL on these.

### 2. Receiving

- The connector subscribes the event, puts it in the same ordered queue as messages and retries the insert until it is stored or the runtime stops, always under one event key: `friend:` plus the control's id if there is one, else a Guid made once at receipt. Never the person's id, since the key outlives an erasure.
- The payload gets one last optional field with kind and direction. The text is the greeting, cleaned like a poll question and cut to 500 characters. The message id stays empty and is accepted only with this field. Zalo's own time is used when there is one.
- **Requested by the other person:** a message row with the greeting (a new `MessagePlaceholders` word when it is empty), `provider_message_id` NULL, and the invite, in one transaction. `is_stranger` becomes true.
- **Withdrawn** counts only when the acting side is the person; **Rejected** only when it is our own account; **Added** in both directions; **Removed** only sets the mark. An unknown direction changes nothing. Our own outgoing requests are ignored. These kinds take their own path **before** `EnsureContactAsync`: lock the conversation by its thread; if there is none, mark the event processed and write nothing.
- Withdrawn closes the open card (6), Rejected closes it (5) and keeps the mark, Added closes it (4) and clears the mark. Without an open card Added only clears the mark. Whenever `is_stranger` changes, open apps get the conversation's summary.
- **A request while one is open:** the same control id or time, or neither and the open one is younger than 24 h: nothing is stored. Otherwise the old card is closed (6, its `answer_request_id` cleared) and then the new one stored, in one transaction.
- **A request after a closed one:** with a control id or time, a new card if it is another request. Without: after a declined or withdrawn one only when that closed more than 24 h ago; after an accepted one only when the conversation is marked as stranger again.
- **Effects of a card:** one unread; routed once at arrival. No waiting time, no `last_inbound_at`, no care count, no deal, no reopening beyond what an unread needs, no customer push beyond the usual "assigned to you". The figures of new, open and unassigned conversations do not count a conversation in which nobody has written yet.
- **The person's first real message** is an ordinary one: the card never counts as the first stored row for the placement. It is unread, waits, is routed and opens exactly one deal, also when its time is a few seconds before the card's and when the backfill brings it.
- **Name:** without a name the contact is stored without one and shown by a neutral word, never by the provider id. The usual picture refresh runs. For an open card it is tried again on a bounded schedule, and a refusal for such a profile does not count towards the account's pause.
- The notice "đã đồng ý kết bạn" may come as `chat.ecard` from sender "0", which reads as our own message. It must not be stored as a reply of the shop, end a waiting time or count as an answer.

### 3. Answering

`AnswerChannelFriendInvite` (conversation, message, accept) and its reply. In this order: permission `omnichannel.conversation.handle`; conversation visible; the caller is its assignee or holds the assign right, or nobody is assigned; the message is a card of it; capability; switch; account Active; expiry; pause; limits; reserve.

- **Reserve**, one transaction, locks in the order conversation, ledger, invite: the invite goes from 1 to 2 or 3 or the caller gets Conflict with the present state; ledger row, audit row and connector command are written with it.
- **Limits:** one at a time and at least 3 s apart per account; 300 answers in 24 h as a safety net; per card 10 min after note 1 or 2 and at most 3 attempts in 24 h. A block pauses as today. Three refusals in a row that the error map does not know pause the account like a block.
- **The call:** started only if the command still lives longer than the call's own time limit, and only if the invite still names this command. One call, never repeated.
- **Outcome**, one transaction with three separate rules: the ledger row is always written (also after it had expired, if the answer is a success, and Blocked always); the invite changes only while it is open; expiry gives back only invites in state 2 or 3 that name the expired request. A late success finds its card by conversation and seq, closes it and clears `answer_request_id`, so a second command in the queue refuses itself. On a deadlock only the database write is tried again.
- Success: 4 or 5, accept clears the mark. A provider code: back to 1 with note 2. Network failure, HTTP 5xx, unreadable answer, timeout or stop: back to 1 with note 1. Refused before the call: back to 1 with note 0 and the reason to the caller.
- A card with note 1 or 2 can be closed by an agent without a call ("no longer open"), by the same right and rules, audited.
- While a person has an open card, `Send friend request` to them on that account is refused by the Host, since Zalo would take it as an acceptance. This includes find-by-phone.

### 4. Around it

- Wire: the invite on `ChannelMessageWire`, `is_stranger` on `ConversationWire`, "answering is on" in the account list, one event for a changed invite to everybody who sees the conversation (never a new message event). Numbers foreseen: opcodes 0x4076 and 0x4077, event 0x4823, command kinds 24 and 25, audit actions 100, 101 and one more; take the next free ones if master uses them. No provider id goes to a client. A card cannot be quoted, forwarded or reacted to.
- A new capability for received friend requests, true for Zalo personal only.
- `NX_CHANNEL_FRIEND_ANSWER_ENABLED`: unset or empty is on, `0` or `false` turns it off, anything else but `1` or `true` stops the Host (owner decision 2026-12-31: built Zalo features are on without a variable). Forwarded where `NX_CHANNEL_POLL_ACTIONS_ENABLED` is. Showing has no switch.
- `QrLoginWarningVersion`: decide by reading its text whether the wider scope needs a new version, and say why in the PR.
- Audit rows hold ids only. Texts for both languages in the portal. No name, greeting or provider id in logs, push or audit.
- Personal data: the export of a contact gets the state and times of its cards; an erasure closes open cards, clears `answer_request_id` and the mark. `docs/pdp-compliance.md` gets a section. For the rows of **sent** requests, whose `provider_user_id` is neither exported nor erased today: include it if it is a few lines in the same statements, otherwise open an ordinary issue.
- The socket client reads and sends all of it; the app does not use it yet, and an app without 754 shows the greeting as an ordinary message.
- `ZaloFriendRequestStructureTests`: accept and reject leave the ban and may be named only in the session seam and the friend command handler. Add a rule that no inbound, runtime or timer code starts them. The other calls stay banned.

## Definition of done

- A test per line of task 2, among them: message 5 s older than the card, and by backfill; events for an unknown and for an erased person leave no contact; duplicate, stale and replayed requests; each direction; mark cleared reaches clients without an open card.
- Tests for task 3: two agents at once give one command and one audit row; every refusal of the order; each limit; unknown outcome is never sent again; late success after expiry with a second command waiting; echo before the outcome; block recorded although the card is closed; close without a call; Send refused with an open card.
- Two-organization tests for apply, answer, outcome, expiry and relay. Export and erasure.
- Pinned lists brought up to date (migrations, policy count, schema catalog, wire files, audit texts, deployment parity).
- The PR says: deploy the Host before the connector; answering is on by default; and lists what is assumed of Zalo.
- All unit and architecture tests pass; integration tests run in CI if this session has no Docker. A draft pull request with green `CI gate`.
