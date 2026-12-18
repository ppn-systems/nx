# 1 — Add the per-scope SQLite local workspace store (`workspace.db`) to the client core

> **Type:** feat
> **Scope:** `ui/core` local store (shared: package configuration)
> **Depends on:** none
> **Declared paths:**
> - `Directory.Packages.props`
> - `ui/Nx.UI.Core/Nx.UI.Core.csproj`
> - `ui/Nx.UI.Core/Storage/ClientStoragePaths.cs`
> - `ui/Nx.UI.Core/Abstractions/ILocalWorkspaceStore.cs`
> - `ui/Nx.UI.Core/LocalStore/**`
> - `tests/app/Nx.UI.Tests/LocalWorkspaceStoreTests.cs`
> - `tests/architecture/Nx.Architecture.Tests/LayerDependencyTests.cs`
> - `docs/execution/1-client-sqlite-local-store.md`

## Context

The client keeps rooms, messages, members, labels, drafts and saved-attachment paths only in memory (`RoomStateCache`, `RoomDraftStore`), so every app start and every room open reloads everything from the server, and nothing is visible offline. The owner wants one SQLite file per account scope (`ScopeKey`) holding rooms, messages, members, labels, drafts, saved attachments and each room's `highest_mod_seq`, so the UI renders from disk in < 10 ms and syncs only the delta. This prompt delivers **only the store** (schema, read/write API, in-memory twin for showcase/tests, tests). Wiring it into the session/ViewModels is prompt 3; encryption at rest is prompt 5. The DB is **kept across sign-out** (owner decision, recorded in `.agents/skills/avalonia-client/SKILL.md` "Signing out keeps local data").

## Findings

- Verified: no SQLite package exists in central package management; data packages are only `Dapper.AOT` and `Npgsql` — `Directory.Packages.props:21-28`.
- Verified: `Nx.UI.Core` has no Avalonia reference and only references `Microsoft.Extensions.Logging.Abstractions` + contracts — `ui/Nx.UI.Core/Nx.UI.Core.csproj:7-16`. The `avalonia-client` skill assigns the SQLite local store to `ui/Nx.UI.Core` — `.agents/skills/avalonia-client/SKILL.md` Layout block.
- Verified: client app data root is `%LocalAppData%/PPNSystems/Nx` (`ClientStoragePaths.AppDataRootDirectory`), media is `…/media` — `ui/Nx.UI.Core/Storage/ClientStoragePaths.cs:13-30`. There is no `scopes` directory yet.
- Verified: `ServerScopeKey.Compute` returns exactly 16 lowercase hex characters — `ui/Nx.UI.Core/Models/ServerScopeKey.cs:22-37`.
- Verified: package quarantine is enforced by `s_quarantinedPackages` — `tests/architecture/Nx.Architecture.Tests/LayerDependencyTests.cs:60-70`.
- Verified: UI models to persist and their fields: `ConversationRoomItem` (`ui/Nx.UI.Core/Models/ConversationRoomItem.cs`, has `byte[]? AvatarBytes` at line 100), `ChatMessageItem` (`ui/Nx.UI.Core/Models/ChatMessageItem.cs`, has no `ModSeq`/expiry fields; `Attachment.ImageBytes` lives in `ChatAttachmentPreview.cs:39`), `ConversationMemberItem` (`AvatarBytes` at line 36), `ConversationLabelItem`, `RoomDraftState(string Text, QuoteReplyPreview? QuoteReply, ComposerMode Mode)` (`ui/Nx.UI.Core/Models/RoomDraftState.cs:9`).
- Verified (nuget.org flat-container API, 2026-12-18): `Microsoft.Data.Sqlite.Core` `11.0.1` targets `net10.0` and depends on `SQLitePCLRaw.core` `3.0.5`; `SQLite3MC.PCLRaw.bundle` `2.8.0` (SQLite3 Multiple Ciphers, MIT) depends on `SQLitePCLRaw.core` `3.0.2`, so both resolve together. SQLite3MC works as plain SQLite when no key is set, and prompt 5 turns on encryption with `PRAGMA key` without changing packages. (`Microsoft.Data.Sqlite` `10.0.16` pins `SQLitePCLRaw` `2.1.14`, which SQLite3MC `2.6+` cannot use — do not pick it.)
- Suspected: the bundle must be initialized once per process with `SQLitePCL.Batteries_V2.Init()` before the first `SqliteConnection` when using `Microsoft.Data.Sqlite.Core` (no bundle auto-init). Check: `OpenAsync` fails with "You need to call SQLitePCL.raw.SetProvider()" if not.
- Suspected: `System.Text.Json` source generation handles the `required`/`init` members of these records. Check: the round-trip tests in Task 6 fail if it does not; if a type cannot be generated, store that type with explicit columns instead of JSON.

