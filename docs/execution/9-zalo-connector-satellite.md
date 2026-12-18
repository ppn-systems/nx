# 9 — Implement the Zalo personal connector satellite (QR login, encrypted session, listener, inbound/outbound)

> **Type:** feat
> **Scope:** `satellites/zalo` connector runtime
> **Depends on:** 6
> **Declared paths:**
> - `satellites/Nx.Connector.Zalo/**`
> - `server/Nx.Abstractions/Persistence/IOmnichannelStore.cs`
> - `server/Nx.Domain/Omnichannel/OutboundDispatch.cs`
> - `server/Nx.Infrastructure/Omnichannel/**`
> - `server/Nx.Infrastructure/Persistence/OmnichannelSql.cs`
> - `server/Nx.Infrastructure/Persistence/PostgresOmnichannelStore.Outbound.cs`
> - `tests/satellites/Nx.Connector.Zalo.Tests/**`
> - `tests/server/Nx.Application.Tests/PostgresOmnichannelStoreIntegrationTests.cs`
> - `tests/Nx.Tests.slnx`
> - `docs/execution/9-zalo-connector-satellite.md`

## Context

Prompt 6 adds the omnichannel tables (`omni_channel_account`, `omni_inbound_event`, `omni_outbound_job`, `omni_connector_command`, global `omni_channel_account_registry`), `IOmnichannelStore`, and the resilient `IPostgresNotificationListener`. This prompt turns `satellites/Nx.Connector.Zalo` from a one-line skeleton into the real long-running process that, using the owner's **Zalo.Net** library: runs QR login requested through `omni_connector_command`, stores the Zalo session **encrypted**, keeps one realtime listener per account, writes every inbound message into `omni_inbound_event` (deduped), and sends outbound text jobs. `Nx.Host` handlers, client UI and media re-hosting come later; the connector never talks to `Nx.Host` or clients directly.

## Findings

- Verified: the connector is a skeleton referencing `Nx.Abstractions`, `Nx.Domain`, `Nx.Infrastructure`, `Zalo.Net`, `Microsoft.Extensions.Logging.Console` with `PublishAot=true` — `satellites/Nx.Connector.Zalo/Nx.Connector.Zalo.csproj:1-25`, `Program.cs:12-18`. No `Microsoft.Extensions.Hosting` package is centrally managed (`Directory.Packages.props:20-27`) — write a plain async `Main` loop; do not add packages.
- Verified: allowed satellite references are exactly `Nx.Domain`, `Nx.Abstractions`, `Nx.Infrastructure`, and `Zalo.Net` only in this project — `tests/architecture/Nx.Architecture.Tests/LayerDependencyTests.cs:41-68`. The `System.Security.Cryptography` ban applies to `server/` only (`LayerDependencyTests.cs:505-525`), so the satellite may use `AesGcm` and `RandomNumberGenerator`.
- Verified (Zalo.Net 1.1.0 source, `src/Zalo.Net/ZaloWebClient.cs`, `src/Zalo.Net.Contracts/ZaloModels.cs`):
  - `ZaloWebClient(IWebProxy? proxy = null)` implements `IZaloClient`; events `MessageReceived` (`ZaloMessageEvent`) and `StatusChanged` (`ZaloSessionStatusChanged(Uid, ZaloConnectionStatus, Reason?)`) are raised synchronously on the listener thread.
  - `StartQrLoginAsync(ct)` → `ZaloQrSession(Guid SessionId, string QrImageBase64, string QrCode, DateTimeOffset ExpiresAt)` (~100 s); `PollQrStatusAsync(sessionId, ct)` → `ZaloLoginState(SessionId, ZaloLoginStatus Status, DisplayName?, AvatarUrl?, ErrorMessage?)` with statuses `Pending, Scanned, Connected, Expired, Declined, Failed, NotFound`.
  - `ConsumePendingMaterial(sessionId)` is one-shot and returns `ZaloSessionMaterial(CookiesJson, SecretKey, Imei, Uid, UserAgent, Language)`; `ZaloJsonContext` (source-generated) serializes it — `src/Zalo.Net.Contracts/ZaloJsonContext.cs:15`.
  - `static LoginWithSessionAsync(material, ct, proxy)` → `ZaloSession` whose `Material` may carry a refreshed `SecretKey` (persist it back). `RunWithReconnectAsync(material, proxy, ct)` backs off 2 s → 60 s and **returns normally** after raising `SessionExpired` or on `DuplicateConnection` — watch `StatusChanged` to know why.
  - `static SendTextAsync(session, threadId, ZaloThreadType, text, ct)` → `ZaloSendResult(MsgId, CliMsgId)`; `static GetUserInfoAsync(session, uid, ct)` → `ZaloUserProfile(Uid, DisplayName, AvatarUrl)`; instance `GetLastMessagesAsync(...)` for backfill.
  - `ZaloMessageEvent(MsgId, CliMsgId, MsgType, UidFrom, IdTo, DisplayName, ThreadId, ThreadType, TimestampMs, object? Content, Attachments, IsSelf, RawJson, …)`; `Content` is a `string` for text, a JSON node otherwise. The listener replays recent history every 30 s and after reconnect, so duplicates are normal.
