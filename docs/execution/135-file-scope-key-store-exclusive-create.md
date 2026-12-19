# 135 — Make `FileScopeKeyStore` key creation provably exclusive and reproduce the create-once race deterministically

> **Type:** fix
> **Scope:** `ui/storage` — `FileScopeKeyStore` (creation path only) and its unit tests. No wire, contract, migration, server, satellite, app-head or CI change.
> **Depends on:** 91 (merged: introduced the read-then-create-new design and `AbsentKey_CreatesOnce_UnderRace`). Not blocked by any running prompt.
> **Branch:** `fix/135-file-scope-key-store-exclusive-create`
> **Migration:** none. **Contracts / wire:** none (`WireProtocol.Version` unchanged, no golden manifest touched). **New packages:** none.
> **Commit read:** `origin/master` after `git fetch origin master`. Every `path:line` below is `git show origin/master:<path>`; the working tree is shared and not at master, so re-verify with `git grep -n <pattern> origin/master -- <paths>`.
> **Evidence:** CI run `https://github.com/ppn-systems/nx/actions/runs/50450532554`, job `155667461260` (`Test (light)`, Linux): `FileScopeKeyStoreTests.AbsentKey_CreatesOnce_UnderRace [FAIL]` with `Assert.Equal() Failure: Collections differ` at `FileScopeKeyStoreTests.cs:137` (`Expected: [65, 70, 75, 131, 99, ···]`, `Actual: [194, 97, 41, 124, 37, ···]`), on a PR that did not touch this area. 851 other tests in the same project passed.
> **Declared paths:**
> - `ui/Nx.UI.Storage/LocalStore/FileScopeKeyStore.cs`
> - `tests/app/Nx.UI.Tests/FileScopeKeyStoreTests.cs`
>
> Disjoint from the prompts running now: 127 (`contracts/Nx.Contracts.Omnichannel`, omnichannel handlers, client Omnichannel files, golden manifests), 128 (`contracts/Nx.Contracts.Chat`, chat handlers, `SocketSession.Chat*`, client chat session files, golden manifests), 133 (`satellites/Nx.Sidecar`, new server Omnichannel persistence files, migrations), 134 (`deploy/`, `docs/deploy`, `.github/workflows/deploy.yml`, `Nx.Connector.Messenger` options). This prompt touches only the two files above under `ui/Nx.UI.Storage/LocalStore/` and `tests/app/Nx.UI.Tests/`; none of those prompts lists a `ui/`, `app/` or `tests/app/` path. Prompt 119 (CI) mentions this flake as item H of its analysis but only edits `.github/**`, so it does not conflict.

## Context

The client encrypts its local SQLite store and media disk cache with a per-scope 32-byte key kept in `scopes/<scopeKey>/db.key` (`FileScopeKeyStore`). Logout must never delete local data, so a key that is created twice with the second silently replacing the first would make everything encrypted with the first key permanently unreadable: a data-loss bug, not just a flaky test. The test `AbsentKey_CreatesOnce_UnderRace` exists precisely to prove that two store instances racing on an absent key agree on one key, and it failed once on Linux CI with two different keys. Two different 32-byte keys returned with no exception means two creators both believed they had published the key; either production allows that, or the test observed something production does not do. This prompt finds out which with a deterministic reproduction, then fixes the root cause without weakening the test. `AGENTS.md`: Native AOT, warnings as errors, no reflection; `System.Security.Cryptography` is forbidden only in `server/` (client already uses it).

## Findings