## Tasks

1. **Packages.** In `Directory.Packages.props` add `<PackageVersion Include="Microsoft.Data.Sqlite.Core" Version="11.0.1" />` and `<PackageVersion Include="SQLite3MC.PCLRaw.bundle" Version="2.8.0" />` to the "Microsoft Extensions & Data" group. In `ui/Nx.UI.Core/Nx.UI.Core.csproj` add `<PackageReference Include="Microsoft.Data.Sqlite.Core" />` and `<PackageReference Include="SQLite3MC.PCLRaw.bundle" />`. Do **not** reference `Microsoft.Data.Sqlite` (meta package) or `SQLitePCLRaw.bundle_e_sqlite3`. In `LayerDependencyTests.s_quarantinedPackages` add `("Microsoft.Data.Sqlite", ["Nx.UI.Core"])`, `("SQLitePCLRaw", ["Nx.UI.Core"])` and `("SQLite3MC", ["Nx.UI.Core"])` (the prefix rule also covers `Microsoft.Data.Sqlite.Core`). Initialize the provider once (thread-safe, e.g. a `static readonly Lazy<bool>` or `Interlocked` guard in `SqliteLocalWorkspaceStore`) with `SQLitePCL.Batteries_V2.Init()` before the first connection. If restore fails or the provider cannot be initialized, open a `blocked` issue with the exact error instead of switching packages.
2. **Paths.** In `ClientStoragePaths` add `public static string ScopesDirectory => Path.Combine(AppDataRootDirectory, "scopes");` and `public static string GetWorkspaceDatabasePath(string scopeKey)` returning `Path.Combine(ScopesDirectory, scopeKey, "workspace.db")`. It must throw `ArgumentException` unless `scopeKey` matches 16 lowercase hex chars (`[0-9a-f]{16}`) — this blocks path traversal.
3. **Port.** Create `ui/Nx.UI.Core/Abstractions/ILocalWorkspaceStore.cs` (`public interface ILocalWorkspaceStore : IAsyncDisposable`) with exactly:
   - `string ScopeKey { get; }`
   - `Task<IReadOnlyList<ConversationRoomItem>> LoadRoomsAsync(CancellationToken ct = default);`
   - `Task ReplaceRoomsAsync(IReadOnlyList<ConversationRoomItem> rooms, CancellationToken ct = default);` — authoritative list: upsert all, delete rooms not in the list **and** their messages, members, sync state, drafts.
   - `Task UpsertRoomAsync(ConversationRoomItem room, CancellationToken ct = default);`
   - `Task RemoveRoomAsync(Guid roomId, CancellationToken ct = default);` (same cascade as above for one room)
   - `Task<IReadOnlyList<ChatMessageItem>> LoadMessagesAsync(Guid roomId, int limit, CancellationToken ct = default);` — newest `limit` rows by `room_seq`, returned in ascending `room_seq`, excluding rows whose `expires_at_unix_ms > 0 AND expires_at_unix_ms <= now` (use the injected `TimeProvider`).
   - `Task UpsertMessagesAsync(Guid roomId, IReadOnlyList<StoredMessage> messages, CancellationToken ct = default);` — upsert by `message_id`; a row is replaced only when incoming `ModSeq >= stored mod_seq`.
   - `Task ReplaceRoomMessagesAsync(Guid roomId, IReadOnlyList<StoredMessage> messages, CancellationToken ct = default);` — delete all messages of the room, then insert, in one transaction.
   - `Task<long> GetHighestModSeqAsync(Guid roomId, CancellationToken ct = default);` (returns `0` when unknown)
   - `Task SetHighestModSeqAsync(Guid roomId, long modSeq, CancellationToken ct = default);` — stores `max(existing, modSeq)`; never moves backwards.
   - `Task<IReadOnlyList<ConversationMemberItem>> LoadMembersAsync(Guid roomId, CancellationToken ct = default);` / `Task ReplaceMembersAsync(Guid roomId, IReadOnlyList<ConversationMemberItem> members, CancellationToken ct = default);`
   - `Task<IReadOnlyList<ConversationLabelItem>> LoadLabelsAsync(CancellationToken ct = default);` / `Task ReplaceLabelsAsync(IReadOnlyList<ConversationLabelItem> labels, CancellationToken ct = default);`
   - `Task<IReadOnlyDictionary<Guid, RoomDraftState>> LoadDraftsAsync(CancellationToken ct = default);` / `Task SaveDraftAsync(Guid roomId, RoomDraftState? draft, CancellationToken ct = default);` — `null`, or whitespace `Text` with `QuoteReply == null`, deletes the row.
   - `Task<IReadOnlyDictionary<Guid, string>> LoadSavedAttachmentPathsAsync(CancellationToken ct = default);` / `Task SetSavedAttachmentPathAsync(Guid messageId, string localPath, CancellationToken ct = default);`
