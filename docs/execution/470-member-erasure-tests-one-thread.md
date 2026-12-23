# 470 — Member erasure tests run posted work on their own thread

> **Type:** test
> **Scope:** ui
> **Depends on:** PR #618 (on `master`)
> **Declared paths:**
> - `tests/app/Nx.UI.Tests/Contacts/MemberNameErasureTests.cs`
> - Other files under `tests/app/Nx.UI.Tests/**` only where task 2 finds the same fault; `tests/app/Nx.UI.Tests/Fixtures/QueuedUIDispatcher.cs` if it needs a member

## Findings

CI of #618 went red once on `MemberNameTests.NameLearntWhileTheRoomListLoads_…`. The cause was proven there: `SynchronousUIDispatcher` runs posted work on the thread that posts it. The member directory answers on another thread (`MemberDirectoryService.FetchAsync` yields first), so the view model's name handler ran beside the test's own call into the view model, threw a `NullReferenceException` in `ConversationListViewModel.FindConversationItem`, and the test's own handler never ran. The app posts to one UI thread, so it is a fault of the tests only. #618 fixed that class with `Fixtures/QueuedUIDispatcher.cs`.

`MemberNameErasureTests` still has the pattern in two tests: `CachedFetchedAndOpenMemberLists_ShowTheErasedLabel` and `ComposerQuoteAndSharedMedia_FollowTheName` (`SynchronousUIDispatcher` in its `ViewModel` helper, over a real `SocketWorkspaceSession`).

About 100 test files name `SynchronousUIDispatcher`. Most of them are fine: their doubles answer on the calling thread.

## Tasks

1. Use `QueuedUIDispatcher` in the two tests, with `RunAll` at the points where the app's UI thread would be free.
2. Look through the other tests that build a view model over a real `SocketWorkspaceSession` (`SessionHarness` or the like) and a `SynchronousUIDispatcher`. Fix those where a session event can be raised on another thread while the test's thread is inside the view model. List in the PR the ones you looked at and left, with the reason in a few words.
3. A test that turns out to prove nothing is deleted, with the reason in the PR.

## Constraints

- No production code changes, no longer timeout, no retry, no skipped test. A real race in production code is reported in the PR and to the parent session, not fixed here.
- Do not change `SynchronousUIDispatcher` for all its users.
- Assertions stay as they are.

## Definition of done

- [ ] For each test changed: the fault is shown with a temporary delay in the window (not committed), failures before and after are counted, and both counts are in the PR.
- [ ] The UI test project passes, with the counts before and after.

## Verification

```bash
dotnet test tests/app/Nx.UI.Tests/Nx.UI.Tests.csproj -c Release -p:EnableSourceLink=false -p:EnableSourceControlManagerQueries=false
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release -p:EnableSourceLink=false -p:EnableSourceControlManagerQueries=false
```

## Out of scope

- `ui/Nx.UI.ViewModels/Workspace/**`: prompt 469 is splitting `WorkspaceViewModel` at the same time.
