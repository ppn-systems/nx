# 10 — Add the `Nx.FCM` push satellite: drain `notification_outbox` to FCM (Android/iOS), APNs (macOS) and WNS (Windows)

> **Type:** feat
> **Scope:** `satellites/push` (shared: SQL migrations, solutions, deploy)
> **Depends on:** 6, 8
> **Declared paths:**
> - `satellites/Nx.FCM/**`
> - `server/Nx.Infrastructure/Migrations/Scripts/0003_push_delivery.sql`
> - `server/Nx.Domain/Push/**`
> - `server/Nx.Abstractions/Persistence/IPushDeliveryStore.cs`
> - `server/Nx.Infrastructure/Persistence/PushSql.cs`
> - `server/Nx.Infrastructure/Persistence/PostgresPushDeliveryStore.cs`
> - `tests/satellites/Nx.FCM.Tests/**`
> - `tests/server/Nx.Application.Tests/PostgresPushDeliveryStoreIntegrationTests.cs`
> - `tests/server/Nx.Application.Tests/SqlTenantIsolationGuardTests.cs`
> - `tests/server/Nx.Application.Tests/BaselineSchemaMigrationTests.cs`
> - `tests/architecture/Nx.Architecture.Tests/LayerDependencyTests.cs`
> - `tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj`
> - `Nx.sln`
> - `satellites/Nx.Satellites.slnx`
> - `tests/Nx.Tests.slnx`
> - `.github/workflows/ci.yml`
> - `.github/workflows/packages.yml`
> - `deploy/docker/fcm.Dockerfile`
> - `deploy/docker-compose.yml`
> - `deploy/.env.example`
> - `docs/deploy/secrets-and-variables.md`
> - `docs/deploy/push-providers.md`
> - `AGENTS.md`
> - `docs/execution/10-push-satellite-fcm-apns-wns.md`

## Context

The owner wants a dedicated satellite, named **`Nx.FCM`**, that takes push commands from PostgreSQL (`LISTEN/NOTIFY` + sweep) and delivers them with **Google FCM** for Android and iOS, and through the **OS push services** for desktop: **APNs** for macOS and **WNS** for Windows (FCM has no desktop SDK). `Nx.Host` already writes `notification_outbox` rows (member + room + seq + reason, never text) but nothing drains them and there is no device-token table. This prompt adds the device table, delivery bookkeeping, the satellite with three providers, packaging, and docs. Client token registration (wire packets + platform code) is a later prompt.

## Findings

- Verified: `notification_outbox(organization_id, id, member_id, room_id, seq, reason smallint /*1 dm,2 direct_mention,3 mention_all,4 quote_reply,5 channel_message*/, attempts, due_at)` with forced RLS — `server/Nx.Infrastructure/Migrations/Scripts/0001_initial_schema.sql:302-317,541-546`; rows are inserted by the chat store — `server/Nx.Infrastructure/Persistence/ChatSql.cs:152`; domain `NotificationOutboxEntry`, `NotificationReason` — `server/Nx.Domain/Chat/`; read port `INotificationOutboxStore.ListNotificationOutboxAsync` — `server/Nx.Abstractions/Persistence/INotificationOutboxStore.cs`. Nothing consumes the outbox today and there is no NOTIFY on it.
- Verified: push payloads must never contain message text, file names, sender-written room names, or contact PII — `.agents/skills/chat-domain/SKILL.md:62,106`, `.agents/skills/do-not-do/SKILL.md:43`, `.agents/skills/identity-and-deployment/SKILL.md:96-98`.
- Verified: satellites may reference only `Nx.Domain`, `Nx.Abstractions`, `Nx.Infrastructure`; the map is `LayerDependencyTests.cs:41-45`; the `System.Security.Cryptography` ban covers `server/` only (`LayerDependencyTests.cs:505-525`), so the satellite may use `RSA`/`ECDsa` for JWT signing.
- Verified: satellites are listed in `Nx.sln:34`, `satellites/Nx.Satellites.slnx`, `tests/Nx.Tests.slnx`, built in `ci.yml:63-69` and AOT-published in `ci.yml:84-90`.
- Verified: prompt 6 adds `IPostgresNotificationListener` (dedicated connection, backoff, catch-up on reconnect) and `ListOrganizationIdsAsync` for sweeps; prompt 8 adds `deploy/docker/*.Dockerfile`, a service list at the top of `packages.yml` with a commented `fcm` entry, a commented `fcm` service in `deploy/docker-compose.yml`, and reserved secret/variable names `FCM_SERVICE_ACCOUNT_JSON_B64`, `FCM_PROJECT_ID`, `APNS_AUTH_KEY_P8_B64`, `APNS_KEY_ID`, `APNS_TEAM_ID`, `APNS_BUNDLE_ID`, `APNS_USE_SANDBOX`, `WNS_CLIENT_ID`, `WNS_CLIENT_SECRET` — `docs/execution/8-packages-cicd-cloudflare-deploy.md` Tasks 2, 4, 6.
- Verified (prior art, sibling project): FCM HTTP v1 with a hand-written OAuth2 service-account JWT (RS256, scope `https://www.googleapis.com/auth/firebase.messaging`, token cached until 5 min before expiry) because `Google.Apis.Auth` is not AOT-friendly; only `UNREGISTERED` / `NOT_FOUND` mean a dead token; tokens are logged as a short SHA-256 fingerprint; the service-account JSON is stored base64 on one line.
- Suspected: WNS now authenticates with Microsoft Entra ID client credentials (`https://login.microsoftonline.com/<tenant>/oauth2/v2.0/token`, scope `https://wns.windows.com/.default`), which needs a tenant id in addition to `WNS_CLIENT_ID/SECRET`. Check Microsoft's current WNS docs; if confirmed add variable `WNS_TENANT_ID`; if the legacy `login.live.com` flow is still the only option for unpackaged apps, implement that and document it.

