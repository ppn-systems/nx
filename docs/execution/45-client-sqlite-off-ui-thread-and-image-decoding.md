# 45 — Run the local SQLite store on a dedicated worker and decode images to displayed size off the UI thread

> **Type:** perf
> **Scope:** `ui/storage` (Part A) and `ui/components` image decoding (Part B). Two independent parts; either can merge alone.
> **Depends on:** 37 (merged: `ui/Nx.UI.Storage` exists). Parallel-safe with 32 and 41 only if the coordinator confirms none of them declares a file listed below. This prompt deliberately does NOT touch `WorkspaceViewModel*.cs`, `SocketWorkspaceSession*.cs` or the conversation mapper.
> **Declared paths:**
> - `ui/Nx.UI.Storage/LocalStore/SqliteLocalWorkspaceStore.cs`
> - `ui/Nx.UI.Components/Media/BitmapDecoder.cs`
> - `ui/Nx.UI.Components/Media/ThumbnailDecoder.cs` (new)
> - `ui/Nx.UI.Components/Media/ThumbnailCache.cs` (new)
> - `ui/Nx.UI.Components/Controls/ThumbnailImage.cs` (new)
> - `ui/Nx.UI.Components/Converters/ByteArrayToBitmapConverter.cs`
> - `ui/Nx.UI.Components/Controls/AvatarBadgeControl.axaml.cs`
> - `ui/Nx.UI.Components/Controls/AttachmentPreviewControl.axaml` (one `<Image>` at line 27 only)
> - `ui/Nx.UI.ViewModels/Timeline/MessageEntryViewModel.cs` (add one read-only `Guid AttachmentObjectId` property only; coordinator: check overlap with 32/41)
> - `tests/app/Nx.UI.Tests/LocalWorkspaceStoreTests.cs`
> - `tests/app/Nx.UI.Tests/LocalStoreWorkerTests.cs` (new)
> - `tests/app/Nx.UI.Tests/ThumbnailDecodingTests.cs` (new)

## Context

Opening a room awaits `ILocalWorkspaceStore.LoadMessagesAsync` from the UI context, and `Microsoft.Data.Sqlite` async methods complete synchronously, so the SQLite read, SQLite3MC decryption and JSON deserialization all run on the UI thread. Separately, every avatar and attachment preview is decoded at full resolution in a binding converter (`Bitmap(stream)`) on the UI thread. Both are jank sources on mobile (`avalonia-client`, `csharp-aot`: no blocking work in UI code). The `ILocalWorkspaceStore` interface stays unchanged; no wire, server or contracts change; nothing downloaded or stored on disk changes.

## Findings

Part A (store):
- Verified: the store is one `SqliteConnection` guarded by a `SemaphoreSlim _gate`; every public method does `await this._gate.WaitAsync(ct).ConfigureAwait(false)` then async ADO.NET calls — `ui/Nx.UI.Storage/LocalStore/SqliteLocalWorkspaceStore.cs:33-34`, `:212-235` (LoadRooms), `:315-346` (LoadMessages). No `Task.Run`/thread hop exists in the file. An uncontended `WaitAsync` completes synchronously, so the work runs on the caller's thread.
- Verified: pragmas already set once at open: `PRAGMA journal_mode=WAL; PRAGMA synchronous=NORMAL; PRAGMA foreign_keys=ON;` — `SqliteLocalWorkspaceStore.cs:85`. `Pooling = false`, `Cache = Private` — `:99-105`. WAL needs no change.
- Verified: UI-thread callers: `ui/Nx.UI.ViewModels/Workspace/WorkspaceViewModel.cs:767-768` (rooms, labels) and `:933-934` (messages, members) await the session with `.ConfigureAwait(true)`; the session forwards directly: `app/Nx.Shell/Services/SocketWorkspaceSession.LocalCache.cs:23-51`. Write-behind calls use `ConfigureAwait(false)` with `CancellationToken.None` (`:70-77`).
- Verified: `DisposeAsync` takes `_gate`, sets `_disposed`, disposes the connection — `SqliteLocalWorkspaceStore.cs:657-669`. `BeginAsync`/`Command` throw `ObjectDisposedException` when disposed — `:717-730`. The class never deletes the DB file (`:21`); only `FileScopeKeyStore.DeleteDatabaseKeyAsync` (`ui/Nx.UI.Storage/LocalStore/FileScopeKeyStore.cs:107`) deletes anything, and it is out of scope.
- Verified: interface `ui/Nx.UI.Core/Abstractions/ILocalWorkspaceStore.cs:16-71` (14 members, all `Task`/`Task<T>` with `CancellationToken ct = default`). `InMemoryLocalWorkspaceStore` (`ui/Nx.UI.Storage/LocalStore/InMemoryLocalWorkspaceStore.cs`) uses a `Lock`, no I/O; leave it alone.
- Verified (flaky test): `LocalWorkspaceStoreTests.WarmLoad_200Rooms_200Messages_MedianUnder10Ms` (`tests/app/Nx.UI.Tests/LocalWorkspaceStoreTests.cs:252-279`, `[Trait("Category","Perf")]`) does a 1-iteration warm-up, then 20 timed iterations, asserts `median < 10` ms (hard-coded), median = mean of sorted `samples[9]`,`[10]`. It times the full await round trip on the xUnit context, so GC pauses and runner contention on Windows CI shift the median. After Part A it additionally includes a thread hop per call (~tens of microseconds, but scheduling jitter on loaded Windows agents is the real risk).
- Verified: `[Collection("Headless")]` is the existing collection for the file (`LocalWorkspaceStoreTests.cs:21`); `SqliteLocalWorkspaceStore.OpenAsync(ScopeKey, dbPath, time)` is the test entry point (`:58`).

