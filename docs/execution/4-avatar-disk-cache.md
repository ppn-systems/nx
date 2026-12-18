# 4 — Load room, member and friend avatars from the media disk cache (download once when missing)

> **Type:** feat
> **Scope:** `ui/workspace` ViewModels + `ui/components` avatar bindings
> **Depends on:** 2, 3
> **Declared paths:**
> - `ui/Nx.UI.ViewModels/Workspace/AvatarBytesHydrator.cs`
> - `ui/Nx.UI.ViewModels/Workspace/WorkspaceViewModel.Avatars.cs`
> - `ui/Nx.UI.ViewModels/Workspace/WorkspaceViewModel.cs`
> - `ui/Nx.UI.ViewModels/Workspace/WorkspaceViewModel.Sidebar.cs`
> - `ui/Nx.UI.ViewModels/Workspace/WorkspaceViewModel.Details.cs`
> - `ui/Nx.UI.ViewModels/Workspace/ConversationListItemViewModel.cs`
> - `ui/Nx.UI.ViewModels/Workspace/ContactsViewModel.cs`
> - `ui/Nx.UI.ViewModels/Workspace/FriendContactItemViewModel.cs`
> - `ui/Nx.UI.ViewModels/Workspace/JoinedGroupContactItemViewModel.cs`
> - `ui/Nx.UI.Components/Views/ConversationListView.axaml`
> - `ui/Nx.UI.Components/Views/WorkspaceView.axaml`
> - `tests/app/Nx.UI.Tests/AvatarHydrationTests.cs`
> - `docs/execution/4-avatar-disk-cache.md`

## Context

Prompt 2 added `MediaDiskCache` (`media/<scope>/<objectId:N>`), single-flight downloads and the session methods `IsObjectCachedLocally` / `TryReadCachedObjectBytesAsync`. Avatars still bypass it: the room list never shows a room avatar image, member and friend rows only show bytes that happen to be pre-filled, and only the active room's avatar is downloaded (on every room selection). The owner wants every `AvatarObjectId` (rooms, room members, friends/joined groups) read from disk in the background when present (0 network requests) and downloaded in the background exactly once when missing.

## Findings

- Verified: `ConversationListItemViewModel` has initials and color but no avatar bytes — `ui/Nx.UI.ViewModels/Workspace/ConversationListItemViewModel.cs:67-70`; built in `WorkspaceViewModel.Sidebar.cs:216-235`. The list's `AvatarBadgeControl` binds only `Initials`, `ColorIndex`, `IsOnline`, `ChannelBadgeText` — `ui/Nx.UI.Components/Views/ConversationListView.axaml:456-462`. `AvatarBadgeControl` supports `ImageBytes` — `ui/Nx.UI.Components/Controls/AvatarBadgeControl.axaml.cs:66-68,167`.
- Verified: `ConversationRoomItem.AvatarObjectId` and `ConversationMemberItem.AvatarObjectId` exist (`ui/Nx.UI.Core/Models/ConversationRoomItem.cs:97`, `ConversationMemberItem.cs:33`), as do `FriendContactItem.AvatarObjectId` (`FriendContactItem.cs:23`).
- Verified: the active room avatar is downloaded on every selection — `ui/Nx.UI.ViewModels/Workspace/WorkspaceViewModel.Details.cs:640-643`.
- Verified: `RoomMemberEntryViewModel.AvatarBytes` is a settable observable property — `RoomMemberEntryViewModel.cs:82`; members are built in `WorkspaceViewModel.Details.cs:668-680` without avatar bytes; the details view binds `ImageBytes="{Binding AvatarBytes}"` — `ui/Nx.UI.Components/Views/ConversationDetailsView.axaml:1144`.
- Verified: `FriendContactItemViewModel.AvatarBytes` and `JoinedGroupContactItemViewModel.AvatarBytes` are get-only, set from the constructor — `FriendContactItemViewModel.cs:44,70`, `JoinedGroupContactItemViewModel.cs:44,72`; built in `ContactsViewModel.cs:473-478,582`; the contacts view already binds `ImageBytes="{Binding AvatarBytes}"` — `ui/Nx.UI.Components/Views/ContactsView.axaml:559,779`.
- Verified: `ContactsViewModel` only holds `IContactWorkspaceSession` — `ContactsViewModel.cs:26`; it is constructed in `WorkspaceViewModel.cs`.
- Suspected: `WorkspaceView.axaml` contains a second (compact/mobile) conversation list template using `AvatarBadgeControl` with `AvatarInitials`. Check with `grep -n "AvatarInitials" ui/Nx.UI.Components/Views/WorkspaceView.axaml`; bind `ImageBytes` there too only if such a template exists.

## Tasks

1. **`ui/Nx.UI.ViewModels/Workspace/AvatarBytesHydrator.cs`** — `internal sealed class AvatarBytesHydrator`:
   - Constructor `(IObjectStorageWorkspaceSession storage, IUIDispatcher dispatcher)`.
   - In-memory per-workspace memo `Dictionary<Guid, byte[]> _bytes` (this scope only, no static state) and a pending set.
   - `public bool TryGet(Guid objectId, out byte[]? bytes)` — memo only.
   - `public void Request(Guid objectId, Action<byte[]> onReady)`: ignore `Guid.Empty`; if memoized → invoke `onReady` synchronously; if pending → append the callback; else start a background task: `IsObjectCachedLocally` ? `TryReadCachedObjectBytesAsync` : `DownloadObjectBytesAsync`; on non-empty bytes memoize and post every queued callback through `dispatcher`. A failed download clears the pending entry (a later `Request` may retry). At most 4 concurrent fetches.
