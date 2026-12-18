# 2 — Close the loop on the media disk cache for image messages ("Đã có trên máy", 0 network when cached)

> **Type:** feat
> **Scope:** `app/shell` storage + `ui/timeline`
> **Depends on:** none
> **Declared paths:**
> - `ui/Nx.UI.Core/Storage/MediaDiskCache.cs`
> - `ui/Nx.UI.Core/Abstractions/IObjectStorageWorkspaceSession.cs`
> - `ui/Nx.UI.Core/Services/ShowcaseWorkspaceSession.Management.cs`
> - `app/Nx.Shell/Services/SidecarStorageHttpClient.cs`
> - `app/Nx.Shell/Services/WorkspaceObjectTransferService.cs`
> - `app/Nx.Shell/Services/SocketWorkspaceSession.Management.cs`
> - `ui/Nx.UI.ViewModels/Timeline/TimelineEntryProjector.cs`
> - `ui/Nx.UI.ViewModels/Timeline/MessageEntryViewModel.cs`
> - `ui/Nx.UI.ViewModels/Workspace/WorkspaceViewModel.Timeline.cs`
> - `ui/Nx.UI.ViewModels/Workspace/WorkspaceViewModel.PhotoViewer.cs`
> - `ui/Nx.UI.ViewModels/Workspace/MessageMediaHydrator.cs`
> - `tests/app/Nx.UI.Tests/SettingsViewModelTests.cs`
> - `tests/app/Nx.UI.Tests/MediaDiskCacheTests.cs`
> - `tests/app/Nx.UI.Tests/MessageMediaHydrationTests.cs`
> - `docs/execution/2-media-disk-cache-images.md`

## Context

Object bytes are already cached on disk at `media/<scope>/<objectId:N>` after an upload or download, but the cache is a private detail of `SidecarStorageHttpClient`: ViewModels cannot ask "is this object on the device?", image messages are not shown from disk when a room opens, concurrent requests for one object download it several times, a crash mid-write can leave a truncated file, and the attachment card says "Trên Cloud" even when the bytes are on disk. The owner wants: image messages read from `media/<scope>/<objectId>` in the background when present (0 network requests, status "Đã có trên máy"), and downloaded in the background exactly once when missing. Avatars use the same cache in prompt 4; this prompt delivers the cache API and image messages.

## Findings

- Verified: cache dir is `Path.Combine(ClientStoragePaths.MediaDirectory, safeScope)` and file name `objectId.ToString("N")` — `app/Nx.Shell/Services/SidecarStorageHttpClient.cs:27-33,138-154`.
- Verified: `DownloadAsync` already returns cached bytes before asking for a ticket — `SidecarStorageHttpClient.cs:74-85`; but there is no single-flight, and `WriteCacheAsync` writes in place with `File.WriteAllBytesAsync` (not atomic) — `SidecarStorageHttpClient.cs:149-154`.
- Verified: `IObjectStorageWorkspaceSession` exposes only `DownloadObjectBytesAsync` — `ui/Nx.UI.Core/Abstractions/IObjectStorageWorkspaceSession.cs:13-17`; it is part of `IWorkspaceSession` through `IRoomManagementWorkspaceSession` — `ui/Nx.UI.Core/Abstractions/IRoomManagementWorkspaceSession.cs:18`.
- Verified: implementers of `IWorkspaceSession`: `SocketWorkspaceSession` (`app/Nx.Shell/Services/SocketWorkspaceSession.Management.cs:344` implements `DownloadObjectBytesAsync`), `ShowcaseWorkspaceSession` (`ui/Nx.UI.Core/Services/ShowcaseWorkspaceSession.Management.cs:571`), and the test fake `SecondScopeSession` — `tests/app/Nx.UI.Tests/SettingsViewModelTests.cs:464`.
- Verified: an image preview renders only when `IsAttachmentPreviewLoaded && HasAttachmentImageBytes` — `ui/Nx.UI.ViewModels/Timeline/MessageEntryViewModel.cs:373-374`; `isPreviewLoaded` = `autoPreloadMediaOnSync || manuallyLoadedAttachments.Contains(msg.MessageId)` — `ui/Nx.UI.ViewModels/Timeline/TimelineEntryProjector.cs:159-160`; bytes come only from `msg.Attachment.ImageBytes` — `TimelineEntryProjector.cs:164`.
- Verified: message bytes are fetched only when the photo viewer opens — `ui/Nx.UI.ViewModels/Workspace/WorkspaceViewModel.PhotoViewer.cs:100-116`; `WorkspaceObjectTransferService`/`SocketWorkspaceSession.LoadMessagesAsync` never fill `ImageBytes`.
- Verified: status text is "on device" only when a Downloads path was saved — `MessageEntryViewModel.cs:380-389`; strings `AttachmentOnDeviceStatus` = "Đã có trên máy", `AttachmentOnCloudStatus` = "Trên Cloud" — `ui/Nx.UI.Core/Resources/Strings.resx:1836-1840`.
- Verified: `UserPreferences.AutoPreloadMediaOnSync` defaults to `true` — `ui/Nx.UI.Core/Models/UserPreferences.cs:39`.
- Verified: the timeline is rebuilt by `TimelineEntryProjector.Project(...)` in `WorkspaceViewModel.Timeline.cs:99-127`, using `_cache` (`RoomStateCache`) messages.
- Suspected: none.