Part B (images):
- Verified: `ui/Nx.UI.Components/Media/BitmapDecoder.cs:14-41` is `internal static`; `TryDecode(byte[]?)` does `new Bitmap(stream)` (full size) on the calling thread and memoizes in a `ConditionalWeakTable<byte[], Bitmap>` (`:16`, `:32-34`). Callers: `ui/Nx.UI.Components/Converters/ByteArrayToBitmapConverter.cs:21`, `ui/Nx.UI.Components/Controls/AvatarBadgeControl.axaml.cs:270` (inside `UpdateAvatarBitmap`, run from `OnPropertyChanged` at `:262-265`), `ui/Nx.UI.Components/Services/ClipboardService.cs:84` (needs full size; leave untouched).
- Verified: converter usages — viewer: `ui/Nx.UI.Components/Views/PhotoViewerView.axaml:128` (`SelectedPhoto.ImageBytes`) and `:242` (filmstrip); message bubble: `ui/Nx.UI.Components/Controls/AttachmentPreviewControl.axaml:27` (`MaxHeight=220`, `MaxWidth=344` at `:10`); composer/other thumbnails: `ConversationTimelineView.axaml:2204`, `ConversationDetailsView.axaml:843,1290`, `ProfileModalView.axaml:70`.
- Verified: raw bytes retained in the message cache — `ui/Nx.UI.ViewModels/Workspace/WorkspaceViewModel.Timeline.cs:151` (`messages[i] = msg with { Attachment = att with { ImageBytes = bytes } }`) fed by `MessageMediaHydrator` `onBytesReady` (`ui/Nx.UI.ViewModels/Workspace/MessageMediaHydrator.cs:116`), and `WorkspaceViewModel.PhotoViewer.cs:100-114`. Avatar bytes are memoized in `AvatarBytesHydrator._bytes` (`ui/Nx.UI.ViewModels/Workspace/AvatarBytesHydrator.cs:27,135`). `MessageEntryViewModel` holds `AttachmentImageBytes` (`ui/Nx.UI.ViewModels/Timeline/MessageEntryViewModel.cs:142,418`) and does NOT expose the attachment object id (it is only captured in `TimelineEntryProjector.cs:164`).
- Verified: disk cache API — `ui/Nx.UI.Storage/MediaDiskCache.cs:55` `TryReadAsync(Guid, ct)`, `:78` `WriteAsync`; viewer re-reads via `TryReadCachedObjectBytesAsync` (`WorkspaceViewModel.PhotoViewer.cs:110,179`).
- Verified: `Nx.UI.ViewModels` has no Avalonia reference (`Nx.UI.ViewModels.csproj` only CommunityToolkit.Mvvm + Core), so decoding must live in `Nx.UI.Components` (references `Avalonia` 12.1.6, `Directory.Packages.props:56`).
- Verified: Avalonia tests use `SharedHeadlessSession.Instance.Dispatch(...)` with `[Collection("Headless")]` (`tests/app/Nx.UI.Tests/HeadlessWorkspaceViewTests.cs:31,38`); PNG creation from `WriteableBitmap` is shown in `PhotoViewerAndScreenSnipTests.cs:269-298`.
- Suspected (confirm first, record result in the PR description): `Avalonia.Media.Imaging.Bitmap.DecodeToWidth(Stream, int, BitmapInterpolationMode)` and `DecodeToHeight` exist in 12.1.6 and may upscale images smaller than the requested width. Check by compiling a call and decoding a 10x10 PNG with width 200 in a test; if it upscales, only call it when the source is wider than the target (read the size with a header sniff, see Task B2).
- Suspected: `AvatarHydrationTests.FailedDownload_CanRetryLater` (`tests/app/Nx.UI.Tests/AvatarHydrationTests.cs:125-146`) flakes because `FakeStorage.DownloadObjectBytesAsync` increments `_downloadCalls` before `Task.Delay(20)` (`:46-49`) and the test only waits a fixed `Task.Delay(100)` (`:139`) before re-requesting; on a slow runner `LoadAsync` has not yet removed `_pending`, so the second `Request` joins the in-flight waiter list (`AvatarBytesHydrator.cs:75-78`) and no second download happens (assert `Equal(2, DownloadCalls)` at `:145` fails). The cause is in the test and the hydrator's timing, in none of this prompt's files. **Decision: leave it; do not edit.** Report it in the PR description as a separate de-flake candidate (wait on a signal that `_pending` was cleared instead of a fixed delay).

