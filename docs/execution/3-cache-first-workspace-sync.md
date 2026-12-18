# 3 — Render the workspace from `workspace.db` first and sync rooms by `mod_seq` delta

> **Type:** feat
> **Scope:** `app/shell` session + `ui/workspace` ViewModels
> **Depends on:** 1, 2
> **Declared paths:**
> - `ui/Nx.UI.Core/Abstractions/ILocalCacheWorkspaceSession.cs`
> - `ui/Nx.UI.Core/Abstractions/IWorkspaceSession.cs`
> - `ui/Nx.UI.Core/Services/ShowcaseWorkspaceSession.cs`
> - `app/Nx.Shell/Services/SocketWorkspaceSession.cs`
> - `app/Nx.Shell/Services/SocketWorkspaceSession.LocalCache.cs`
> - `app/Nx.Shell/Services/WorkspaceModelMapper.cs`
> - `app/Nx.Shell/Services/ServerConnectionGateway.cs`
> - `ui/Nx.UI.ViewModels/Workspace/WorkspaceViewModel.cs`
> - `ui/Nx.UI.ViewModels/Workspace/WorkspaceViewModel.Composer.cs`
> - `ui/Nx.UI.ViewModels/Workspace/WorkspaceViewModel.RoomModals.cs`
> - `ui/Nx.UI.ViewModels/Workspace/RoomDraftStore.cs`
> - `ui/Nx.UI.ViewModels/Workspace/RoomStateCache.cs`
> - `tests/app/Nx.UI.Tests/SettingsViewModelTests.cs`
> - `tests/app/Nx.UI.Tests/CacheFirstWorkspaceTests.cs`
> - `tests/app/Nx.UI.Tests/SocketWorkspaceDeltaSyncTests.cs`
> - `docs/execution/3-cache-first-workspace-sync.md`

## Context

Prompt 1 added `ILocalWorkspaceStore` / `SqliteLocalWorkspaceStore` (`scopes/<scopeKey>/workspace.db`), prompt 2 added the media disk cache. Nothing uses the store yet: `SocketWorkspaceSession.LoadMessagesAsync` always calls `SyncRoomAsync(roomId, sinceModSeq: 0)` and the ViewModel waits for the network before showing anything. This prompt makes the workspace **cache-first** (rooms, labels, drafts, saved attachments, messages and members render from disk first — also when the network fails) and **delta-synced** (`SyncRoomAsync(roomId, sinceModSeq: localHighestModSeq)`). Sign-out must **not** delete the DB (owner decision; see `.agents/skills/avalonia-client/SKILL.md` "Signing out keeps local data").

## Findings

- Verified: `LoadMessagesAsync` always syncs from 0 — `app/Nx.Shell/Services/SocketWorkspaceSession.cs:100-119`; `LoadRoomsAsync` returns `[]` on failure — `SocketWorkspaceSession.cs:73-89`; `LoadMembersAsync` returns `[]` on failure — `:122-140`; `LoadLabelsAsync` — `:292-296`; pushes are mapped in `OnTimelinePush` — `:351-356`; `DisposeAsync` — `:332-346`.
- Verified: server `SyncRoom` returns messages with `mod_seq > since` ordered ascending, but when more than `limit` exist it sets `Limited = true` and returns the **newest** `limit` messages instead of the next page — `server/Nx.Infrastructure/Persistence/PostgresChatStore.cs:766-830`, `server/Nx.Infrastructure/Persistence/ChatSql.cs:261-268`. Recalled messages come back with cleared bodies (`RoomSyncService.cs:136-139`). The room event stream is gapless (`.agents/skills/chat-domain/SKILL.md:38-39`).
- Verified: `ChatMessageSnapshot` carries `ModSeq` and `ExpiresAtUnixMs` — `app/Nx.Socket/Chat/ChatMessageSnapshot.cs:13-35`; `ChatMessageItem` has neither, so prompt 1 introduced `StoredMessage(ChatMessageItem Message, long ModSeq, long ExpiresAtUnixMs)` in `ui/Nx.UI.Core/LocalStore/StoredMessage.cs`.
- Verified: the live session is built in `ServerConnectionGateway` after password sign-in: `new SocketWorkspaceSession(descriptor, session, _loc, _time)` — `app/Nx.Shell/Services/ServerConnectionGateway.cs:177-189`.
- Verified: `WorkspaceViewModel.InitializeAsync` awaits `LoadRoomsAsync`, quick replies, labels and omnichannel labels before rendering — `ui/Nx.UI.ViewModels/Workspace/WorkspaceViewModel.cs:721-749`; `SelectRoomAsync` awaits `LoadMessagesAsync` then `LoadMembersAsync` before `RebuildTimeline` — `:832-841`; `SyncWorkspaceAsync` clears messages and re-initializes — `:752-756`.
- Verified: drafts live only in memory — `ui/Nx.UI.ViewModels/Workspace/RoomDraftStore.cs:13-44`, saved in `SaveActiveDraft` / restored in `RestoreDraftForRoom` — `WorkspaceViewModel.Composer.cs:665,682`; cleared when `AutoRestoreDrafts` is off — `WorkspaceViewModel.cs:689-692`.
- Verified: saved attachment paths live only in `RoomStateCache._savedAttachmentPaths` — `RoomStateCache.cs:22,34-43`; set at `WorkspaceViewModel.RoomModals.cs:497,523`.
- Verified: sign-out only removes the scope VM and disposes the session; it deletes no files — `ui/Nx.UI.ViewModels/Shell/AppShellViewModel.cs:412-450`.
- Verified: `IWorkspaceSession` composes the segregated session ports — `ui/Nx.UI.Core/Abstractions/IWorkspaceSession.cs:9-18`; implementers: `SocketWorkspaceSession`, `ShowcaseWorkspaceSession`, test fake `SecondScopeSession` (`tests/app/Nx.UI.Tests/SettingsViewModelTests.cs:464`).
- Suspected: `ISocketSession` can be substituted with NSubstitute for session-level tests (it is an interface in `app/Nx.Socket/Abstractions/ISocketSession.cs`). If the subscription methods need non-null disposables, configure them to return `Substitute.For<IDisposable>()`.

