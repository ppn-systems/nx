# 17 — Omnichannel inbox query: filters, search, phone detection, contact profile, bulk read

> **Type:** feat
> **Scope:** `server/omnichannel` inbox query + contacts (shared: SQL migrations, host composition, realtime publisher)
> **Depends on:** 16, 24
> **Renamed by prompt 24:** omnichannel contract types no longer carry the `Omni` prefix (e.g. `OmniConversationWire` → `ConversationWire`, `OmniMessageWire` → `ChannelMessageWire`); `SendOmniQuotedReply`/`SendOmniQuotedReplyReply` are gone (use `SendReply.QuotedMessageId`), replies to `SendReply`/`AddInternalNote` are `PostMessageReply`, `OmniQuickReplyTemplate` is `server/Nx.Application/Omnichannel/QuickReplyTemplateRenderer.cs`, and Domain uses the contract enums directly. Read `.agents/skills/omnichannel/reference/contract-names.md` and translate every contract name in this prompt through it.
> **Declared paths:**
> - `server/Nx.Infrastructure/Migrations/Scripts/0007_omnichannel_inbox_query.sql`
> - `server/Nx.Abstractions/Persistence/IOmniInboxQueryStore.cs`
> - `server/Nx.Abstractions/Persistence/IOmnichannelStore.cs`
> - `server/Nx.Abstractions/Omnichannel/**`
> - `server/Nx.Domain/Omnichannel/Inbox/**`
> - `server/Nx.Infrastructure/Persistence/OmniInboxQuerySql.cs`
> - `server/Nx.Infrastructure/Persistence/PostgresOmniInboxQueryStore.cs`
> - `server/Nx.Infrastructure/Persistence/OmnichannelSql.cs`
> - `server/Nx.Infrastructure/Persistence/PostgresOmnichannelStore*.cs`
> - `server/Nx.Application/Omnichannel/Inbox/**`
> - `server/Nx.Application/Omnichannel/OmnichannelService*.cs`
> - `server/Nx.Handlers/Omnichannel/OmnichannelInboxHandlers.cs`
> - `server/Nx.Handlers/Internal/OmnichannelWireMapper.cs`
> - `server/Nx.Handlers/Realtime/RealtimePublisher.cs`
> - `server/Nx.Abstractions/Realtime/IRealtimePublisher.cs`
> - `server/Nx.Host/Startup.cs`
> - `server/Nx.Host/Program.cs`
> - `tests/server/Nx.Application.Tests/OmniInbox*Tests.cs`
> - `tests/server/Nx.Application.Tests/VietnamesePhoneDetectorTests.cs`
> - `tests/server/Nx.Application.Tests/BaselineSchemaMigrationTests.cs`
> - `tests/server/Nx.Application.Tests/SqlTenantIsolationGuardTests.cs`
> - `tests/server/Nx.Server.TestDoubles/**`
> - `.agents/skills/omnichannel/reference/routing-and-inbox.md`
> - `.agents/skills/omnichannel/reference/contacts-and-merge.md`
> - `docs/execution/17-omnichannel-inbox-query-and-contact-profile.md`
> - Coordinator amendment (issue #52):
> - `server/Nx.Domain/Omnichannel/OmniConversationSummary.cs`
> - `server/Nx.Domain/Omnichannel/ApplyInboundResult.cs`
> - `server/Nx.Domain/Omnichannel/Inbox/VietnamesePhoneDetector.cs` (the detector lives in Domain, not Application)
> - `server/Nx.Infrastructure/Persistence/OmnichannelDataReaderMapper.cs`
> - `server/Nx.Handlers/Omnichannel/OmnichannelHandlers.cs`
> - `server/Nx.Host/Omnichannel/OmnichannelInboundWorker.cs`
> - `tests/server/Nx.Application.Tests/**`, `tests/server/Nx.Host.Tests/Omnichannel*Tests.cs` (tests for the two items below)
>
> **Coordinator decision (issue #52):** (1) Option A — add `HasPhone` and `LastOutboundAt` to `OmniConversationSummary` (`ct.phone_digits <> ''`, `c.last_outbound_at` in `SummarySelect`), so `SyncConversations`, `SyncConversation` and every `ConversationChangedEvent` carry `HasPhone`, `WaitingSinceUnixMs` and `LastOutboundAtUnixMs`; remove any duplicate mapping the parallel `OmniInboxRow` then makes redundant. (2) Add `bool ContactChanged` to `ApplyInboundResult`; `OmnichannelInboundWorker` publishes `ContactChangedEvent` after commit, after the message publish, only when it is true. The event and any log line never carry the phone into push, logs or NOTIFY beyond what the prompt already allows. Add a test for each: sync wire carries the three fields; inbound message with a phone publishes exactly one `ContactChangedEvent`, and none when the phone is unchanged or agent-set.

## Context

Pancake's "Bộ lọc hội thoại" (docs.pancake.biz/pancake/st-f2/st-p1) lets agents filter by:

- unread, channel, state, tag, assignee, received-time range;
- **unreplied**, sortable by longest waiting;
- **read but not replied**;
- **has phone / has no phone**, where the phone is detected automatically in chat.

Search covers customer name or message text. Pancake cannot combine search with filters; Nx will. The CRM side keeps a customer profile with an agent-edited name and phone.

This prompt implements `QueryOmniConversations`, `GetOmniContact`, `UpdateOmniContact` and `BulkMarkOmniConversationsRead` (prompt 14, `0x4050–0x4056`), the `OmniContactChangedEvent` (`0x4807`), and fills `OmniConversationWire.HasPhone` / `WaitingSinceUnixMs` / `LastOutboundAtUnixMs`. It also adds Vietnamese phone detection on inbound text.

## Findings

- Verified: `omni_contact(display_name, display_name_folded GENERATED nx_unaccent(lower(display_name)), phone NULL, avatar_object_id, merged_into_id)`; `omni_message.body`; `omni_conversation(last_message_at, last_inbound_at, assignee_member_ids)` — `server/Nx.Infrastructure/Migrations/Scripts/0002_omnichannel.sql`.
- Verified: prompt 15 adds `waiting_since` and `last_outbound_at`; prompt 16 adds `omni_conversation_tag`; prompt 12 adds `omni_conversation_read(member_id, last_read_seq)` — their prompt files.
- Verified: `nx_unaccent`, `pg_trgm`, and the folded-column-plus-GIN-trigram pattern — `0001_initial_schema.sql:3-30,54,76`.
- Verified: contact rules — display name precedence is agent-edited name > latest provider name, never overwritten by provider data; phone search on normalized digits; a stale contact id follows `merged_into_id` — `.agents/skills/omnichannel/reference/contacts-and-merge.md`.
- Decision (prompt 14): the contact phone is shown to readers in `OmniContactWire`, and never put in push, logs or NOTIFY.
- Suspected: searching message bodies across an org can be slow without an index. Use a GIN trigram index on a folded body column covering all directions (notes are agent-only, so agents may search them). Seed ~5k rows in the integration test; an `EXPLAIN` check is optional.

## Tasks

1. **Migration `0007_omnichannel_inbox_query.sql`:**
   - `omni_contact` columns:
     - `ADD display_name_override text NULL`;
     - `ADD phone_source smallint NOT NULL DEFAULT 0` (`0 none, 1 detected, 2 agent`);
     - `ADD phone_digits text GENERATED ALWAYS AS (regexp_replace(coalesce(phone,''), '\D', '', 'g')) STORED`;
     - `ADD provider_display_name text NOT NULL DEFAULT ''`.
     - Migrate: `provider_display_name = display_name`. Keep `display_name` as the effective name, maintained by the store as `COALESCE(override, provider)`.
   - `omni_message ADD body_folded text GENERATED ALWAYS AS (lower(nx_unaccent(body))) STORED` + a GIN trigram index `(body_folded gin_trgm_ops)`.
   - A GIN trigram index on `omni_contact.display_name_folded`, a btree index on `(organization_id, phone_digits)`, and a btree index on `(organization_id, last_message_at DESC, id)` for keyset paging if prompt 6 lacks it.
   - Idempotent (`IF NOT EXISTS`); forced RLS unchanged.
2. **Phone detection** `server/Nx.Application/Omnichannel/Inbox/VietnamesePhoneDetector.cs`. Pure and AOT-safe: use `[GeneratedRegex]` or a hand-written scanner.
   - Finds VN mobile numbers: `0` or `+84` / `84` followed by 9 digits starting with 3, 5, 7, 8 or 9, allowing spaces, dots and dashes between groups.
   - Normalizes to `0xxxxxxxxx`.
   - Ignores numbers that are parts of longer digit runs, such as order codes.
   - Hooked into the inbound processing path (`OmnichannelInboundWorker` / `ApplyInboundMessageAsync` caller): **only when inbound `Created` and the message is from the customer (not `is_self`)**, and only if `phone_source <> 2`, set `phone = detected, phone_source = 1`. Publish `OmniContactChangedEvent` after commit.
   - Never log the number.
3. **Query store** `IOmniInboxQueryStore` / `PostgresOmniInboxQueryStore`: one parameterized SQL built from fixed fragments (no string-concatenated values; fragments chosen by flags, all values as parameters).
   - Filters:
     - channel accounts `= ANY`, states `= ANY`;
     - assignee: Me / Unassigned / Member;
     - tags: ANY via `EXISTS`, or ALL via `count = cardinality`;
     - unread only: `last_seq > coalesce(read.last_read_seq, 0)` for the caller;
     - `Unreplied`: `waiting_since IS NOT NULL`;
     - `ReadNotReplied`: `waiting_since IS NOT NULL AND read.last_read_seq >= last_seq`;
     - phone: `phone_digits <> ''`, or its negation;
     - time range on `last_message_at`;
     - text: `display_name_folded % @q OR display_name_folded LIKE '%' || @q || '%' OR phone_digits LIKE '%' || @digits || '%' OR EXISTS (message body_folded LIKE …)`, where `@q` is `lower(nx_unaccent(text))` and `@digits` is used only when the text has ≥ 4 digits.
     - Plus the prompt 15 visibility predicate.
   - Sort and paging:
     - `LastMessageDesc` uses keyset `(last_message_at, id) < (cursor)`;
     - `WaitingLongest` uses `(waiting_since, id) > (cursor)` and implies `waiting_since IS NOT NULL`.
     - Limit 1–100.
   - Every query includes `organization_id`.
4. **Application** `server/Nx.Application/Omnichannel/Inbox/OmniInboxService.cs`:
   - `QueryOmniConversations` requires `conversation.read`. Validation: ≤ 20 accounts, ≤ 20 tags, text ≤ 100 chars, `From <= To`.
   - `GetOmniContact` requires `conversation.read` plus visibility of at least one of the contact's conversations (or `assign`); it follows `merged_into_id`.
   - `UpdateOmniContact` requires `conversation.handle` plus the same visibility rule.
     - Name override is 0–100 chars; empty clears the override.
     - Phone, when non-empty, is normalized and must parse as a VN or E.164 number; empty clears it and sets `phone_source = 0`. A set phone gets `phone_source = 2`, which the detector never overwrites.
     - Publish `OmniContactChangedEvent` and `OmniConversationChangedEvent` for the contact's conversations (with per-connection visibility).
   - `BulkMarkOmniConversationsRead` accepts ≤ 100 ids; invisible ids are skipped (not an error) and `Updated` counts the changed ones. This is Pancake's bulk "Đánh dấu đã đọc".
   - Fill `HasPhone`, `WaitingSinceUnixMs` and `LastOutboundAtUnixMs` in all conversation wires (sync, query, events) via `OmnichannelWireMapper`.
   - Provider name updates from the connector/inbound path write `provider_display_name` only, and recompute `display_name` from the override.
5. **Handlers** `OmnichannelInboxHandlers.cs` for the 4 request opcodes; register in `Startup.cs`, compose in `Program.cs`.
6. **Tests:**
   - `VietnamesePhoneDetectorTests`: `"0912 345 678"`, `"+84 912.345.678"`, `"84912345678"` → `0912345678`; a 13-digit order code is ignored; a landline-like `028…` is ignored (mobile only in v1); several numbers → the first one.
   - `OmniInboxServiceTests` (fakes): permission and visibility matrix; the agent phone is not overwritten by detection; empty strings clear overrides; bulk read skips invisible ids.
   - `OmniInboxQueryStoreIntegrationTests` (Testcontainers):
     - each filter alone, and a combined filter + text search;
     - `"nguyen"` finds `"Nguyễn"`;
     - a phone-digit search;
     - message-body search;
     - `WaitingLongest` order;
     - keyset paging with no duplicates or gaps across pages;
     - `ReadNotReplied` versus `Unreplied`;
     - org B sees nothing of org A;
     - migration `0007` applies twice.
   - Update `BaselineSchemaMigrationTests` and `SqlTenantIsolationGuardTests`.
7. **Skills:**
   - `routing-and-inbox.md`: a "Filters & search" section with the implemented filters.
   - `contacts-and-merge.md`: the override/provider name columns and the phone source rule.

## Constraints

- `AGENTS.md`: hand-written SQL with parameters only; per-org isolation, fail-closed; Native AOT (`[GeneratedRegex]` is AOT-safe); no `System.Security.Cryptography` in `server/`.
- Privacy (PDP Law 91/2025): phones and search text are never logged; never in push, NOTIFY or exception messages.
- `omnichannel`: derived effects only when inbound `Created`; provider data never overwrites agent-edited fields.
- Plausible wrong fixes:
  - building SQL by concatenating the search text (injection);
  - `OFFSET` paging (unstable under live inserts; use keyset);
  - running the phone detector on `is_self` / outbound messages, which would store the shop's own hotline as the customer phone.
- Stay strictly inside `Declared paths`; any required edit outside them is a blocker issue.

## Definition of done

- [ ] All 4 request opcodes `0x4050–0x4056` have handlers with `[RequirePermission]` and allow/deny tests.
- [ ] Every filter in `OmniConversationQueryWire` is covered by an integration test, plus one combined filter + search test.
- [ ] Unaccented search (`"nguyen"` → `"Nguyễn"`) and keyset paging are tested.
- [ ] Phone detection runs only for customer inbound on `Created`, never overwrites an agent phone.
- [ ] `dotnet publish server/Nx.Host/Nx.Host.csproj -c Release -r linux-x64` succeeds with 0 warnings; `Nx.Architecture.Tests` passes.
- [ ] All `Verification` commands exit `0` with `0 Warning(s), 0 Error(s)`.

## Verification

```pwsh
# Run sequentially — never run dotnet build/test in parallel, and target .csproj directly:
dotnet build server/Nx.Host/Nx.Host.csproj -c Release
dotnet test tests/server/Nx.Application.Tests/Nx.Application.Tests.csproj -c Release --verbosity minimal
dotnet test tests/server/Nx.Host.Tests/Nx.Host.Tests.csproj -c Release --verbosity minimal
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
dotnet publish server/Nx.Host/Nx.Host.csproj -c Release -r linux-x64
```

## Out of scope

- Contact merge/unmerge and suggested merges (later prompt).
- Birthday detection, ad/post source filters, Facebook comment filters.
- Staff statistics, client UI.
