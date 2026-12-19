# 91 — Stop a transient read failure of the session vault or the database key file from signing the user out or destroying local data

> **Type:** fix
> **Scope:** `app/shell-platform` (`FileSessionTokenVault`), `ui/storage` (`FileScopeKeyStore`), `client/sessions` (one small hunk in `SessionLifecycle`), and their tests.
> **Depends on:** none. Prompts that own other files in the same area and must not be touched here: `app/Nx.Shell/Services/**`, `ui/Nx.UI.ViewModels/Workspace/**`, `ui/Nx.UI.Storage/LocalStore/Sqlite*` (no edit there is needed; see Finding 9).
> **Branch:** `fix/91-session-vault-and-key-store-never-overwrite-unreadable-files`
> **Migration:** none. **Contracts / wire:** none (`WireProtocol.Version` unchanged). **New packages:** none.
> **Read at:** `origin/master` = `033e311939aa82497acc29f974b5335e8688e0c08cfaea632e599efc771f431e`. Every `path:line` below is from that commit, not from the (stale) working tree.
> **Declared paths:**
> - `app/Nx.Shell/Platform/FileSessionTokenVault.cs`
> - `app/Nx.Shell/Platform/SessionVaultUnavailableException.cs` (new)
> - `app/Nx.Shell/Platform/DesktopSessionTokenVault.cs` (only if Task 2 needs it; expected: no change)
> - `ui/Nx.UI.Storage/LocalStore/FileScopeKeyStore.cs`
> - `ui/Nx.UI.Storage/LocalStore/ScopeKeyUnavailableException.cs` (new)
> - `ui/Nx.UI.Core/Abstractions/IScopeKeyStore.cs` (doc comment only)
> - `app/Nx.Shell/Platform/DesktopScopeKeyStore.cs` (only if Task 5 needs it; expected: no change)
> - `client/Nx.Client.Sessions/SessionLifecycle.cs` (only the hunk at `:154-168`, Task 8)
> - `tests/app/Nx.UI.Tests/FileSessionTokenVaultTests.cs`
> - `tests/app/Nx.UI.Tests/LocalStoreEncryptionTests.cs` (only the two `FileScopeKeyStore_*` tests and new key-store tests; no change to the SQLite tests)
> - `tests/app/Nx.UI.Tests/FileScopeKeyStoreTests.cs` (new)
> - `tests/client/Nx.Client.Sessions.Tests/SessionLifecycleVaultFailureTests.cs` (new)

## Context

The desktop client keeps the device-session token and the installation's device id in one file (`sessions.bin`), and the 256-bit key of each account's encrypted local database in `scopes/<scopeKey>/db.key`. Today a read problem on either file is treated as "the file is empty/absent", and the next write then replaces the file. Because the failure can be transient (antivirus or backup holding the file on Windows, a sync tool, a brief permission error), one bad moment can sign the user out of every account and cost the offline cache. Owner rule that must keep holding: **signing out deletes only the vault entry, never local data** (`SessionLifecycle.cs:13-16`, `IScopeKeyStore.cs:10`). This prompt separates "absent" from "unreadable/corrupt" in both classes, never saves over a file that failed to load, and makes the failure surface as a retry-later condition instead of a rejection.

## Findings

**Confirmed**