## Tasks

### Part A — store on a dedicated worker

A1. In `SqliteLocalWorkspaceStore.cs` add a single dedicated worker: one long-lived `Thread` (`IsBackground = true`, name `Nx.LocalStore.<ScopeKey>`) reading from a `System.Threading.Channels.Channel<Func<Task>>`-style queue created with `SingleReader = true`, `SingleWriter = false`, unbounded. The worker loop is a synchronous `while (reader.WaitToRead...)`-free loop: block on the channel via `reader.ReadAllAsync().GetAsyncEnumerator()` driven with `GetAwaiter().GetResult()` on the worker thread (no `SynchronizationContext` there, so awaits inside work items continue on the worker), executing one work item at a time to completion. Do not use `Task.Run`/the thread pool: a pool hop gives no ordering guarantee and no single owner of the connection.
A2. Add `private Task<T> RunAsync<T>(Func<CancellationToken, Task<T>> body, CancellationToken ct)` and a non-generic overload. Contract:
   - Enqueue happens synchronously inside the call (before the first `await`), so FIFO order equals call order; two writes issued in order A then B always commit A then B.
   - Use a `TaskCompletionSource<T>` with `RunContinuationsAsynchronously` so the awaiting caller's continuation is posted back through its own context (UI callers keep `ConfigureAwait(true)` and are marshalled by the caller exactly as today; the worker never invokes caller code inline).
   - If `ct.IsCancellationRequested` when the item is dequeued, complete as cancelled (`TrySetCanceled(ct)`) without touching SQLite. Register `ct` on enqueue so a queued, not-yet-started item completes as cancelled immediately and is skipped when dequeued. After the item has started, pass `ct` through to the ADO.NET calls as today (a started transaction is rolled back by the existing `await using` scope).
   - If the channel writer is completed (store disposing/disposed) throw `ObjectDisposedException`.
   - Exceptions from `body` fault the returned task with the original exception (no wrapping).
