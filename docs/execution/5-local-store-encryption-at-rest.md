# 5 — Encrypt `workspace.db` at rest with a per-scope key (kept across sign-out)

> **Type:** feat
> **Scope:** `ui/core` local store security + `app/shell` key protection (shared: package configuration, composition root)
> **Depends on:** 1, 3
> **Declared paths:**
> - `Directory.Packages.props`
> - `app/Nx.Shell/Nx.Shell.csproj`
> - `ui/Nx.UI.Core/Abstractions/IScopeKeyStore.cs`
> - `ui/Nx.UI.Core/LocalStore/**`
> - `app/Nx.Shell/Platform/DesktopScopeKeyStore.cs`
> - `app/Nx.Shell/Services/ServerConnectionGateway.cs`
> - `app/Nx.Shell/ShellApplication.cs`
> - `tests/app/Nx.UI.Tests/LocalStoreEncryptionTests.cs`
> - `tests/architecture/Nx.Architecture.Tests/LayerDependencyTests.cs`
> - `docs/execution/5-local-store-encryption-at-rest.md`

## Context

The owner chose to **keep** each account's `workspace.db` across sign-out ("khi Đăng xuất không được xóa … bảo mật local là đc") instead of wiping it, so the local copy of messages must be protected at rest. Prompt 1 shipped the store on `SQLite3MC.PCLRaw.bundle` (SQLite3 Multiple Ciphers), which behaves as plain SQLite until a key is set. This prompt adds a random 256-bit key per scope, applies it with SQLite3MC's key pragma, encrypts existing plaintext DBs in place, and protects the key file with Windows DPAPI on Windows and owner-only permissions elsewhere. OS keychain/keystore integration on macOS/iOS/Android is a later prompt.

## Findings

- Verified (after prompt 1 merges — re-check paths): store factory `SqliteLocalWorkspaceStore.OpenAsync(string scopeKey, string? databasePath = null, TimeProvider? time = null, CancellationToken ct = default)` in `ui/Nx.UI.Core/LocalStore/SqliteLocalWorkspaceStore.cs`; packages `Microsoft.Data.Sqlite.Core` `11.0.1` + `SQLite3MC.PCLRaw.bundle` `2.8.0` in `Directory.Packages.props`.
- Verified (after prompt 3 merges — re-check): `ServerConnectionGateway` opens the store after sign-in and falls back to `InMemoryLocalWorkspaceStore` on failure; constructor today is `ServerConnectionGateway(IKnownHostStore knownHosts, TimeProvider? time = null, LocalizationService? localization = null)` — `app/Nx.Shell/Services/ServerConnectionGateway.cs:31-40`; it is created in `ShellApplication.OnFrameworkInitializationCompleted` — `app/Nx.Shell/ShellApplication.cs:43-44`.
- Verified: `System.Security.Cryptography` is forbidden only in `server/` projects (`AGENTS.md` "Runtime & AOT"); client code may use `RandomNumberGenerator` and DPAPI.
- Verified (nuget.org, 2026-12-18): `System.Security.Cryptography.ProtectedData` latest stable `11.0.1` (also `10.0.16`).
- Verified: `avalonia-client` requires DB keys only in OS secure storage and owner-only files — `.agents/skills/avalonia-client/SKILL.md` ("No secrets in plain files") and `reference/offline-sync-and-storage.md` ("Local store").
- Suspected: SQLite3MC accepts a raw 32-byte key via `PRAGMA hexkey = '<64 hex chars>'` and re-encrypts via `PRAGMA hexrekey = '<hex>'`, and `rekey` is **not supported while `journal_mode=WAL`**. Check against the SQLite3MC docs (utelle.github.io/SQLite3MultipleCiphers, "Configuration via SQL" / "Rekey") and by test; if the pragma names differ, use the documented ones.
- Suspected: with `Microsoft.Data.Sqlite.Core`, setting `Password=` in the connection string issues `PRAGMA key` text (not hex). Prefer explicit `PRAGMA hexkey` right after `Open()` and before any other statement.

## Tasks

1. **Port** `ui/Nx.UI.Core/Abstractions/IScopeKeyStore.cs`: `public interface IScopeKeyStore { Task<byte[]> GetOrCreateDatabaseKeyAsync(string scopeKey, CancellationToken ct = default); Task DeleteDatabaseKeyAsync(string scopeKey, CancellationToken ct = default); }`.
2. **Default key store** `ui/Nx.UI.Core/LocalStore/FileScopeKeyStore.cs` (`public sealed class FileScopeKeyStore : IScopeKeyStore`): key file `Path.Combine(ClientStoragePaths.ScopesDirectory, scopeKey, "db.key")` (constructor may take a root override for tests); validates the 16-hex scope key; creates 32 random bytes with `RandomNumberGenerator.GetBytes(32)`; constructor accepts optional `Func<byte[], byte[]> protect` / `Func<byte[], byte[]> unprotect` (identity when null); writes atomically (temp + move), file mode `0600` and directory `0700` on non-Windows; zeroes key buffers it no longer needs with `CryptographicOperations.ZeroMemory`.
3. **Desktop protection** `app/Nx.Shell/Platform/DesktopScopeKeyStore.cs`: factory `public static IScopeKeyStore Create()` returning `FileScopeKeyStore` with DPAPI (`ProtectedData.Protect/Unprotect`, `DataProtectionScope.CurrentUser`, a fixed entropy byte string such as `"Nx.workspace.db.v1"u8`) when `OperatingSystem.IsWindows()`, otherwise without protect hooks. Add `<PackageVersion Include="System.Security.Cryptography.ProtectedData" Version="11.0.1" />` and reference it from `app/Nx.Shell/Nx.Shell.csproj`; guard every call with `OperatingSystem.IsWindows()` so the analyzer (CA1416) and AOT stay clean. Quarantine it in `LayerDependencyTests.s_quarantinedPackages` as `("System.Security.Cryptography.ProtectedData", ["Nx.Shell"])`.
4. **Keyed open** in `SqliteLocalWorkspaceStore.OpenAsync`: add optional parameter `byte[]? databaseKey = null` (keep existing parameters and order; append before `ct` is not allowed — append as a new optional parameter after `time` and keep `ct` last; update callers). When a key is given:
   - Open, run the key pragma as the first statement, then verify with `SELECT count(*) FROM sqlite_master`.
   - If verification fails with `SQLITE_NOTADB` (26) and the file exists: reopen without a key; if that reads successfully (plaintext DB from prompts 1/3), set `PRAGMA journal_mode=DELETE`, run the rekey pragma with the new key, close, and reopen with the key (then WAL again).
   - If it still cannot be read (wrong/lost key), close, rename the file to `workspace.db.unreadable-<unix ms>` (plus `-wal`/`-shm` siblings), and create a fresh encrypted DB. The server is the source of truth; never throw from here for this case.
   - Never log key bytes or hex.