- Verified: skill rules — QR login only (never `LoginByPasswordAsync`); groups (`ThreadType == Group`) dropped in v1 with a counter; one live listener per Zalo uid globally; no auto re-login loop (QR needs a human); refuse silent account swap on re-login (uid must match); backfill after re-login through the same dedupe path — `.agents/skills/omnichannel/SKILL.md:30-57`, `.agents/skills/omnichannel/reference/zalo-personal.md`.
- Verified: prompt 6 store surface (`IOmnichannelStore`): `ListRegisteredChannelAccountsAsync(ChannelKind)`, `ListOrganizationIdsAsync`, `UpsertChannelAccountAsync`, `SetChannelAccountStateAsync`, `SaveSessionMaterialAsync`, `GetSessionMaterialAsync`, `TryEnqueueInboundEventAsync`, `ClaimConnectorCommandsAsync(org, ChannelKind, limit)`, `UpdateConnectorCommandAsync(org, id, state, resultJson)`, `ClaimOutboundJobsAsync(org, channelAccountId, limit)`, `CompleteOutboundJobAsync`, `FailOutboundJobAsync`; NOTIFY channels `nx_omni_command` / `nx_omni_outbound` with payload `<org>:<id>[:<channelAccountId>]` — `docs/execution/6-omnichannel-schema-and-store.md` Tasks 1, 3, 5.
- Suspected: prompt 6 gives no single call that returns what a sender needs for one job (provider thread id, body, message id). Check `IOmnichannelStore` after 6 merges; if missing, add `GetOutboundDispatchAsync` (Task 6) — additive only.

## Tasks

1. **Configuration** `satellites/Nx.Connector.Zalo/Configuration/ZaloConnectorOptions.cs`: read env vars `NX_POSTGRES_CONNECTION_STRING` (required), `NX_OMNI_SECRET_KEY` (required, base64 of exactly 32 bytes; fail fast with a message naming the variable, never its value), `NX_ENVIRONMENT`, `NX_ZALO_SWEEP_SECONDS` (default 30), `NX_ZALO_MAX_ACCOUNTS` (default 50), `NX_ZALO_SEND_MIN_INTERVAL_MS` (default 1500, per account).
2. **Session material protection** `Security/SessionMaterialProtector.cs`: AES-256-GCM. Blob = `0x01` version ‖ 12-byte random nonce ‖ 16-byte tag ‖ ciphertext; associated data = UTF-8 `"nx-zalo-session:v1:" + organizationId + ":" + channelAccountId`. Plaintext = `JsonSerializer.SerializeToUtf8Bytes(material, ZaloJsonContext.Default.ZaloSessionMaterial)`; zero plaintext buffers after use (`CryptographicOperations.ZeroMemory`). Decrypt failure → throw a typed exception; the caller marks the account `needs_relogin` with reason `session_unreadable`.
3. **Account runtime** `Runtime/ZaloAccountRuntime.cs` (one per channel account; depends on `IZaloClient` via a small factory so tests can fake it):
   - Start: load + decrypt material, `LoginWithSessionAsync`, persist back if `SecretKey` changed, set state `active` (`last_connected_at`), then `RunWithReconnectAsync`.
   - `StatusChanged`: `Connected` → `active`; `Reconnecting`/`Disconnected` → `degraded` (reason `reconnecting`); `SessionExpired` → `needs_relogin` (reason `session_expired`); `DuplicateConnection` → `needs_relogin` (reason `duplicate_connection`). After `needs_relogin` the runtime stops and is **not** restarted automatically.
   - `MessageReceived` handler does no I/O: it writes into a bounded `Channel<ZaloMessageEvent>` (capacity 1024, `FullMode = Wait`, single reader). The reader maps and enqueues (Task 4).
   - Backfill: after every successful start following a `needs_relogin` → `active` transition, call `GetLastMessagesAsync` and feed results through the same mapping/enqueue path.
