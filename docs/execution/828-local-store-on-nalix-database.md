# 828 — The chat client keeps its local data in Nalix.Database

> **Type:** feat
> **Scope:** `ui/storage`, `app/shell`
> **Depends on:** none. No other prompt may edit `ui/Nx.UI.Storage/LocalStore/` at the same time
> **Declared paths:**
> - `Directory.Packages.props`, `.gitignore`, `.github/dependabot.yml`, `.github/workflows/ci.yml` (only the path filter `apk_re`)
> - `ui/Nx.UI.Storage/`
> - `ui/Nx.UI.Core/Storage/`, `ui/Nx.UI.Core/Rooms/ConversationRoomItem.cs`
> - `app/Nx.Shell/Services/Connection/`, `app/Nx.Shell/Services/Session/`, `app/Nx.Shell/Services/Storage/`
> - `app/Nx.Shell/Push/PushDeviceIdStore.cs`, `app/Nx.Shell/Faults/FaultClassifier.cs`, `app/Nx.Shell/ShellApplication.cs`, `app/Nx.Shell/Platform/Desktop/DesktopShell.cs`, `app/Nx.Shell/Platform/Protection/`
> - `app/Nx.Android/Linker/TrimSuppressions.xml`, `app/Nx.Desktop/Windows.x86.Suppressions.xml`, `app/Nx.Desktop/Windows.x86.targets` (only for a trim warning of the packages)
> - `scripts/android-emulator-check.sh`, `scripts/android-emulator-signin.py`, `scripts/test-seconds.json`, `scripts/test-windows-x86.ps1`
> - `tests/app/Nx.UI.Tests/`, `tests/architecture/Nx.Architecture.Tests/`, `tests/socket/Nx.Socket.Tests/Chat/SocketSessionOverseeTests.cs`
> - `docs/client-secret-storage.md`, `docs/deploy/packages.md`, `.agents/skills/avalonia-client/SKILL.md`, `.agents/skills/deploy-and-ci/SKILL.md`

## Context

The owner on 2027-01-01: the local store moves from SQLite to Nalix.Database 14.4.12. **Old local data is not transferred.** After the update the app starts with an empty store and takes everything from the server; the old files are deleted and no SQLite code stays. Lost once and accepted: drafts, unsent and refused messages with their files, the remembered places of saved files. The engine was measured and attacked before; do not write benchmarks.

## Findings

Verified at `f3e202738`:

- `SqliteLocalWorkspaceStore` (partial, `ui/Nx.UI.Storage/LocalStore/`) implements `ILocalWorkspaceStore`. `ServerConnectionGateway.OpenLocalStoreAsync` opens it, and falls back to memory when that fails. `CustomerStoreGate` wraps it. All database work already runs in order, off the UI thread, through `LocalStoreWorkQueue`.
- The key is `scopes/<scopeKey>/db.key`. The **same key opens the media cache**. `WindowsDpapiSecretProtector` uses the text `Nx.workspace.db.v1` as entropy: changing it loses every key.
- `FilePushDeviceIdStore` takes the folder of an account, and the check against a manipulated scope key, from `ClientStoragePaths.GetWorkspaceDatabasePath`. Its file must stay in `scopes/<scopeKey>/`, also when the store moves one folder deeper.
- `FaultClassifier.IsSessionObject` recognises a disposed store by the name of its type.
- An empty store needs no new screen: `WorkspaceLoader.LoadStoredAsync` returns false, the skeleton stands, `LoadNetworkAsync` fills it. `CatchUpAsync` skips conversations without stored messages.
- `FileRelease` learns the file of a recalled message from the stored row. If the row is not stored, no file is released. After an empty start a cached picture of a recalled message would stay for up to 90 days.
- `ConversationRoomItem.CustomerHandle` can hold a customer's phone number and is written into the stored room. The skill forbids that. Three tests expect the number in the stored room or its JSON: `ChannelRoomStateBehaviourTests` (`Dispose_KeepsPersistedChannelRoomsInTheWorkspaceDb`), `OmnichannelSupportStatusRemovedTests`, and with the in-memory store `MergedCustomerAndRemovedTagTests.MergeFirstSeenByTheListAfterAStart_TakesTheStoredPhoneOffThePanel`. `CustomerInfoViewModel.CanSaveCustomerInfo` waits for the loaded details, so an empty number of a stored room is not sent to the server.
- SQLite let two stores of one process open the same file. Nalix.Database locks the folder. `WorkspaceScopeRegistry.RemoveAsync` takes the account off its list first and disposes its session later, after up to three waits at a sign-out. A new sign-in in that time meets a store that is still open.
- `ShellApplication` makes the gateway and receives `SetAppInFront` on every head. `DesktopShell.OnExit` waits at most 2 s (`s_storeLimit`) and the process is gone when it returns; it does not close the stores.
- `LayerDependencyTests` keeps `Microsoft.Data.Sqlite` to one project and names it in a second list; `PlatformPackageMajorTests` and `DeadMemberAllowList` name SQLite things too. About 30 test files open a `SqliteConnection` to look into or spoil the file.
- `android-emulator-check.sh` looks for `libsqlite3mc`, `android-emulator-signin.py` for `workspace.db`. `apk_re` in `ci.yml` does not contain `ui/Nx.UI.Storage/`, so today a change of the store does not start the emulator. The skill `deploy-and-ci` lists what starts it.
- `THIRD-PARTY-NOTICES.md` lists copied source only. There is no licence screen and no SBOM. Nothing to change there.

