# 423 — A fault before the handler is answered and logged too

> **Type:** fix
> **Scope:** server
> **Depends on:** none
> **Declared paths:**
> - `server/Nx.Handlers/Middleware/**`, `server/Nx.Handlers/Internal/Logging.cs`
> - `server/Nx.Host/Composition/DispatchPipeline.cs`
> - `tests/server/Nx.Host.Tests/**`: only tests of the pipeline, and `CapturingLogger.cs`

## Findings

- Verified by reading: `HandlerFaultMiddleware` has order 110 and is the innermost middleware. An exception thrown by `OrganizationScopeMiddleware` (100) or `ProtocolGateMiddleware` (10) does not pass through it.
- Verified by reading: `OrganizationScopeMiddleware` reads the database through `RefreshPermissionsIfExpiredAsync` when a role assignment of the member has expired. If that read fails, the exception leaves the pipeline: the client gets no reply and waits for its own timeout, and Nalix logs `handler-error` without the exception (ppn-systems/nalix#1079).
- Verified by reading (Nalix 14.4.5): the terminal handler step catches what a handler throws, logs it, calls `WithErrorHandling` and replies FAIL. Only a cancellation of the running token is passed on. So `HandlerFaultMiddleware` sees almost nothing but the timeout of `TimeoutMiddleware`, answers it with `OpStatus.Fault`, and `TimeoutMiddleware` never sends its own TIMEOUT reply. Whether that is wanted is not written down anywhere.

## Tasks

1. An exception from any Nx middleware is logged once, with its type, stack trace, opcode and connection id and without personal data, and the client gets one reply with the sequence id of its request. Access is never granted by a fault: the handler does not run.
2. Prefer one boundary placed outside the Nx middlewares over a catch in each. Decide what is left for the innermost position; if nothing is, remove it.
3. A handler timeout ends in one defined reply. Compare what `RequestRejectionMapper` and the clients do with TIMEOUT and with `OpStatus.Fault`, choose the one that serves the user, and write the reason in the PR.
4. Cancellation of the connection itself stays silent: no reply and no error log.
5. `CapturingLogger` puts the time with milliseconds on each line; issue #243 needs it.

## Definition of done

- [ ] Tests over a real WebSocket connection, with a permission resolver that throws: one reply arrives well before the request timeout, one log entry holds the exception, the handler did not run. They fail on `master`.
- [ ] A test for the handler timeout and one for a handler that throws: exactly one reply each.
- [ ] Every `Verification` command exits `0`.

## Verification

```bash
dotnet build server/Nx.Host/Nx.Host.csproj -c Release
dotnet test tests/server/Nx.Host.Tests/Nx.Host.Tests.csproj -c Release --verbosity minimal
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
```

## Out of scope

- The cause of #243, the limits themselves, and any change in Nalix.
