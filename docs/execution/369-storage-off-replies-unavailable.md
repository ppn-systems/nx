# 369 — Storage requests get a reply when file storage is off

> **Type:** fix
> **Scope:** `server/storage`
> **Depends on:** none
> **Declared paths:**
> - `server/Nx.Application/Storage/UnavailableStorageService.cs`
> - `server/Nx.Host/Composition/StorageComposition.cs`
> - `server/Nx.Host/Composition/StorageServices.cs`
> - `tests/server/Nx.Application.Tests/UnavailableStorageServiceTests.cs`
> - `tests/server/Nx.Host.Tests/StorageUnavailableWebSocketTests.cs`

## Context

The owner wants a missing secret to switch off only its own feature. Prompt 355 lets a server start without file storage. A client that then sends a file gets no reply at all and waits ten seconds for a timeout. Reported in issue 478.

## Findings

- Verified: `StorageComposition.Create` leaves the storage service `null` when there is no ticket secret outside Development, and `HandlerRegistration.MapStorage` maps `StorageHandlers` only when it is not `null`. The three storage opcodes then have no handler.
- Verified: issue 478 measured the upload request ending with a `TimeoutException` after ten seconds.
- Verified: `UnavailableStoredObjectInspector` already follows the fail-closed "unavailable" pattern in `Nx.Application.Storage`.
- Verified: `OpStatus.Unavailable` exists, and `WorkspaceObjectTransferService` returns any status that is not `Ok` to its caller without starting a transfer.
- Suspected: `StorageServices.Service` has the concrete type `StorageService?`. Confirm that no consumer needs more than `IStorageService`.

## Tasks

1. Add `UnavailableStorageService : IStorageService`. Every method returns `OpStatus.Unavailable` with empty ids, URL and ticket, and touches no store.
2. `StorageComposition` uses it when there is no signer. `StorageServices.Service` becomes a non-null `IStorageService`. The existing warning log stays.
3. Tests: `UnavailableStorageServiceTests` for the three methods; `StorageUnavailableWebSocketTests` signs in to a Host composed with the unavailable service and asserts that upload, complete and download each reply with `Unavailable`, and that an unauthenticated request still gets `Unauthorized`.

## Constraints

- `identity-and-deployment`, `nalix-core`, `csharp-aot`, `testing`, `do-not-do`.
- Fail closed: never fall back to a default ticket secret outside Development, and never return a ticket.
- Plausible wrong fixes: shortening the client timeout; making `StorageHandlers` accept a null service.
- Do not edit `HandlerRegistration.cs`; prompt 367 is changing it, and no change is needed there.
- Stay strictly inside `Declared paths`; any required edit outside them is a blocker issue, not an ad-hoc change.

## Definition of done

- [ ] With no ticket secret in Production, the three storage requests reply with `OpStatus.Unavailable` instead of timing out.
- [ ] With a ticket secret, behaviour is unchanged and the existing storage tests pass.
- [ ] The tests of task 3 pass.
- [ ] The PR body says `Closes #478`.
- [ ] Every `Verification` command exits `0` with `0 Warning(s), 0 Error(s)`.

## Verification

```pwsh
dotnet build server/Nx.Host/Nx.Host.csproj -c Release
dotnet test tests/server/Nx.Application.Tests/Nx.Application.Tests.csproj -c Release --verbosity minimal
dotnet test tests/server/Nx.Host.Tests/Nx.Host.Tests.csproj -c Release --verbosity minimal
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
```

## Out of scope

- Hiding the attach button in the clients, new texts, and the Sidecar.
