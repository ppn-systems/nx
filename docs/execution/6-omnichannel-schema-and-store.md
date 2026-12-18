# 6 — Add the omnichannel PostgreSQL schema, store, and LISTEN/NOTIFY listener (Zalo foundation)

> **Type:** feat
> **Scope:** `server/omnichannel` persistence (shared: SQL migrations)
> **Depends on:** none
> **Declared paths:**
> - `server/Nx.Infrastructure/Migrations/Scripts/0002_omnichannel.sql`
> - `server/Nx.Domain/Omnichannel/**`
> - `server/Nx.Abstractions/Persistence/IOmnichannelStore.cs`
> - `server/Nx.Abstractions/Persistence/IPostgresNotificationListener.cs`
> - `server/Nx.Infrastructure/Persistence/OmnichannelSql.cs`
> - `server/Nx.Infrastructure/Persistence/OmnichannelDataReaderMapper.cs`
> - `server/Nx.Infrastructure/Persistence/PostgresOmnichannelStore*.cs`
> - `server/Nx.Infrastructure/Persistence/PostgresNotificationListener.cs`
> - `tests/server/Nx.Application.Tests/PostgresOmnichannelStoreIntegrationTests.cs`
> - `tests/server/Nx.Application.Tests/PostgresNotificationListenerIntegrationTests.cs`
> - `tests/server/Nx.Application.Tests/SqlTenantIsolationGuardTests.cs`
> - `tests/server/Nx.Application.Tests/BaselineSchemaMigrationTests.cs`
> - `docs/execution/6-omnichannel-schema-and-store.md`

## Context

Omnichannel (Zalo personal + Facebook Messenger → agent inbox) has UI and skills but no backend: no tables, no store, and the satellites are skeletons. Per `AGENTS.md`, `satellites/Nx.Connector.Zalo` and `Nx.Connector.Messenger` talk to `Nx.Host` **only** through PostgreSQL inbox/outbox tables + `LISTEN/NOTIFY` (+ periodic sweep). This prompt lays the shared foundation every later Zalo prompt builds on: the schema (with forced RLS), a store, and a reusable resilient `LISTEN` helper. It adds no handlers, no contracts, no satellite code.

## Findings

- Verified: one migration script exists, embedded via `<EmbeddedResource Include="Migrations\Scripts\*.sql" />` — `server/Nx.Infrastructure/Nx.Infrastructure.csproj:22`, run by `server/Nx.Infrastructure/Migrations/SqlMigrationRunner.cs`; baseline checked by `tests/server/Nx.Application.Tests/BaselineSchemaMigrationTests.cs`.
- Verified: tenant tables use forced RLS keyed on `current_setting('nx.organization_id')` with role `nx_app` (`NOBYPASSRLS`) — `server/Nx.Infrastructure/Migrations/Scripts/0001_initial_schema.sql:21-30,465-476`; global pre-auth tables (e.g. `organization`, `device_session_token_lookup`) are "allowlisted outside tenant RLS" — `0001_initial_schema.sql:33-146`.
- Verified: org-scoped access goes through `OrganizationDbSession.OpenAsync(dataSource, organizationId, ct)` (sets the RLS GUC in a transaction) — `server/Nx.Infrastructure/Persistence/OrganizationDbSession.cs`, used at `PostgresChatStore.cs:773-776`.
- Verified: every SQL constant must contain `organization_id` or be allowlisted with a reason — `tests/server/Nx.Application.Tests/SqlTenantIsolationGuardTests.cs:15-46`.
- Verified: integration tests start PostgreSQL with Testcontainers and connect as a `NOBYPASSRLS` runtime user — `tests/server/Nx.Application.Tests/PostgresChatStoreIntegrationTests.cs:48`.
- Verified: `omnichannel` skill rules: dedupe on `(channel_account_id, provider_message_id)` with `ON CONFLICT DO NOTHING`; derived effects only when the insert created the row; internal notes can never become outbound; session material encrypted at rest; conversation = (channel account, provider thread), resolved ones reopen — `.agents/skills/omnichannel/SKILL.md` Non-negotiables/Decisions.
- Verified (prior art, sibling project): a resilient listener needs one dedicated connection, `LISTEN`, `WaitAsync`, keepalive, reconnect backoff 1/2/5/15/60 s, and a catch-up scan on every (re)connect because PostgreSQL drops NOTIFY for disconnected listeners.
- Verified: Zalo.Net replays recent messages every 30 s and after every reconnect, so inbound dedupe is mandatory (Zalo.Net `ZaloWsListener.HistorySyncInterval`).
- Suspected: `BaselineSchemaMigrationTests` may assert a single script or a fixed table list. Check it; extend it to include `0002_omnichannel.sql` rather than weakening it.

## Tasks