- Verified: creation path is `read -> (absent) -> generate -> write unique temp (FileMode.CreateNew) -> File.Move(temp, path, overwrite: false) -> on IOException with File.Exists(path) return null and re-read` in a 4-round loop — `ui/Nx.UI.Storage/LocalStore/FileScopeKeyStore.cs:46-67` (loop), `:117-177` (`TryCreateAsync`, move at `:156`, loser branch at `:158-163`). The only thing that makes two concurrent creators safe is that `File.Move(..., overwrite: false)` is exclusive (fails for the second mover).
- Verified: the test starts two instances with `Task.Run` and `Task.WhenAll`, then asserts `keys[0] == keys[1]` (`tests/app/Nx.UI.Tests/FileScopeKeyStoreTests.cs:126-140`, failing assert at `:137`), file bytes equal `keys[0]` (`:138`), and no `*.tmp` (`:139`). Nothing in the test is order-dependent or timing-dependent beyond the race it intends to exercise; it has no sleeps. The test is not asserting anything wrong.
- Verified from the CI log: the failure is a plain key mismatch, no exception, no timeout. The winner returns its in-memory `fresh` (`:165`); the loser returned a different key. That is only possible if both `File.Move` calls succeeded (the second replaced the first) or the loser read a file that was then replaced. The loser path itself (`:158-163`, then re-read at `:53`) is correct when the move is exclusive.
- Verified: nothing else writes `db.key`. `DeleteDatabaseKeyAsync` only deletes (`:191-202`); `DesktopScopeKeyStore.Create()` only constructs the store (`app/Nx.Shell/Platform/DesktopScopeKeyStore.cs:17-23`); `MediaDiskCache` and `ServerConnectionGateway` consume `IScopeKeyStore` (`ui/Nx.UI.Storage/MediaDiskCache.cs:419`, `app/Nx.Shell/Services/ServerConnectionGateway.cs:31`).
- Suspected (not proven; confirm with Task 1): the exclusivity of `File.Move(overwrite: false)` is a runtime implementation detail, not a documented guarantee, and may degrade to a non-atomic "exists check then rename" on some filesystems/runtime paths (for example when a hard-link based implementation is unavailable). If so, two creators can both pass the check and the later rename silently replaces the earlier key, which matches the CI symptom exactly. Refute by showing, with the Task 1 seam, that the loser path is taken and keys agree on this machine; the CI failure then still stands as evidence about the runner, and the fix below (an exclusion that does not depend on `File.Move` semantics) remains justified because the cost of being wrong is silent data loss.
- Suspected (do not fix here): `DeleteDatabaseKeyAsync` is not coordinated with creation (a delete between a loser's failed move and its re-read makes the loser create a third key). Only add a note to the PR body; deletion is a deliberate user action (purge), not part of this race.

## Tasks

Two commits. Commit 1 changes no behavior and proves the reproduction; commit 2 fixes and flips the test expectation only if commit 1 shows production is racy.

### Commit 1 — deterministic seam and characterization

1. `ui/Nx.UI.Storage/LocalStore/FileScopeKeyStore.cs`: add an `internal` constructor overload (the existing public constructor keeps its signature and delegates) taking one extra optional parameter `Func<CancellationToken, Task>? afterAbsentCheck = null` (visible to tests through the existing `InternalsVisibleTo Nx.UI.Tests`, `ui/Nx.UI.Storage/Nx.UI.Storage.csproj:9`). In `GetOrCreateDatabaseKeyAsync` await it exactly once per round, only when `ReadExistingAsync` returned `null`, immediately before `TryCreateAsync`. Default is a no-op returning `Task.CompletedTask`. No behavior change when it is `null`.
2. `tests/app/Nx.UI.Tests/FileScopeKeyStoreTests.cs`: keep `AbsentKey_CreatesOnce_UnderRace` exactly as it is (same assertions, same name). Add `AbsentKey_BothCreatorsSeeAbsent_ThenRace_AgreeOnOneKey`: two stores on the same root, each with an `afterAbsentCheck` that signals its own `TaskCompletionSource` (created with `TaskCreationOptions.RunContinuationsAsynchronously`) and then awaits a shared "both have seen absent" `TaskCompletionSource` that the test completes after `await Task.WhenAll(seenA.Task, seenB.Task)`. Run both `GetOrCreateDatabaseKeyAsync` calls with `Task.Run`, release the barrier, `await Task.WhenAll`. Assert: both keys have length 32 and are equal; the file bytes equal that key; `Directory.GetFiles(dir, "*.tmp")` is empty; the winner key was not replaced (read the file twice, equal). This forces the exact interleaving "both observed absent before either created" on every run with no sleeps. Run it once on unchanged production code and record the outcome in the PR body (pass = `File.Move(overwrite: false)` is exclusive on this machine, fail = production is racy here).
3. Add `AbsentKey_RaceIsDeterministic_Repeated` only if Task 2's test is fully barrier-driven: the same scenario in a loop of 50 iterations, each with a fresh scope key (`Guid.NewGuid().ToString("N")[..16]`, lowercase hex as `ScopeKeyPattern` requires) and a fresh barrier. No `Thread.Sleep`, no `Task.Delay`, no retry on failure.

Commit 1 message: `test(ui-storage): deterministic key-creation race seam for FileScopeKeyStore [exec/135]`.

### Commit 2 — exclusive creation that does not rely on `File.Move` semantics

4. Production fix (applies whether or not Task 2 failed locally; the runner evidence already shows a divergent-key outcome, and the guarantee must come from an OS-level exclusion, not a runtime detail). In `FileScopeKeyStore.cs` serialize creators per scope with an advisory creation lock held only while a key is being created:
   - Lock file: `Path.Combine(directory, "db.key.lock")`, opened with `new FileStream(lockPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None)` (`FileShare.None` is a mandatory share mode on Windows and an advisory `flock` on Unix, and the OS releases it when the process dies, so a crash never leaves a stale lock). An `IOException`/`UnauthorizedAccessException` on open means another creator holds it: wait via `this._retryDelay` (the existing injected delay, `FileScopeKeyStore.cs:30`) and retry, bounded to 200 attempts at `s_firstRetryDelay` (25 ms), then throw `ScopeKeyUnavailableException(..., isPermanent: false)`. Never delete the lock file (deleting it races with the next opener).
   - Order inside `TryCreateAsync`: ensure the directory exists with the current mode setting (`:120-128` unchanged); generate `fresh` and run `protect` first, so a throwing `protect` creates neither lock nor temp file (keeps `FailedWrite_LeavesNoTempFile` strict: the directory must still contain zero files, `FileScopeKeyStoreTests.cs:143-153`); then acquire the lock; then call `ReadExistingAsync` again under the lock and return that key (zeroing `fresh`/`toWrite`) if it is no longer absent; otherwise write the unique temp as today (`FileMode.CreateNew`, owner-only mode, `Flush(flushToDisk: true)`) and publish with `File.Move(temp, path, overwrite: false)`; release the lock in `finally`.
   - Keep `File.Move(..., overwrite: false)` as defence in depth and keep the existing `catch (IOException) when (File.Exists(path))` loser branch. Under the lock it can no longer be reached by a well-behaved peer, but it still protects against a process that does not use the lock.
   - Keep every existing guarantee: an existing unreadable or wrong-length file is never replaced (`ReadExistingAsync` is untouched, `:70-115`); key material and protected bytes are zeroed with `CryptographicOperations.ZeroMemory` on every path; nothing in logs, exception messages or `ToString` contains key bytes.
5. Tests (same file). Do not loosen, skip, retry or add sleeps to any existing test.
   - `AbsentKey_BothCreatorsSeeAbsent_ThenRace_AgreeOnOneKey` and `AbsentKey_RaceIsDeterministic_Repeated` from commit 1 must pass unchanged on the fixed code. If commit 1 showed a local failure, state in the PR body that these tests failed before and pass after.
   - New `AbsentKey_LoserWaitsForLock_ThenReadsWinnersKey`: store A holds the creation lock (pause A inside creation with a second test-only seam if needed, `Func<CancellationToken, Task>? afterLockAcquired`, same `internal` constructor), store B is started and its injected `retryDelay` awaits a `TaskCompletionSource` that the test completes only after A has returned. Assert B returns A's key, the file bytes equal it, B's `retryDelay` was invoked at least once (counter), and `*.tmp` is empty. No real waiting.
   - New `LockHeldTooLong_ThrowsTransient_AndCreatesNothing`: hold `db.key.lock` open with `FileShare.None` in the test, use a no-op `retryDelay`; assert `ScopeKeyUnavailableException` with `IsPermanent == false` and that `db.key` does not exist.
   - New `ExistingKey_IsReadWithoutTakingTheLock`: create the key, then hold `db.key.lock` open with `FileShare.None` and assert a second store returns the same key (the fast path must not need the lock, so a held lock never blocks reads).
6. Update the `<summary>` of `FileScopeKeyStore` (`:15-19`) with one sentence on the creation lock. Do not change `IScopeKeyStore` (`ui/Nx.UI.Core/Abstractions/IScopeKeyStore.cs`).

Commit 2 message: `fix(ui-storage): serialize FileScopeKeyStore key creation with an OS creation lock [exec/135]`.

## Constraints

- Skills to load first: `do-not-do`, `csharp-aot`, `testing`, `avalonia-client`, `review-gates`.
- Plausible wrong fixes, all forbidden: marking the test `[Fact(Skip=...)]`/`[Trait("Flaky")]`; wrapping the test in a retry loop or re-running on failure; adding `Task.Delay`/`Thread.Sleep` or staggering the two tasks; replacing `Assert.Equal(keys[0], keys[1])` with a weaker check; catching the mismatch in production by "re-reading and preferring the file" after returning a key (the winner has already handed its key out, so that cannot repair a double create); writing the final `db.key` directly with `FileMode.CreateNew` (a reader can observe a zero or short file and hit the permanent wrong-length branch, `FileScopeKeyStore.cs:79-85`, which would turn a transient race into a permanent failure).
- Never log key material, and never put key bytes or their hex in exception messages, test output, or `Assert` messages beyond the existing byte-array equality assertions.
- Never delete or overwrite `db.key` on any new code path; logout/purge behavior (`DeleteDatabaseKeyAsync`) stays exactly as is.
- Code style: 2-line PPN Systems Apache-2.0 header kept, explicit types (no `var`), `this.` on instance members, no `Nx`/`Nalix`/`Avalonia` type-name prefixes, C# 14, no reflection, trimming/AOT-safe, warnings as errors. `Nx.UI.Storage` stays free of Nalix and Avalonia references. `client/Nx.Client.Sessions` must not be touched and must not gain any mention of Nalix, Avalonia, `ILogger` or `Microsoft.JSInterop`.
- Architecture caps in `tests/architecture/**` are never raised. No cap names `FileScopeKeyStore.cs` or `FileScopeKeyStoreTests.cs` (verified by `git grep -n "FileScopeKeyStore" origin/master -- tests/architecture` returning nothing), but run the architecture suite anyway; if a cap or layer test fails because of this change, stop and open a blocker issue instead of editing it.
- Tests are deterministic: barriers via `TaskCompletionSource`, no sleeps, no wall-clock assertions, temp roots under `Path.GetTempPath()` removed in `Dispose` (already the fixture pattern, `FileScopeKeyStoreTests.cs:18-28`).
- Stay strictly inside `Declared paths`; any required edit outside them (including `LocalStoreEncryptionTests.cs`, `MediaDiskCache*`, `DesktopScopeKeyStore.cs`) is a blocker issue, not an ad-hoc change. If an existing test in another file enumerates the scope directory and breaks because of the new `db.key.lock` file, report it as a blocker with the file and line instead of editing it.

## Definition of done

- [ ] `FileScopeKeyStoreTests.AbsentKey_CreatesOnce_UnderRace` is byte-for-byte unchanged in its assertions and passes; no test in the file is skipped, retried, or given a sleep.
- [ ] `AbsentKey_BothCreatorsSeeAbsent_ThenRace_AgreeOnOneKey` forces both stores to observe an absent key before either creates (both `afterAbsentCheck` signals complete before the barrier is released) and asserts two equal 32-byte keys, file bytes equal that key, and `Directory.GetFiles(dir, "*.tmp")` empty; it passes on the fixed code on every run, and the PR body records its result on the unfixed code from commit 1.
- [ ] `AbsentKey_RaceIsDeterministic_Repeated` runs 50 barrier-driven iterations with distinct scope keys and passes.
- [ ] `AbsentKey_LoserWaitsForLock_ThenReadsWinnersKey` asserts the loser returns the winner's key and that its injected `retryDelay` was called at least once.
- [ ] `LockHeldTooLong_ThrowsTransient_AndCreatesNothing` asserts `ScopeKeyUnavailableException.IsPermanent == false` and `File.Exists(KeyFile) == false`.
- [ ] `ExistingKey_IsReadWithoutTakingTheLock` returns the existing key while `db.key.lock` is held with `FileShare.None`.
- [ ] Existing tests still pass unchanged: `UnreadableKeyFile_Transient_ThrowsAndKeepsFileBytes` (3 unprotect calls, bytes untouched), `WrongLengthKeyFile_ThrowsPermanent_AndFileUntouched` (5-byte file untouched), `UnprotectCryptographicException_ThrowsPermanent_AndFileUntouched`, `LockedKeyFile_ThrowsAndKeepsFile`, and `FailedWrite_LeavesNoTempFile` (directory contains zero files after a throwing `protect`).
- [ ] `git grep -n "overwrite: true" -- ui/Nx.UI.Storage/LocalStore/FileScopeKeyStore.cs` returns nothing and `git diff --stat origin/master...HEAD` lists only the two declared paths.
- [ ] All Verification commands exit `0` with `0 Warning(s), 0 Error(s)`.

## Verification

```pwsh
# Run sequentially — never run dotnet build/test in parallel, and target .csproj directly:
dotnet build ui/Nx.UI.Storage/Nx.UI.Storage.csproj -c Release -p:EnableSourceLink=false -p:EnableSourceControlManagerQueries=false
dotnet test tests/app/Nx.UI.Tests/Nx.UI.Tests.csproj -c Release --verbosity minimal --filter "FullyQualifiedName~FileScopeKeyStoreTests" -p:EnableSourceLink=false -p:EnableSourceControlManagerQueries=false
dotnet test tests/app/Nx.UI.Tests/Nx.UI.Tests.csproj -c Release --verbosity minimal -p:EnableSourceLink=false -p:EnableSourceControlManagerQueries=false
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal -p:EnableSourceLink=false -p:EnableSourceControlManagerQueries=false
```

Run the `FileScopeKeyStoreTests` filter 20 times in a row on the fixed code (still sequential) and report that all 20 passed. Do not publish; Native AOT publish is not affected because no project file or reference changes.

## Out of scope

- `FileSessionTokenVault` / `DesktopSessionTokenVault` and any other DPAPI caller (prompt 103 territory); the `.bak` fall-back behavior.
- Coordinating `DeleteDatabaseKeyAsync` with creation, key rotation, or moving the key into an OS keychain.
- CI changes (prompt 119), retry-on-failure CI policy, or quarantining the test.
- Any change to `MediaDiskCache`, the SQLite store, `IScopeKeyStore`, `DesktopScopeKeyStore`, localization, wire contracts, or `docs/`.