2. **Wiring** — create the hydrator in `WorkspaceViewModel.cs` from `_session` and `_dispatcher`; pass `Action<Guid, Action<byte[]>> requestAvatar` (and `Func<Guid, byte[]?> tryGetAvatar`) to `ContactsViewModel`'s constructor (new optional trailing parameters, default `null`). Keep everything else in the new partial `WorkspaceViewModel.Avatars.cs`.
3. **Room list** — add `[ObservableProperty] public partial byte[]? AvatarBytes { get; set; }` and `public Guid AvatarObjectId { get; init; }` to `ConversationListItemViewModel`. In `WorkspaceViewModel.Sidebar.cs`, when building each item set `AvatarBytes` from `TryGet(room.AvatarObjectId)`; if missing, `Request(room.AvatarObjectId, bytes => item.AvatarBytes = bytes)`. Bind `ImageBytes="{Binding AvatarBytes}"` on the list `AvatarBadgeControl` in `ConversationListView.axaml` (and in `WorkspaceView.axaml` only if the suspected second template exists).
4. **Active room + members** — in `WorkspaceViewModel.Details.cs` replace the unconditional download at lines ~640-643 with memo → `Request` (setting `ActiveRoomAvatarBytes` only if the room is still active when bytes arrive). For each `RoomMemberEntryViewModel`, set `AvatarBytes` from the memo or `Request(m.AvatarObjectId, b => entry.AvatarBytes = b)`. Pass `ConversationMemberItem.AvatarObjectId` through as needed (no model changes).
5. **Contacts** — make `FriendContactItemViewModel.AvatarBytes` and `JoinedGroupContactItemViewModel.AvatarBytes` observable settable properties (`[ObservableProperty] public partial byte[]? AvatarBytes { get; set; }`, constructor still sets the initial value). In `ContactsViewModel`, when the constructor argument bytes are null and the item has a non-empty avatar object id, use the memo or `requestAvatar`.
6. **Tests** `tests/app/Nx.UI.Tests/AvatarHydrationTests.cs` (fake `IObjectStorageWorkspaceSession` counting calls; `SynchronousUIDispatcher`):
   - `CachedAvatar_ReadFromDisk_ZeroDownloads`
   - `MissingAvatar_DownloadedOnce_ForManyRequesters` (same object id requested by a room row, a member row and a friend row → exactly 1 `DownloadObjectBytesAsync` call, all three receive the bytes)
   - `FailedDownload_CanRetryLater`
   - `RoomList_ItemReceivesAvatarBytes_WhenRoomHasAvatarObjectId`
   - `SelectingRoomTwice_DoesNotDownloadActiveRoomAvatarTwice`

## Constraints

- `avalonia-client`: ViewModels never touch Avalonia types; I/O off the UI thread; results posted through `IUIDispatcher`; per-scope state only (no static caches); cache key is object id.
- `csharp-aot`: header, explicit types, `this.` rules, compiled bindings with `x:DataType` (already declared on the templates — do not add `ReflectionBinding`), zero warnings.
- Plausible wrong fix: awaiting avatar downloads while building the room list or member list — this blocks rendering; always render initials first and swap the image in when ready. Another: decoding bitmaps in the ViewModel — pass raw bytes; `AvatarBadgeControl` already converts them.
- Do not change `IObjectStorageWorkspaceSession`, `MediaDiskCache`, or session/store code (prompts 2/3).
- Stay strictly inside `Declared paths`; any required edit outside them is a blocker issue, not an ad-hoc change.

## Definition of done

- [ ] A room whose `AvatarObjectId` file already exists in `media/<scope>/` shows its avatar image in the room list with **0** `DownloadObjectBytesAsync` calls.
- [ ] One avatar object referenced by a room, a member and a friend is fetched from the network exactly **once**, and all three rows show it.
- [ ] Re-selecting the same room does not trigger a second avatar download.
- [ ] Every test in Task 6 passes; existing `Nx.UI.Tests` (including headless view tests) stay green.
- [ ] All `Verification` commands exit `0` with `0 Warning(s), 0 Error(s)`.

## Verification

```pwsh
# Run sequentially — never run dotnet build/test in parallel, and target .csproj directly:
dotnet build ui/Nx.UI.ViewModels/Nx.UI.ViewModels.csproj -c Release
dotnet build ui/Nx.UI.Components/Nx.UI.Components.csproj -c Release
dotnet build app/Nx.Desktop/Nx.Desktop.csproj -c Release
dotnet test tests/app/Nx.UI.Tests/Nx.UI.Tests.csproj -c Release --verbosity minimal
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
```

## Out of scope

- Profile modal / "Me" tab own-avatar and cover loading (already use `DownloadProfileMediaAsync`, which goes through the disk cache).
- Thumbnail variants, eviction, avatar change invalidation beyond the new object id (avatars are immutable per object id).
- Persisting avatar bytes in SQLite (never — bytes stay in the media cache).