Verified on the engine (14.4.11 and the sources of 14.4.12):

- `TieredMemoryBudgetBytes` is enforced since 14.4.11. With 8 MB and the default page of 1,024 rows, a page of 40 messages takes 15 ms; with 16 MB and 128 rows 0.6 ms.
- `AutoCheckpointIntervalSeconds` does nothing for a plain data source. Without a checkpoint the log only grows, and deleted text stays in it and in the old image.
- With `VerifyTieredPagesOnOpen` off, damage in a page shows at the first read or checkpoint, and every later checkpoint fails until the store is rebuilt. `Build()` succeeds again at the next start, so the damage must be remembered outside the folder.
- Range reads of an ordered index only run upward: store the negated sequence to read the newest first.
- The table generator comes with the package `Nalix.Database.Abstractions` and works with a reference to `Nalix.Database` alone under central versions with transitive pinning (built once with 14.4.12, 0 warnings).
- `DatabaseEncryptionErrorCode.UnsupportedFormatVersion` means a newer package wrote the vault. It is the same exception type as a damaged vault.

Suspected: trim or AOT warnings of the package on Android and win-x86 that the trial did not see.

## Decided

1. **Package.** `Nalix.Database` 14.4.12, referenced by `Nx.UI.Storage` only. The other Nalix packages stay at their version. Both SQLite packages go. Table code comes from the package's source generator (D6).
2. **Settings.** `messages` and kept messages `Tiered`, the other tables normal; `TieredMemoryBudgetBytes` 16 MB, `PageSlotCapacity` 128, `VerifyTieredPagesOnOpen` off, `MaxWalSegmentBytes` 8 MB, `SyncMode` `FlushPerCommit`, `CheckpointOnDispose` off, `UseSchemaVersion(1)` with automatic upgrade, `UseEncryption` with the key of `db.key` and `CipherSuiteType.Salsa20Poly1305` (the present ChaCha20 is about 6 times slower on Mono arm64). Say why beside each value that looks arbitrary.
3. **Shape.** One `Guid` key per table. The payload stays the JSON of `LocalStoreJsonContext`. Columns beside it only for what is searched: messages by (room, negated sequence), by expiry and by object id; kept messages and saved paths by room. The behaviour of `ILocalWorkspaceStore` stays, including the limit of 400 messages a room, duplicate ids, released files, hidden and expired rows, and the cursor written in one transaction with its rows.
4. **Threads.** The ordered queue stays. All engine calls, a checkpoint too, run on it. No `DatabasePartition`, no second writer.
5. **Place.** `scopes/<scopeKey>/store-1`. The number is the file format. A later package that cannot read the format gets the next number; say so beside the version in `Directory.Packages.props`.
6. **Opening.** It first waits until an earlier store of the same account in this process has finished closing, without counting that in the 5 s below: otherwise a quick new sign-in would run from memory until the next start. After that `Build()` is the first thing that touches the folder. What can go wrong:
   - *Busy, no access, disk full, newer schema, newer format (`UnsupportedFormatVersion`), key missing*: move and delete nothing; memory for this run, as now. Before that, *busy* and *no access* are tried again for about 5 s, because a virus scanner or the process that is just ending lets go soon.
   - *Damage* (`DatabaseCorruptionException`, or `DatabaseEncryptionException` for a damaged vault, header or failed authentication; a wrong key only when `db.key` itself was read properly): rename the folder to `store-1.damaged`, open **that** with `OpenRescue()`, carry drafts, kept messages and saved paths into a new empty store, then delete it. If the app dies in between, the next opening finishes. If the rescue fails, only the newest set-aside folder is kept. If the folder cannot be renamed, nothing else is done: memory for this run.
   - *Damage found later*, at a read or a checkpoint: leave a mark beside the folder (not in it). The next opening that sees the mark takes the damage path without trying `Build()` on the folder, and removes the mark only when the new store stands.
   An error that is in neither list is not damage either: memory for this run. An unexpected exception inside a transaction, or an engine that refuses further work, leads to dispose and one new `Build()`.
