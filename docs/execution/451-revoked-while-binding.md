# 451 — A session revoked while its connection binds is closed at once

> **Type:** fix
> **Scope:** server
> **Depends on:** nothing (PR #591 is on `master`)
> **Declared paths:**
> - `server/Nx.Handlers/Identity/**`, `server/Nx.Handlers/Session/**`, `server/Nx.Handlers/Realtime/**`
> - `server/Nx.Abstractions/Realtime/**`, `server/Nx.Abstractions/Identity/**`
> - `server/Nx.Host/Composition/**`
> - `tests/server/Nx.Host.Tests/**`, `tests/server/Nx.Application.Tests/**`, `tests/server/Nx.Server.TestDoubles/**`

## Findings

Reported by the review of #591, older than that PR; read in the code, not reproduced. Start with a failing test.

- `IdentityHandlers` calls the sign-in or resume service, which commits the session and then resolves the permissions, and binds the connection afterwards (`BindAuthenticatedConnectionAsync`).
- `SessionRealtimeControl.DisconnectDeviceSessionAsync` closes the connections the registry finds for a session. A disable, a password reset, an own password change, a sign-out of the device or an erasure that commits and disconnects before the bind finds none.
- The connection is then bound to a revoked session and works until `OpenSessionPass` runs, up to one hour. A disabled member keeps reading and sending for that long.
- `NotifyMemberPermissionsChangedAsync` updates the bound connections in the same way: a role taken away inside the gap may stay in force on that connection. Check it, and fix it here if it is the same gap.

## Tasks

1. Close the gap for sign-in and for resume, whatever ended the session. One organization lives on one node (D8), so knowing it in memory is allowed; reading the database after the bind is allowed too. Choose, and say in the PR what it costs when hundreds of clients resume at once after a restart (`ResumeStormWebSocketIntegrationTests`).
2. Whatever is remembered in memory is bounded in number and in time, and is kept per organization (D9).
3. The client gets the same notice and the same close as for a session revoked while connected. It never gets an "Ok" with a token for a session that is already over.
4. `OpenSessionPass` stays as the safety net.

## Definition of done

- [ ] Tests, each failing on `master`: a disable, a reset and a revoked device landing between the commit of the session and the bind, for sign-in and for resume. Order them with signals, not with time.
- [ ] A test that a session of one organization or device never closes that of another.
- [ ] The normal sign-in and resume make no more round trips to PostgreSQL than before, or the PR gives the number and the reason.
- [ ] No deadlock with the authentication gate: a test in which the revocation runs while the gate is held.
- [ ] Every `Verification` command exits `0`; what needs Docker is named in the PR.

## Verification

```bash
dotnet build server/Nx.Host/Nx.Host.csproj -c Release
dotnet test tests/server/Nx.Host.Tests/Nx.Host.Tests.csproj -c Release --filter "Category!=Integration" --verbosity minimal
dotnet test tests/server/Nx.Application.Tests/Nx.Application.Tests.csproj -c Release --filter "Category!=Integration" --verbosity minimal
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
```

## Out of scope

- `server/Nx.Application/Identity/**` and the password change itself (prompt 450), clients, contracts, migrations.