4. **Types** in `ui/Nx.UI.Core/LocalStore/`:
   - `StoredMessage.cs`: `public sealed record StoredMessage(ChatMessageItem Message, long ModSeq, long ExpiresAtUnixMs);`
   - `LocalStoreJsonContext.cs`: `internal sealed partial class LocalStoreJsonContext : JsonSerializerContext` with `[JsonSerializable]` for `ConversationRoomItem`, `ChatMessageItem`, `ConversationMemberItem`, `ConversationLabelItem`, `RoomDraftState`. Never reflection-based `JsonSerializer` overloads.
   - `LocalStoreSchema.cs`: `internal static class LocalStoreSchema` with `public const int CurrentVersion = 1;` and the v1 DDL as `const string`s. Tables (every one `WITHOUT ROWID` where it has a natural PK): `rooms(room_id TEXT PRIMARY KEY, sort_key INTEGER NOT NULL, payload TEXT NOT NULL)`, `messages(message_id TEXT PRIMARY KEY, room_id TEXT NOT NULL, room_seq INTEGER NOT NULL, mod_seq INTEGER NOT NULL, expires_at_unix_ms INTEGER NOT NULL, payload TEXT NOT NULL)` + `CREATE INDEX ix_messages_room_seq ON messages(room_id, room_seq)`, `members(room_id TEXT NOT NULL, member_id TEXT NOT NULL, ordinal INTEGER NOT NULL, payload TEXT NOT NULL, PRIMARY KEY(room_id, member_id))`, `labels(label_id TEXT PRIMARY KEY, ordinal INTEGER NOT NULL, payload TEXT NOT NULL)`, `drafts(room_id TEXT PRIMARY KEY, payload TEXT NOT NULL)`, `saved_attachments(message_id TEXT PRIMARY KEY, local_path TEXT NOT NULL)`, `room_sync_state(room_id TEXT PRIMARY KEY, highest_mod_seq INTEGER NOT NULL)`, `kv(key TEXT PRIMARY KEY, value TEXT NOT NULL)`. GUIDs stored as `ToString("D")`. `rooms.sort_key` = `LastActivityAtUtc.ToUnixTimeMilliseconds()`; `LoadRoomsAsync` orders by `sort_key DESC`. Members/labels keep input order via `ordinal`.
   - Before serializing, strip bytes: rooms/members `with { AvatarBytes = null }`, messages `Attachment = Attachment with { ImageBytes = null }`. Bytes belong to the media disk cache (prompt 2), never to the DB.
