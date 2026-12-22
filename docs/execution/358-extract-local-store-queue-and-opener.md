# 358 — Extract the worker queue and the database opener from `SqliteLocalWorkspaceStore`

> **Type:** refactor
> **Scope:** `ui/storage`, the client's local SQLite store. No schema, SQL, encryption or public API change.
> **Depends on:** none
> **Declared paths:**
> - `ui/Nx.UI.Storage/LocalStore/SqliteLocalWorkspaceStore.cs`
> - `ui/Nx.UI.Storage/LocalStore/LocalStoreWorkQueue.cs`
> - `ui/Nx.UI.Storage/LocalStore/LocalStoreDatabaseOpener.cs`
> - `tests/architecture/Nx.Architecture.Tests/LocalStoreResponsibilityStructureTests.cs`

## Context

`SqliteLocalWorkspaceStore` mixes three responsibilities: a dedicated worker thread that serializes work, opening and keying the database file (including in-place encryption and moving unreadable files aside), and the queries. The first two have no knowledge of rooms or messages. Moving them out leaves the store with queries and lets threading and encryption code be read on its own.

## Findings

- Verified: the queue is `_queue`, `_workerDone`, `_worker`, `_workerThreadId`, `WorkerLoop` and both `RunAsync` overloads in `ui/Nx.UI.Storage/LocalStore/SqliteLocalWorkspaceStore.cs`.
- Verified: the opener is `s_providerInitialized`, `SqliteNotADb`, `OpenRawAsync`, `TryVerifyAsync`, `OpenKeyedAsync`, `TryEncryptPlaintextAsync`, `MoveAside`, plus the directory and file-mode handling inside `OpenAsync`.
- Verified: `WorkerThreadId` is public and read by `tests/app/Nx.UI.Tests/LocalStoreWorkerTests.cs:65`; `StripBytes` is used by `InMemoryLocalWorkspaceStore.cs:370`. Both stay on the store.
- Verified: four architecture test classes read SQL text and method bodies from `SqliteLocalWorkspaceStore.cs` (`LocalStoreReplaceStructureTests`, `LocalStoreCursorTransactionStructureTests`, `ClientPerformanceStructureTests`, `ClientSyncHotPathStructureTests`). The queries therefore stay in that file.
- Suspected: `DisposeAsync` depends on the exact order of completing the queue, waiting for the worker and closing the connection. Read it in full before moving anything, and keep that order.

## Tasks

1. `LocalStoreWorkQueue` (`internal sealed`): owns the channel, the thread and the completion source. Constructor takes the scope key (thread name `Nx.LocalStore.<scope>`) and blocks until the thread has started, as today. Members: `int WorkerThreadId`, both `RunAsync` overloads, and what `DisposeAsync` of the store needs to stop accepting work and await the worker.
2. A call after shutdown must still throw `ObjectDisposedException` whose `ObjectName` is `SqliteLocalWorkspaceStore`.
3. `LocalStoreDatabaseOpener` (`internal static`): one entry point `Task<SqliteConnection> OpenAsync(string path, byte[]? key, CancellationToken ct)` that initializes the provider, prepares the directory, opens and keys the database, and sets file modes. Migration, pragmas and the first purge stay in `SqliteLocalWorkspaceStore.OpenAsync`, in the same order. A failure after the connection was opened must still dispose it.
4. The store delegates to both types. Its public surface does not change.
5. Add `LocalStoreResponsibilityStructureTests.SqliteStore_DelegatesThreadingAndOpening`: the store file contains none of `new Thread(`, `Channel.CreateUnbounded`, `PRAGMA hexkey`, `PRAGMA hexrekey`; the queue file contains no `Sqlite` type usage except the `nameof` of task 2; the opener file contains neither `INSERT INTO` nor `LocalStoreMigrator`.

## Constraints

- `avalonia-client`: all SQLite work stays on the one dedicated thread, with no `SynchronizationContext`. Do not replace the thread with `Task.Run` or a semaphore.
- `PRAGMA hexkey` stays the first statement on a keyed connection. The key never reaches a log, an exception message or a connection string.
- An unreadable database is moved aside, never deleted.
- Plausible wrong fix: splitting the store into partial files. That only moves lines; the responsibilities stay in one type.
- `csharp-aot`, `do-not-do`: licence header, explicit types, no `Nx` type prefix, no line-count pins.
- Stay strictly inside `Declared paths`; any required edit outside them is a blocker issue.

## Definition of done

- [ ] `LocalStoreResponsibilityStructureTests.SqliteStore_DelegatesThreadingAndOpening` passes.
- [ ] `LocalStoreWorkerTests`, `LocalStoreMigrationTests`, `FileScopeKeyStoreTests` and `HideMessageForMeTests` pass without editing any file under `tests/app`.
- [ ] The four architecture test classes named in Findings pass unchanged.
- [ ] Every `Verification` command exits `0` with `0 Warning(s), 0 Error(s)`.

## Verification

```bash
dotnet build ui/Nx.UI.Storage/Nx.UI.Storage.csproj -c Release
dotnet test tests/app/Nx.UI.Tests/Nx.UI.Tests.csproj -c Release --verbosity minimal
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
```

## Out of scope

- `InMemoryLocalWorkspaceStore`, `LocalStoreSchema`, `LocalStoreMigrator`, query changes and new indexes.