5. **Gateway/composition** — add optional constructor parameter `IScopeKeyStore? scopeKeyStore = null` to `ServerConnectionGateway`; when opening the scope store, `byte[] key = await scopeKeyStore.GetOrCreateDatabaseKeyAsync(descriptor.ScopeKey, ct)` and pass it; zero the array after `OpenAsync` returns. With `scopeKeyStore == null` the behavior from prompt 3 is unchanged (tests/showcase). In `ShellApplication.cs` pass `DesktopScopeKeyStore.Create()`.
6. **Tests** `tests/app/Nx.UI.Tests/LocalStoreEncryptionTests.cs` (temp dirs, 16-hex scope key):
   - `KeyedDb_FileHeaderIsNotPlainSqlite` (first 16 bytes ≠ `"SQLite format 3\0"`).
   - `KeyedDb_ReopenWithSameKey_ReturnsData`.
   - `KeyedDb_ReopenWithoutKey_CannotReadRooms` (opening with `databaseKey: null` either throws or returns no rows — assert no plaintext room title is readable).
   - `PlaintextDb_IsEncryptedInPlace_DataPreserved` (create with prompt-1 behavior, no key; reopen with key → same rooms; header no longer plain).
   - `WrongKey_MovesFileAsideAndStartsEmpty`.
   - `FileScopeKeyStore_ReturnsSameKeyAcrossInstances_AndFileIsOwnerOnly` (skip mode check on Windows).
   - `FileScopeKeyStore_ProtectHooksAreApplied` (protect = XOR-with-0xFF in test; raw file bytes differ from returned key).

## Constraints

- `identity-and-deployment` / Law 91/2025: local personal data protected at rest; sign-out keeps the encrypted DB and its key (owner decision); only explicit account-data removal (later prompt) deletes `db.key`.
- `csharp-aot`: header, explicit types, `this.` rules, zero IL2xxx/IL3xxx and CA1416 warnings; no reflection.
- `do-not-do`: no secrets in logs, exceptions, or plain unprotected files on Windows.
- Plausible wrong fix: deriving the key from the user's password — sign-out/sign-in and password changes would brick the cache, and the password never reaches local storage. Another: using `Password=` with the hex string as text — that derives a different key from the text instead of using the raw 32 bytes.
- Do not change the store's public read/write API, the media cache (media files remain owner-only but unencrypted in v1), or any ViewModel.
- Stay strictly inside `Declared paths`; any required edit outside them is a blocker issue, not an ad-hoc change.

## Definition of done

- [ ] After sign-in through `ServerConnectionGateway` with `DesktopScopeKeyStore`, `scopes/<scopeKey>/workspace.db` does not start with `SQLite format 3\0`, and `scopes/<scopeKey>/db.key` exists (DPAPI-protected on Windows, mode `0600` elsewhere).
- [ ] Reopening with the same scope key returns all previously stored rooms/messages; opening without the key exposes no room title.
- [ ] A plaintext `workspace.db` created by prompts 1/3 is encrypted in place on first keyed open with no data loss.
- [ ] An unreadable DB is renamed to `workspace.db.unreadable-<ms>` and a fresh encrypted DB is created without throwing.
- [ ] Every test in Task 6 passes; `LayerDependencyTests` passes with the new quarantine entry.
- [ ] All `Verification` commands exit `0` with `0 Warning(s), 0 Error(s)`.

## Verification

```pwsh
# Run sequentially — never run dotnet build/test in parallel, and target .csproj directly:
dotnet build ui/Nx.UI.Core/Nx.UI.Core.csproj -c Release
dotnet build app/Nx.Shell/Nx.Shell.csproj -c Release
dotnet build app/Nx.Desktop/Nx.Desktop.csproj -c Release
dotnet test tests/app/Nx.UI.Tests/Nx.UI.Tests.csproj -c Release --verbosity minimal
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
dotnet publish app/Nx.Desktop/Nx.Desktop.csproj -c Release -r linux-x64
```

## Out of scope

- macOS Keychain, iOS Keychain/file-protection class, Android Keystore key wrapping (follow-up prompt; mobile heads keep the app-sandbox `0600` key file for now).
- Encrypting media cache files.
- A "remove account data from this device" UI and remote wipe handling.
- Auto sign-in / storing session tokens.
