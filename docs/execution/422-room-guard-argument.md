# 422 — The room guard asks only for what it reads

> **Type:** refactor
> **Scope:** chat
> **Depends on:** none (PR #529 is merged)
> **Declared paths:**
> - `server/Nx.Application/Chat/**`
> - `server/Nx.Application/Storage/StorageService.cs`
> - the composition of these services in `server/Nx.Host/**`, only for constructor arguments
> - `tests/server/**`: only constructor calls and `RoomActorGuardTests.cs`, `ChatReadPathCostIntegrationTests.cs`

## Findings

- Verified: since #529 `CallerRoomAccessGuard.RequireRoomActorAsync` and `RequireRoomMemberAsync` read the caller together with the room, and take an `IMemberDirectoryReader` that they only null-check. The comment in the method says so.
- Verified: ten chat services and `StorageService` pass it. Some of them hold the field for nothing else; that is not counted here.

## Tasks

1. Remove the argument from both methods and the comment that excuses it. `RequireActiveCallerAsync` really reads the directory and keeps it.
2. In every service that then has no use for its member directory, remove the field and the constructor argument, and correct the composition and the tests.
3. Nothing else changes: same statuses, same number of reads.

## Definition of done

- [ ] No unused constructor argument is left in the touched services.
- [ ] No test is weakened. A test that only proved the null check goes.
- [ ] Every `Verification` command exits `0`. Without Docker add `--filter "Category!=Integration"` and say so.

## Verification

```bash
dotnet build server/Nx.Host/Nx.Host.csproj -c Release
dotnet test tests/server/Nx.Application.Tests/Nx.Application.Tests.csproj -c Release --verbosity minimal
dotnet test tests/server/Nx.Host.Tests/Nx.Host.Tests.csproj -c Release --verbosity minimal
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
```

## Out of scope

- The SQL behind the guard and the services of `server/Nx.Application/Omnichannel`.
