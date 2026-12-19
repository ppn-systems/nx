# 207 — Purge a room's local cache on Left/RoomDeleted pushes and delete the unused scope-key delete API

> **Type:** refactor
> **Scope:** `app/shell` (room-list push handling), `ui/storage` (key store surface), `tests/app`
> **Depends on:** none
> **Declared paths:**
> - `app/Nx.Shell/Services/RoomListPushService.cs`
> - `app/Nx.Shell/Services/SocketWorkspaceSession.cs`
> - `tests/app/Nx.UI.Tests/RoomListPushServiceTests.cs`
> - `ui/Nx.UI.Core/Abstractions/IScopeKeyStore.cs`
> - `ui/Nx.UI.Storage/LocalStore/FileScopeKeyStore.cs`
> - `ui/Nx.UI.Storage/EphemeralScopeKeyStore.cs`
> - `tests/app/Nx.UI.Tests/LocalStoreEncryptionTests.cs`
> - `tests/app/Nx.UI.Tests/MediaDiskCacheEncryptionTests.cs`
> - `tests/app/Nx.UI.Tests/MediaDiskCacheEvictionTests.cs`

## Context

Two members of the client local-store surface have no production caller: `ILocalWorkspaceStore.RemoveRoomAsync` and `IScopeKeyStore.DeleteDatabaseKeyAsync`. This prompt decides each on evidence. `RemoveRoomAsync` is WIRED: when the server tells a member they left, were removed from, or lost a room (`RoomListChangeKind.Left` / `RoomDeleted`), the cached messages, members, sync state and draft of that room must not linger on disk (privacy; AGENTS.md "Security & privacy", PDP Law). `DeleteDatabaseKeyAsync` is DELETED: logout must never delete local data (owner decision) and no client "remove this server from device" or erasure flow exists, so the method is dead surface that could only destroy the database key.

## Findings

- Verified: `RemoveRoomAsync` is declared at `ui/Nx.UI.Core/Abstractions/ILocalWorkspaceStore.cs:31` and implemented at `ui/Nx.UI.Storage/LocalStore/SqliteLocalWorkspaceStore.cs:404` (transaction around `DeleteRoomRowsAsync`) and `ui/Nx.UI.Storage/LocalStore/InMemoryLocalWorkspaceStore.cs:86`; the only other references are the pass-through test doubles `tests/app/Nx.UI.Tests/Session/SessionTestDoubles.cs:317`, `tests/app/Nx.UI.Tests/SocketWorkspacePushCursorTests.cs:213` and the test `tests/app/Nx.UI.Tests/LocalStoreRetentionTests.cs:89`. Production callers: none (grep of `*.cs`).
- Verified: the server already tells the affected member. `RoomListChangeKind.Left` ("Member left or was removed from a room") and `RoomDeleted` ("deleted or archived") exist at `contracts/Nx.Contracts.Chat/RoomListChangeKind.cs:12,24`; they are published to the affected member only at `server/Nx.Application/Chat/RoomMembershipService.cs:249` (self leave), `server/Nx.Application/Chat/RoomModerationService.cs:132` (removed by moderator), `:368` (`RoomDeleted` per former member) and `server/Nx.Application/Identity/OrganizationUnitService.cs:164,264`.
- Verified: the client receives them as `ChatRoomListPush(RoomId, ChangeKind, ...)` (`client/Nx.Socket/Chat/ChatRoomListPush.cs:12`) through `SubscribeRoomListChanges(_roomList.OnPush)` (`app/Nx.Shell/Services/SocketWorkspaceSession.cs:90-91`), but `RoomListPushService.OnPush` returns early for every kind except `ReadStateUpdated` and `MetadataUpdated` (`app/Nx.Shell/Services/RoomListPushService.cs:55-67`). So Left/RoomDeleted pushes are dropped today.
- Verified: the only existing cleanup is the next full room sync: `RoomSyncSessionService.LoadRoomsAsync` calls `store.ReplaceRoomsAsync` which "deletes every cached room missing from the list" (`app/Nx.Shell/Services/RoomSyncSessionService.cs:53-54`). Until that sync runs (or if the app stays on the cache fallback offline) the messages remain.
- Verified: the session already owns the store (`_store`, `app/Nx.Shell/Services/SocketWorkspaceSession.cs:35`, assigned at `:77`) and constructs `RoomListPushService` at `:90` with `(socket, _loc, _time, onReadState)`. `RoomListPushService`'s only other constructor call is `tests/app/Nx.UI.Tests/RoomListPushServiceTests.cs:31`.
- Verified: `IScopeKeyStore.DeleteDatabaseKeyAsync` (`ui/Nx.UI.Core/Abstractions/IScopeKeyStore.cs:19`) is implemented by `FileScopeKeyStore` (`ui/Nx.UI.Storage/LocalStore/FileScopeKeyStore.cs:383-393`) and `EphemeralScopeKeyStore` (`ui/Nx.UI.Storage/EphemeralScopeKeyStore.cs:23-31`), and by test fakes `MediaDiskCacheEncryptionTests.cs:184,192` and `MediaDiskCacheEvictionTests.cs:192`; the only call is `tests/app/Nx.UI.Tests/LocalStoreEncryptionTests.cs:112`. No production caller. The interface doc already says "The key survives sign-out" (`IScopeKeyStore.cs:9`).
- Verified: no client flow could legitimately call it. Sign-out removes only the session token: `AppShellViewModel.SignOutActiveScopeAsync` doc "only the session token is removed, never local data" (`ui/Nx.UI.ViewModels/Shell/AppShellViewModel.cs`, `RemoveScopeAsync` ~`:471`); a grep of `app/ ui/ client/` for forget/erase/wipe/remove-from-device finds only the unrelated `SenderErased` display flag. Deleting the key would make the encrypted DB (and the encrypted media cache keyed from it) permanently unreadable.
- Verified: size budget — `SocketWorkspaceSession.cs` is pinned at 309 lines (`tests/architecture/Nx.Architecture.Tests/SocketWorkspaceSessionStructureTests.cs:23`); the line `:90` must be edited in place, not split.
- Suspected: orphaned `saved_attachments` rows after `RemoveRoomAsync` (pinned by `LocalStoreRetentionTests.cs:75-90`, prompt 92 Finding 9a) — leave as is.