## Tasks

1. **Port** `ui/Nx.UI.Core/Abstractions/ILocalCacheWorkspaceSession.cs` — `public interface ILocalCacheWorkspaceSession` with disk-only reads (never network) and local writes:
   - `Task<IReadOnlyList<ConversationRoomItem>> LoadCachedRoomsAsync(CancellationToken ct = default);`
   - `Task<IReadOnlyList<ChatMessageItem>> LoadCachedMessagesAsync(Guid roomId, CancellationToken ct = default);` (limit 200)
   - `Task<IReadOnlyList<ConversationMemberItem>> LoadCachedMembersAsync(Guid roomId, CancellationToken ct = default);`
   - `Task<IReadOnlyList<ConversationLabelItem>> LoadCachedLabelsAsync(CancellationToken ct = default);`
   - `Task<IReadOnlyDictionary<Guid, RoomDraftState>> LoadDraftsAsync(CancellationToken ct = default);` / `Task SaveDraftAsync(Guid roomId, RoomDraftState? draft, CancellationToken ct = default);`
   - `Task<IReadOnlyDictionary<Guid, string>> LoadSavedAttachmentPathsAsync(CancellationToken ct = default);` / `Task SetSavedAttachmentPathAsync(Guid messageId, string localPath, CancellationToken ct = default);`
   Add it to the `IWorkspaceSession` composition list.
2. **Socket session** — add constructor parameter `ILocalWorkspaceStore? localStore = null` to `SocketWorkspaceSession` (default `new InMemoryLocalWorkspaceStore(account.ScopeKey)` — adjust to the constructor prompt 1 actually shipped). Implement `ILocalCacheWorkspaceSession` in the new partial file `SocketWorkspaceSession.LocalCache.cs` by delegating to the store. Change the existing methods (write-through, cache fallback):
   - `LoadRoomsAsync`: on `IsOk` → `ReplaceRoomsAsync(rooms)` then return the mapped rooms; on non-OK status **or** any exception except `OperationCanceledException` → return `LoadCachedRoomsAsync`.
   - `LoadMessagesAsync(roomId)`: `long since = await store.GetHighestModSeqAsync(roomId)`; call `SyncRoomAsync(roomId, sinceModSeq: since, limit: 200)`; on failure/exception (not cancellation) → return cached messages. On success map each snapshot to `new StoredMessage(WorkspaceModelMapper.MapMessage(...), s.ModSeq, s.ExpiresAtUnixMs)`; if `outcome.Limited` → `ReplaceRoomMessagesAsync`, else `UpsertMessagesAsync`; if any message returned → `SetHighestModSeqAsync(roomId, max ModSeq)`; finally return `store.LoadMessagesAsync(roomId, 200)`.
   - `LoadMembersAsync`: on OK → `ReplaceMembersAsync`; on failure → cached members (do **not** overwrite the cache with an empty list on failure).
   - `LoadLabelsAsync`: on OK → `ReplaceLabelsAsync`; on failure → cached labels.
   - `SendMessageAsync`: when `outcome.IsOk`, upsert the returned item as `StoredMessage(item, ModSeq: 0, 0)` (the next delta sync replaces it); do not change `highest_mod_seq`.
   - `OnTimelinePush`: upsert `StoredMessage(mapped, push.Message.ModSeq, push.Message.ExpiresAtUnixMs)` on a background task (`_ = this.PersistPushAsync(...)`, exceptions swallowed and not logged with bodies); advance `highest_mod_seq` **only** when `push.Message.ModSeq == current + 1` (gapless stream); otherwise leave it so the next `LoadMessagesAsync` catches up. Raise `MessageReceived` exactly as today (do not wait for the DB).
   - `DisposeAsync`: dispose the store (closes the connection) after unsubscribing; **never delete** the DB file.
   Put any mapping helper you need (`MapStoredMessage`) in `WorkspaceModelMapper.cs`.
