# 730 — Two tests that fail by chance

> **Type:** fix
> **Scope:** `tests/app/Nx.UI.Tests`
> **Depends on:** none. In parallel: 715, 722, 724, 728 (edits `CustomerPipelineViewModelTests.cs`, part of the same test class) and 729 (edits `scripts/test-in-parts.py` and other test files).
> **Declared paths:**
> - `tests/app/Nx.UI.Tests/Omnichannel/CustomerListViewModelTests.cs`, `tests/app/Nx.UI.Tests/Omnichannel/CustomerBoardViewModelTests.cs`
> - `tests/app/Nx.UI.Tests/Storage/SidecarStorageHttpClientWriteOnceTests.cs`
> - Only if task 1 finds that the app itself can do it: `ui/Nx.UI.ViewModels/Workspace/Timeline/MessageTimelineViewModel*.cs`, `ui/Nx.UI.ViewModels/Workspace/PictureBudget.cs` and a test beside their present ones in `tests/app/Nx.UI.Tests/Timeline/`

## Context

Each red run by chance costs a whole CI run, and `master` was red once although the pull request had passed on the same tree.

## Findings

1. **`CustomerListViewModelTests.Message_PressedWhileTheRecordStillOpensItsConversation_GoesToTheInbox`** (in `CustomerBoardViewModelTests.cs`) failed on Windows in run 52741321694 (push of `ebde0f2c`) with "Collection was modified" in `MessageTimelineViewModel.Pictures.cs`, `IPictureRows.Rooms()`. The way there: `ShowRoomAsync`, `IsMobileConversationOpen`, `OnPanelChanged`, `ScheduleTrim`, `SynchronousUIDispatcher.Post`, `PictureBudget.Trim`.
   Verified: in the app `ScheduleTrim` posts to the UI thread. In this class `RunAsync` gives the workspace a `SynchronousUIDispatcher`, which runs a posted action at once on whatever thread posts it, and no `SynchronizationContext`, so continuations run on the thread pool. Two threads can then use the lists of one room.
   Suspected: that is the whole cause and the app is not affected. Not proven.
2. **`SidecarStorageHttpClientWriteOnceTests.AnUploadWhoseFirstAnswerWasLost_IsCompleted`** failed once with `InvalidOperationException: Not listening` while its server is disposed (issue #956). `LosingServer.DisposeAsync` cancels, then stops the listener; when the loop is between two accepts, the next `AcceptTcpClientAsync` throws `InvalidOperationException`, which the filter in `ServeAsync` does not take. The filter's `&&` also binds only to its first alternative, so a `SocketException` is swallowed without a stop.

`Fixtures/SingleThreadContext.cs`, `SingleThreadFactAttribute` and `SingleThreadUIDispatcher.cs` exist for tests that need one thread as the app has it.

## Tasks

1. Prove the cause of finding 1: find which second thread changes the list of messages, and whether every such change runs on the UI thread in the app. If one does not, that is a fault of the app: fix it there, with a test that fails without the fix. Do not catch the exception and do not copy the list to hide it.
2. Run the tests of `CustomerListViewModelTests` (all files of the partial class) on one thread through `RunAsync`, with the fixtures above, so that a posted action never runs beside another. No test of the class may need a change of what it asserts; one that only passed because of the pool is reported in the pull request.
3. In `LosingServer.ServeAsync`, end quietly on the four exceptions only after a stop was asked for, `InvalidOperationException` included.

## Constraints

- No retry, no longer wait, no `Skip`, no lost assertion.
- Other test classes that use `SynchronousUIDispatcher` the same way are not changed here; list them in the pull request with their number of tests.

## Definition of done

- [ ] The pull request names the second thread of finding 1 and says, with the code line, why the app is or is not affected.
- [ ] A loop of at least 200 runs of the test of finding 1 passes; the same loop before the change is reported too, with a delay put temporarily into `Rooms()` if it does not fail by itself.
- [ ] The test of finding 2 passes 200 times, and a stop between two accepts (forced temporarily) fails before the change and passes after it.
- [ ] The number of tests of `Nx.UI.Tests` is the same before and after, plus any test task 1 adds.
- [ ] The pull request says `Closes #956`.

## Verification

```bash
dotnet build tests/app/Nx.UI.Tests/Nx.UI.Tests.csproj -c Release
python3 -I scripts/test-in-parts.py tests/app/Nx.UI.Tests/Nx.UI.Tests.csproj
dotnet build tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --no-build --verbosity minimal
```
