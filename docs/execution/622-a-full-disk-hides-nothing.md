# 622 — client: a full disk or a damaged local database hides nothing the server sent, and the storage screen tells the truth

- **Type:** fix
- **Scope:** client (local store, room and message loading, storage settings)
- **Depends on:** none
- **Declared paths:**
  - `app/Nx.Shell/Services/Rooms/RoomSyncSessionService.cs`
  - `app/Nx.Shell/Services/Omnichannel/OmnichannelRoomSessionService.cs`
  - `ui/Nx.UI.Storage/LocalStore/**`, except `FileScopeKeyStore.cs` and `ScopeKeyUnavailableException.cs` (prompt 623)
  - `ui/Nx.UI.Storage/LocalStorageUsageService.cs`, `ui/Nx.UI.Storage/MediaDiskCache.cs`
  - `ui/Nx.UI.Core/Models/StorageUsageSnapshot.cs`, `ui/Nx.UI.Core/Abstractions/IStorageUsageService.cs`, `socket/Nx.Socket/Storage/StorageUsageSnapshot.cs` (only if it is the same figure)
  - `ui/Nx.UI.ViewModels/Settings/SettingsStorageViewModel.cs`, `SettingsViewModel.cs`, `ui/Nx.UI.ViewModels/Shell/AppShellViewModel.cs` (the storage service call only)
  - `ui/Nx.UI.Components/Views/Settings/StorageSettingsView.axaml`, `ui/Nx.UI.Showcase/Fakes/SimulatedStorageUsageService.cs`, `app/Nx.Shell/ShellApplication.cs` (the storage service line only)
  - `ui/Nx.UI.Core/Resources/Strings.resx`, `Strings.en.resx`, `ui/Nx.UI.Core/Localization/LocalizationService.Strings.cs`
  - `tests/app/Nx.UI.Tests/**`

## Findings (read on `origin/master` 085cf6be; nothing was reproduced)

1. **With a full disk an online member does not see what others wrote.** `RoomSyncSessionService.LoadRoomsAsync`, `LoadMessagesAsync` and `LoadMembersAsync` read the server's answer and write it to SQLite in one `try`. A failed write goes to the same `catch` as a failed request: the answer is thrown away, the stored rows come back and the load counts as failed. `OmnichannelRoomSessionService.SyncMessagesAsync` does the same for customer conversations. `CacheSentAsync` already treats its write as best effort.
2. **A damaged database is never repaired.** `LocalStoreDatabaseOpener` sets a file aside only on `SQLITE_NOTADB` (26). `SQLITE_CORRUPT` (11) is thrown to `ServerConnectionGateway.OpenLocalStoreAsync`, which opens an in-memory store: drafts and unsent messages are then lost at every restart, without a word. When the damage shows only on a later page, reads and writes of the running store fail, at every start again.
3. **The storage screen shows invented figures.** `LocalStorageUsageService` counts 12.5 MB for each other account, adds that to media that already holds theirs, and shows 18.4, 6.2 and 4.8 MB for an empty installation. "Clear cache" empties `<root>/cache`, which nothing writes, so its button is never enabled; the media cache that can be downloaded again (up to 1 GB) cannot be cleared at all.

## Decided

**A write that fails**
- What the server answered is what the member sees, whether or not it could be stored. A failed write of the store never marks a load as failed and never returns older rows instead.
- For messages the rows returned are the readable stored ones with the server's rows over them and what the answer hides or clears taken out, in the order and to the limit of a normal load. A hidden, cleared or recalled message never comes back because the disk is full. `HistoryRemoved` is raised as after a successful write.
- The cursor is not moved by a write that failed, so the next load asks for the same changes again. A long customer conversation is still read to its end.
- A failed read of the store leaves the server's rows alone. A failed request behaves as today.

**A damaged database**
- `SQLITE_CORRUPT` at open, during the migration or in the purge at open: the file is set aside as an unreadable one is today, and a new store starts. No full integrity check at each start.
- The same error in a running store is remembered on disk, so that the next open sets the file aside.
- Before that, drafts and unsent messages that can still be read are carried over, each on its own, so one bad row does not lose the others.
- A file that is locked, on a full disk or written by a newer version is never set aside.
- One set-aside database per scope is kept, the newest.

**The storage screen**
- Every figure is measured, or is not shown. No baseline and no estimate per account. The media row covers all accounts of this device, and its text says so if the current one does not; the row for other accounts goes unless it can be measured without counting anything twice.
- "Clear" empties the media cache through `MediaDiskCache`, safely beside a running download, and the figure after it is measured. Files of messages that are not sent yet, drafts, captures and the database stay. If the media of the other accounts on this device goes too, the text says so.
- Remove what nothing uses afterwards, in the showcase and the texts too.

## Definition of done

- [ ] For the room list, internal messages, members and customer messages: a store whose writes fail with `SQLITE_FULL` gives the server's rows, not marked as failed. Through the real SQLite store (for example with `PRAGMA max_page_count`), not only a double.
- [ ] A recall, a hidden message and a cleared history in such an answer are gone from what is returned; the next load with a working store stores everything.
- [ ] A database with a damaged page, encrypted and plain, opens afterwards as a new store with the drafts and unsent messages that could be read; the damaged file is still there. The two shapes: the error at open, and the error in a running store followed by a new open.
- [ ] A locked, a full and a too-new database are not set aside.
- [ ] The storage figures of two accounts equal the files on disk; clearing empties the media cache and keeps an unsent file; the button works in the real view.
- [ ] Each new test fails when its production line is reverted.

## Constraints

- `avalonia-client` skill: no secret is deleted or created here; keys are prompt 623.
- Nothing is logged about content, names or paths of members.

## Verification

```bash
dotnet build tests/app/Nx.UI.Tests/Nx.UI.Tests.csproj -c Release -p:EnableSourceLink=false -p:EnableSourceControlManagerQueries=false
dotnet test tests/app/Nx.UI.Tests/Nx.UI.Tests.csproj -c Release --no-build --verbosity minimal
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
dotnet build app/Nx.Desktop/Nx.Desktop.csproj -c Release -p:EnableSourceLink=false -p:EnableSourceControlManagerQueries=false
```

## Out of scope

- A notice that the disk is full; the lost wrap key and `known_hosts.json` (prompt 623).