A3. Rewrite each of the 14 public methods to `return this.RunAsync(async workerCt => { ...existing body without the _gate... }, ct);` keeping every signature, argument validation (`ArgumentNullException.ThrowIfNull`, `ThrowIfNegative` run on the calling thread before enqueue) and SQL byte-for-byte. Remove `_gate` and every `_gate.WaitAsync/Release`; the worker is the serialisation. Keep `ConfigureAwait(false)` on the awaits inside bodies.
A4. `OpenAsync` keeps opening, keying, pragma and migration on the calling task as today (one-time, before the store is returned) and then starts the worker. Do not change `PRAGMA journal_mode=WAL; synchronous=NORMAL; foreign_keys=ON` (`:85`). Add `PRAGMA busy_timeout=5000;` to the same string only if no test breaks; otherwise omit (single connection, so it is not required).
A5. `DisposeAsync`: first `Interlocked.Exchange` guard as today; complete the channel writer; await the worker's completion (a `TaskCompletionSource` signalled when the loop exits), so every item already enqueued runs to completion (graceful drain, writes are not lost); only then dispose the connection and set `_disposed`. Items enqueued after completion fault with `ObjectDisposedException`. Do not call anything that deletes `workspace.db`, `-wal` or `-shm` (the owner rule: signing out never deletes local data; `MoveAside` stays only on the wrong-key open path at `:198-209`).
A6. Add one public diagnostics member to the concrete class (NOT to `ILocalWorkspaceStore`): `public int WorkerThreadId { get; }` (managed thread id captured when the worker starts) with an XML doc saying it exists for tests. This is the test hook for thread identity (the test assembly has no `InternalsVisibleTo`).
A7. De-flake `WarmLoad_200Rooms_200Messages_MedianUnder10Ms` in `LocalWorkspaceStoreTests.cs` (keep the method name, the `Perf` trait and the intent "warm load of 200 rooms + 200 messages is fast"). Exact changes:
   - Warm-up: 3 untimed iterations instead of 1 (currently `:262-263`).
   - Samples: 31 timed iterations (odd count) instead of 20; median is `samples[15]` (replaces the `samples[9]/[10]` average at `:277`).
   - Threshold: read from a constant `private const double WarmLoadMedianBudgetMs = 50;` when `Environment.GetEnvironmentVariable("CI")` is null or empty, and `100` when `CI` is set, replacing the literal `10`. (Intent preserved: still fails if the load regresses to hundreds of ms or back onto per-row slow paths; the previous 10 ms was a local-machine number.)
   - Add a work-done assertion that does not depend on wall-clock: in every iteration the existing `Assert.Equal(200, ...)` for rooms and messages stays; additionally assert the returned message list is in ascending `RoomSeq` (first `RoomSeq` 1, last 200).
   - Keep the failure message with the measured median.

### Part B — decode to displayed size, off the UI thread, bounded cache

B1. New `ui/Nx.UI.Components/Media/ThumbnailDecoder.cs`: `public static class ThumbnailDecoder` (public with a remark "public so the test assembly can reach it without InternalsVisibleTo", as `MessageMediaHydrator` does).
   - `public const int MaxDecodeDimension = 4096;` and `public const int MaxSourceBytes = 32 * 1024 * 1024;`.
   - `public static Bitmap? TryDecodeToWidth(byte[]? bytes, int targetWidth)`: returns null for null/empty bytes, for `bytes.Length > MaxSourceBytes`, or when `targetWidth <= 0`. Clamp `targetWidth` to `[1, MaxDecodeDimension]`. Decode with `Bitmap.DecodeToWidth(stream, clamped, BitmapInterpolationMode.MediumQuality)` from a `MemoryStream(bytes, writable: false)`. Result width is never greater than the clamped target and never greater than the source width (apply the Suspected-upscale guard from Findings: if confirmed that small images are upscaled, sniff the header width for PNG/JPEG/GIF/WebP and use `min(source, target)`; if the width cannot be sniffed fall back to `DecodeToWidth` with the clamped target). Catch exactly `ArgumentException or InvalidOperationException or IOException or NotSupportedException` and return null.
   - `public static Bitmap? TryDecodeFull(byte[]? bytes)`: the viewer path; same null/size guards; decodes with `DecodeToWidth(stream, MaxDecodeDimension)` only when the source is wider than `MaxDecodeDimension` (hostile-image cap), otherwise `new Bitmap(stream)`; a 30000x30000 or >32 MiB payload must not allocate a full-size bitmap.
