# 286 — Deflake the media-cache idle-eviction test and the Vietnamese fold allocation test

> **Type:** fix
> **Scope:** `ui/storage` (media disk cache startup-sweep seam), `tests/app`
> **Depends on:** none (282 owns `ILocalWorkspaceStore`/`LocalStore`/`SocketWorkspace*` tests; 284 owns `wasm/`; 285 owns server chat persistence; none touches the files below)
> **Declared paths:**
> - `ui/Nx.UI.Storage/MediaDiskCache.cs`
> - `tests/app/Nx.UI.Tests/MediaDiskCacheEvictionTests.cs`
> - `tests/app/Nx.UI.Tests/VietnameseTextFolderTests.cs`

## Context

Two tests failed intermittently in CI on 2026-12-20 and passed on re-run: `MediaDiskCacheEvictionTests.Sweep_IdleBeyondMaxAge_Deleted_ReadRefreshesAge` (GitHub Actions run 50627690838 attempt 1, `windows-latest` only, PR #372, `Build & Test (windows-latest)`, log line `MediaDiskCacheEvictionTests.cs:line 98`, `Assert.True()` Expected True / Actual False) and `VietnameseTextFolderTests.Fold_AsciiAlreadyFolded_ReturnsSameInstanceWithoutAllocating` (PR #374, run 50628978217 attempt 1, `Test (light)`, `VietnameseTextFolderTests.cs:line 57`, `Expected: 0 / Actual: 7800`). Both are nondeterminism in the test setup, not in the behaviour they prove. A flaky gate trains people to re-run CI, so fix them by removing the nondeterminism, never by retrying, skipping, widening thresholds or excluding via `[Trait]` (`testing`, `do-not-do`). The fix for test 1 needs one tiny `internal` seam in production code; test 2 is test-only. No wire, schema, localization or `WorkspaceViewModel`/`SocketWorkspaceSession` change.

## Findings

- Verified: the failing assertion is `Assert.True(File.Exists(cache.GetPath(read)))`, i.e. the file that `TryReadAsync` is supposed to have refreshed was deleted by the sweep — `tests/app/Nx.UI.Tests/MediaDiskCacheEvictionTests.cs:83-99`; CI log line 98.
- Verified: the test writes both files with `WriteAsync` (`MediaDiskCacheEvictionTests.cs:87-88`), then back-dates both to 31 days (`:90-92`), then reads `read` (which touches it) and runs `SweepAsync` (`:94-96`).
- Verified: `WriteAsync` and `Contains` both call `StartStartupSweep()` (`ui/Nx.UI.Storage/MediaDiskCache.cs:101`, `:169`), which fires `Task.Run(this.StartupSweepAsync)` exactly once per instance and discards the task (`:445-451`, `:454-464`). It runs `SweepAsync` on a thread-pool thread with no way for a caller to await it.
- Verified: `SweepCore` deletes any object file with `now - file.LastWriteTimeUtc > _maxAge` (`MediaDiskCache.cs:295`), and `Touch` (the "read refreshes age" step) is only applied inside `TryReadAsync` (`:160`, `:396-414`). So if the fire-and-forget startup sweep enumerates the directory after the test back-dates `read` (`:92`) but before `TryReadAsync` touches it (`:94`), it legitimately deletes `read`. That interleaving is a pure scheduling race; it is far more likely on a loaded Windows runner where the pool thread is delayed (this test took 355 ms in the failing run).
- Verified (refutes the NTFS hypothesis): eviction and the LRU stamp use last-WRITE time (`File.GetLastWriteTimeUtc` / `SetLastWriteTimeUtc`, `MediaDiskCache.cs:219`, `:281`, `:295`, `:318`, `:401-403`), never last-access time, and the clock is the injected `TimeProvider` (`:272`, `:400`). There is no production bug in the age logic; do not change it.
- Verified: in the failing Vietnamese run the delta was 7800 bytes over 1000 iterations of `Fold` + `ContainsPrefolded` (CI log). 7800 is not a multiple of 1000 (a real per-call allocation would be at least 24 B x 1000) and is below one 8 KB allocation quantum, so the code under test did not allocate per call. Reading the code confirms the folded-ASCII path returns the input instance and `Contains(..., StringComparison.Ordinal)` allocates nothing — `ui/Nx.UI.Core/Text/VietnameseTextFolder.cs:19-29`, `:67-72`, `:74-112`.
- Verified: the measuring loop lives inline in the `[Fact]` method (`tests/app/Nx.UI.Tests/VietnameseTextFolderTests.cs:43-58`) with a single warm-up call (`:48-49`), so the measured thread executes a tier-0 method containing a 1000-iteration back-edge loop. 1000 iterations is the default on-stack-replacement patchpoint threshold, so the loop can trigger a synchronous OSR/tier-up JIT on the measuring thread inside the measured window.
- Suspected (cannot be reproduced without the CI runner): the 7.8 KB is runtime/JIT work attributed to the measuring thread (OSR transition of the test method, or a lazily initialised runtime helper) rather than code under test. Check: after the fix, the measured window contains only a call to an already-JIT'ed, fully optimized `static` helper. If the failure ever recurs with that shape, treat it as a new finding and open a follow-up, do not widen the threshold.
- Verified: sibling allocation tests use the same `GetAllocatedBytesForCurrentThread` approach with 10 warm-up iterations (`tests/satellites/Nx.Sidecar.Tests/MessengerSignatureVerifierTests.cs:76-90`) or none (`tests/contracts/Nx.Contracts.Tests/WireBoundsTests.cs:57-70`); they are out of scope here.
- Verified: `ui/Nx.UI.Storage/Nx.UI.Storage.csproj:9` already grants `InternalsVisibleTo Nx.UI.Tests`; `MediaDiskCacheTests.cs:18,118` pins only the PUBLIC member names (`GetMembers(BindingFlags.Public ...)`), so an `internal` member does not disturb it. `Cache_HasNoWipeApi_SignOutKeepsFiles` forbids public names containing Delete/Clear/Wipe/Purge; the new member must not be public.

## Tasks

1. **Production seam, `ui/Nx.UI.Storage/MediaDiskCache.cs`.** Add `private volatile Task _startupSweep = Task.CompletedTask;`. In `StartStartupSweep()` assign `_startupSweep = Task.Run(this.StartupSweepAsync);` inside the existing `CompareExchange` guard (still fire-and-forget for production callers). Add `internal Task WhenStartupSweepCompletedAsync() => _startupSweep;` with a one-line XML doc ("Test seam: completes when the one-time startup sweep started by the first `Contains`/`WriteAsync` has finished; `CompletedTask` if none started"). `StartupSweepAsync` already swallows exceptions, so awaiting it never throws. No public API change, no behaviour change.
2. **Fix test 1, `MediaDiskCacheEvictionTests.cs`.** In `Sweep_IdleBeyondMaxAge_Deleted_ReadRefreshesAge`, immediately after the two `WriteAsync` calls and BEFORE the `SetLastWriteTimeUtc` calls, add `await cache.WhenStartupSweepCompletedAsync();` with a comment: the startup sweep must have finished on the fresh files so it cannot observe the back-dated state. Keep every assertion and the 30-day/31-day values unchanged; the test must still prove "stale idle file deleted, read file survives because the read refreshed it". Do NOT touch the other tests in this class.
3. **New regression test locking the seam, same file:** `StartupSweep_OnFirstContains_EvictsPreExistingIdleFile`. Using `NewCache(maxAge: TimeSpan.FromDays(30))` write one object, back-date it 31 days with `File.SetLastWriteTimeUtc`, then create a SECOND cache instance via `NewCache(maxAge: TimeSpan.FromDays(30))` (fresh `_startupSweepStarted`), call `second.Contains(Guid.CreateVersion7())` (any id), `await second.WhenStartupSweepCompletedAsync()`, and assert `Assert.False(File.Exists(first.GetPath(id)))`. This proves the startup sweep still runs and is awaitable without an explicit `SweepAsync` call.
4. **Fix test 2, `VietnameseTextFolderTests.cs`, `Fold_AsciiAlreadyFolded_ReturnsSameInstanceWithoutAllocating`.** Keep `Assert.Same(folded, VietnameseTextFolder.Fold(folded))` and the exact `Assert.Equal(0L, ...)` (threshold stays zero). Move the measured work into a private `[MethodImpl(MethodImplOptions.NoInlining | MethodImplOptions.AggressiveOptimization)] private static long MeasureAllocatedBytes(string folded, int iterations)` that does `long before = GC.GetAllocatedBytesForCurrentThread(); for (...) { _ = VietnameseTextFolder.Fold(folded); _ = VietnameseTextFolder.ContainsPrefolded(folded, "van"); } return GC.GetAllocatedBytesForCurrentThread() - before;`. `AggressiveOptimization` means the helper is jitted fully optimized on first call: no tier-0 body, no OSR patchpoint, no call counting inside the measured window. In the test: call `_ = MeasureAllocatedBytes(folded, 200);` once as warm-up (JITs the helper and the callees outside the window), then `Assert.Equal(0L, MeasureAllocatedBytes(folded, 1000));`. Add `using System.Runtime.CompilerServices;`. No retry loop, no minimum-of-N, no tolerance.
5. Run the verification commands sequentially. Run the two touched classes at least 5 times each locally (`--filter "FullyQualifiedName~MediaDiskCacheEvictionTests"` and `--filter "FullyQualifiedName~VietnameseTextFolderTests"`) and report that all runs passed.

## Constraints

- `testing`: tests must be deterministic; no `Thread.Sleep`, no retries, no `[Fact(Skip=...)]`, no `[Trait]` exclusion, no widened byte threshold, no weakened assertion. `do-not-do`: no new per-file line-count pins; no new architecture test is needed because the change is a seam plus behaviour tests.
- `csharp-aot`: 2-line PPN Systems Apache-2.0 header kept, explicit types (no `var`), `this.` on instance members and underscore-prefixed private fields as the file already uses them; the new field/method follow the existing style of `MediaDiskCache`.
- Most plausible wrong fixes: (a) sleeping or polling in the test until the startup sweep "should" be done — still a race; (b) making the startup sweep synchronous or removing it — changes production startup behaviour and the bounded-cache guarantee from prompt 93; (c) switching eviction to last-access time or adding a Windows-specific branch — the code already uses last-write time and the root cause is the race, not NTFS; (d) raising the allocation threshold (e.g. `< 8192`) — would stop detecting a real 24-byte-per-call regression; (e) marking `VietnameseTextFolder.Fold`/`ContainsPrefolded` `AggressiveOptimization` in production to satisfy the test — hurts PGO and is out of scope.
- Do not change the public surface of `MediaDiskCache` (`MediaDiskCacheTests.s_expectedSurface`) and do not add any public member whose name contains Delete/Clear/Wipe/Purge.
- Logout/sign-out must not delete local data: untouched. Do not edit `wasm/Nx.Web.ViewModels/Text/VietnameseText.cs` or its tests (284 owns them); this prompt only edits the `Nx.UI.Tests` Vietnamese test.
- Stay strictly inside `Declared paths`; any required edit outside them is a blocker issue, not an ad-hoc change. Merge with `git merge origin/master` if the base moves.

## Definition of done

- [ ] `MediaDiskCache.WhenStartupSweepCompletedAsync()` exists as `internal`, returns the task created by the single `Task.Run` in `StartStartupSweep()`, and `MediaDiskCacheTests.<surface test>` (public member names) still passes unchanged.
- [ ] `MediaDiskCacheEvictionTests.Sweep_IdleBeyondMaxAge_Deleted_ReadRefreshesAge` awaits the startup sweep before back-dating and still asserts `File.Exists(stale) == false` and `File.Exists(read) == true`; it passes 5 consecutive local runs.
- [ ] `MediaDiskCacheEvictionTests.StartupSweep_OnFirstContains_EvictsPreExistingIdleFile` passes and fails if `StartStartupSweep()` stops running the sweep.
- [ ] `VietnameseTextFolderTests.Fold_AsciiAlreadyFolded_ReturnsSameInstanceWithoutAllocating` still asserts `Assert.Same(folded, Fold(folded))` and an allocated-bytes delta of exactly `0L` over 1000 iterations, measured inside a `NoInlining | AggressiveOptimization` static helper after a 200-iteration warm-up; passes 5 consecutive local runs.
- [ ] `git diff --name-only origin/master` lists only the three Declared paths.
- [ ] All verification commands exit `0` with `0 Warning(s), 0 Error(s)`.

## Verification

```pwsh
# Run sequentially — never run dotnet build/test in parallel, and target .csproj directly:
dotnet build ui/Nx.UI.Storage/Nx.UI.Storage.csproj -c Release
dotnet test tests/app/Nx.UI.Tests/Nx.UI.Tests.csproj -c Release --filter "FullyQualifiedName~MediaDiskCache" --verbosity minimal
dotnet test tests/app/Nx.UI.Tests/Nx.UI.Tests.csproj -c Release --filter "FullyQualifiedName~VietnameseTextFolderTests" --verbosity minimal
dotnet test tests/app/Nx.UI.Tests/Nx.UI.Tests.csproj -c Release --verbosity minimal
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
```

## Out of scope

- Any other allocation-measuring test (`WireBoundsTests`, `MessengerSignatureVerifierTests`, `NotificationPayloadTests`, `MessengerWebhookBodyReaderTests`): no failures observed; do not pre-emptively rewrite them.
- Changing eviction semantics, the touch interval, the recent-write grace, or adding access-time handling.
- `MediaDiskCacheTests.cs` and the other tests in `MediaDiskCacheEvictionTests` (`Sweep_OverCap_...`, `Sweep_DoesNotThrowWhenFileIsOpenForRead_Windows`, etc.): they do not depend on the interleaving that failed; leave them as is.
- Anything under `wasm/`, `ui/Nx.UI.Storage` LocalStore/`ILocalWorkspaceStore`, `app/Nx.Shell/Services`, server chat persistence (in-flight prompts 282, 284, 285).
