# 359 — Purge finished rows from `notification_outbox` in the retention pass

> **Type:** perf
> **Scope:** `server/retention`: one bounded delete added to the existing retention purge. No migration, no wire change.
> **Depends on:** none
> **Declared paths:**
> - `server/Nx.Abstractions/Persistence/Retention/IRetentionStore.cs`
> - `server/Nx.Application/Retention/RetentionPurgeService.cs`
> - `server/Nx.Application/Internal/Logging.cs`
> - `server/Nx.Infrastructure/Persistence/Retention/RetentionSql.cs`
> - `server/Nx.Infrastructure/Persistence/Retention/PostgresRetentionStore.cs`
> - `tests/server/Nx.Application.Tests/RetentionPurgeServiceTests.cs`
> - `tests/server/Nx.Application.Tests/PostgresRetentionPurgeIntegrationTests.cs`
> - `tests/server/Nx.Application.Tests/PostgresRecalledAttachmentPurgeIntegrationTests.cs`
> - `docs/deploy/secrets-and-variables.md`

## Context

Sending a message inserts one `notification_outbox` row per notified member. Rows are marked sent, failed or without a device, but nothing removes them afterwards, so the table grows with messages times recipients for the life of the server. On a deployment without push providers the rows stay pending forever. The table is on the message send path, so its indexes grow with it. The retention job already deletes other expired records in bounded batches; this prompt adds the outbox to it.

## Findings

- Verified: rows are inserted by `ChatSql.FanOutMessage` (`server/Nx.Infrastructure/Persistence/Chat/ChatSql.Send.cs:78`).
- Verified: the only deletes are the recall cleanup (`ChatSql.MessageActions.cs:92`) and the erasure of one member (`DataSubjectSql.Erasure.cs:118`). `PushSql.cs` only updates state.
- Verified: the push worker fails pending jobs older than one hour (`satellites/Nx.FCM/Delivery/PushWorker.cs:36`), so an older row can never produce a notification.
- Verified: `ix_notification_outbox_due` on `(organization_id, due_at)` is not partial and serves the delete (`Migrations/Scripts/0001_baseline.sql:388`); `nx_app` holds `DELETE` on the table (grant list at line 607).
- Verified: `RetentionPurgeService.PurgeOrganizationAsync` runs bounded batches of `RecordBatchSize`; `PurgeDeviceSessionsAsync` is the closest pattern for port, SQL and store method.
- Verified: `RetentionPassResult` is built positionally in `PostgresRetentionPurgeIntegrationTests` and `PostgresRecalledAttachmentPurgeIntegrationTests`.
- Verified: `PostgresRetentionStore` is the only implementer of `IRetentionStore`; tests substitute the port.
- Suspected: none.

## Tasks

1. `IRetentionStore`: `Task<int> PurgeNotificationOutboxAsync(OrganizationId organizationId, DateTimeOffset cutoff, int limit, CancellationToken ct = default)`.
2. `RetentionSql.PurgeNotificationOutbox`: delete at most `$3` rows with `organization_id = $1` and `due_at < $2`, selected in `due_at` order by a subquery that also filters by organization, skips rows in the sending state (use the `SqlEnumValues` constant), and has the same legal-hold guard as `PurgeDeviceSessions`. Use `FOR UPDATE SKIP LOCKED` in the subquery, so the purge never waits for the push worker.
3. `PostgresRetentionStore`: implement it like `PurgeDeviceSessionsAsync`.
4. `RetentionPurgeService`: `internal static readonly TimeSpan NotificationOutboxRetention = TimeSpan.FromDays(7)`; run the batches after the audit purge with the same loop shape. Add `int NotificationsDeleted` as the last member of `RetentionPassResult`, include it in the "anything done" condition and in the `RetentionPassCompleted` log message.
5. Tests:
   - `RetentionPurgeServiceTests.PurgeOrganization_DeletesOutboxRowsOlderThanSevenDays`: cutoff is now minus seven days, and a full batch triggers another call.
   - `PostgresRetentionPurgeIntegrationTests.NotificationOutbox_PurgesOldFinishedAndPendingRows_KeepsRecentAndSending`.
   - Extend `CrossOrganization_PurgeOfOrganizationA_NeverTouchesOrganizationBRows` with an old outbox row in each organization.
   - A legal-hold case for the outbox, in the style of the existing legal-hold tests.
   - Update positional `RetentionPassResult` expectations.
6. `docs/deploy/secrets-and-variables.md`: where the retention job is described, one Vietnamese sentence stating that push queue rows are deleted after 7 days.

## Constraints

- `identity-and-deployment`, `do-not-do`: every statement is scoped by `organization_id` and runs in an `OrganizationDbSession` (forced RLS).
- Seven days is a constant, not a setting. The rows hold ids only, so no legal retention period applies to them.
- Plausible wrong fix: deleting inside `MarkPushJobsSent`. It loses delivery diagnostics and never cleans deployments that run no push satellite.
- No migration: the existing index and grant are sufficient.
- `csharp-aot`, `testing`: hand-written SQL, explicit types, Testcontainers for integration tests, no line-count pins.
- Stay strictly inside `Declared paths`; any required edit outside them is a blocker issue.

## Definition of done

- [ ] All tests of task 5 pass, including the isolation and legal-hold cases.
- [ ] `SqlTenantIsolationGuardTests` passes without a new allowlist entry.
- [ ] No file under `server/Nx.Infrastructure/Migrations` changes.
- [ ] Every `Verification` command exits `0` with `0 Warning(s), 0 Error(s)`.

## Verification

```bash
dotnet build server/Nx.Host/Nx.Host.csproj -c Release
dotnet test tests/server/Nx.Application.Tests/Nx.Application.Tests.csproj -c Release --verbosity minimal
dotnet test tests/server/Nx.Host.Tests/Nx.Host.Tests.csproj -c Release --verbosity minimal
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
```

If Docker is not available to the session, say so in the PR and rely on CI for the integration tests.

## Out of scope

- The connector inbox and outbound tables, push delivery behaviour, `push_device` cleanup, and a configurable period.