5. **Implementation** `ui/Nx.UI.Core/LocalStore/SqliteLocalWorkspaceStore.cs`: `public sealed class SqliteLocalWorkspaceStore : ILocalWorkspaceStore`.
   - Factory: `public static async Task<SqliteLocalWorkspaceStore> OpenAsync(string scopeKey, string? databasePath = null, TimeProvider? time = null, CancellationToken ct = default)`; `databasePath ?? ClientStoragePaths.GetWorkspaceDatabasePath(scopeKey)` (scope key validated in both cases).
   - Create the directory; on non-Windows set the directory to `UnixFileMode.UserRead | UserWrite | UserExecute` and the DB file (after first open) to `UserRead | UserWrite` via `File.SetUnixFileMode` (guard with `OperatingSystem.IsWindows()`).
   - One `SqliteConnection` (`Mode=ReadWriteCreate;Cache=Private;Pooling=False`) kept open for the store's lifetime; all operations serialized through one `SemaphoreSlim(1, 1)` (exactly one writer per DB). On open run `PRAGMA journal_mode=WAL; PRAGMA synchronous=NORMAL; PRAGMA foreign_keys=ON;`, then migrate: read `PRAGMA user_version`; if `0`, run v1 DDL in a transaction and set `PRAGMA user_version = 1`; if greater than `CurrentVersion`, throw `InvalidOperationException`.
   - Hand-written parameterized SQL (`$name` parameters) only; multi-row writes in one transaction with one prepared command re-used per row. Never call `SqliteConnection` on the UI thread — the API is async and callers already run off-thread; use `ConfigureAwait(false)` throughout.
   - `DisposeAsync` closes the connection; it never deletes the file.
   - Also add `ui/Nx.UI.Core/LocalStore/InMemoryLocalWorkspaceStore.cs` (`public sealed class InMemoryLocalWorkspaceStore : ILocalWorkspaceStore`) with identical semantics backed by dictionaries, for the showcase session and ViewModel tests.
6. **Tests** `tests/app/Nx.UI.Tests/LocalWorkspaceStoreTests.cs` (each test uses a fresh temp directory and a 16-hex scope key; delete the directory in `Dispose`):
   - `OpenAsync_CreatesWorkspaceDbWithUserVersion1`
   - `ClientStoragePaths_GetWorkspaceDatabasePath_RejectsNonHexScopeKey` (e.g. `"../../etc"` → `ArgumentException`)
   - `Rooms_RoundTrip_OrderedByLastActivityDesc_AndAvatarBytesNotPersisted`
   - `ReplaceRoomsAsync_RemovesMissingRoomsAndCascadesMessagesMembersDraftsSyncState`
   - `UpsertMessagesAsync_IgnoresOlderModSeq_ReplacesNewerModSeq`
   - `LoadMessagesAsync_ReturnsNewestLimitAscending_AndSkipsExpired` (use `FakeTimeProvider`)
   - `ReplaceRoomMessagesAsync_DropsPreviousRows`
   - `SetHighestModSeqAsync_IsMonotonic` (set 10, set 5 → get returns 10)
   - `Drafts_SaveLoadAndDeleteOnEmpty`
   - `SavedAttachmentPaths_RoundTrip`
   - `ReopenAfterDispose_DataSurvives` (models "sign out then sign in again": dispose, `OpenAsync` same path, data still there)
   - `UnixFileModes_AreOwnerOnly` (skip body when `OperatingSystem.IsWindows()`): dir `0700`, file `0600`.
   - `WarmLoad_200Rooms_200Messages_MedianUnder10Ms` with `[Trait("Category", "Perf")]`: seed 200 rooms and 200 messages in one room, warm up once, then measure 20 runs of `LoadRoomsAsync()` + `LoadMessagesAsync(roomId, 200)` with `Stopwatch`; assert median `< 10 ms`.
   - `InMemoryLocalWorkspaceStore_MatchesSqliteSemantics` (runs the mod-seq, draft and cascade scenarios against both implementations).

## Constraints