7. **Checkpoints.** Always `CreateSnapshot` with both purge arguments true, only when nothing else is queued:
   - a removal waits (recall, hide, clear, expiry, removed room or member, trim): at the latest 15 minutes after the first; an erasure: at once;
   - 5,000 or more rows written since the last, after about 5 s of quiet;
   - the app leaves the front, the account closes or the app ends: when a removal waits or 1,000 rows were written;
   - after a failed write or checkpoint (full disk, file held by another program): again after about a minute.
   After a start that replays a log, a removal counts as waiting. `SetAppInFront(false)` also comes each time a desktop window loses the focus, hence the thresholds. The gateway knows the open stores; `ShellApplication.SetAppInFront` and the exit in `DesktopShell` ask it, so no interface of the view models changes. The end of the app stays within its present wait of 2 s, drafts first; a checkpoint that does not fit is not waited for, a commit is.
8. **Old files.** One small sweep at app start, in the background, without waiting for a sign-in: in every folder under `scopes`, delete what begins with `workspace.db` and folders `store-<n>` with a smaller number, with what is set aside beside them. Errors are ignored; it runs at every start. `db.key` and everything that begins with it is never touched. This is the owner's explicit exception from "local data is never deleted"; signing out and switching the server still delete nothing.
9. **Media cache.** The store holds a mark that the media cache of its account was emptied for it. An opened store without the mark empties that account's folder (`MediaDiskCache.ClearAll` on `media/<scopeKey>` beside the scopes of the key store, not all accounts), then writes the mark, before the store is used. So an app that dies in between does it at the next start, and a store made after damage does it too. Not when opening failed and memory is used. A file that cannot be deleted does not stop the opening.
10. **Phone number.** `CustomerHandle` gets `[JsonIgnore]` like the tags beside it. It stays available in memory as before; after a start it is there once the customer's details are loaded. In the first two tests of the finding the expectation becomes an empty number; the third keeps its own until 829.
11. **Lost key.** What `FileScopeKeyStore` and `LostKeyRecovery` do for `workspace.db` today they do for the store folder.

## Tasks

1. Package, tables, store, opening, checkpoints, sweep. Then remove `SqliteLocalWorkspaceStore`, `LocalStoreMigrator`, `LocalStoreSchema`, `LocalStoreRecovery` and everything only SQLite needed. `InMemoryLocalWorkspaceStore` stays (829).
2. Move the tests. Tests of behaviour keep their expectations and change only how they open and look into the store. Tests of SQLite's own migration go. Name each removed test and its reason in the pull request.
3. New tests, at least:
   - another process that holds the store is refused, and no file is moved; when it lets go within the wait, the store opens;
   - the same account signs in again while its earlier session is still closing: the new session has the store on disk, not memory;
   - damage that only a read or a checkpoint finds is repaired at the next opening, although `Build()` would succeed;
   - a vault with a newer format number is left as it is;
   - on Windows, a foreign handle on each file at opening and during a checkpoint: no damage path, and the next try works;
   - a child process killed while writing: every acknowledged message, draft and kept message is there. No new project for it: the test assembly starts itself;
   - a removed text is in none of the files after the checkpoint, and is found before it. Search with encryption **and** `CompressSnapshots` off, otherwise the search proves nothing; remember the swap file;
   - a removal waits at most 15 minutes, after a kill too (fake clock);
   - a full disk at opening, writing and checkpoint through an `IStorageDevice` of the test, and recovery afterwards;
   - damage in the vault, the image, the log and a message page; death in the middle of a rescue; kept messages and drafts survive where they can be read;
   - the sweep: account signed in, signed out, files with the suffixes of today (`-wal`, `-shm`, `.damaged`, `.unreadable-`, `.lost-key`), a locked file, `db.key` untouched;
   - a picture in the media cache is gone after an empty store was created, also when the app died between creating and emptying; it stays after an ordinary opening and after a failed one, and so do the pictures of another account;
   - a stored room does not contain the customer's phone number;
   - after close nothing holds a file: the folder can be deleted on Windows;
   - a small store made with this package version, kept as a fixture with an invented key and invented data (one `.zip`, which git and `NamingTests` already treat as binary), opens and reads. It fails when a later package cannot read today's files.