## Tasks

1. **`ui/Nx.UI.Core/Storage/MediaDiskCache.cs`** — `public sealed class MediaDiskCache` (no Avalonia, no network):
   - `public MediaDiskCache(string scopeKey, string? rootDirectory = null)`: directory = `Path.Combine(rootDirectory ?? ClientStoragePaths.MediaDirectory, scopeKey)`; throw `ArgumentException` unless `scopeKey` is 16 lowercase hex chars (`ServerScopeKey` format).
   - `public string GetPath(Guid objectId)` → `Path.Combine(dir, objectId.ToString("N"))`; throws for `Guid.Empty`.
   - `public bool Contains(Guid objectId)` → `false` for `Guid.Empty`; otherwise `File.Exists` and length > 0.
   - `public async Task<byte[]?> TryReadAsync(Guid objectId, CancellationToken ct = default)` → `null` when absent or empty.
   - `public async Task WriteAsync(Guid objectId, byte[] data, CancellationToken ct = default)` → create dir (on non-Windows set `0700`), write to `<path>.<Guid.NewGuid():N>.tmp`, then `File.Move(tmp, path, overwrite: true)`; on non-Windows set file mode `0600`; delete the temp file on failure.
   - Never deletes or evicts files (eviction is out of scope).
2. **`SidecarStorageHttpClient`**: replace the private cache helpers with a `MediaDiskCache` field built from the constructor's `scopeKey` (keep the constructor signature; drop the `Replace(':', '_')` sanitizing because the scope key is validated hex). Expose `public MediaDiskCache Cache { get; }`. Keep the existing read-cache-first behavior.
3. **Single-flight** in `WorkspaceObjectTransferService.DownloadBytesAsync`: hold `ConcurrentDictionary<Guid, Task<byte[]?>> _inflight`; concurrent callers for the same `objectId` await the same task; remove the entry when it completes (success or failure) so a failed download can be retried later. Add `public bool IsCached(Guid objectId)` and `public Task<byte[]?> TryReadCachedAsync(Guid objectId, CancellationToken ct = default)` delegating to `_storageClient.Cache`.
4. **Port**: add to `IObjectStorageWorkspaceSession`:
   - `bool IsObjectCachedLocally(Guid objectId);` — synchronous file-existence check, no network.
   - `Task<byte[]?> TryReadCachedObjectBytesAsync(Guid objectId, CancellationToken ct = default);` — disk only, never network.
   Implement in `SocketWorkspaceSession.Management.cs` (delegate to `_objectTransfer`), in `ShowcaseWorkspaceSession.Management.cs` (answer from its in-memory `_objectBytes`), and in the test fake `SecondScopeSession` (`false` / `null`).