1. **Migration** `server/Nx.Infrastructure/Migrations/Scripts/0002_omnichannel.sql` (idempotent `IF NOT EXISTS`, `GRANT … TO nx_app`, forced RLS policy per tenant table exactly like `0001`):
   - Global, **no RLS**, no PII: `omni_channel_account_registry(channel_account_id uuid PRIMARY KEY, organization_id uuid NOT NULL REFERENCES organization(id), channel_kind smallint NOT NULL, created_at timestamptz NOT NULL DEFAULT now())` — lets satellites discover accounts before entering an org context.
   - `omni_channel_account(organization_id, id, channel_kind smallint /*1 zalo_personal, 2 facebook_page*/, display_name text, external_account_uid text NULL, state smallint /*1 connecting,2 active,3 degraded,4 needs_relogin,5 disabled*/, state_reason text NOT NULL DEFAULT '', session_material_encrypted bytea NULL, proxy_url text NULL, created_by_member_id uuid NOT NULL, created_at, updated_at, last_connected_at timestamptz NULL, PRIMARY KEY(organization_id, id))`, unique `(organization_id, channel_kind, external_account_uid) WHERE external_account_uid IS NOT NULL`.
   - `omni_contact(organization_id, id, display_name, display_name_folded text /* nx_unaccent(lower()) */, phone text NULL, avatar_object_id uuid NULL, merged_into_id uuid NULL, created_at, updated_at, PK(organization_id,id))`.
   - `omni_channel_identity(organization_id, id, contact_id, channel_account_id, provider_user_id text, display_name text, avatar_url text NULL, created_at, PK(organization_id,id))`, unique `(organization_id, channel_account_id, provider_user_id)`.
   - `omni_conversation(organization_id, id, channel_account_id, contact_id, provider_thread_id text, state smallint /*1 open,2 pending,3 resolved*/, last_seq bigint NOT NULL DEFAULT 0, last_message_at timestamptz NULL, last_inbound_at timestamptz NULL, assignee_member_ids uuid[] NOT NULL DEFAULT '{}', created_at, updated_at, PK(organization_id,id))`, unique `(organization_id, channel_account_id, provider_thread_id)`, index `(organization_id, last_message_at DESC)`.
   - `omni_message(organization_id, conversation_id, seq bigint, id uuid, direction smallint /*1 inbound,2 outbound,3 internal_note*/, provider_message_id text NULL, client_message_id uuid NULL, sender_member_id uuid NULL, body text NOT NULL DEFAULT '', attachment_object_id uuid NULL, attachment_file_name text NOT NULL DEFAULT '', attachment_content_type text NOT NULL DEFAULT '', attachment_size_bytes bigint NOT NULL DEFAULT 0, delivery_state smallint NOT NULL /*0 none,1 pending,2 sent,3 failed*/, created_at, PK(organization_id, conversation_id, seq))`, unique `(organization_id, id)`, unique `(organization_id, conversation_id, provider_message_id) WHERE provider_message_id IS NOT NULL`, unique `(organization_id, conversation_id, client_message_id) WHERE client_message_id IS NOT NULL`, `CHECK (direction <> 3 OR provider_message_id IS NULL)`.
   - `omni_inbound_event(organization_id, id, channel_account_id, provider_event_key text, payload jsonb NOT NULL, received_at, claimed_at NULL, processed_at NULL, attempts smallint NOT NULL DEFAULT 0, last_error text NOT NULL DEFAULT '', PK(organization_id,id))`, unique `(organization_id, channel_account_id, provider_event_key)`, partial index on pending rows.
   - `omni_outbound_job(organization_id, id, channel_account_id, conversation_id, message_id uuid, state smallint /*1 pending,2 sending,3 sent,4 failed*/, attempts smallint, due_at, last_error, provider_message_id text NULL, created_at, updated_at, PK(organization_id,id))`, FK `(organization_id, message_id) → omni_message(organization_id, id)`, plus a trigger `BEFORE INSERT` that raises if the referenced message has `direction = 3` (notes never leave Nx).
   - `omni_connector_command(organization_id, id, channel_kind smallint, channel_account_id uuid NULL, kind smallint /*1 start_qr_login,2 cancel_qr_login,3 disconnect_account,4 reconnect_account*/, state smallint /*1 pending,2 running,3 succeeded,4 failed,5 expired,6 cancelled*/, requested_by_member_id uuid NOT NULL, result jsonb NOT NULL DEFAULT '{}', created_at, updated_at, expires_at timestamptz NOT NULL, PK(organization_id,id))`.
   - `AFTER INSERT` (and for commands also `AFTER UPDATE OF state, result`) triggers calling `pg_notify` on channels `nx_omni_inbound`, `nx_omni_outbound`, `nx_omni_command`, `nx_omni_command_result` with payload `'<organization_id>:<id>'` (for outbound also `:<channel_account_id>`) — ids only, never text.