4. Scripts and CI: the emulator check expects no SQLite library, the sign-in script finds the new store after the restart; `ui/Nx.UI.Storage/` goes into `apk_re`, with a case in `AndroidReleaseBuildTests` and the line about it in the skill `deploy-and-ci`. Keep the shard seconds up to date.
5. Guards: quarantine of `Nalix.Database` to `Nx.UI.Storage`; SQLite allowed nowhere.
6. Documents and the skill: how the data is stored, when deleted text leaves the disk, the folder number, `Build()` first, rescue on a copy. Remove the SQLite sentences. The owner rule "never deletes local data" in the skill stays and names the one exception of Decided 8.

## Constraints

- D6, D9 (one folder per account, as now), D11, D17. No store, key or media file is opened before the server's value is there.
- Never `Buffered`, never `OpenRescue()` on the live folder, never delete or set aside because a file is busy. The likely wrong fix is one `catch` for all of these.
- Logs name kinds of errors only: no path with an account, no text, no number.
- No message to the user, no setting, no import, no switch back to SQLite, no server change.
- No test asserts milliseconds.
- Stay strictly inside `Declared paths`; any required edit outside them is a blocker issue, not an ad-hoc change.

## Definition of done

- [ ] `git grep -il sqlite -- app ui tests scripts .github Directory.Packages.props docs/client-secret-storage.md docs/deploy .agents` names only the guard that forbids it and the notes and tests about deleting `workspace.db`.
- [ ] Every test of task 3 exists, and at least those for removed text, the busy file, the second sign-in, the mark of damage, the sweep and the kill fail when their rule is reverted (say how you saw it).
- [ ] The tests of `ILocalWorkspaceStore` behaviour pass with unchanged expectations, apart from the phone number in the tests named in Findings.
- [ ] `Nx.UI.Tests`, `Nx.Architecture.Tests` and `Nx.Socket.Tests` are green.
- [ ] `ci.yml` and `ios.yml`, both started by hand on the branch, are green with the jobs for Windows x64, Windows x86, the installer and the Android emulator **run, not skipped**. Run numbers stand in the pull request.
- [ ] The pull request names the size of the Android package before and after; it is not larger.
- [ ] `python3 .agents/check_instructions.py` reports 0 findings.

## Verification

```bash
dotnet build ui/Nx.UI.Storage/Nx.UI.Storage.csproj -c Release
dotnet build app/Nx.Desktop/Nx.Desktop.csproj -c Release
dotnet build tests/app/Nx.UI.Tests/Nx.UI.Tests.csproj -c Release
dotnet test tests/app/Nx.UI.Tests/Nx.UI.Tests.csproj -c Release --no-build --filter "FullyQualifiedName~LocalStore"
dotnet test tests/app/Nx.UI.Tests/Nx.UI.Tests.csproj -c Release --no-build
dotnet build tests/socket/Nx.Socket.Tests/Nx.Socket.Tests.csproj -c Release
dotnet test tests/socket/Nx.Socket.Tests/Nx.Socket.Tests.csproj -c Release --no-build --filter "Category!=Integration"
dotnet build tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --no-build
dotnet publish app/Nx.Desktop/Nx.Desktop.csproj -c Release -r linux-x64
```

## Out of scope

- The in-memory store (829).
- Search in local messages, other tables, a larger limit per room.
- The trial on a real phone before the release: the owner.
- The speed of ChaCha20 in `Nalix.Codec`.
