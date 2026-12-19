# 205 — Give `AvatarBytesHydrator` an awaitable load seam and delete the retry/poll loop from `AvatarHydrationTests`

> **Coordinator decisions (binding):**
> - Nx is in the dev phase: this prompt adds one small public method to a UI view-model helper; no wire contract, no DB change, `WireProtocol.Version` stays `1`.
> - Never rebase: merge `origin/master` into the branch. Branch name: `test/205-avatar-hydration-awaitable-seam`.
> - The executor has no Docker: run only the `.csproj` commands below (none needs Docker); state in the PR body that no Testcontainers test was run.
> - Never skip a test, never raise a timeout, never loosen an assertion. Never write the abbreviation "Org" (write "Organization"). No `Nx` prefix on new C# type names.
> - Architecture tests (#211): add no partial file to `WorkspaceViewModel` or `SocketWorkspaceSession`; raise no existing line budget.

> **Type:** test
> **Scope:** `ui/viewmodels` (one additive method on `AvatarBytesHydrator`) and `tests/app` (`AvatarHydrationTests`)
> **Depends on:** 203 (merged; it left this loop in place because it needs a production seam)
> **Declared paths:**
> - `ui/Nx.UI.ViewModels/Workspace/AvatarBytesHydrator.cs`
> - `tests/app/Nx.UI.Tests/AvatarHydrationTests.cs`

## Context

Prompt 203 made most client/UI/wasm tests deterministic but left `AvatarHydrationTests.FailedDownload_CanRetryLater` polling: it re-issues `hydrator.Request` every 10 ms (`Task.Delay(10)`, 10 s `DateTime.UtcNow` deadline) because `AvatarBytesHydrator` clears its `_pending` entry slightly after the storage fake returns, and no signal says when. The hydrator runs each load on `Task.Run` and exposes nothing awaitable, so the test cannot know when the failed load is fully settled. `testing` skill: "no fixed `Task.Delay` waits". The minimal seam is an awaitable that completes exactly when a load has finished (pending entry removed, memo stored, callbacks posted to the dispatcher), added without changing `Request` behaviour. A `TimeProvider` is not the right seam: the hydrator has no time dependency. This stays AOT-safe: a `TaskCompletionSource` and no reflection.

## Findings

- Verified: `AvatarBytesHydrator.Request(Guid, Action<byte[]>)` returns `void`; on a first request it adds `_pending[objectId] = [onReady]` under `_sync` and starts `Task.Run(() => this.LoadAsync(objectId))` fire-and-forget — `ui/Nx.UI.ViewModels/Workspace/AvatarBytesHydrator.cs:59-96`.
- Verified: `LoadAsync` removes the pending entry and memoizes under `_sync` (`:128-137`), returns early on a null/empty result (`:139-142`, so a failed load never calls callbacks and never memoizes), otherwise posts each callback via `_dispatcher.Post` (`:144-149`). A `Request` made before the removal joins the old waiter list and is dropped (`:75-78`), which is why the test polls.
- Verified: the polling test is `FailedDownload_CanRetryLater` — `tests/app/Nx.UI.Tests/AvatarHydrationTests.cs:157-190`: `await storage.FirstDownloadReturned...` (`:164`), the retry loop with `DateTime.UtcNow` deadline and `await Task.Delay(10)` (`:172-182`), asserts `DownloadCalls == 2` and bytes `[9, 9, 9]` (`:185-189`). `FakeStorage.FirstDownloadReturned` / `_firstDownloadReturned` (`:35,41,70`) exist only for this test.
- Verified: other `Request` call sites ignore the result and need no change: `ui/Nx.UI.ViewModels/Workspace/WorkspaceViewModel.Avatars.cs:16` (`=> _avatars.Request(objectId, onReady);`). The class is `public sealed` for test access (`AvatarBytesHydrator.cs:17-19`). No architecture test references `AvatarBytesHydrator` (`grep -rn AvatarBytesHydrator tests/architecture` is empty).
- Verified (survey, `tests/app`, `tests/client`, `tests/wasm` at master `326e6d2`): the only remaining `Task.Delay`/`Thread.Sleep` are `AvatarHydrationTests.cs:181` (this prompt), `tests/wasm/Nx.Web.Tests/AdminSessionReconnectTests.cs:157` (`Task.Delay(75)` negative "no early reconnect" settle, needs a different seam — not the same pattern) and `tests/app/Nx.UI.Tests/FileSessionTokenVaultTests.cs` (`Task.Delay(5)`, see 203 findings; the seam is `FileSessionTokenVault` clock, owned by 204). The `DateTime.UtcNow` deadline loop in `tests/app/Nx.UI.Tests/MobileZaloLayoutTests.cs:321-334` pumps the headless render loop and was classified keep in 203. None of these is included.
- Suspected: none.

## Tasks

1. In `AvatarBytesHydrator.cs` replace `_pending`'s value type with a private nested `sealed class PendingLoad` holding `List<Action<byte[]>> Waiters` and `TaskCompletionSource Done` (created with `TaskCreationOptions.RunContinuationsAsynchronously`). Adapt `Request`/`LoadAsync` accordingly; behaviour (memo fast path, join of in-flight load, `Task.Run` start, single download, callbacks via `_dispatcher.Post`) is unchanged.
2. Add `public Task RequestAsync(Guid objectId, Action<byte[]> onReady)` containing the current `Request` logic. It returns `Task.CompletedTask` for `Guid.Empty` and for a memoized hit (callback invoked synchronously, as today); otherwise it returns the in-flight load's `Done.Task` (a joining caller gets the same task). `LoadAsync` completes `Done` with `TrySetResult()` as its very last step on every path: after the `_pending` removal and memoization under `_sync`, after all callbacks are posted, and also on the early failure return and on the swallowed-exception path (use `try/finally`). `Done` never faults. Make `Request` a one-line wrapper: `_ = this.RequestAsync(objectId, onReady);` and keep its XML doc. Document `RequestAsync` as: "completes when the load this request belongs to has finished; used by tests and callers that must sequence after hydration".
3. In `AvatarHydrationTests.cs` rewrite `FailedDownload_CanRetryLater` with no loop and no delay, keeping its name and every assertion:
   - `Task failed = hydrator.RequestAsync(s_avatar, _ => Assert.Fail("failed load must not invoke callbacks"));` then `await failed.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(true);` (hang guard on the awaited task only).
   - `Assert.False(hydrator.TryGet(s_avatar, out _));` (kept); add `Assert.Equal(1, storage.DownloadCalls);`.
   - `Task retry = hydrator.RequestAsync(s_avatar, b => retried.TrySetResult(b));` `await retry.WaitAsync(...)`; then `byte[] retriedBytes = await retried.Task.WaitAsync(...)`; keep `Assert.Equal(2, storage.DownloadCalls)` and `Assert.Equal<byte>([9, 9, 9], retriedBytes)`.
   - Delete `FakeStorage.FirstDownloadReturned`, `_firstDownloadReturned` and the `TrySetResult` call in the failure branch of `DownloadObjectBytesAsync`; remove the now-stale comment about the pending entry clearing "slightly after" (`:166-168`). Keep `FirstDownloadStarted` (a signal, used by `MissingAvatar_DownloadedOnce_ForManyRequesters`).
4. Add one new test `RequestAsync_JoinedRequesters_ShareOneLoadTask`: hold the download (`storage.HoldNextDownload()`), call `RequestAsync` twice for `s_avatar`, assert both returned tasks are not completed, `storage.CompleteHeld([9, 9, 9])`, await both, assert `DownloadCalls == 1` and both callbacks received `[9, 9, 9]`. Add `RequestAsync_MemoizedAvatar_ReturnsCompletedTask`: after a completed load, `RequestAsync` returns a task with `IsCompletedSuccessfully == true` and invokes the callback synchronously.
5. Do not touch `WorkspaceViewModel*`, other tests, or any other file. If the survey finds nothing else of this exact pattern (it does not, see Findings), say so in the PR body; list `AdminSessionReconnectTests.cs:157` as follow-up there.

## Constraints

- Skills: `testing`, `csharp-aot`, `avalonia-client`, `review-gates`, `do-not-do`. Keep the 2-line PPN Systems Apache-2.0 header, explicit types (no `var`), `this.` on instance members of new code (existing `_field` style in this file may stay untouched), no `Nx`/`Nalix`/`Avalonia` type prefixes.
- Plausible wrong fix 1: inject `TimeProvider`/retry-backoff into the hydrator — it has no time dependency and this would add production surface for nothing. Wrong fix 2: keep the loop but swap `Task.Delay(10)` for `Task.Yield()` or `SpinWait` (still a poll). Wrong fix 3: make `Request` return `Task` (changes a public signature used by the view model; the additive `RequestAsync` is the minimal seam). Wrong fix 4: complete `Done` before the `_pending` removal or before callbacks are posted — the retry would then race the cleanup again.
- AOT: no reflection, no new package; `TaskCompletionSource` (non-generic) is trimming-safe.
- Stay strictly inside `Declared paths`; any other required edit is a blocker, not an ad-hoc change.

## Definition of done

- [ ] `AvatarHydrationTests.cs` contains no `Task.Delay`, `Thread.Sleep`, `SpinWait` or `DateTime.UtcNow` (`grep -nE "Task\.Delay|Thread\.Sleep|SpinWait|DateTime\.UtcNow" tests/app/Nx.UI.Tests/AvatarHydrationTests.cs` is empty).
- [ ] `FailedDownload_CanRetryLater` passes: after the first awaited `RequestAsync`, `TryGet` is false and `DownloadCalls == 1`; after the second, `DownloadCalls == 2` and the callback bytes equal `[9, 9, 9]`; no assertion removed or weakened.
- [ ] New tests `RequestAsync_JoinedRequesters_ShareOneLoadTask` and `RequestAsync_MemoizedAvatar_ReturnsCompletedTask` pass; the five existing `AvatarHydrationTests` tests still pass unchanged apart from item 3.
- [ ] `AvatarBytesHydrator.Request(Guid, Action<byte[]>)` keeps its `void` signature; `WorkspaceViewModel.Avatars.cs` is untouched.
- [ ] `AvatarHydrationTests` passes 20 consecutive runs (`for i in 1..20 dotnet test ... --filter "FullyQualifiedName~AvatarHydrationTests" --no-build`); paste the loop output in the PR body.
- [ ] All `Verification` commands exit `0` with `0 Warning(s), 0 Error(s)`.

## Verification

```pwsh
# Run sequentially; never run dotnet build/test in parallel, never target Nx.sln.
dotnet build ui/Nx.UI.ViewModels/Nx.UI.ViewModels.csproj -c Release
dotnet test tests/app/Nx.UI.Tests/Nx.UI.Tests.csproj -c Release --verbosity minimal --filter "FullyQualifiedName~AvatarHydrationTests"
dotnet test tests/app/Nx.UI.Tests/Nx.UI.Tests.csproj -c Release --verbosity minimal
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
```

## Out of scope

- `AdminSessionReconnectTests.cs:157` (`Task.Delay(75)`), `FileSessionTokenVaultTests.cs` (`Task.Delay(5)`), `MobileZaloLayoutTests.cs` render-pump loop, and the `tests/client` `Spin.UntilAsync` helpers.
- Retry/backoff policy for failed avatar downloads, cancellation tokens, bounding the memo, or any change to `WorkspaceViewModel*`, `IObjectStorageWorkspaceSession` or wire contracts.