4. **Inbound mapping** `Inbound/ZaloInboundMapper.cs`; the payload record and its source-generated context live in `server/Nx.Infrastructure/Omnichannel/ZaloInboundPayload.cs` + `server/Nx.Infrastructure/Omnichannel/OmnichannelPayloadJsonContext.cs` (`public`), because `Nx.Host` parses the same JSON in a later prompt; the command result record `ConnectorCommandResultPayload(string Status, string? QrImageBase64, long ExpiresAtUnixMs, Guid? ChannelAccountId, string? DisplayName, string? Reason)` lives there too, for the same reason:
   - Drop `ThreadType == Group` (increment a counter, log at Debug with ids only).
   - Payload record (`ZaloInboundPayload`, versioned with a `V = 1` field): `ThreadId, UidFrom, DisplayName, MsgId, CliMsgId, MsgType, TimestampMs, IsSelf, Text (string? — only when Content is a string), Attachments[] (Url, FileName, Type)`. Unknown content → `Text = null`, `MsgType` kept. Never include `RawJson`.
   - `providerEventKey = "msg:" + MsgId`; call `TryEnqueueInboundEventAsync(org, channelAccountId, key, json)` — replays return `false` and are counted, not logged.
5. **QR login commands** `Commands/ZaloCommandProcessor.cs`:
   - Claim `omni_connector_command` rows for `ChannelKind.ZaloPersonal` on NOTIFY (`nx_omni_command`) and on every sweep (`ListOrganizationIdsAsync` → `ClaimConnectorCommandsAsync`). Ignore expired rows (`state = expired`).
   - `start_qr_login`: `StartQrLoginAsync` → update the command (`running`) with result JSON `{"status":"pending","qrImageBase64":…,"expiresAt":…}`; poll `PollQrStatusAsync` every 2 s, writing `{"status":"scanned","displayName":…}` etc. on change. On `Connected`: `ConsumePendingMaterial`, `LoginWithSessionAsync`, then: if the command has a `channel_account_id` (re-login) and the material `Uid` differs from the stored `external_account_uid` → command `failed` with `{"status":"failed","reason":"uid_mismatch"}` and discard the material; otherwise encrypt, `UpsertChannelAccountAsync` / `SaveSessionMaterialAsync` (state `connecting`), start the runtime, and set the command `succeeded` with `{"status":"connected","channelAccountId":…}`. On `Expired`/`Declined`/`Failed`/`NotFound` → `failed`/`expired` with the status only.
   - **When the command reaches any terminal state, its result JSON must no longer contain `qrImageBase64`.**
   - `cancel_qr_login` cancels the matching in-flight poll; `disconnect_account` stops the runtime and sets `disabled`; `reconnect_account` restarts a runtime whose state is `degraded`.
6. **Outbound sending** `Outbound/ZaloOutboundSender.cs`: on NOTIFY `nx_omni_outbound` for an account this process runs (payload `<org>:<jobId>:<channelAccountId>`) and on every sweep, `ClaimOutboundJobsAsync(org, account, 20)`; for each job get the dispatch data (provider thread id, body, message id) — if the store lacks such a call, add `Task<OutboundDispatch?> GetOutboundDispatchAsync(OrganizationId, Guid jobId, CancellationToken)` (record in `server/Nx.Domain/Omnichannel/OutboundDispatch.cs`, SQL in `OmnichannelSql.cs` with `organization_id`, implementation in `PostgresOmnichannelStore.Outbound.cs`, one integration test). Send with `SendTextAsync` (`ZaloThreadType.User`), respecting `NX_ZALO_SEND_MIN_INTERVAL_MS` per account; success → `CompleteOutboundJobAsync(org, jobId, MsgId)`; `ZaloApiException` → `FailOutboundJobAsync` with retry at 30 s / 2 min / 10 min, then final failure after 4 attempts. Jobs with an attachment are failed with reason `attachment_not_supported_yet` (media is a later prompt). Accounts not in `active` state fail jobs with reason `account_not_active` without calling Zalo.
7. **Leases** `Runtime/ZaloLeaseManager.cs`: one dedicated `NpgsqlConnection`; before starting a runtime take `pg_try_advisory_lock(hashtextextended('nx_zalo_uid:' || $1, 0))` keyed by the Zalo uid (not the account id) so one uid has one listener globally across replicas; release on stop. If the lease connection drops, stop all runtimes and re-acquire with the prompt 6 backoff.
8. **Supervisor** `Program.cs` + `Runtime/ZaloConnectorSupervisor.cs`: async `Main` that builds the Npgsql data source, store, listener, protector; handles SIGTERM/SIGINT via `PosixSignalRegistration` + `Console.CancelKeyPress`; starts runtimes for every registered Zalo account whose state is `active`/`degraded`/`connecting` (up to `NX_ZALO_MAX_ACCOUNTS`); runs one `IPostgresNotificationListener` on `nx_omni_command` and `nx_omni_outbound` whose `onConnected` callback runs a full sweep; a periodic sweep every `NX_ZALO_SWEEP_SECONDS`; graceful shutdown stops runtimes within 10 s.
9. **Tests** — new project `tests/satellites/Nx.Connector.Zalo.Tests` (xUnit, references the connector, `Nx.Server.TestDoubles` if useful, Testcontainers PostgreSQL), added to `tests/Nx.Tests.slnx`:
   - `SessionMaterialProtectorTests`: round-trip; tamper of any byte fails; wrong org/account AAD fails; blob never contains the cookie or secret strings.
   - `ZaloInboundMapperTests`: group dropped; text kept; non-string content → `Text == null`; `RawJson` never serialized; key `msg:<MsgId>`.
   - `ZaloAccountRuntimeTests` (fake `IZaloClient`): `SessionExpired` → `needs_relogin` and runtime does not restart; `DuplicateConnection` → `needs_relogin`; refreshed `SecretKey` is persisted.
   - `ZaloCommandProcessorTests` (fake client + real store in Testcontainers): QR success creates an account with encrypted material and the terminal result has no `qrImageBase64`; re-login with a different uid fails `uid_mismatch` and keeps the old material.
   - `ZaloInboundEnqueueIntegrationTests`: the same `ZaloMessageEvent` delivered 3 times yields 1 `omni_inbound_event` row.
   - `ZaloOutboundSenderTests`: success completes the job with the provider id; failure schedules a retry; attachment job fails `attachment_not_supported_yet`.