1. Verified: `FileSessionTokenVault.Load` returns an empty vault on `CryptographicException`, `JsonException`, **`IOException`**, **`UnauthorizedAccessException`**, `ArgumentException`, `NotSupportedException` — `app/Nx.Shell/Platform/FileSessionTokenVault.cs:131-134`. The class doc even promises "never throws" — `:21`. In addition `File.Exists` (`:121`) swallows access errors and returns `false`, so a permissions problem on the directory also reads as an empty vault.
2. Verified: `WriteAsync` does `Load()` then `Save()` — `FileSessionTokenVault.cs:75-78`; `DeleteAsync` the same — `:89-92`; `GetOrCreateDeviceIdAsync` does `Load()`, sees `DeviceId == Guid.Empty` on a failed load, creates `Guid.CreateVersion7()` and saves — `:104-112`. So after a failed load the file is overwritten with only the new entry (other accounts' entries lost) or a brand-new device id (server sees a new device).
3. Verified: `SessionLifecycle.AttemptAsync` treats a `null` from `_vault.ReadAsync` as "entry vanished": `EndSession()` and `AttemptKind.Rejected` — `client/Nx.Client.Sessions/SessionLifecycle.cs:464-468`; the loop turns `Rejected` into `RaiseEnded(SessionEndReason.Rejected)` and stops — `:417-419`. That is the forced sign-out. `GetOrCreateDeviceIdAsync` is called at `:476`.
4. Verified: `FileScopeKeyStore` generates a new key when the stored key is unusable — but only for two causes: `unprotect` throws `CryptographicException`/`ArgumentException` (different Windows user) or the decoded key is not 32 bytes — `ui/Nx.UI.Storage/LocalStore/FileScopeKeyStore.cs:47-58` then falls through to key creation `:65-103`. `SqliteLocalWorkspaceStore.OpenKeyedAsync` then cannot open the database with the new key and calls `MoveAside` — `ui/Nx.UI.Storage/LocalStore/SqliteLocalWorkspaceStore.cs:275-276` (`MoveAside` at `:301-312` renames the db plus `-wal`/`-shm`; the bytes are kept as `workspace.db.unreadable-<ms>`, not deleted, but the app starts with an empty cache).
5. Verified: the new key is written with `File.Move(temp, path, overwrite: true)` — `FileScopeKeyStore.cs:96` — so it irrecoverably replaces the old (possibly merely temporarily unreadable) key file. The temp is never deleted if the write fails (`:79-96`), and the write does not `Flush(flushToDisk: true)`.
6. Verified: `UnprotectWindows` on Windows is the only DPAPI variant per class: `app/Nx.Shell/Platform/DesktopSessionTokenVault.cs:23-25,35-37` and `DesktopScopeKeyStore.cs:20-22,32-34`; both only build `FileSessionTokenVault`/`FileScopeKeyStore` with `protect`/`unprotect` delegates, so fixing the two classes covers them. `ProtectedData.Unprotect` throws `CryptographicException` for a wrong user/corrupt blob; it can also throw for a transient condition, which is why Task 3 retries before judging.

**Refuted / corrected versus the audit note**

7. Refuted: "`WriteAsync` overwrites non-atomically". `FileSessionTokenVault.Save` already writes a temp file with owner-only mode, `Flush(flushToDisk: true)` and `File.Move(temp, _path, overwrite: true)` — `FileSessionTokenVault.cs:148-181`, and removes the temp on failure `:183-188`. What is missing is only (a) the refusal to save after a failed load and (b) a previous-generation backup.
8. Refuted (partly): "the key store generates a new key when the key file is unreadable *by IO error*". `File.ReadAllBytesAsync(path)` at `FileScopeKeyStore.cs:43` is outside the `try` (`:44-58`), so an `IOException` or `UnauthorizedAccessException` there propagates and does not create a new key. Only the crypto/wrong-length cases of Finding 4 do, plus `File.Exists` (`:41`) returning `false` on an access error, which skips straight to key creation and `overwrite: true`.
9. Verified (good news, changes the scope): the caller already degrades safely when the key store throws. `ServerConnectionGateway.OpenLocalStoreAsync` catches every non-cancellation exception from `GetOrCreateDatabaseKeyAsync` and from opening the store and returns `InMemoryLocalWorkspaceStore` — `app/Nx.Shell/Services/ServerConnectionGateway.cs:330-346` — so **throwing from the key store means "run without the local store, database untouched"** with no edit outside the declared paths. Likewise `AppShellViewModel.RestoreLastSessionAsync` catches a throw from `ReadMostRecentAsync` (`ServerConnectionGateway.cs:225`, outside the gateway's own `try`) and falls back to the choose-server screen without touching the vault — `ui/Nx.UI.ViewModels/Shell/AppShellViewModel.cs:314,328-331`.
10. Verified: `SessionLifecycle` already maps *exceptions* from the vault to a retry: `AttemptAsync` catches `IsTransportFailure` (anything but cancellation/OOM) and returns `AttemptKind.Unreachable` — `SessionLifecycle.cs:513-516`; `SignInAsync` does the same around `GetOrCreateDeviceIdAsync` — `:132-142`. So the lifecycle only needs the vault to **throw instead of returning an empty result**; no lifecycle logic changes there. One gap: `_vault.WriteAsync` at sign-in is outside any `try` — `SessionLifecycle.cs:157-167` — so a vault write failure after the server accepted the password escapes `SignInAsync` (Task 8).
11. Verified: no other `ISessionTokenVault` implementation touches disk: `InMemorySessionTokenVault` (`client/Nx.Client.Sessions/InMemorySessionTokenVault.cs`, memory only), the test double `RecordingVault` (`tests/client/Nx.Client.Sessions.Tests/Fakes.cs:208-241`, wraps the in-memory one and already has `FailWrites` throwing `IOException`). The browser `BrowserSessionVault` (`wasm/Nx.Web/Services/BrowserSessionVault.cs`) implements a different interface (`ISessionVault`, `wasm/Nx.Web.ViewModels/Abstractions/ISessionVault.cs`) and is out of scope. The only `IScopeKeyStore` implementation is `FileScopeKeyStore`.
12. Verified: sign-out never deletes local data: `DeleteDatabaseKeyAsync` has no production caller (grep of `*.cs` outside `tests/`), the SQLite path only renames via `MoveAside` (`SqliteLocalWorkspaceStore.cs:276`), and `SessionLifecycle.DeleteTokenAsync` deletes only the vault entry (`:326-336`).

**Existing tests that encode the buggy behaviour (must change deliberately)**

13. `FileSessionTokenVaultTests.CorruptFile_ReadsAsEmptyVault` (`tests/app/Nx.UI.Tests/FileSessionTokenVaultTests.cs:90-100`) and `UnprotectThrows_ReadsAsEmptyVault` (`:102-112`) assert that a corrupt/undecryptable file reads as empty and that `GetOrCreateDeviceIdAsync` then succeeds (which silently replaces the file). Task 6 rewrites them.

**Suspected (check, do not assume)**

14. Suspected: `FileShare.None` held open by the test process makes `File.ReadAllBytes` throw `IOException` on Ubuntu as well as Windows (.NET on Unix emulates share modes with advisory `flock`). Check: write the lock-based test first and run it against the unfixed code on Ubuntu; it must fail there (the vault returns empty instead of throwing). If it does not fail on Ubuntu, delete the lock-based tests and keep only the hook-based ones (Task 6/7 specify both; the hook-based ones are the required, deterministic ones).

## Tasks

Write in this order. Task 1 is committed first on its own and must pass before any production edit.

1. **Characterization tests first (all must pass on unchanged code).** Add to the existing test classes, same style (`IDisposable` temp dir, `ConfigureAwait(true)`), no production change:
   - `FileSessionTokenVaultTests`: `Characterize_TwoAccountsAndDeviceId_SurviveReopen` (write entries for slugs `a` and `b` plus device id with one instance; a second instance reads both and the same device id), `Characterize_MissingFile_ReadsEmptyAndCreatesDeviceIdFile` (no file → `ReadMostRecentAsync` is `null`; `GetOrCreateDeviceIdAsync` returns non-empty and the file now exists).
   - New `FileScopeKeyStoreTests`: `Characterize_FirstCallCreates32ByteKey_SecondCallReturnsSame` (temp root, 32 bytes, equal across instances), `Characterize_AbsentFile_IsCreatedAtScopeKeyDbKeyPath`. (The two existing `LocalStoreEncryptionTests.FileScopeKeyStore_*` tests at `:98-129` already cover owner-only mode and the protect hooks; leave them unchanged.)
2. **Add `SessionVaultUnavailableException`** (`app/Nx.Shell/Platform/SessionVaultUnavailableException.cs`): `public sealed class SessionVaultUnavailableException : IOException` with constructor `(string message, Exception? inner)` and a `bool IsPermanent` property (`true` = the bytes are readable but unusable: corrupt JSON or undecryptable and no valid backup; `false` = IO/permission failure that persisted after the retries). Messages must not contain tokens, paths' contents or entry data (path is fine). Same pattern in `ui/Nx.UI.Storage/LocalStore/ScopeKeyUnavailableException.cs` named `ScopeKeyUnavailableException : IOException` with the same `IsPermanent` property.
3. **`FileSessionTokenVault`: separate absent / transient / permanent.** Rewrite `Load()` (`:116-142`) to return a result that is one of `Absent` (file does not exist — decided by `FileNotFoundException`/`DirectoryNotFoundException` from opening, not by `File.Exists`), `Loaded(SessionVaultFile)`, or throws `SessionVaultUnavailableException`:
   - Read with `File.ReadAllBytes` inside a loop of **3 attempts**; on `IOException` or `UnauthorizedAccessException` (but not `FileNotFound`/`DirectoryNotFound`) wait `25 ms`, then `100 ms` between attempts through an injectable `Action<TimeSpan> retryDelay` (new optional last constructor parameter, default `Thread.Sleep`), and after the third failure throw `SessionVaultUnavailableException(IsPermanent: false)`. The retry runs inside the existing `lock (_gate)`; the worst-case block is about 125 ms and the callers already run off the UI thread (`AppShellViewModel.cs:314`).
   - An `IOException`/`UnauthorizedAccessException` thrown by the `unprotect` delegate counts as the same transient read failure (same retry loop; this is also how the tests simulate it on every OS).
   - `JsonException`, `CryptographicException`, `ArgumentException`, `NotSupportedException` or a `null` deserialization are **permanent**: do not retry; go to Task 4.
   - Never log or include file bytes in any message; keep `CryptographicOperations.ZeroMemory(plain)` in `finally` (`:137-140`).
   - `ReadAsync`, `ReadMostRecentAsync`, `WriteAsync`, `DeleteAsync` and `GetOrCreateDeviceIdAsync` all use this `Load()`; they therefore throw `SessionVaultUnavailableException` instead of returning empty/creating a new device id when the file exists but cannot be read. `Absent` keeps today's behaviour (empty vault; first write creates the file). Update the class summary at `:18-22` (it currently promises "never throws").
4. **Permanent corruption: use the backup, otherwise quarantine, never overwrite.**
   - In `Save` (`:144-197`), before `File.Move(temp, _path, overwrite: true)` (`:181`), if `_path` exists copy it to `_path + ".bak"` using the same owner-only temp-then-replace sequence (a stale `.bak` is replaced; the `.bak` holds the previous generation in the same protected form). A failure to write the backup throws like any other save failure and leaves `_path` unchanged.
   - When the primary load is **permanent**, try `_path + ".bak"` with the same `unprotect`; if it loads, use it (the next `Save` rewrites the primary from it) — no data change on disk until a real write.
   - If there is no usable `.bak`, rename the bad primary to `_path + ".corrupt-" + <UtcNow unix ms>` (rename, never delete; keep at most the 3 newest `.corrupt-*` files, deleting older ones) and treat the vault as `Absent`. This is the only case where a sign-out is acceptable, because the tokens are genuinely gone; it must not happen for IO errors.
   - **`Save` must never run after a failed load.** `WriteAsync`, `DeleteAsync` and `GetOrCreateDeviceIdAsync` only call `Save` with the `Loaded`/`Absent` result of the same locked section; a thrown `SessionVaultUnavailableException` propagates before `Save`.
5. **`FileScopeKeyStore`: create a key only when the file truly does not exist** (`FileScopeKeyStore.cs:38-104`).
   - Replace `File.Exists` (`:41`) + `ReadAllBytesAsync` with a read in the same 3-attempt/25 ms/100 ms retry loop (injectable `Func<TimeSpan, CancellationToken, Task> retryDelay`, default `Task.Delay`). `FileNotFoundException`/`DirectoryNotFoundException` means absent → create. `IOException`/`UnauthorizedAccessException` after retries → throw `ScopeKeyUnavailableException(IsPermanent: false)`; do not create a key.
   - Wrong length (`key.Length != KeyLength`, `:47`), or `unprotect` throwing `CryptographicException`/`ArgumentException` (`:54`) → throw `ScopeKeyUnavailableException(IsPermanent: true)`; do **not** create a key and do **not** touch the file (default for owner question 1).
   - Creation path (`:65-103`): write the temp with `Flush(flushToDisk: true)`, delete the temp on failure, and replace `File.Move(temp, path, overwrite: true)` with `overwrite: false`; if it throws because the file now exists (another instance won the race), delete the temp and re-run the read path instead of overwriting.
   - Keep the key-material hygiene (`ZeroMemory` of `stored`, `key`, `toWrite`). Update the doc comment of `IScopeKeyStore.GetOrCreateDatabaseKeyAsync` (`ui/Nx.UI.Core/Abstractions/IScopeKeyStore.cs:14`) to say it throws `IOException` (specifically `ScopeKeyUnavailableException`) when an existing key cannot be read or is unusable, and creates a key only when none exists.
6. **Failing-before / passing-after vault tests** in `FileSessionTokenVaultTests` (use an `IOException` thrown by the `unprotect` hook to simulate a transient failure on every OS; pass a no-op `retryDelay` so tests do not sleep). Replace the two tests of Finding 13 with the permanent-corruption tests below.
   - `TransientReadFailure_Write_DoesNotOverwriteAndKeepsOtherAccounts`: write accounts `a` and `b` (with a `Xor` protect pair); reopen with an `unprotect` that always throws `IOException`; `WriteAsync(c)` throws `SessionVaultUnavailableException` with `IsPermanent == false`; file bytes identical to before (compare `File.ReadAllBytes`); with a good `unprotect`, `a`, `b` and the device id are all still there and `c` is absent.
   - `TransientReadFailure_GetOrCreateDeviceId_ThrowsAndKeepsDeviceId`: device id `D` created; failing reopen throws, file bytes unchanged; healthy reopen returns `D`.
   - `TransientReadFailure_Read_ThrowsInsteadOfReturningNull` for `ReadAsync` and `ReadMostRecentAsync`; `TransientReadFailure_Delete_DoesNotOverwrite`.
   - `TransientReadFailure_RetriesBeforeGivingUp`: hook throws `IOException` on the first two calls then succeeds → read returns the entry, the recorded `retryDelay` calls are `[25 ms, 100 ms]`; hook always throwing → exactly 3 hook calls, then the exception.
   - `LockedFile_ThrowsAndLeavesFile` (hold `new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None)` open; see Finding 14 for the Ubuntu check) and `DirectoryInsteadOfFile_...` is NOT used (already covered by `FailedWrite_LeavesNoTempFile`).
   - `CorruptPrimary_WithValidBackup_RestoresFromBackup`: write `a`, then write `b` (so `.bak` holds `a`), overwrite the primary with `{ not json`; `ReadAsync(a)` returns the entry and the primary file bytes are still the corrupt bytes (no write on read).
   - `CorruptPrimary_NoBackup_QuarantinesAndReadsEmpty`: result is empty, a single `sessions.bin.corrupt-*` file exists with the original bytes, a following `GetOrCreateDeviceIdAsync` creates a new file; at most 3 `.corrupt-*` files are kept after 4 corruption rounds.
   - `Write_KeepsPreviousGenerationAsBackup`: after two writes `sessions.bin.bak` exists, is owner-only on Unix (`UserRead | UserWrite`, skip the assertion on Windows as the existing tests do), and decodes to the first generation; `FailedWrite_LeavesNoTempFile` still passes and also leaves no `.bak.tmp`.
   - `Unprotect_CryptographicException_NoBackup_Quarantines` (the rewritten `UnprotectThrows_ReadsAsEmptyVault`).
7. **Failing-before / passing-after key-store tests** in `FileScopeKeyStoreTests` (temp root, `Xor` protect pair, no-op `retryDelay`):
   - `UnreadableKeyFile_Transient_ThrowsAndKeepsFileBytes`: key created; reopen with an `unprotect` throwing `IOException` → `ScopeKeyUnavailableException`, `IsPermanent == false`, `db.key` bytes unchanged, no new key; healthy reopen returns the original key.
   - `UnreadableKeyFile_RetriesThenSucceeds`: fails twice, third read ok → original key, delays `[25 ms, 100 ms]`.
   - `WrongLengthKeyFile_ThrowsPermanent_AndFileUntouched`: write 5 raw bytes to `scopes/<key>/db.key` (no hook) → `IsPermanent == true`, file still those 5 bytes, no temp file.
   - `UnprotectCryptographicException_ThrowsPermanent_AndFileUntouched`.
   - `LockedKeyFile_ThrowsAndKeepsFile` (`FileShare.None` hold; same Ubuntu check as Finding 14).
   - `AbsentKey_CreatesOnce_UnderRace`: two `FileScopeKeyStore` instances call `GetOrCreateDatabaseKeyAsync` concurrently on an empty root (`Task.WhenAll`); both return the same 32 bytes and the file holds that key (the `overwrite: false` move).
   - `FailedWrite_LeavesNoTempFile` for the key store (a directory at `db.key` is NOT usable here because it is read first; instead make `protect` throw `IOException` and assert no `db.key.tmp`).
   - Sign-out rule, in `LocalStoreEncryptionTests` next to the existing key-store tests: `KeyStoreUnavailable_DoesNotMoveDatabaseAside` — create `workspace.db` bytes in a temp dir, call the failing key store, assert it throws and that the directory still contains `workspace.db` and no `workspace.db.unreadable-*` (the store is never opened because the key is never obtained).
8. **`SessionLifecycle` sign-in hunk (`:154-168` only).** Today `_vault.WriteAsync` after a successful password sign-in is unguarded, so a vault failure escapes `SignInAsync` although the server already issued a token. Wrap it in `try/catch (Exception ex) when (IsTransportFailure(ex))` and, on failure, set `_pending = new SessionVaultEntry(...)` (the same entry) so the existing `TryPersistPendingAsync` retry (`:528-545`, called from the monitor at `:397-400`) persists it later; sign-in still returns `SignedIn`. Do not change `AttemptAsync` or the `Rejected` semantics.
9. **Lifecycle tests** in the new `tests/client/Nx.Client.Sessions.Tests/SessionLifecycleVaultFailureTests.cs`, using a local `ThrowingVault : ISessionTokenVault` that wraps `InMemorySessionTokenVault` and can be set to throw `IOException` from `ReadAsync` / `GetOrCreateDeviceIdAsync` / `WriteAsync` (reuse `Harness`, `TestData`, `Spin` from `Fakes.cs`; do not edit `Fakes.cs`):
   - `Resume_VaultReadThrows_IsUnreachableNotRejected`: `Resume(entry)`; vault read throws; assert `EndedCount == 0`, state is not `SignedOut`, `h.Vault` delete count is 0 and the entry still exists; then stop throwing and assert the lifecycle reaches `Connected` on a later attempt (advance the fake time with the existing backoff helpers used by `SessionLifecycleTests` lines ~278-345).
   - `Resume_DeviceIdThrows_IsUnreachableNotRejected` (same, for `GetOrCreateDeviceIdAsync` at `SessionLifecycle.cs:476`).
   - `SignIn_VaultWriteThrows_StillSignedIn_AndPersistsLater`: `SignedIn` is returned, the vault write is retried and the entry is stored after the vault recovers.
   - `SignOut_DeletesOnlyTheVaultEntry` as a guard of the owner rule (already implied by existing tests; keep it only if no existing test asserts "no local-data operation", otherwise skip).
10. Do not edit `SqliteLocalWorkspaceStore.cs`, `ServerConnectionGateway.cs` or `AppShellViewModel.cs`: Finding 9 shows they already behave correctly for a throwing store/vault. If a test shows otherwise, stop and open a `blocked` issue naming the exact hunk instead of editing.

## Constraints

- Skills: `do-not-do`, `csharp-aot`, `avalonia-client`, `testing`, `review-gates`. Two-line PPN Systems Apache-2.0 header on every new `.cs` file, explicit types (no `var`), `this.` on instance properties/methods (not on fields), no `Nx`/`Nalix`/`Avalonia` type prefixes, `ConfigureAwait(false)` in library code and `ConfigureAwait(true)` in tests as the neighbouring tests do. `Nx.Shell` and `Nx.UI.Storage` are client projects: `System.Security.Cryptography` is allowed there (it is already used; the `server/` ban does not apply). Native AOT/trim safe: no reflection serializers (reuse `SessionVaultJsonContext`).
- The most plausible wrong fix: **catching the error and returning empty / generating a new key "so the app keeps working"**. That is exactly the bug. The other plausible wrong fix is retrying forever or in the UI path; retry is bounded (3 attempts, 125 ms) and everything beyond that is a thrown error that the lifecycle already maps to `Unreachable` (`SessionLifecycle.cs:513-516`).
- Never delete a user file to recover: corrupt files are renamed (`.corrupt-*`) or restored from `.bak`; the database is never touched by these classes.
- Never log or include token, key or file contents in exception messages or test output.
- Test portability (Ubuntu and Windows CI): temp directories only; share-mode locks via `FileShare.None` only where Finding 14 confirmed them; Unix mode assertions guarded by `OperatingSystem.IsWindows()` like `FileSessionTokenVaultTests.cs:144,163`; no `chmod 000` tricks (root-run CI ignores them); no Windows-only DPAPI in tests (use the `Xor` hook pair).
- Stay strictly inside `Declared paths`; any required edit outside them is a blocker issue, not an ad-hoc change. Concurrent prompts own `app/Nx.Shell/Services/**`, `ui/Nx.UI.ViewModels/Workspace/**` and `ui/Nx.UI.Storage/LocalStore/Sqlite*`.

## Definition of done

- [ ] With `unprotect` throwing `IOException`, `FileSessionTokenVault.WriteAsync`, `DeleteAsync`, `ReadAsync`, `ReadMostRecentAsync` and `GetOrCreateDeviceIdAsync` each throw `SessionVaultUnavailableException` with `IsPermanent == false` after exactly 3 hook calls with delays `[25 ms, 100 ms]`, and `sessions.bin` bytes are byte-identical before and after (`FileSessionTokenVaultTests.TransientReadFailure_*`).
- [ ] A vault holding accounts `a`, `b` and device id `D` still returns all three after a failed `WriteAsync(c)` followed by a healthy reopen.
- [ ] A corrupt primary with a valid `.bak` reads the `.bak` entries without writing; with no valid `.bak` the primary is renamed to `sessions.bin.corrupt-<ms>` with the original bytes and the vault reads as empty; at most 3 `.corrupt-*` files remain.
- [ ] After two writes `sessions.bin.bak` exists and decodes to the first generation; no `*.tmp` file remains after a failed write.
- [ ] `FileScopeKeyStore.GetOrCreateDatabaseKeyAsync` throws `ScopeKeyUnavailableException` (`IsPermanent == false`) for a transient read failure and (`IsPermanent == true`) for a 5-byte key file and for `CryptographicException` from `unprotect`; in all three cases `db.key` bytes are unchanged and no `db.key.tmp` exists; a key is created only when `db.key` does not exist, and two concurrent first calls return the same 32 bytes.
- [ ] `Resume` with a vault that throws `IOException` from `ReadAsync` or `GetOrCreateDeviceIdAsync` raises no `Ended` event (`EndedCount == 0`), never reaches `SessionState.SignedOut`, performs 0 vault deletes, and reconnects once the vault recovers (`SessionLifecycleVaultFailureTests`).
- [ ] `SignInAsync` returns `SessionSignInStatus.SignedIn` when the vault write throws, and the entry is persisted by the next retry.
- [ ] `KeyStoreUnavailable_DoesNotMoveDatabaseAside`: no `workspace.db.unreadable-*` file is created and `workspace.db` is untouched.
- [ ] The characterization tests of Task 1 passed before the production change and still pass after it; the lock-based tests either fail-before/pass-after on Ubuntu or were removed per Finding 14.
- [ ] All `Verification` commands exit `0` with `0 Warning(s), 0 Error(s)`.

## Verification

```pwsh
# Run sequentially — never run dotnet build/test in parallel, and target .csproj directly:
dotnet build client/Nx.Client.Sessions/Nx.Client.Sessions.csproj -c Release
dotnet build ui/Nx.UI.Storage/Nx.UI.Storage.csproj -c Release
dotnet build app/Nx.Shell/Nx.Shell.csproj -c Release
dotnet test tests/client/Nx.Client.Sessions.Tests/Nx.Client.Sessions.Tests.csproj -c Release --verbosity minimal
dotnet test tests/app/Nx.UI.Tests/Nx.UI.Tests.csproj -c Release --verbosity minimal --filter "FullyQualifiedName~FileSessionTokenVaultTests|FullyQualifiedName~FileScopeKeyStoreTests|FullyQualifiedName~LocalStoreEncryptionTests"
dotnet test tests/app/Nx.UI.Tests/Nx.UI.Tests.csproj -c Release --verbosity minimal
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
```

## Owner questions (defaults apply unless the owner overrides)

1. **Wrong-length or undecryptable `db.key`** (corrupt, or Windows DPAPI of a different user). Default: do not generate a new key, do not overwrite the file, do not open or move the database; the session runs with the in-memory store (the gateway already falls back, `ServerConnectionGateway.cs:342-345`) and the offline cache stays unavailable until the owner decides on a reset. Alternative: rename `db.key` to `db.key.corrupt-<ms>`, create a new key and let the existing `MoveAside` retire the database (today's behaviour, but with the key file kept). That needs a follow-up prompt because the move-aside lives in `Sqlite*`.
2. **Vault permanently corrupt with no backup.** Default: quarantine and read as empty, which signs that device out once (the tokens are unrecoverable). Alternative: throw permanently and leave the file, which makes sign-in impossible until a file is removed by hand; rejected as a worse failure mode.
3. **Retry budget** (3 attempts, 25 ms then 100 ms, inside the file lock). Default as written; raise only if CI or antivirus data shows longer holds.
4. **UI wording** for "storage temporarily unavailable" at the choose-server screen is not part of this prompt (needs `Nx.UI.ViewModels`/`Strings*.resx`, owned by other prompts); today the user simply sees choose-server after a failed restore and an "unreachable" sign-in result while the file stays locked.

## Out of scope

- `SqliteLocalWorkspaceStore` move-aside policy, `ServerConnectionGateway`, `AppShellViewModel`, any localized string or UI message.
- The browser vault (`wasm/Nx.Web/Services/BrowserSessionVault.cs`) and any server code.
- Changing the vault file format, DPAPI entropy values, `SessionVaultFile` JSON shape or `ISessionTokenVault`/`IScopeKeyStore` method signatures.
- A "reset local data" user action, and deleting local data on sign-out (explicitly forbidden by the owner rule).