## Tasks

1. `app/Nx.Shell/Services/RoomListPushService.cs`: add `using Nx.UI.Core.Abstractions;`. Add a `private readonly ILocalWorkspaceStore _store;` field and a constructor parameter `ILocalWorkspaceStore store` placed after `time` (before `onReadState`); `ArgumentNullException.ThrowIfNull(store)`. Update the class `<summary>` to mention that Left/RoomDeleted purge the room's local cache.
2. In `OnPush`, before the `MetadataUpdated` check, add: if `push.ChangeKind` is `RoomListChangeKind.Left` or `RoomListChangeKind.RoomDeleted`, call `_ = this.RemoveRoomCacheAsync(push.RoomId);` and `return;`. Add `private async Task RemoveRoomCacheAsync(Guid roomId)` that does `await _store.RemoveRoomAsync(roomId, _cts.Token).ConfigureAwait(false)` inside `try`, with `catch (Exception)` under the same `#pragma warning disable CA1031` pattern already used in `RunAsync` and the comment "Best effort: the next full room sync (`ReplaceRoomsAsync`) removes any room the server no longer lists." Guard with `_disposed` the same way `OnPush` does (read under `_gate`; if disposed, return).
3. `app/Nx.Shell/Services/SocketWorkspaceSession.cs`: change line 90 in place to pass the store: `_roomList = new RoomListPushService(socket, _loc, _time, _store, (id, seq, mentions) => this.RoomReadStateUpdated?.Invoke(id, seq, mentions));` — keep it ONE line; the file must stay at 309 lines (no budget change).
4. `tests/app/Nx.UI.Tests/RoomListPushServiceTests.cs`: in `Rig`, create `public InMemoryLocalWorkspaceStore Store { get; } = new("0000000000000000", this.Time)` is not possible in a property initializer, so build it in the `Rig` constructor with `new InMemoryLocalWorkspaceStore(time: this.Time)` (ctor at `ui/Nx.UI.Storage/LocalStore/InMemoryLocalWorkspaceStore.cs:33` has defaults `scopeKey = "0000000000000000", time = null`), and pass it to the service. Add tests:
   - `OnPush_Left_RemovesRoomFromLocalStore_AndDoesNotSyncRooms`: seed with `Store.UpsertRoomAsync(room)` and `Store.UpsertMessagesAsync(s_room, [...])`, push `Left`, then assert `LoadRoomsAsync` is empty, `LoadMessagesAsync(s_room, 10)` is empty, `r.SyncCalls.Count == 0`, `r.Time.TimersCreated == 0`.
   - `OnPush_RoomDeleted_RemovesRoomFromLocalStore` (same with `RoomDeleted`).
   - `OnPush_LeftForOtherRoom_KeepsUnrelatedRoom`: two seeded rooms, push `Left` for one, the other stays.
   - `OnPush_ReadStateAndMetadata_DoNotTouchLocalStore`: seed one room, push `ReadStateUpdated` and `MetadataUpdated`, assert the room still loads.
   - `OnPush_Left_StoreThrows_IsSwallowed`: use `Substitute.For<ILocalWorkspaceStore>()` returning a faulted `Task` from `RemoveRoomAsync`; assert `OnPush` does not throw (add an optional `ILocalWorkspaceStore? store = null` constructor parameter on `Rig` to allow this).
   Keep every existing test unchanged apart from the `Rig` constructor wiring. In-memory store completes synchronously so no extra signalling is needed.