3. **Gateway** — in `ServerConnectionGateway`, after computing `descriptor`, open `await SqliteLocalWorkspaceStore.OpenAsync(descriptor.ScopeKey, ct: ct)`; if opening throws (corrupt/locked file), fall back to `InMemoryLocalWorkspaceStore` so sign-in never fails because of the cache. Pass it to `SocketWorkspaceSession`. If sign-in later fails in the same method, dispose the store.
4. **Showcase** — `ShowcaseWorkspaceSession` implements `ILocalCacheWorkspaceSession` over a private `InMemoryLocalWorkspaceStore` (cached reads return its in-memory showcase data so the demo behaves as before). Test fake `SecondScopeSession` implements it with empty results / no-ops.
5. **ViewModel cache-first** (`WorkspaceViewModel.cs`):
   - `InitializeAsync`: phase 1 (disk) — `LoadCachedRoomsAsync`, `LoadCachedLabelsAsync`, `LoadDraftsAsync` (into `_draftStore` only when `_autoRestoreDrafts`), `LoadSavedAttachmentPathsAsync` (into `_cache`); if cached rooms exist → `_cache.ReplaceMetadata(cachedRooms, current quick replies)`, `Labels.ApplyLabels`, `RebuildFilterTabs`, `RefreshConversationList`, and select the preferred/first room (which renders cached messages, see below). Phase 2 (network) — the existing body (rooms, quick replies, labels, omnichannel labels, contacts) replaces the cached data; if the active room still exists keep it selected and refresh it, otherwise select the first room. A network failure in phase 2 must leave the phase-1 UI intact.
   - `SelectRoomAsync`: when `!_cache.HasLoadedMessages(roomId)`: first `LoadCachedMessagesAsync` + `LoadCachedMembersAsync`; if any cached messages → `_cache.SetRoomMessages`, `_cache.SetActiveMembers`, `RebuildTimeline(room)` and `ScrollToBottomRequested` **before** any network call; then call `LoadMessagesAsync` (delta) and `LoadMembersAsync`, store results, and rebuild the timeline only if `this.ActiveRoomId == roomId` still. Keep the rest of the method (details, mark-read, clipboard) after the network phase.
   - `SyncWorkspaceAsync` keeps clearing the in-memory message cache but no longer implies a full download: it re-runs `InitializeAsync`, which now delta-syncs.
6. **Drafts** — `RoomDraftStore`: add `public void Load(IReadOnlyDictionary<Guid, RoomDraftState> drafts)` and `public IReadOnlyCollection<Guid> RoomIds { get; }`. In `WorkspaceViewModel.Composer.cs` `SaveActiveDraft`, after updating `_draftStore`, persist with `_ = _session.SaveDraftAsync(roomId, draftOrNull)` when `_autoRestoreDrafts`. When `AutoRestoreDrafts` turns off (`WorkspaceViewModel.cs:689-692`), call `SaveDraftAsync(roomId, null)` for every id in `_draftStore.RoomIds` before `ClearAll()`.
7. **Saved attachments** — in `WorkspaceViewModel.RoomModals.cs` after each `_cache.SetSavedAttachmentPath(messageId, savedPath)` also `_ = _session.SetSavedAttachmentPathAsync(messageId, savedPath)`. Add `RoomStateCache.LoadSavedAttachmentPaths(IReadOnlyDictionary<Guid, string>)`.
8. **Tests**
   - `tests/app/Nx.UI.Tests/SocketWorkspaceDeltaSyncTests.cs` (NSubstitute `ISocketSession`, `InMemoryLocalWorkspaceStore`, `account.ScopeKey = "0123456789abcdef"`):
     - `FirstLoad_SyncsFromZero_SecondLoad_SyncsFromHighestModSeq`: first `SyncRoomAsync(room, 0, 200)` returns mod_seq 1..3; second call is received with `sinceModSeq: 3` (`Received(1).SyncRoomAsync(room, 3, 200, Arg.Any<CancellationToken>())`).
     - `DeltaEdit_ReplacesLocalBody`: second sync returns message 2 with `ModSeq = 4` and a new body → returned list shows the new body, count still 3, highest = 4.
     - `LimitedReply_ReplacesRoomMessages`.
     - `NetworkFailure_ReturnsCachedRoomsMessagesMembersLabels` (non-OK status, and separately a thrown `IOException`).
     - `TimelinePush_AdvancesHighestOnlyWhenContiguous` (push ModSeq 4 after 3 → 4; then push 6 → stays 4).
     - `DisposeAsync_KeepsWorkspaceDbFile` (use `SqliteLocalWorkspaceStore.OpenAsync` on a temp path; after `DisposeAsync`, `File.Exists(path)` is `true` and reopening returns the messages).
   - `tests/app/Nx.UI.Tests/CacheFirstWorkspaceTests.cs` (fake `IWorkspaceSession` whose network methods await a `TaskCompletionSource` that the test controls, and whose cached methods return seeded data):
     - `Initialize_RendersCachedRoomsAndActiveTimeline_BeforeNetworkCompletes` (assert `Conversations.Count` and `TimelineEntries.Count` > 0 while network TCS is still pending).
     - `Initialize_NetworkFailure_KeepsCachedUi`.
     - `Drafts_RestoredFromLocalStore_AfterNewWorkspaceInstance`.
     - `SavedAttachmentPath_PersistedAndRestored`.
     - `AutoRestoreDraftsOff_DeletesPersistedDrafts`.

