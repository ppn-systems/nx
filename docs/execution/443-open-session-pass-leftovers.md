# 443 — Revoking a member's sessions cannot lose to the open-session pass

> **Type:** fix
> **Scope:** server
> **Depends on:** PR #582 (merged)
> **Declared paths:**
> - `server/Nx.Infrastructure/Persistence/Identity/DeviceSessionSql.cs`, `server/Nx.Infrastructure/Persistence/Identity/PostgresDeviceSessionStore.cs`, `server/Nx.Infrastructure/Persistence/Identity/DeviceSessionRevocation.cs`
> - `server/Nx.Application/Identity/OpenSessionPass.cs`, `server/Nx.Abstractions/Persistence/Identity/IDeviceSessionStore.cs`
> - `tests/server/Nx.Application.Tests/**`, `tests/server/Nx.Host.Tests/OpenSessionPassTests.cs`, `tests/server/Nx.Server.TestDoubles/InMemoryIdentityStore.cs`

## Findings

From the review of PR #582, read in the code; the first was not reproduced.

- `RenewOpenSessions` updates many rows of `device_session` with no fixed lock order, and so do `RevokeAllMemberSessions` and `RevokeOtherMemberSessions`. When two of them touch two of the same rows at once, PostgreSQL can abort one with a deadlock. If that is the revocation, locking a member or changing a password fails.
- Once `idle_expires_at` equals `absolute_expires_at`, `RenewOpenSessions` updates the row no more, so `last_seen_at` stands still for the rest of the session's life although the connection is open. The device list shows it and sorts by it.
- No test fails when `OpenSessionConnections.CloseSessionAsync` runs without the authentication gate, or when `ConnectionRegistry.TryClearPrincipal` ignores the session id.

## Tasks

1. Every statement that changes several `device_session` rows takes their locks in one order. Look for others besides these three, member erasure and retention included, and name in the PR the ones you leave and why. A revocation that commits first still wins over the pass, and every session of the member at that moment is still revoked: a session inserted or resumed meanwhile must not be handled worse than today.
2. `last_seen_at` of an open connection moves with the pass until the session ends, at the same rate of writes as before the clamp.
3. Add the two missing tests: the connection signs in to another session while the pass waits for its gate, and it is not closed.

## Definition of done

- [ ] A database test that makes the pass and a revocation of all sessions of the member overlap on several rows in opposite physical order. It fails on the old statements with a deadlock, or the PR says why it cannot be forced and shows the lock order with `EXPLAIN`.
- [ ] A database test for `last_seen_at` after the clamp, and one that shows a second pass right after the first writes nothing.
- [ ] The two tests of task 3 fail without the gate and without the session-id check respectively. Show it.
- [ ] Integration tests need PostgreSQL. Run them against a local one if you can; otherwise say so and leave them to CI.
- [ ] Every `Verification` command exits `0`.

## Verification

```bash
dotnet build server/Nx.Host/Nx.Host.csproj -c Release
dotnet test tests/server/Nx.Application.Tests/Nx.Application.Tests.csproj -c Release --filter "Category!=Integration" --verbosity minimal
dotnet test tests/server/Nx.Host.Tests/Nx.Host.Tests.csproj -c Release --filter "Category!=Integration" --verbosity minimal
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
```

## Out of scope

- A schema change, the length of the session windows, the schedule of the pass, the clients.
