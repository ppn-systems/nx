# 394 — Push delivery without waiting for other organizations

> **Type:** perf
> **Scope:** satellites, database
> **Depends on:** none
> **Declared paths:**
> - `satellites/Nx.FCM/**`, `tests/satellites/Nx.FCM.Tests/**`
> - `server/Nx.Infrastructure/Migrations/Scripts/0030_push_notify_per_statement.sql`
> - `tests/server/Nx.Application.Tests/**`: only the schema snapshot and tests of the push outbox

## Findings

- Verified: the trigger `trg_notification_outbox_notify` sends one `pg_notify` per row, so a message in a room with 500 members sends 500 notifications, with a payload `organization:row`.
- Hypothesis: the consumer in `Nx.FCM` uses only the organization part of the payload.
- Hypothesis: `PushWorker` handles one organization at a time and waits for its whole batch, so one slow organization delays all others. `AccountPassPump` in `Nx.Satellites.Runtime` already runs keyed work in parallel without running one key twice at once.

## Tasks

1. New migration: a statement-level trigger with a transition table that notifies once per organization. The payload holds the organization only.
2. Deliver for several organizations in parallel with an upper bound, never the same organization twice at the same time. Keep the global send gate, retry rules and the periodic sweep.

## Constraints

- Push payloads never contain message text (D17). No reflection, AOT-safe.
- Do not edit an existing migration.

## Definition of done

- [ ] An integration test shows one notification for an insert of many rows of one organization and two for two organizations. If Docker is missing here, CI runs it and the PR says so.
- [ ] A test shows that a blocked organization does not delay another one, and that one organization never runs twice at once.
- [ ] Every `Verification` command exits `0` with `0 Warning(s), 0 Error(s)`.

## Verification

```pwsh
dotnet build satellites/Nx.FCM/Nx.FCM.csproj -c Release
dotnet test tests/satellites/Nx.FCM.Tests/Nx.FCM.Tests.csproj -c Release --verbosity minimal
dotnet test tests/server/Nx.Application.Tests/Nx.Application.Tests.csproj -c Release --verbosity minimal
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
```

## Out of scope

- Which organizations have due work: a query over all organizations needs an owner decision.
