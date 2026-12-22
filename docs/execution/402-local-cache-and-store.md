# 402 — Local media cache and message store

> **Type:** fix, perf
> **Scope:** ui
> **Depends on:** none
> **Declared paths:**
> - `ui/Nx.UI.Storage/**`
> - `ui/Nx.UI.Core/Abstractions/ILocalWorkspaceStore.cs`: only removal of dead members
> - `tests/app/Nx.UI.Tests/**`: only tests and doubles of the media cache and the local store

## Findings

- Verified: the timeline asks `MediaDiskCache` for each attachment row on each rebuild whether the file exists, on the UI thread. Each question builds a path and reads the file's metadata.
- Verified: `SqliteLocalWorkspaceStore` has 809 lines for rooms, messages, sync cursor, members, labels, drafts and saved paths.
- Hypothesis: `DeleteRoomRowsAsync` leaves the rows of `saved_attachments`, so the path of a downloaded file stays after the room is gone.
- Hypothesis: `SweepAsync` of the cache does its work synchronously behind an async signature.
- Hypothesis: `ReplaceRoomMessagesAsync`, `SetHighestModSeqAsync` and `PurgeExpiredAsync` are called only by tests. Check whether expired messages are purged another way before removing the last one; a missing purge is a bug to fix, not dead code.

## Tasks

1. The cache answers "present" from memory. Write, delete, sweep and a failed read keep it correct, also when a file is removed from outside.
2. Removing a room removes its saved paths. The file the user saved stays.
3. Split the store class by area into partial files or helper types; the interface stays one.
4. The sweep must not block the caller. Remove members that only tests call.

## Constraints

- The local data stays per account and server; nothing readable for another account.
- Parameterized SQL only. No secret or message text in logs.

## Definition of done

- [ ] A test shows that repeated questions read no metadata, and that each of write, delete, sweep and outside removal gives the right answer.
- [ ] A test shows that removing a room leaves no row for it in any table.
- [ ] Every `Verification` command exits `0` with `0 Warning(s), 0 Error(s)`.

## Verification

```pwsh
dotnet build app/Nx.Desktop/Nx.Desktop.csproj -c Release
dotnet test tests/app/Nx.UI.Tests/Nx.UI.Tests.csproj -c Release --verbosity minimal
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
```

## Out of scope

- The timeline (395), session tokens and the file picker (403).
