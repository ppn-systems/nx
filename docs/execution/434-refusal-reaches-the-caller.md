# 434 — A refused request is told so at once, and faults log no message text

> **Type:** fix
> **Scope:** server, socket
> **Depends on:** none
> **Declared paths:**
> - `server/Nx.Handlers/Middleware/**`, `server/Nx.Handlers/Internal/**`
> - `server/Nx.Host/Composition/DispatchPipeline.cs`, `server/Nx.Host/Internal/Logging.cs`
> - `socket/Nx.Socket/**`
> - `tests/server/Nx.Application.Tests/**`, `tests/server/Nx.Host.Tests/**`, `tests/socket/Nx.Socket.Tests/**`

## Findings

Verified by reading; reproduce the first with a real client and host before the fix.

1. `OrganizationScopeMiddleware` answers a missing sign-in or a missing permission with a `MutationResult`. A request that waits for another reply type ignores it (`PipelineFaultMiddleware` says so in its comment and sends a `FAIL` directive with the request's sequence id for that reason). So a member whose permission was withdrawn waits for the full client timeout on every typed request and then sees a connection problem, not "not allowed". `RequestRejectionMapper` already maps `UNAUTHENTICATED` to Unauthorized and `UNAUTHORIZED`/`FORBIDDEN` to Forbidden.
2. `DispatchPipeline` logs what a handler throws through `DispatchFault` with the exception object, so its message reaches the log. A message is free text and can quote personal data (D17); `PipelineFaultMiddleware` leaves it out on purpose. The line also has no connection id.

## Tasks

1. Every refusal of `OrganizationScopeMiddleware` ends the waiting call at once with the right status, whatever reply type it waits for. Look at how Nalix `PermissionMiddleware` answers a level refusal, so that one refusal has one shape.
2. A caller that waits for a `MutationResult` still ends up with the same `OpStatus` as today. Find every caller that reads Forbidden or Unauthorized from the returned status, and make sure none of them now gets an exception it does not handle. Retry rules must not repeat a refusal.
3. Check what an Unauthorized answer does to the session in the client (sign-out, reconnect), and keep that as it is for mutations; for typed requests, choose deliberately and say so in the PR.
4. Log a handler's fault by exception types and stack traces only, through one shared description with `PipelineFaultMiddleware`. Add the connection id if the hook gives a way to it; if not, say so in the PR.

## Definition of done

- [ ] End-to-end tests over the real socket client: a typed request and a mutation, each without a principal and without the permission, end well under the client timeout with the right status. The typed ones fail without the change.
- [ ] A test that a handler's exception message is not in the log line; it fails without the change.
- [ ] No packet, opcode or golden file changes.
- [ ] Every `Verification` command exits `0`; say what could not run without PostgreSQL.

## Verification

```bash
dotnet build server/Nx.Host/Nx.Host.csproj -c Release
dotnet test tests/server/Nx.Application.Tests/Nx.Application.Tests.csproj -c Release --verbosity minimal
dotnet test tests/socket/Nx.Socket.Tests/Nx.Socket.Tests.csproj -c Release --verbosity minimal
dotnet test tests/app/Nx.UI.Tests/Nx.UI.Tests.csproj -c Release --verbosity minimal
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
```

Also run the `Nx.Host.Tests` classes you touch.

## Out of scope

- `ui/`, `app/`, `wasm/`: if a caller there needs a change, open a `blocked` issue that names it.