## Constraints

- `AGENTS.md`: the connector is an isolated satellite talking to `Nx.Host` only through PostgreSQL tables + `LISTEN/NOTIFY` + sweep; Native AOT with warnings as errors; no reflection JSON (use `ZaloJsonContext` and a connector `JsonSerializerContext`).
- `omnichannel`: QR only, never password login; session material is a password-equivalent credential — ciphertext in the DB, never in logs, NOTIFY payloads, command results, or exceptions; groups dropped; no auto re-login loop; uid mismatch refused; replays deduped by the unique key, not by an in-memory set alone.
- Privacy (`review-gates` Gate 5, PDP Law 91/2025): logs carry ids, counters and states only — no message text, display names, phone numbers, QR data, or cookies.
- `identity-and-deployment`: every store call is org-scoped; the satellite uses the `nx_app` (`NOBYPASSRLS`) role; discovery uses the global registry only.
- Plausible wrong fix: catching `SessionExpired` and immediately looping `LoginWithSessionAsync` — it will not recover and may get the account locked. Another: doing DB writes inside the `MessageReceived` handler — it blocks Zalo.Net's listener thread; use the channel.
- Stay strictly inside `Declared paths`; any required edit outside them is a blocker issue, not an ad-hoc change.

## Definition of done

- [ ] `dotnet publish satellites/Nx.Connector.Zalo/Nx.Connector.Zalo.csproj -c Release -r linux-x64` succeeds with 0 warnings (AOT).
- [ ] Starting the published binary without `NX_OMNI_SECRET_KEY` exits non-zero with a message naming the variable and not echoing any value.
- [ ] A start-QR command processed with a fake client produces: an `omni_channel_account` row whose `session_material_encrypted` does not contain the fake cookie string, a registry row, and a terminal command result with `"status":"connected"` and no `qrImageBase64` key.
- [ ] Delivering the same message event 3 times yields exactly 1 `omni_inbound_event` row; a group-thread event yields 0 rows.
- [ ] A fake `SessionExpired` status sets the account to `needs_relogin` and no further login attempt is made within 2 minutes of fake time.
- [ ] Every test in Task 9 passes; `Nx.Architecture.Tests` passes unchanged.
- [ ] All `Verification` commands exit `0` with `0 Warning(s), 0 Error(s)`.

## Verification

```pwsh
# Run sequentially — never run dotnet build/test in parallel, and target .csproj directly:
dotnet build satellites/Nx.Connector.Zalo/Nx.Connector.Zalo.csproj -c Release
dotnet test tests/satellites/Nx.Connector.Zalo.Tests/Nx.Connector.Zalo.Tests.csproj -c Release --verbosity minimal
dotnet test tests/server/Nx.Application.Tests/Nx.Application.Tests.csproj -c Release --verbosity minimal
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
dotnet publish satellites/Nx.Connector.Zalo/Nx.Connector.Zalo.csproj -c Release -r linux-x64
```

## Out of scope

- `Nx.Host` handlers that create commands, process `omni_inbound_event`, and broadcast to agents (prompt 10); client UI (prompt 11).
- Outbound images/files, quote replies, recall, reactions, typing/seen, media re-hosting of inbound attachments, avatar re-hosting.
- Per-account proxies UI (the `proxy_url` column may be read if set, nothing more), ToS acknowledgement storage (Host/UI prompts), Messenger.
- Dockerfile/compose changes (prompt 8 already ships the `connector-zalo` image and compose profile).