5. **Hydrator** `ui/Nx.UI.ViewModels/Workspace/MessageMediaHydrator.cs` — `internal sealed class MessageMediaHydrator`:
   - Constructor `(IObjectStorageWorkspaceSession storage, IUIDispatcher dispatcher)`.
   - `public void Hydrate(Guid roomId, IReadOnlyList<ChatMessageItem> messages, bool allowNetworkDownload, Action<Guid, Guid, byte[]> onBytesReady)`: for each message whose `Attachment is { IsImage: true, ImageBytes: null }`, `ObjectId != Guid.Empty` and `!IsRecalled`, and not already pending in this hydrator: if `IsObjectCachedLocally` → read with `TryReadCachedObjectBytesAsync` on a background task; else if `allowNetworkDownload` → `DownloadObjectBytesAsync` (single-flight underneath). When bytes are non-empty, post `onBytesReady(roomId, messageId, bytes)` through `dispatcher`. Swallow `OperationCanceledException`; never log bodies.
   - At most 4 concurrent reads/downloads (`SemaphoreSlim(4)`).
6. **Wire** in `WorkspaceViewModel.Timeline.cs` (create the hydrator lazily from `_session` and `_dispatcher` in this partial file only): after `this.TimelineEntries.ReplaceAll(entries)`, call `Hydrate(room.RoomId, messages, allowNetworkDownload: _autoPreloadMediaOnSync, onBytesReady)`. `onBytesReady` replaces the message in `_cache` (`TryGetRoomMessages` → `messages[i] = msg with { Attachment = att with { ImageBytes = bytes } }`), calls `_cache.MarkAttachmentLoaded(messageId)` **only when the bytes came from disk** (cached images always show even when auto-preload is off), and coalesces a single `RebuildTimeline` for the active room per dispatcher tick (if several images arrive, rebuild once). Ignore results for a room that is no longer active except for updating `_cache`.
7. **Status**: in `MessageEntryViewModel` add `[ObservableProperty] [NotifyPropertyChangedFor(nameof(AttachmentStorageStatusText))] public partial bool IsAttachmentCachedOnDevice { get; set; }` and change `AttachmentStorageStatusText` to `this.IsAttachmentSavedLocally || this.IsAttachmentCachedOnDevice ? _onDeviceStatusLabel : _onCloudStatusLabel`. Do not change `IsAttachmentSavedLocally` (the open-folder action depends on it). In `TimelineEntryProjector.Project` add a trailing optional parameter `Func<Guid, bool>? isObjectCachedLocally = null` and set `createdEntry.IsAttachmentCachedOnDevice = msg.Attachment is { ObjectId: var id } && id != Guid.Empty && isObjectCachedLocally?.Invoke(id) == true` right after construction. Pass `_session.IsObjectCachedLocally` from `WorkspaceViewModel.Timeline.cs`.
8. **Photo viewer**: in `WorkspaceViewModel.PhotoViewer.cs` (both the lookup at lines ~100-116 and `SavePhotoFromViewerAsync`), try `TryReadCachedObjectBytesAsync` before `DownloadObjectBytesAsync`.
9. **Tests**:
   - `tests/app/Nx.UI.Tests/MediaDiskCacheTests.cs`: `WriteAsync_ThenContainsAndTryReadAsync_ReturnBytes`; `GetPath_IsMediaScopeObjectIdN`; `Constructor_RejectsNonHexScopeKey`; `WriteAsync_LeavesNoTempFiles`; `Contains_FalseForEmptyGuidAndZeroLengthFile`; `UnixFileModes_AreOwnerOnly` (skip on Windows).
   - `tests/app/Nx.UI.Tests/MessageMediaHydrationTests.cs` (fake `IObjectStorageWorkspaceSession` counting calls; `SynchronousUIDispatcher`): `CachedImage_IsReadFromDisk_WithZeroDownloadCalls`; `MissingImage_IsDownloadedOnce_WhenAutoPreloadOn` (two `Hydrate` calls for the same message → exactly 1 `DownloadObjectBytesAsync` call); `MissingImage_NotDownloaded_WhenAutoPreloadOff`; `RecalledOrNonImage_IsSkipped`; `AttachmentStatus_IsOnDevice_WhenCached` (project a message with `isObjectCachedLocally` returning `true` → `AttachmentStorageStatusText` equals `loc.Get("AttachmentOnDeviceStatus")`).
   - A transfer-service test is not possible without HTTP; instead cover single-flight with `WorkspaceObjectTransferService` only if it can be constructed with a fake `HttpMessageHandler` (`new SidecarStorageHttpClient(scopeKey, new HttpClient(handler))` plus a substitute `IStorageSocketClient`): `ConcurrentDownloads_SameObject_HitNetworkOnce`. `WorkspaceObjectTransferService` is `internal` — if testing it requires `InternalsVisibleTo` outside `Declared paths`, skip this test and say so in the PR.