2. **Domain records** under `server/Nx.Domain/Omnichannel/`: enums `ChannelKind`, `ChannelAccountState`, `ConversationState`, `OmniMessageDirection`, `OmniDeliveryState`, `OutboundJobState`, `ConnectorCommandKind`, `ConnectorCommandState` (numeric values exactly as in Task 1), and records `ChannelAccountRecord`, `OmniContactRecord`, `OmniConversationRecord`, `OmniMessageRecord`, `InboundEventRecord`, `OutboundJobRecord`, `ConnectorCommandRecord`, `InboundMessageInput` (channel account id, provider thread id, provider user id, display name, avatar url, provider message id, body, sent-at, is-self, attachment fields), `ApplyInboundResult(bool Created, Guid ConversationId, long Seq, Guid MessageId)`. Use the existing strongly typed ids (`OrganizationId`, etc. in `Nx.Domain.Identifiers`) where the chat store does.
3. **Port** `server/Nx.Abstractions/Persistence/IOmnichannelStore.cs` — all methods take `OrganizationId` first except the registry read:
   - Registry: `ListRegisteredChannelAccountsAsync(ChannelKind kind, ct)` → `(OrganizationId, Guid ChannelAccountId)` list (global, allowlisted SQL).
   - Accounts: `UpsertChannelAccountAsync`, `GetChannelAccountAsync`, `ListChannelAccountsAsync`, `SetChannelAccountStateAsync(org, id, state, reason)`, `SaveSessionMaterialAsync(org, id, byte[] encrypted, externalUid, displayName)`, `GetSessionMaterialAsync`. Creating an account also inserts the registry row in the same transaction.
   - Inbound: `TryEnqueueInboundEventAsync(org, channelAccountId, providerEventKey, string payloadJson, ct)` → `bool inserted` (`ON CONFLICT DO NOTHING`); `ClaimInboundEventsAsync(org, int limit, ct)` (`FOR UPDATE SKIP LOCKED`, sets `claimed_at`, increments `attempts`); `MarkInboundEventProcessedAsync`; `MarkInboundEventFailedAsync(org, id, error)`.
   - Pipeline: `ApplyInboundMessageAsync(org, InboundMessageInput, ct)` in **one transaction**: upsert identity+contact, find or reopen (resolved → open) the conversation, insert the message with the next `seq` (dedupe on provider message id), update `last_seq/last_message_at/last_inbound_at`; returns `Created = false` and no side effects on replay. `IsSelf = true` rows are stored as `direction = 2` with `delivery_state = 2`.
   - Outbound: `AppendOutboundMessageAsync(org, conversationId, clientMessageId, senderMemberId, body, attachment…, ct)` → message + `omni_outbound_job` in one transaction (dedupe on `client_message_id`); `AppendInternalNoteAsync(...)` → message with `direction = 3`, **no job**; `ClaimOutboundJobsAsync(org, channelAccountId, limit, ct)`; `CompleteOutboundJobAsync(org, jobId, providerMessageId)` (sets job `sent`, message `delivery_state = 2`, `provider_message_id`); `FailOutboundJobAsync(org, jobId, error, DateTimeOffset? retryAt)`.
   - Read: `ListConversationsAsync(org, int limit, ct)`, `GetConversationAsync`, `GetConversationMessagesAsync(org, conversationId, long afterSeq, int limit, ct)`.
   - Commands: `CreateConnectorCommandAsync`, `ClaimConnectorCommandsAsync(org, ChannelKind, limit)`, `UpdateConnectorCommandAsync(org, id, state, string resultJson)`, `GetConnectorCommandAsync`.
   - Org sweep helper: `ListOrganizationIdsAsync(ct)` (global, allowlisted) for fallback sweeps.
