# 436 — An open connection keeps its session alive, and ends when the session does

> **Type:** fix
> **Scope:** server
> **Depends on:** PR #570 (merged): a device whose session has expired gets no push
> **Declared paths:**
> - `server/Nx.Host/Internal/**`, `server/Nx.Host/Composition/**`, `server/Nx.Host/Startup.cs`, and one new folder under `server/Nx.Host/` for the worker
> - `server/Nx.Handlers/Session/**`, `server/Nx.Handlers/Realtime/SessionRealtimeControl.cs`, `server/Nx.Handlers/Identity/IdentityHandlers.cs`
> - `server/Nx.Application/Identity/**`, `server/Nx.Abstractions/Persistence/Identity/**`, `server/Nx.Abstractions/Realtime/**`, `server/Nx.Abstractions/Identity/**`
> - `server/Nx.Infrastructure/Persistence/Identity/**`
> - `tests/server/**`

## Findings

Verified by reading; start with failing tests.

- `DeviceSessionRecord` gives a session 30 days idle and 90 days absolute lifetime. The expiry is read and moved only in `SessionResumeFlow`, that is when a connection signs in or resumes.
- A connection that stays open, such as a desktop client in the office, never resumes. After 30 days its session is expired in the database while the member works with it: its pushes stop (PR #570), the retention sweep can remove the session, and the next reconnect asks for a password.
- The other way round, an open connection stays authenticated after the absolute lifetime, for as long as it stays open. Nothing on the server ends it.

## Tasks

1. An open, signed-in connection counts as use of its session: its idle expiry moves on, clamped to the absolute one, long before it is reached.
2. When a session reaches its end, by the absolute lifetime or because its row is revoked, expired or gone, its open connections end within one interval. The client must then reach the sign-in screen by its normal path: a resume of such a session already answers `SessionExpired`. Prefer that over a new wire value; check what the client does when the server just closes the connection, and that it does not loop.
3. One periodic pass per host, in the style of the existing workers, over the connections this host holds: tenant-scoped, one batched statement per organization, no query per connection, nothing written for a session whose expiry was moved recently. A failing organization does not stop the others. A session with several connections is handled once.
4. A resume, a sign-out or a revocation that runs at the same moment wins: the pass never extends a revoked or expired session and never closes a connection that has just signed in again with another session.
5. Choose the interval so that it is cheap (hours, not seconds) and say why. No new environment variable.

## Definition of done

- [ ] Tests with a fake clock: a connection open for more than 30 days keeps its session and its pushes; at 90 days it is closed; a revoked or removed session closes its connection; each fails without the change.
- [ ] Two organizations: a pass for one never reads or changes sessions of the other, under the runtime role.
- [ ] A test for the race with a revocation between reading and writing.
- [ ] A count of statements: it depends on the number of organizations with connections, not on the number of connections.
- [ ] Every `Verification` command exits `0`; say what could not run without Docker.

## Verification

```bash
dotnet build server/Nx.Host/Nx.Host.csproj -c Release
dotnet publish server/Nx.Host/Nx.Host.csproj -c Release -r linux-x64
dotnet test tests/server/Nx.Application.Tests/Nx.Application.Tests.csproj -c Release --verbosity minimal
dotnet test tests/server/Nx.Host.Tests/Nx.Host.Tests.csproj -c Release --verbosity minimal
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
```

The publish must print no line with "will always throw".

## Out of scope

- The lifetimes themselves, client changes, the wire protocol. `OrganizationScopeMiddleware` and `DispatchPipeline` change in PR #576: keep edits away from them, or merge it first.