## Constraints

- `csharp-aot`: 2-line header, explicit types, `this.` on members but not fields, no reflection, zero trim/AOT warnings.
- `avalonia-client`: ViewModels never touch Avalonia types or `Dispatcher.UIThread`; file I/O and decoding stay off the UI thread; UI updates go through `IUIDispatcher` and are coalesced; cache key is the object id, never a presigned URL; media cache is per scope.
- Privacy (`review-gates` Gate 5): no URLs, tickets or file contents in logs.
- Plausible wrong fix: calling `DownloadObjectBytesAsync` synchronously inside `TimelineEntryProjector` or awaiting all images before showing the timeline — this blocks the room open. Hydration must be fire-and-forget after the timeline renders. Another: marking network-downloaded images as "manually loaded" when auto-preload is off — that silently overrides the user's preference.
- Do not touch avatar loading (prompt 4), the SQLite store (prompts 1/3) or `RoomStateCache.cs`/`WorkspaceViewModel.cs` (prompt 3 owns them).
- Stay strictly inside `Declared paths`; any required edit outside them is a blocker issue, not an ad-hoc change.

## Definition of done

- [ ] With a file already present at `media/<scope>/<objectId:N>`, opening a room whose image message references `objectId` shows the rendered image and `AttachmentStorageStatusText == "Đã có trên máy"` (vi-VN) with **0** calls to `DownloadObjectBytesAsync` / ticket requests (asserted by `CachedImage_IsReadFromDisk_WithZeroDownloadCalls`).
- [ ] With the file absent and auto-preload on, two hydrations of the same message produce exactly **1** network download, after which the file exists at `media/<scope>/<objectId:N>`.
- [ ] With the file absent and auto-preload off, **0** network downloads happen and the "load preview" button stays visible.
- [ ] `MediaDiskCache.WriteAsync` leaves no `*.tmp` files and the target file is readable after a successful write.
- [ ] `IObjectStorageWorkspaceSession` has `IsObjectCachedLocally` and `TryReadCachedObjectBytesAsync`, implemented by `SocketWorkspaceSession`, `ShowcaseWorkspaceSession` and the test fake.
- [ ] Every test named in Task 9 passes (or the PR states why the optional transfer-service test was skipped).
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

- Avatars for rooms, members and friends (prompt 4).
- LRU eviction, size caps, variants/thumbnails, deleting media of recalled messages.
- Persisting messages/rooms in SQLite (prompts 1/3); encryption of media files (prompt 5 covers the DB only).
- New localized strings (existing `AttachmentOnDeviceStatus`/`AttachmentOnCloudStatus` are reused).
