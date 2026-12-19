# 144 — Fix the wall-clock time bomb in `StorageAndManagementTests`: `InMemoryChatStore` must use the same clock as the services under test

> **Type:** fix
> **Scope:** `tests/server` — the test double `InMemoryChatStore` and the tests that construct it. Test-only. No production, wire, contract, client, migration, composition-root, deploy or CI change.
> **Depends on:** nothing. Parallel prompts:
> - 140 (Facebook Page connect: omnichannel contracts/server/connector files, PR #195)
> - 142 (deploy: `.github/workflows/*`, `deploy/*`, `docs/deploy/*`, `scripts/*`, deployment architecture tests)
>
> No shared file (see Declared paths).
> **Branch:** `fix/144-in-memory-chat-store-requires-test-clock`
> **Migration:** none.
> **Contracts / wire:** none. `WireProtocol.Version` stays `1`.
> **Commit read:** `origin/master` (711cc4e). Every `path:line` below is `git show origin/master:<path>`; re-verify with `git grep -n <pattern> origin/master -- <paths>`.
> **Declared paths:**
> - `tests/server/Nx.Server.TestDoubles/InMemoryChatStore.cs`
> - `tests/server/Nx.Application.Tests/ChatConcurrentSendPublishOrderCharacterizationTests.cs`
> - `tests/server/Nx.Application.Tests/ChatReadVisibilityTests.cs`
> - `tests/server/Nx.Application.Tests/ChatRoomServiceTests.cs`
> - `tests/server/Nx.Application.Tests/ContactRelationshipLifecycleTests.cs`
> - `tests/server/Nx.Application.Tests/ContactRelationshipServiceTests.cs`
> - `tests/server/Nx.Application.Tests/ConversationLabelServiceTests.cs`
> - `tests/server/Nx.Application.Tests/InputCapsServiceTests.cs`
> - `tests/server/Nx.Application.Tests/MemberStatusBatchTests.cs`
> - `tests/server/Nx.Application.Tests/MemberTargetValidationCharacterizationTests.cs`
> - `tests/server/Nx.Application.Tests/RoomInvitationAcceptServiceTests.cs`
> - `tests/server/Nx.Application.Tests/RoomInvitationServiceTests.cs`
> - `tests/server/Nx.Application.Tests/RoomLifecycleRoundTripTests.cs`
> - `tests/server/Nx.Application.Tests/RoomSendPrecheckStatusTests.cs`
> - `tests/server/Nx.Application.Tests/StorageAndManagementTests.cs`
> - `tests/server/Nx.Application.Tests/StorageUploadBindingTests.cs`
> - `tests/server/Nx.Application.Tests/WireInputValidationTests.cs`
> - `tests/server/Nx.Host.Tests/ChatWebSocketIntegrationTests.cs`

## Context

Master turned red at about 2026-12-19 08:00 UTC, on both OSes and locally (issue #196):

- **Failing test:** `StorageAndManagementTests.RoomManagementService_ProfilePermissionsPreferencesBoardAndSearch_WorkEndToEnd`.
- **Assertion:** `Assert.Single() Failure: The collection was empty` at `tests/server/Nx.Application.Tests/StorageAndManagementTests.cs:215`.

This is a time bomb, not a flake. The sequence:

1. The test's services use `FakeTimeProvider` fixed at `2026-12-18T08:00Z` (`StorageAndManagementTests.cs:42`).
2. The test sets `disappearingSeconds: 86400` (`:177`).
3. So the sent message gets `ExpiresAt = 2026-12-19T08:00Z`, computed from the fake clock (`InMemoryChatStore.cs:370-372`).
4. The store itself was built with `new()` (`StorageAndManagementTests.cs:39`). Its visibility rule therefore uses `TimeProvider.System` (`InMemoryChatStore.cs:44`, the `IsVisible` checks at `:48`, `:499`, `:535`, `:625` and in `InMemoryChatStore.Management.cs:263,303`).
5. Since the real clock passed 2026-12-19 08:00 UTC, the search finds nothing.

The double's own comment (`InMemoryChatStore.cs:39`) says tests must pass the same clock they give the services. 16 other test files construct it without a clock and are latent time bombs of the same kind.

## Findings

- `InMemoryChatStore(TimeProvider? time = null)` defaults to `TimeProvider.System` (`InMemoryChatStore.cs:43-44`).
- These constructions pass no clock: each `new()` / `new InMemoryChatStore()` in the declared test files (run `git grep -n -E "new InMemoryChatStore\(\)|InMemoryChatStore [_a-zA-Z]+ = new\(\)" origin/master -- tests`). `ChatReadVisibilityTests.cs:41` is the one place that already passes `_time`.
- Production is consistent: `PostgresMessageSearchStore` evaluates expiry with SQL `now()`, and the services use `TimeProvider.System` in production, so both sides use the same clock. This prompt does not change production.

## Tasks

### 1. Make the clock mandatory

Change the constructor to `public InMemoryChatStore(TimeProvider time)`, with no default and `ArgumentNullException.ThrowIfNull(time)`. Update the XML doc to say: "Pass the same clock the services under test use; expiry visibility is evaluated with it."

### 2. Pass the right clock at every construction site

In each declared test file:
- If the test (class or method) already has a `TimeProvider` or `FakeTimeProvider` that it gives to the services, construct the store with that same instance. For field initialisers that cannot reference another instance field, move the construction into the constructor.
- If the services in that test use `TimeProvider.System` or no clock, pass `TimeProvider.System` explicitly. That keeps today's behaviour and makes the choice visible. Never pass a fresh `FakeTimeProvider` that differs from the services' clock.
- `StorageAndManagementTests`: construct with `_time`. After that, the search at `:205-215` must find the message, because the message expires 24 h after the fake "now" and the fake clock is not advanced before the search.

### 3. Regression guard

Add one test in `StorageAndManagementTests.cs` that pins the expiry boundary on the fake clock:
1. In a room with `disappearingSeconds: 86400`, send a message and assert that search finds it.
2. Advance `_time` by `86400 s - 1 ms`; it is still found.
3. Advance another 2 ms; it is no longer found.

This proves expiry follows the injected clock in both directions.

## Constraints

- Test-only. No file outside Declared paths.
- Do not weaken, skip or delete any assertion. Do not shift a fake start date to "later" as the fix: the fix is the shared clock.
- No `Thread.Sleep`, no `Task.Delay` and no real-clock reads in the changed tests.
- Build and test sequentially, targeting `.csproj` paths, with `-p:EnableSourceLink=false -p:EnableSourceControlManagerQueries=false`.

## Definition of done

1. `InMemoryChatStore` has no parameterless constructor and no `TimeProvider.System` default (`git grep -n "time ?? TimeProvider.System" -- tests` returns nothing).
2. Every construction site in the declared files passes the services' clock, or `TimeProvider.System` explicitly where the services use the system clock.
3. `RoomManagementService_ProfilePermissionsPreferencesBoardAndSearch_WorkEndToEnd` passes. The new boundary test passes.
4. These all pass, with `Passed!` in CI on Linux and Windows:
   - `tests/server/Nx.Application.Tests/Nx.Application.Tests.csproj`
   - `tests/server/Nx.Host.Tests/Nx.Host.Tests.csproj`
   - `tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj`
5. The PR body says `Fixes #196`. The executor closes issue #196 after CI is green.

## Verification

```bash
dotnet build tests/server/Nx.Application.Tests/Nx.Application.Tests.csproj -c Release -p:EnableSourceLink=false -p:EnableSourceControlManagerQueries=false
dotnet test tests/server/Nx.Application.Tests/Nx.Application.Tests.csproj -c Release --no-build -p:EnableSourceLink=false -p:EnableSourceControlManagerQueries=false
dotnet test tests/server/Nx.Host.Tests/Nx.Host.Tests.csproj -c Release -p:EnableSourceLink=false -p:EnableSourceControlManagerQueries=false
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release -p:EnableSourceLink=false -p:EnableSourceControlManagerQueries=false
```

## Out of scope

- Production stores or services.
- Other test doubles. If another double has the same `TimeProvider.System` default, list it in the PR body as a follow-up and do not change it.