## Tasks

1. **Migration** `0003_push_delivery.sql` (idempotent, RLS like `0001`):
   - `push_device(organization_id, id, member_id, device_session_id uuid NULL, provider smallint /*1 fcm,2 apns,3 wns*/, platform smallint /*1 android,2 ios,3 macos,4 windows*/, token text NOT NULL, app_id text NOT NULL DEFAULT '', locale text NOT NULL DEFAULT 'vi-VN', created_at, updated_at, last_success_at NULL, invalidated_at NULL, PK(organization_id,id))`, unique `(organization_id, provider, token)`, index `(organization_id, member_id) WHERE invalidated_at IS NULL`, FK to `member`.
   - `ALTER TABLE notification_outbox ADD COLUMN IF NOT EXISTS state smallint NOT NULL DEFAULT 1 /*1 pending,2 sending,3 sent,4 failed,5 no_device*/, claimed_at timestamptz NULL, sent_at timestamptz NULL, last_error text NOT NULL DEFAULT ''`; partial index on pending rows by `due_at`.
   - `AFTER INSERT` trigger on `notification_outbox` → `pg_notify('nx_push', organization_id || ':' || id)`.
2. **Domain + port**: `server/Nx.Domain/Push/` (`PushProvider`, `PushPlatform`, `PushDeliveryState`, `PushDeviceRecord`, `PushJob` = outbox entry + target devices); `IPushDeliveryStore`: `ClaimPushJobsAsync(org, limit)` (`FOR UPDATE SKIP LOCKED`, due rows, state → sending, attempts+1), `ListActiveDevicesAsync(org, memberId)`, `MarkPushJobSentAsync`, `MarkPushJobNoDeviceAsync`, `RetryPushJobAsync(org, id, error, dueAt)`, `FailPushJobAsync`, `MarkDeviceSuccessAsync`, `InvalidateDeviceAsync(org, deviceId)`, `UpsertDeviceAsync` (used by tests now, by Host later), `ListOrganizationIdsWithDueJobsAsync` (global allowlisted read of `organization` ids only — or reuse prompt 6 `ListOrganizationIdsAsync`). Implementation `PostgresPushDeliveryStore` + `PushSql.cs`, org-scoped via `OrganizationDbSession`.
3. **Project** `satellites/Nx.FCM/Nx.FCM.csproj` (Exe, `PublishAot`, `InvariantGlobalization`, trim/AOT analyzers, references `Nx.Domain`, `Nx.Abstractions`, `Nx.Infrastructure`, `Microsoft.Extensions.Logging.Console`); plain async `Main` (no Hosting package), SIGTERM/SIGINT handling, `IPostgresNotificationListener` on `nx_push` with a sweep on connect and every 15 s; per-org claim of up to 100 jobs; bounded parallelism (8) for HTTP sends.
4. **Payload policy** `Payload/PushPayloadBuilder.cs`: data = `{ "v":"1", "kind":"chat", "org":<guid>, "room":<guid>, "seq":<long>, "reason":<int> }` only; visible notification uses **fixed localized strings** from the device `locale` (vi-VN default: title `"Nx"`, body by reason, e.g. `"Bạn có tin nhắn mới"`, `"Bạn được nhắc đến"`; en-US equivalents) — never content, names, or room titles. A unit test asserts the serialized payload contains only the allowed keys.
5. **Providers** (each optional: missing config → provider disabled; jobs whose devices all use disabled providers become `no_device` with `last_error = provider_disabled`):
   - `Providers/Fcm/FcmSender.cs` — HTTP v1 `POST https://fcm.googleapis.com/v1/projects/{NX_FCM_PROJECT_ID}/messages:send`; `Providers/Fcm/GoogleServiceAccountTokenSource.cs` — parse base64 JSON (`client_email`, `private_key`, `token_uri`) via a source-gen context, sign RS256 JWT with `RSA.ImportFromPem`, exchange at `token_uri`, cache until 5 min before expiry, single-flight refresh. Android: `android.priority = "high"`, `notification.channel_id = "nx_messages"`; iOS: `apns.headers["apns-push-type"]="alert"`, `apns.payload.aps.mutable-content = 1`. `UNREGISTERED`/`NOT_FOUND` → invalidate device; `429`/`5xx` → retry with `Retry-After` or backoff.
   - `Providers/Apns/ApnsSender.cs` — token auth: ES256 JWT (`kid` = `NX_APNS_KEY_ID`, `iss` = `NX_APNS_TEAM_ID`, `ECDsa.ImportPkcs8PrivateKey` from the base64 `.p8`), refreshed every 50 min; HTTP/2 `POST https://api.push.apple.com/3/device/<token>` (`api.sandbox.push.apple.com` when `NX_APNS_USE_SANDBOX=true`), headers `apns-topic` = `NX_APNS_BUNDLE_ID`, `apns-push-type: alert`, `apns-priority: 10`. `410` or `400 BadDeviceToken` → invalidate.
   - `Providers/Wns/WnsSender.cs` — obtain an access token per the verified WNS auth flow (see Findings), cache it; `POST` the toast XML (fixed localized text, `launch` attribute carrying the ids) to the device's channel URI with `X-WNS-Type: wns/toast`. **The channel URI must be `https` and its host must end with `.notify.windows.com`; reject anything else as invalid (SSRF guard)** — enforced both here and in `UpsertDeviceAsync`. `404`/`410` → invalidate.