4. **Implementation** `PostgresOmnichannelStore` (split into partial files `PostgresOmnichannelStore.cs`, `.Accounts.cs`, `.Inbound.cs`, `.Outbound.cs`, `.Commands.cs`), SQL constants in `OmnichannelSql.cs`, row mapping in `OmnichannelDataReaderMapper.cs`; hand-written Npgsql SQL only, org-scoped work inside `OrganizationDbSession`.
5. **Listener** `server/Nx.Abstractions/Persistence/IPostgresNotificationListener.cs` + `server/Nx.Infrastructure/Persistence/PostgresNotificationListener.cs`: `Task RunAsync(IReadOnlyList<string> channels, Func<string, string, CancellationToken, Task> onNotification /*channel, payload*/, Func<CancellationToken, Task> onConnected /*catch-up*/, CancellationToken ct)`; one dedicated `NpgsqlConnection` with `KeepAlive`, `LISTEN` each channel (channel names validated against `^[a-z_][a-z0-9_]{0,62}$`), loop on `WaitAsync(ct)`, call `onConnected` after every successful (re)connect, reconnect with backoff 1/2/5/15/60 s (use an injected `TimeProvider` for delays), never log payloads beyond ids.
6. **Tests** (Testcontainers PostgreSQL, `NOBYPASSRLS` runtime user, `[Trait("Category","Integration")]`):
   - `PostgresOmnichannelStoreIntegrationTests`: `Migration0002_AppliesTwice_Idempotent`; `InboundEvent_SameProviderKey_InsertedOnce`; `ApplyInboundMessage_Replay_CreatesOneMessage_AndReturnsCreatedFalse`; `ApplyInboundMessage_ResolvedConversation_Reopens`; `ApplyInboundMessage_IsSelf_StoredAsOutboundSent`; `InternalNote_HasNoOutboundJob_AndDirectInsertOfJobForNoteFails`; `ClaimInboundEvents_TwoConcurrentClaimers_GetDisjointRows`; `OrgB_CannotReadOrgA_Conversations_Messages_Accounts_Commands` (cross-org isolation); `Registry_ListsAccountsAcrossOrgs_WithoutPii`; `Notify_IsSentOnInboundInsert_WithIdsOnlyPayload`.
   - `PostgresNotificationListenerIntegrationTests`: `ReceivesNotification`; `CallsOnConnected_AfterReconnect` (terminate the backend with `pg_terminate_backend` and assert the catch-up callback runs again).
   - Update `SqlTenantIsolationGuardTests.s_globalSqlAllowlist` with the registry and org-list queries (with reasons) and `BaselineSchemaMigrationTests` for script 0002.

## Constraints

- `identity-and-deployment` / `do-not-do`: `organization_id` leads every tenant key and every query; forced RLS on every tenant table; the only global tables are `omni_channel_account_registry` (no PII) — add a cross-org isolation test.
- `omnichannel`: exactly-once storage on at-least-once inbound; derived effects only when created; notes never outbound (DB trigger + API shape); session material column holds ciphertext only (encryption is done by the connector in a later prompt — the store never sees plaintext keys).
- `csharp-aot`: header, explicit types, `this.` rules, `_camelCase` fields, no EF/Dapper reflection, no `System.Security.Cryptography` in `server/`, zero warnings.
- Privacy: NOTIFY payloads and logs carry ids only — never names, phone numbers, message text.
- Plausible wrong fix: giving the satellites a `BYPASSRLS` role to read all orgs — that breaks fail-closed isolation; use the global registry + per-org sessions. Another: dedupe in C# with a "exists?" SELECT before INSERT — races under replay bursts; use the unique index + `ON CONFLICT`.
- Do not add contracts/opcodes (prompt 7), handlers, workers, or satellite code (later prompts).
- Stay strictly inside `Declared paths`; any required edit outside them is a blocker issue, not an ad-hoc change.

## Definition of done

- [ ] `0002_omnichannel.sql` applies on a fresh DB after `0001` and re-applies with no error; all 9 tenant tables have `relforcerowsecurity = true`; `omni_channel_account_registry` has no RLS and no name/phone/text columns.
- [ ] Inserting the same `(channel_account_id, provider_event_key)` twice yields 1 row and `TryEnqueueInboundEventAsync` returns `true` then `false`.
- [ ] Calling `ApplyInboundMessageAsync` twice with the same provider message id yields exactly 1 `omni_message` row and the second call returns `Created == false`.
- [ ] Inserting an `omni_outbound_job` for a `direction = 3` message raises an error.
- [ ] A session bound to org B reads 0 rows of org A from every omnichannel tenant table.
- [ ] A NOTIFY on `nx_omni_inbound` arrives with payload `<org-guid>:<event-guid>` after an inbound insert.
- [ ] Every test in Task 6 passes; `SqlTenantIsolationGuardTests` passes.
- [ ] All `Verification` commands exit `0` with `0 Warning(s), 0 Error(s)`.

## Verification

```pwsh
# Run sequentially — never run dotnet build/test in parallel, and target .csproj directly:
dotnet build server/Nx.Infrastructure/Nx.Infrastructure.csproj -c Release
dotnet build server/Nx.Host/Nx.Host.csproj -c Release
dotnet test tests/server/Nx.Application.Tests/Nx.Application.Tests.csproj -c Release --verbosity minimal
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
dotnet publish server/Nx.Host/Nx.Host.csproj -c Release -r linux-x64
```

## Out of scope

- Wire contracts/opcodes (prompt 7), Host inbound worker and handlers, Zalo connector process, client wiring, Messenger.
- Routing/auto-distribution, tags, quick replies tables (later prompts).
- Media re-hosting of provider attachments.