B2. New `ui/Nx.UI.Components/Media/ThumbnailCache.cs`: `public sealed class ThumbnailCache` — bounded LRU keyed by `(Guid ObjectId, int Width)` (`readonly record struct ThumbnailKey`). Budget in decoded bytes (`width * height * 4`, default 24 MiB, constructor parameter `long maxBytes` for tests) with `Lock` (not `lock(object)`), a `LinkedList` + `Dictionary` LRU; `TryGet`, `Add` (evicts least-recently-used until under budget; an entry larger than the whole budget is not cached), `Count`, `Clear`. Evicted bitmaps are disposed only when not currently displayed: do NOT dispose on evict (controls own display lifetime); just drop the reference and let the GC finalise. Expose a static `ThumbnailCache.Shared` instance.
B3. New `ui/Nx.UI.Components/Controls/ThumbnailImage.cs`: `public sealed class ThumbnailImage : Image` with styled properties `Bytes` (`byte[]?`), `ObjectId` (`Guid`, default empty), `DecodeWidth` (`int`, default 256). On change of any of them: if `ObjectId != Guid.Empty` and `ThumbnailCache.Shared.TryGet` hits, set `Source` synchronously; otherwise cancel the previous decode (`CancellationTokenSource` per control), `Task.Run` `ThumbnailDecoder.TryDecodeToWidth(bytes, DecodeWidth * scaling)` (scaling = `VisualRoot?.RenderScaling ?? 1`), then `Dispatcher.UIThread.Post` the result to `Source` only if the token is not cancelled and the control still holds the same `Bytes`; add to the cache when `ObjectId` is not empty. `OnDetachedFromVisualTree` cancels and clears `Source`. No reflection, no `Task` left unobserved (catch `OperationCanceledException`; the decoder already swallows decode errors).
B4. `AvatarBadgeControl.axaml.cs`: in `UpdateAvatarBitmap` (`:268-277`) stop calling `BitmapDecoder.TryDecode` synchronously. Decode with `ThumbnailDecoder.TryDecodeToWidth(bytes, ceil(size * scaling))` off the UI thread using the same cancel-previous pattern as B3 (size = the control's diameter property, whichever it already exposes; read it before editing), keep `HasAvatarImage`/`InitialsText` visibility semantics unchanged: initials stay visible until the bitmap arrives.
B5. `AttachmentPreviewControl.axaml:27`: replace the `<Image ... Converter=ByteArrayToBitmapConverter>` with `<controls:ThumbnailImage Bytes="{Binding AttachmentImageBytes}" ObjectId="{Binding AttachmentObjectId}" DecodeWidth="344" MaxHeight="220" Stretch="Uniform" />` (the `controls` xmlns already exists, `:4`). Add `public Guid AttachmentObjectId { get; }` to `MessageEntryViewModel.cs`, assigned in the constructor from the same `attachment?.ObjectId ?? Guid.Empty` source used near `:142` (read the constructor first; if the attachment object id is not available in the constructor parameters, do NOT change the constructor signature — report a blocker issue and leave `ObjectId` unbound; the control then decodes off-thread without the LRU).
B6. `BitmapDecoder.cs` / `ByteArrayToBitmapConverter.cs`: keep the converter (the viewer, filmstrip and the remaining small thumbnails use it) but route `BitmapDecoder.TryDecode` through `ThumbnailDecoder.TryDecodeFull` so no path can allocate an unbounded bitmap. The viewer (`PhotoViewerView.axaml:128`) therefore keeps full resolution up to `MaxDecodeDimension`; do not edit `PhotoViewerView.axaml`. `ClipboardService.cs:84` keeps calling `BitmapDecoder.TryDecode` unchanged.
B7. Message-cache byte retention: the retention sites are `WorkspaceViewModel.Timeline.cs:151` and `WorkspaceViewModel.PhotoViewer.cs:100-114`, which are out of this prompt's declared paths (other prompts edit them). This prompt does NOT edit them. In the PR description state: "full-size `ImageBytes` still retained at the two sites above; follow-up prompt must stop storing it once `ThumbnailImage` and the disk cache are in (the viewer already re-reads via `TryReadCachedObjectBytesAsync`, `WorkspaceViewModel.PhotoViewer.cs:110,179`)". Do not "fix" it by editing those files or by nulling `ImageBytes` elsewhere.

### Tests (xUnit; follow `LocalWorkspaceStoreTests` patterns; `[Collection("Headless")]` where Avalonia types are used)

T1. `tests/app/Nx.UI.Tests/LocalStoreWorkerTests.cs` (temp-dir DB as in `LocalWorkspaceStoreTests.OpenStoreAsync`; dispose the dir in `DisposeAsync`):
   - `Calls_FromSynchronizationContext_DoNotRunSqliteOnThatContext`: install a single-thread test `SynchronizationContext` (a dedicated thread running a queue), call `LoadRoomsAsync`/`UpsertRoomAsync` from inside it, assert `store.WorkerThreadId != contextThreadId` and that the continuation after `await ... .ConfigureAwait(true)` runs back on the context thread.
   - `ConcurrentWrites_PreserveCallOrder`: from one caller issue `SetHighestModSeqAsync` 1..500 in order without awaiting each (collect tasks), plus 200 `UpsertMessagesAsync` with ascending `RoomSeq`; after `Task.WhenAll`, assert `GetHighestModSeqAsync == 500` and `LoadMessagesAsync` returns ascending `RoomSeq` with the last write winning for a re-upserted message id.
   - `Cancellation_BeforeStart_DoesNotTouchSqlite`: block the worker with a gate item (use a large `ReplaceRoomsAsync` while the test holds nothing; instead enqueue a `LoadRoomsAsync` against a cancelled token) and assert `OperationCanceledException`/`TaskCanceledException`, then assert nothing was written for a cancelled `UpsertRoomAsync` (`LoadRoomsAsync` does not contain the room).
   - `DisposeAsync_DrainsQueuedWrites_ThenRejectsNewWork`: enqueue 100 `UpsertRoomAsync` without awaiting, call `DisposeAsync`, reopen the same DB path with a new store and assert 100 rooms; a call after dispose throws `ObjectDisposedException`.
   - `DisposeAsync_KeepsDatabaseFileOnDisk`: file `workspace.db` still exists after dispose (owner rule).
T2. `tests/app/Nx.UI.Tests/ThumbnailDecodingTests.cs` (create PNGs with `WriteableBitmap` as in `PhotoViewerAndScreenSnipTests.cs:269-298`; run inside `SharedHeadlessSession.Instance.Dispatch`):
   - `DecodeToWidth_Returns_BitmapNoWiderThanRequested`: 1200x800 PNG, target 128 -> `PixelSize.Width <= 128`, aspect ratio preserved within 1 px.
   - `DecodeToWidth_SmallSource_IsNotUpscaled`: 10x10 PNG, target 200 -> width `<= 10` (documents the result of the Suspected-upscale check).
   - `Decode_OversizedPayload_IsRejected`: byte array of `ThumbnailDecoder.MaxSourceBytes + 1` returns null for both `TryDecodeToWidth` and `TryDecodeFull`.
   - `DecodeFull_WideImage_IsCappedAtMaxDecodeDimension`: a 5000x10 PNG -> width `== ThumbnailDecoder.MaxDecodeDimension`; a 800x600 PNG -> exactly 800x600 (viewer still gets full size).
   - `DecodeToWidth_CorruptBytes_ReturnsNull`.
   - `ThumbnailCache_EvictsLeastRecentlyUsed_WhenOverBudget`: budget fits two 64x64 entries; add A, B, touch A, add C -> B evicted, A and C present; `Count == 2`.
   - `ThumbnailCache_EntryLargerThanBudget_IsNotCached`.
   - `ThumbnailCache_KeysByObjectIdAndWidth`: same object at widths 64 and 128 are separate entries.

## Constraints

- Skills: `avalonia-client`, `csharp-aot`, `testing`, `do-not-do`, `review-gates`. Native AOT/trimming safe, warnings as errors: no reflection, no new packages (`System.Threading.Channels` is part of the shared framework; Avalonia and Microsoft.Data.Sqlite.Core are already pinned), no `dynamic`.
- C# conventions: 2-line PPN Systems Apache-2.0 header on new files, explicit types (no `var`), `this.` on instance members of new code, `Lock` instead of `lock (object)`, no `Nx`-prefixed type names, `_ =` discards for ignored results as in surrounding code.
- Wrong fix 1: wrapping each call site in `Task.Run` (callers live in `WorkspaceViewModel.cs` / `SocketWorkspaceSession.LocalCache.cs`, out of scope, and ordering is lost). The fix lives only inside the store.
- Wrong fix 2: `Task.Run` inside each store method while keeping `_gate`: the lock does not order callers across the hop and a thread-pool thread can still be the UI-adjacent context under a custom scheduler; use the single dedicated worker.
- Wrong fix 3: changing `ILocalWorkspaceStore` or the in-memory store, or opening a second connection for reads. One connection, one worker.
- Wrong fix 4: raising the perf threshold without a warm-up/median change, or deleting the test, or marking it `[Fact(Skip=...)]`.
- Wrong fix 5: re-encoding or shrinking what is stored in the disk cache or what is downloaded; Part B changes only the in-memory decode.
- Do not edit `WorkspaceViewModel*.cs`, `SocketWorkspaceSession*.cs`, the conversation mapper (`app/Nx.Shell/Services/WorkspaceModelMapper.cs`), `PhotoViewerView.axaml`, `ClipboardService.cs`, `AvatarBytesHydrator.cs`, `MessageMediaHydrator.cs`.
- Stay strictly inside `Declared paths`; any required edit outside them is a blocker issue, not an ad-hoc change.

## Definition of done

- [ ] `SqliteLocalWorkspaceStore` has no `_gate`; every one of the 14 `ILocalWorkspaceStore` members executes its SQLite work on the dedicated worker thread: test `LocalStoreWorkerTests.Calls_FromSynchronizationContext_DoNotRunSqliteOnThatContext` asserts `WorkerThreadId` differs from the context thread id and the continuation returns to the context thread.
- [ ] `LocalStoreWorkerTests.ConcurrentWrites_PreserveCallOrder` passes: `GetHighestModSeqAsync == 500` and messages load in ascending `RoomSeq`.
- [ ] `LocalStoreWorkerTests.Cancellation_BeforeStart_DoesNotTouchSqlite` passes: a cancelled `UpsertRoomAsync` faults with `OperationCanceledException` and the room is absent from `LoadRoomsAsync`.
- [ ] `LocalStoreWorkerTests.DisposeAsync_DrainsQueuedWrites_ThenRejectsNewWork` passes: 100 rooms present after reopen, post-dispose call throws `ObjectDisposedException`; `DisposeAsync_KeepsDatabaseFileOnDisk` passes (`workspace.db` exists).
- [ ] `ILocalWorkspaceStore.cs` and `InMemoryLocalWorkspaceStore.cs` are byte-unchanged (`git diff --stat` shows neither).
- [ ] `WarmLoad_200Rooms_200Messages_MedianUnder10Ms` still exists with `Category=Perf`, uses 3 warm-ups, 31 samples, median `samples[15]`, budget 50 ms (100 ms when `CI` is set), asserts ascending `RoomSeq` 1..200, and passes 10 consecutive local runs.
- [ ] `ThumbnailDecodingTests` all pass: 1200x800 at target 128 yields `Width <= 128`; payload of `MaxSourceBytes + 1` returns null; a 5000x10 PNG via `TryDecodeFull` has `Width == 4096`; an 800x600 PNG via `TryDecodeFull` is exactly 800x600; LRU test evicts the least-recently-used key and `Count == 2`.
- [ ] `ThumbnailImage` is the only image element in `AttachmentPreviewControl.axaml` line 27 and sets `Source` only from `Dispatcher.UIThread`; `AvatarBadgeControl.axaml.cs` no longer calls `BitmapDecoder.TryDecode`.
- [ ] `AvatarHydrationTests.FailedDownload_CanRetryLater` is untouched and the PR description records the cause analysis from Findings.
- [ ] PR description states the Suspected-upscale check result and lists the retention follow-up (Task B7).
- [ ] All `Verification` commands exit `0` with `0 Warning(s), 0 Error(s)`.

## Verification

```pwsh
# Run sequentially — never run dotnet build/test in parallel, and target .csproj directly:
dotnet build ui/Nx.UI.Storage/Nx.UI.Storage.csproj -c Release
dotnet build ui/Nx.UI.ViewModels/Nx.UI.ViewModels.csproj -c Release
dotnet build ui/Nx.UI.Components/Nx.UI.Components.csproj -c Release
dotnet test tests/app/Nx.UI.Tests/Nx.UI.Tests.csproj -c Release --verbosity minimal --filter "FullyQualifiedName~LocalWorkspaceStoreTests|FullyQualifiedName~LocalStoreWorkerTests|FullyQualifiedName~ThumbnailDecodingTests"
dotnet test tests/app/Nx.UI.Tests/Nx.UI.Tests.csproj -c Release --verbosity minimal
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
```

## Out of scope

- Dropping `ImageBytes` from the message cache (`WorkspaceViewModel.Timeline.cs:151`, `PhotoViewer.cs:100-114`) and the incremental timeline projection: separate prompt after 32/41.
- Fixing `AvatarHydrationTests.FailedDownload_CanRetryLater` (cause is a fixed 100 ms wait in the test, see Findings).
- Any change to `ILocalWorkspaceStore`, the SQLite schema, encryption/keying, the disk cache format, what is downloaded, server, contracts, packages, or `ClipboardService`/`PhotoViewerView.axaml`.
- Converting the remaining small thumbnails (`ConversationTimelineView.axaml:2204`, `ConversationDetailsView.axaml:843,1290`, `ProfileModalView.axaml:70`) to `ThumbnailImage`; they keep the converter, now size-capped.