6. **Retry policy**: per job, attempt delays 10 s, 1 min, 5 min, 30 min; after 5 attempts → `failed`. A job is `sent` when at least one device accepted it.
7. **Configuration** `Configuration/PushOptions.cs`: `NX_POSTGRES_CONNECTION_STRING` (required), `NX_FCM_PROJECT_ID`, `NX_FCM_SERVICE_ACCOUNT_JSON_B64`, `NX_APNS_KEY_P8_B64`, `NX_APNS_KEY_ID`, `NX_APNS_TEAM_ID`, `NX_APNS_BUNDLE_ID`, `NX_APNS_USE_SANDBOX`, `NX_WNS_CLIENT_ID`, `NX_WNS_CLIENT_SECRET` (+ `NX_WNS_TENANT_ID` if confirmed). Log at startup which providers are enabled, never values.
8. **Wiring**: add `Nx.FCM` to `Nx.sln`, `satellites/Nx.Satellites.slnx`, `tests/Nx.Tests.slnx`; `LayerDependencyTests.s_allowedSatelliteReferences["Nx.FCM"]` = the same three projects and add the project reference in the architecture test csproj; `ci.yml` build + AOT smoke publish; `AGENTS.md` satellites bullet adds `satellites/Nx.FCM` (push delivery via FCM/APNs/WNS, communicates with `Nx.Host` only through PostgreSQL + `LISTEN/NOTIFY`) and the layout line `satellites/: Nx.{Sidecar,Connector.Zalo,Connector.Messenger,FCM}`.
9. **Packaging/deploy**: `deploy/docker/fcm.Dockerfile` (same pattern as the other services), enable the `fcm` entry in the `packages.yml` service list and the `fcm` service in `deploy/docker-compose.yml` (no ports, read-only, `cap_drop: [ALL]`), map the GitHub names to `NX_*` env vars, add keys to `deploy/.env.example`; move the push names in `docs/deploy/secrets-and-variables.md` from "Reserved" to "Required for push" and finish `docs/deploy/push-providers.md` (Firebase service account + project id, Android `google-services.json` and iOS APNs key upload in Firebase, Apple `.p8` key for macOS, Partner Center / Entra app for WNS) — Vietnamese prose, English identifiers.
10. **Tests**:
    - `tests/satellites/Nx.FCM.Tests` (fake `HttpMessageHandler`, `FakeTimeProvider`): `FcmSender_BuildsV1Request_WithBearerToken_AndNoContentFields`; `FcmSender_Unregistered_InvalidatesDevice`; `ServiceAccountToken_IsCachedUntilFiveMinutesBeforeExpiry`; `ApnsSender_UsesSandboxHost_WhenConfigured_AndSetsTopic`; `ApnsSender_410_InvalidatesDevice`; `WnsSender_RejectsNonWindowsChannelHost`; `PayloadBuilder_EmitsOnlyAllowedKeys_ForEveryReasonAndLocale`; `Retry_AfterFiveAttempts_MarksFailed`. Use throwaway RSA/ECDsa keys generated in the test, never real credentials.
    - `PostgresPushDeliveryStoreIntegrationTests` (Testcontainers): claim is disjoint for two concurrent claimers; insert into `notification_outbox` emits `nx_push` with ids only; org B cannot see org A devices or jobs; duplicate `(provider, token)` upserts one row; a non-`notify.windows.com` WNS channel is rejected.
    - Update `SqlTenantIsolationGuardTests` allowlist (with reasons) and `BaselineSchemaMigrationTests` for `0003`.

