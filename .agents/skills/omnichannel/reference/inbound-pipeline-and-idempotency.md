# Inbound pipeline & idempotency

## Inbox / staging table (`satellites/Nx.Sidecar` for Facebook, `satellites/Nx.Connector.Zalo` for Zalo)

```sql
-- intended shape; final DDL owned by the data-access skill
create table omni_inbound_event (
  id                 bigint generated always as identity primary key,
  organization_id             uuid        not null,
  channel_account_id uuid        not null,
  provider_event_key text        not null,          -- mid, or synthetic key for receipts
  received_at        timestamptz not null default now(),
  payload            bytea       not null,          -- raw JSON of one messaging item, encrypted at rest
  status             smallint    not null default 0, -- 0 pending, 1 done, 2 failed, 3 dead
  attempts           int         not null default 0,
  next_attempt_at    timestamptz not null default now(),
  last_error         text,                           -- safe text only
  unique (channel_account_id, provider_event_key)
);
create index on omni_inbound_event (status, next_attempt_at) where status in (0, 2);
```

- `satellites/Nx.Sidecar` (Facebook) and `satellites/Nx.Connector.Zalo` (Zalo): `insert … on conflict do nothing` per item, then `NOTIFY omni_inbound, '<organization_id>'` in the same transaction, commit (`Nx.Sidecar` returns 200 to Meta after commit).
- `Nx.Host` worker (per node, only for organizations hosted on that node): `LISTEN omni_inbound` + periodic sweep every N seconds (missed notifications, restarts). Claim with `select … where status in (0,2) and next_attempt_at <= now() order by id for update skip locked limit 100`.
- Failure: increment `attempts`, exponential `next_attempt_at`, after max attempts → `dead` + admin-visible alert. Never drop silently.
- Retention: processed `omni_inbound_event` payloads are redacted to `{}` 24 h after `processed_at` by the Host sweep (`InboundPayloadRedactor`, at most every 10 minutes per organization, batches of 500). `provider_event_key` and `processed_at` stay so webhook retries and backfills keep deduping; dead-lettered rows keep their payload for diagnosis; row deletion is not implemented.
- Inbound media: a row whose payload has `$.attachments[*].sourceUrl` is "awaiting media", on any platform. The Host claim withholds it for 10 minutes (`IInboundMediaStore.MediaHold`) while the platform's connector (today `satellites/Nx.Connector.Messenger`) re-hosts the attachment (`ClaimMediaEventsAsync` → `CompleteMediaAsync`, compare-and-set, resets `attempts`, `pg_notify('nx_omni_inbound', '<organization>:<eventId>')`; `ReleaseMediaAsync` for transient retries) and rewrites the payload (object id, no `sourceUrl`). After the hold the Host applies the event with a placeholder body and never copies the URL; the Host never fetches provider media. Every terminal re-host outcome rewrites the payload, so no URL survives redaction or a dead-letter.
- Routing in SaaS: the sidecar must write into the database of the shard hosting the Page's organization (Page id → organization → shard lookup, cached). TBD topology (see SKILL.md).

## Zalo realtime path (`satellites/Nx.Connector.Zalo`)

- `satellites/Nx.Connector.Zalo` runs as an isolated satellite process. `MessageReceived` handler must be non-blocking: copy the event into a bounded per-account `Channel<ZaloMessageEvent>`; a single consumer per account normalizes and persists events to `omni_inbound_event` (`provider_event_key = MsgId`) + `NOTIFY omni_inbound, '<organization_id>'` in one transaction, which `Nx.Host` consumes (`LISTEN/NOTIFY` + periodic sweep). The WebSocket cannot be back-pressured, so size the queue generously; on overflow, drop, record a gap marker, and trigger `BackfillAsync` (dedupe makes it safe).
- Persisting raw events to `omni_inbound_event` first gives crash durability between WS receipt and `Nx.Host` pipeline processing — Zalo has no provider-side retry for the WS push other than history sync.

## Outbound outbox (`Nx.Host` → satellites)

- `Nx.Host` persists outbound send and reaction jobs and connect/seen commands into the PostgreSQL outbox table + `NOTIFY omni_outbound, '<organization_id>'` in one transaction.
- `satellites/Nx.Connector.Zalo` and `satellites/Nx.Connector.Messenger` listen on `omni_outbound` + periodic sweep, claim rows (`FOR UPDATE SKIP LOCKED`), execute against the provider, and write status/provider ids back.

## The idempotent pipeline (single transaction per event)

```text
1. insert omni_message (organization_id, channel_account_id, provider_message_id, …) on conflict do nothing returning id
   └─ no row returned → duplicate → optionally merge late fields (e.g., media ready) → stop
2. upsert channel identity (channel_account_id, provider_user_id) → contact_id (create contact if new)
3. find conversation by (channel_account_id, provider_thread_id); if none → create (open);
   if resolved → reopen (open, clear assignee per inbox policy); if snoozed → wake
4. update conversation: last_message_at, last_customer_message_at (inbound only), unread counters
5. enqueue routing job if conversation is unassigned and inbox mode != manual
6. enqueue media fetch jobs
7. commit → then publish realtime push to agents (Nalix hub in `server/Nx.Handlers` / `server/Nx.Host`) and mobile push (no text)
```

- Side effects after commit only (push, routing execution). If the process dies after commit but before push, clients reconcile on next sync — pushes are hints, not the source of truth.
- Unique keys:
  - `omni_message (channel_account_id, provider_message_id)` — inbound and echoes.
  - `omni_message (organization_id, client_message_id)` — Nx outbound sends.
  - `omni_channel_identity (channel_account_id, provider_user_id)`.
  - `omni_conversation (channel_account_id, provider_thread_id)`.
- Receipts (`DeliveryUpdate`/`ReadUpdate`): `update omni_message set status = greatest(status, :new) where conversation_id = :c and direction = 'out' and provider_sent_at <= :watermark` — monotonic, naturally idempotent.
- Echo vs our own send: when an outbound send is in flight, its echo may arrive before `SendAsync` returns. Insert outbound row with `client_message_id` first; when the echo arrives, match by provider id or client id (Zalo `CliMsgId`, Messenger `metadata` we set) and update instead of inserting a second row.

## Ordering

- Display order = provider timestamp, tie-break by provider id, then insertion id. Do not rely on arrival order (Meta batches/out-of-order; Zalo history sync interleaves).
- Conversation `last_message_at` uses `greatest(...)` so a late old event does not move it backwards.

## Backfill

- Trigger after: `Nx.Host` or satellite start, Zalo re-login, listener gap/overflow, Facebook webhook re-subscribe.
- Zalo: `GetLastMessagesAsync` / `GetCloudMessagesAsync` → map `ZaloHistoryMessage` → same pipeline. Messenger: Conversations API (`/{page-id}/conversations`, then messages) — verify fields/permissions in Meta docs; rate-limit heavily.
- Backfilled messages must not trigger mobile push or auto-assignment storms: mark `source = backfill`; route only if the conversation would otherwise be orphaned.

## Observability

- Metrics per channel account: events received, duplicates dropped, staging lag (now − received_at of oldest pending), dead events, send failures by `ChannelError.Code`, account state.
- Logs: ids and codes only; never message text, tokens, cookies, phone numbers.
