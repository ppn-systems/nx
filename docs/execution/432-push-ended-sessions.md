# 432 — No push to a device whose session has ended

> **Type:** fix
> **Scope:** server, satellites
> **Depends on:** none
> **Declared paths:**
> - `server/Nx.Infrastructure/Persistence/Push/**`, `server/Nx.Abstractions/Persistence/Push/**`
> - `server/Nx.Infrastructure/Persistence/Retention/**`, `server/Nx.Infrastructure/Migrations/**` (only if a grant or an index is needed)
> - `satellites/Nx.FCM/**`
> - `tests/server/Nx.Application.Tests/**`, `tests/server/Nx.Host.Tests/**`, `tests/satellites/Nx.FCM.Tests/**`

## Findings

Verified by reading; reproduce the second one with a test against PostgreSQL first.

- A push device is invalidated when its session is revoked. A session can also end by itself: 30 days idle or 90 days absolute (`DeviceSessionRecord`). Nothing invalidates the device then.
- `PushSql.ListActiveDevicesForMembers` looks only at `push_device.invalidated_at`. So a device whose session has expired, for example after a sign-out that never reached the server, keeps getting notifications of that member without a limit in time.
- `push_device.device_session_id` has no foreign key, so a purged session leaves its device row active too. Check what retention does with such rows.

## Tasks

1. A push goes only to devices whose session exists, belongs to the same organization and member, is not revoked and has not expired. Decide it at the moment of delivery, in the same query, with the clock the store already uses.
2. Check first how a session's idle time advances for a phone that only receives push and is seldom opened: a member who is still signed in must not lose notifications earlier than their session ends.
3. Rows of ended sessions do not pile up: they are invalidated or removed by an existing sweep, not by a new worker.
4. The database role of `Nx.FCM` may lack rights on the session table. Grant the least that is needed, never the token hash; if a column-level grant is needed, follow the `postgres-and-tenancy` skill for the migration.

## Definition of done

- [ ] Integration tests: active, revoked, idle-expired, absolutely expired and missing session, and the session of another organization. The expired and the missing case fail without the change.
- [ ] The query plan for a batch of members uses indexes; the plan is in the PR.
- [ ] Tenant isolation, SQL smoke and migration tests pass. No token or personal data in a log.
- [ ] Every `Verification` command exits `0`; say what could not run without PostgreSQL.

## Verification

```bash
dotnet build server/Nx.Host/Nx.Host.csproj -c Release
dotnet build satellites/Nx.FCM/Nx.FCM.csproj -c Release
dotnet test tests/server/Nx.Application.Tests/Nx.Application.Tests.csproj -c Release --verbosity minimal
dotnet test tests/satellites/Nx.FCM.Tests/Nx.FCM.Tests.csproj -c Release --verbosity minimal
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
```

## Out of scope

- The client's sign-out (prompt 431), the lifetimes of sessions.