## Constraints

- Privacy (`chat-domain`, `do-not-do`, `review-gates` Gate 5, PDP Law 91/2025): payloads carry ids, counts and fixed strings only; logs carry ids, provider, HTTP status and token **fingerprints** (first 8 hex of SHA-256), never tokens, credentials, or content.
- `AGENTS.md`: satellite is an isolated process; talks to `Nx.Host` only via PostgreSQL; Native AOT, warnings as errors; no reflection JSON; no new HTTP listener (Sidecar stays the only HTTP surface — this satellite only makes outbound calls).
- `csharp-aot`: no `Google.Apis.*`, `FirebaseAdmin`, or other reflection-heavy SDKs; source-generated JSON; `HttpClient` via one `SocketsHttpHandler` per provider with `PooledConnectionLifetime`.
- Plausible wrong fix: putting the message preview in the notification "because the app shows it anyway" — forbidden. Another: treating every 400 from FCM as a dead token — only `UNREGISTERED`/`NOT_FOUND` invalidate.
- Stay strictly inside `Declared paths`; any required edit outside them is a blocker issue, not an ad-hoc change.

## Definition of done

- [ ] `dotnet publish satellites/Nx.FCM/Nx.FCM.csproj -c Release -r linux-x64` succeeds with 0 warnings.
- [ ] With no provider configured the satellite starts, logs that all providers are disabled, and marks due jobs `no_device`/`provider_disabled` without throwing.
- [ ] The FCM request body captured by the fake handler contains `token`, the fixed localized title/body, and data keys exactly `v, kind, org, room, seq, reason`.
- [ ] A WNS device whose channel host is not `*.notify.windows.com` is rejected at upsert and never contacted.
- [ ] Inserting a `notification_outbox` row emits `nx_push` with payload `<org-guid>:<id-guid>`.
- [ ] `Nx.Architecture.Tests` passes with `Nx.FCM` in the satellite map; every test in Task 10 passes.
- [ ] All `Verification` commands exit `0` with `0 Warning(s), 0 Error(s)`.

## Verification

```pwsh
# Run sequentially — never run dotnet build/test in parallel, and target .csproj directly:
dotnet build satellites/Nx.FCM/Nx.FCM.csproj -c Release
dotnet test tests/satellites/Nx.FCM.Tests/Nx.FCM.Tests.csproj -c Release --verbosity minimal
dotnet test tests/server/Nx.Application.Tests/Nx.Application.Tests.csproj -c Release --verbosity minimal
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
dotnet publish satellites/Nx.FCM/Nx.FCM.csproj -c Release -r linux-x64
docker build -f deploy/docker/fcm.Dockerfile -t nx-fcm:test .
```

## Out of scope

- Client token registration packets and platform code (Android/iOS FCM SDK, macOS APNs, Windows WNS channel) — later prompt.
- Deciding *who* gets a notification (mute, DND, presence suppression): the Host's outbox writer owns that.
- Omnichannel push reasons (new customer message for an assignee) — added when the Host omnichannel pipeline lands.
- Badge counts, notification grouping, rich media.