- Follow `csharp-aot`: 2-line PPN Systems Apache-2.0 header, explicit types (no `var`), `this.` on instance properties/methods/events and never on fields (`_camelCase` fields), no `Nx`/`Sqlite` type-name prefix rule violations beyond the descriptive `SqliteLocalWorkspaceStore`, zero IL2xxx/IL3xxx warnings, source-generated JSON only.
- Follow `avalonia-client`: no Avalonia reference in `Nx.UI.Core`; one DB per scope; no static caches; DB is never deleted by this code (sign-out keeps data).
- Follow `do-not-do`: no EF Core, no ORM, no reflection serializers; no message bodies, emails or tokens in logs or exception messages.
- Plausible wrong fix: putting the store in `app/Nx.Shell` or `ui/Nx.UI.ViewModels` — it belongs in `Nx.UI.Core` so ViewModel tests can use it without the shell. Another: persisting `AvatarBytes`/`ImageBytes` blobs in the DB — they bloat it and duplicate the media cache.
- Do not wire the store into `SocketWorkspaceSession`, `WorkspaceViewModel`, `ServerConnectionGateway` or `ShellApplication` (prompt 3). Do not add encryption (prompt 5).
- Stay strictly inside `Declared paths`; any required edit outside them is a blocker issue, not an ad-hoc change.

## Definition of done

- [ ] `Directory.Packages.props` pins `Microsoft.Data.Sqlite.Core` `11.0.1` and `SQLite3MC.PCLRaw.bundle` `2.8.0`; only `Nx.UI.Core` references them; `LayerDependencyTests.PackageReferences_StayQuarantinedAndBanForbiddenPackages` passes with the three new quarantine entries.
- [ ] `SqliteLocalWorkspaceStore.OpenAsync("0123456789abcdef", <temp>/workspace.db)` creates a file whose `PRAGMA user_version` is `1` and which contains the 8 tables listed in Task 4.
- [ ] `ClientStoragePaths.GetWorkspaceDatabasePath("0123456789abcdef")` ends with `scopes/0123456789abcdef/workspace.db` (platform separator) and a non-hex key throws `ArgumentException`.
- [ ] After `UpsertMessagesAsync` with `ModSeq = 7` then `ModSeq = 5` for the same `MessageId`, `LoadMessagesAsync` returns the `ModSeq = 7` body.
- [ ] After `SetHighestModSeqAsync(room, 10)` then `(room, 5)`, `GetHighestModSeqAsync(room)` returns `10`.
- [ ] After `DisposeAsync` and a new `OpenAsync` on the same path, rooms, messages, drafts, labels, members, saved attachment paths and `highest_mod_seq` are all returned unchanged.
- [ ] No persisted `payload` column contains a non-null `AvatarBytes` or `ImageBytes` value.
- [ ] Every test listed in Task 6 passes, including `WarmLoad_200Rooms_200Messages_MedianUnder10Ms`.
- [ ] All `Verification` commands exit `0` with `0 Warning(s), 0 Error(s)`.

## Verification

```pwsh
# Run sequentially — never run dotnet build/test in parallel, and target .csproj directly:
dotnet build ui/Nx.UI.Core/Nx.UI.Core.csproj -c Release
dotnet build app/Nx.Desktop/Nx.Desktop.csproj -c Release
dotnet test tests/app/Nx.UI.Tests/Nx.UI.Tests.csproj -c Release --verbosity minimal --filter "FullyQualifiedName~LocalWorkspaceStoreTests"
dotnet test tests/app/Nx.UI.Tests/Nx.UI.Tests.csproj -c Release --verbosity minimal
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
# AOT/trim check of the client head (record the result in the PR; if the environment lacks the native toolchain, say so):
dotnet publish app/Nx.Desktop/Nx.Desktop.csproj -c Release -r linux-x64
```

## Out of scope

- Wiring the store into sessions/ViewModels, delta sync, sign-out behavior (prompt 3).
- Media/avatar disk cache (prompts 2 and 4).
- Encryption at rest / key management (prompt 5).
- Offline startup into the last scope (prompt 6).
- Outbox, gaps table, local search, reactions table (later prompts).