## Constraints

- `avalonia-client`: local store is the source of truth for rendering; SQLite and JSON work never on the UI thread (the store API is async; ViewModels only await it); UI updates via `IUIDispatcher`; one store per scope; sign-out keeps the DB.
- `chat-domain`: sync is state-based by `mod_seq`; server counters overwrite local counters after a sync; never advance the cursor past a gap.
- `csharp-aot`: header, explicit types, `this.` rules, no reflection, zero warnings. No `catch (Exception)` without `when (ex is not OperationCanceledException)`.
- Privacy (`review-gates` Gate 5): never log message bodies, drafts, file paths with names, emails or tokens.
- Plausible wrong fix: setting `highest_mod_seq` from `outcome.HeadSeq` — `HeadSeq` is `room.last_seq` and can exceed the mod_seq of messages hidden by visibility/expiry filters, and on `Limited` it would skip the gap. Use the max `ModSeq` actually received. Another: deleting `workspace.db` in sign-out or `DisposeAsync` "for privacy" — the owner explicitly wants it kept (encryption arrives in prompt 5).
- Do not touch avatar code paths (`WorkspaceViewModel.Sidebar.cs`, `WorkspaceViewModel.Details.cs`, `ContactsViewModel.cs` — prompt 4) or `AppShellViewModel.cs`/`ShellApplication.cs` (prompt 6).
- Stay strictly inside `Declared paths`; any required edit outside them is a blocker issue, not an ad-hoc change.

## Definition of done

- [ ] After a first `LoadMessagesAsync(room)` that received mod_seq 1..3, the next `LoadMessagesAsync(room)` calls `ISocketSession.SyncRoomAsync(room, sinceModSeq: 3, limit: 200, ...)` (never `0` again for that room).
- [ ] With the network failing (non-OK status or thrown exception), `LoadRoomsAsync`, `LoadMessagesAsync`, `LoadMembersAsync` and `LoadLabelsAsync` return the previously cached data, not `[]`.
- [ ] `WorkspaceViewModel.InitializeAsync` populates `Conversations` and the active room's `TimelineEntries` from the cache while the network calls are still pending.
- [ ] After `SocketWorkspaceSession.DisposeAsync` (what sign-out calls), the `workspace.db` file still exists and reopening it returns the same rooms, messages, drafts and saved attachment paths.
- [ ] A draft typed in room A is restored from `workspace.db` in a brand-new `WorkspaceViewModel` for the same scope.
- [ ] Every test named in Task 8 passes; existing `Nx.UI.Tests` stay green.
- [ ] All `Verification` commands exit `0` with `0 Warning(s), 0 Error(s)`.

## Verification

```pwsh
# Run sequentially — never run dotnet build/test in parallel, and target .csproj directly:
dotnet build ui/Nx.UI.Core/Nx.UI.Core.csproj -c Release
dotnet build ui/Nx.UI.ViewModels/Nx.UI.ViewModels.csproj -c Release
dotnet build app/Nx.Shell/Nx.Shell.csproj -c Release
dotnet build app/Nx.Desktop/Nx.Desktop.csproj -c Release
dotnet test tests/app/Nx.UI.Tests/Nx.UI.Tests.csproj -c Release --verbosity minimal
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
```

## Out of scope

- Opening the last scope at app start without signing in / offline banner (prompt 6).
- Encryption at rest (prompt 5); avatar hydration (prompt 4).
- Outbox/optimistic resend, gap markers in the timeline, history paging persistence, local search.
- Omnichannel conversation persistence (only internal-chat rooms flow through `LoadRoomsAsync` today).