5. DELETE `DeleteDatabaseKeyAsync`: remove the member and its XML doc from `ui/Nx.UI.Core/Abstractions/IScopeKeyStore.cs:18-19`; remove `FileScopeKeyStore.DeleteDatabaseKeyAsync` (`:382-393`) and `EphemeralScopeKeyStore.DeleteDatabaseKeyAsync` (`:23-31`); remove the three no-op implementations in `MediaDiskCacheEncryptionTests.cs:184,192` and `MediaDiskCacheEvictionTests.cs:192`; in `LocalStoreEncryptionTests.cs:112-113` remove the `DeleteDatabaseKeyAsync` call and the `Assert.False(File.Exists(...db.key))` line that follows it (the preceding assertions of `FileScopeKeyStore_ReturnsSameKeyAcrossInstances_AndFileIsOwnerOnly` stay). Remove any `using` that becomes unused so the build stays warning-free. Do not touch the historical prompts under `docs/execution/`.

## Constraints

- Logout must not delete local data (`do-not-do`, `identity-and-deployment`): the new purge reacts only to server-side membership loss, never to sign-out; `AppShellViewModel.RemoveScopeAsync` is not touched.
- Wrong fix 1: calling `ReplaceRoomsAsync` or a full `SyncRoomsAsync` from the Left/RoomDeleted path — heavier, races the coalesced metadata sync, and would not run offline-first; use `RemoveRoomAsync` directly.
- Wrong fix 2: keeping `DeleteDatabaseKeyAsync` "for future erasure" or wiring it to sign-out — destroys the encrypted DB/media-cache key; delete it (add a client erasure flow only in its own prompt when a product flow exists).
- Wrong fix 3: adding a new partial/field/method on `WorkspaceViewModel` or `SocketWorkspaceSession`, or raising any budget in `SocketWorkspaceSessionStructureTests` / the `WorkspaceViewModel` structure tests (#211). Only the in-place one-line edit at `SocketWorkspaceSession.cs:90` is allowed. Do not add UI state changes (room-list removal in the view model) here.
- No new wire packet or contract change; `WireProtocol.Version` unchanged; no omnichannel inbox/agent-availability files touched (`nalix-core`, `omnichannel`).
- C# 14/AOT style (`csharp-aot`): 2-line PPN Systems header kept, explicit types (no `var`), `this.` on instance members, no `Nx` type prefixes. Tests per `testing`. Never weaken or skip existing tests.
- Stay strictly inside `Declared paths`; any required edit outside them is a blocker issue, not an ad-hoc change.

## Definition of done

- [ ] `RoomListPushService.OnPush` with `ChangeKind == Left` or `RoomDeleted` calls `ILocalWorkspaceStore.RemoveRoomAsync(push.RoomId)` and starts no room sync and no timer (`OnPush_Left_RemovesRoomFromLocalStore_AndDoesNotSyncRooms`, `OnPush_RoomDeleted_RemovesRoomFromLocalStore` pass: `LoadRoomsAsync` and `LoadMessagesAsync` return empty, `SyncCalls.Count == 0`, `TimersCreated == 0`).
- [ ] A Left push for room A leaves room B cached (`OnPush_LeftForOtherRoom_KeepsUnrelatedRoom`); `ReadStateUpdated` and `MetadataUpdated` pushes never remove a room (`OnPush_ReadStateAndMetadata_DoNotTouchLocalStore`); a throwing store does not make `OnPush` throw (`OnPush_Left_StoreThrows_IsSwallowed`).
- [ ] `RemoveRoomAsync` now has a production caller (`RoomListPushService`); `grep -rn DeleteDatabaseKeyAsync --include=*.cs app ui client tests` returns nothing; `IScopeKeyStore` exposes only `GetOrCreateDatabaseKeyAsync`.
- [ ] `SocketWorkspaceSession.cs` is still exactly 309 lines and no architecture budget changed; `Nx.Architecture.Tests` passes.
- [ ] All `Verification` commands exit `0` with `0 Warning(s), 0 Error(s)` / all tests pass.

## Verification

```pwsh
# Run sequentially — never run dotnet build/test in parallel, and target .csproj directly:
dotnet build ui/Nx.UI.Storage/Nx.UI.Storage.csproj -c Release
dotnet build app/Nx.Shell/Nx.Shell.csproj -c Release
dotnet test tests/app/Nx.UI.Tests/Nx.UI.Tests.csproj -c Release --verbosity minimal
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
```

## Out of scope

- Removing the room from the in-memory conversation list / closing an open timeline on Left/RoomDeleted (view-model work; separate prompt).
- Deleting `saved_attachments` rows or media-cache files of a removed room (prompt 92 Finding 9a).
- Any client "remove server from this device" / PDP erasure flow, or deleting local data on sign-out.
- Server, contracts, golden manifest, migrations, omnichannel inbox / agent-availability UI.
