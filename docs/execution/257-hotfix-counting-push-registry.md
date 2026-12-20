# 257 — Hotfix: master test build — CountingPushRegistry misses InvalidateDevicesForSessionsAsync

> **Declared paths:**
> - `tests/server/Nx.Application.Tests/MemberAdminServiceTests.cs`

## Context

Master (4b0d1eb3) does not compile `tests/server/Nx.Application.Tests`: PR #330 (prompt 246) added `IPushDeviceRegistry.InvalidateDevicesForSessionsAsync(OrganizationId, IReadOnlyCollection<DeviceSessionId>, CancellationToken)` (`server/Nx.Abstractions/Persistence/Push/IPushDeviceRegistry.cs:32`), and PR #326 (prompt 243) independently added the test double `MemberAdminServiceTests.CountingPushRegistry` (`tests/server/Nx.Application.Tests/MemberAdminServiceTests.cs:~442`), which implements the interface without that member. Each PR was green alone; together they break `Test (app)` and `Build & Test (windows-latest)` for every open PR (issue #340).

## Tasks

1. In `CountingPushRegistry`, implement `InvalidateDevicesForSessionsAsync` by delegating to `this.Inner.InvalidateDevicesForSessionsAsync(...)` and counting the call in a new `public int ForSessionsCalls { get; private set; }` property, mirroring `ForSessionCalls`.
2. Do not change any assertion in the file. Do not add a default interface member to `IPushDeviceRegistry` (coordinator rule: implement in every implementation).
3. Open the PR with `Fixes #340` in the body.

## Definition of done

- [ ] `dotnet build tests/server/Nx.Application.Tests/Nx.Application.Tests.csproj` exits 0 with 0 warnings, 0 errors.
- [ ] `dotnet test tests/server/Nx.Application.Tests/Nx.Application.Tests.csproj --filter FullyQualifiedName~MemberAdminServiceTests` passes (Testcontainers-free).
- [ ] CI `Test (app)` and `Build & Test (windows-latest)` are green.

## Verification

```pwsh
dotnet build tests/server/Nx.Application.Tests/Nx.Application.Tests.csproj
dotnet test tests/server/Nx.Application.Tests/Nx.Application.Tests.csproj --filter FullyQualifiedName~MemberAdminServiceTests
```

## Out of scope

Everything else.
