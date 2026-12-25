# 619 — tests: no test guesses when background work has run, and the gaps the last reviews named are closed

- **Type:** test
- **Scope:** tests, and one repair in the picture hydrator (finding 8, added by the coordinator)
- **Depends on:** pull requests 787 and 798, both merged
- **Declared paths:**
  - `tests/app/Nx.UI.Tests/**`
  - `tests/satellites/Nx.Connector.Zalo.Tests/**`
  - `ui/Nx.UI.ViewModels/Workspace/Timeline/MessageMediaHydrator.cs` (finding 8 only)

## Findings

The first two were measured by the executor of 606 on Linux, with the thread pool kept busy (as many sleeping work items as the pool has threads, plus four, topped up) for 200 ms and for 1000 ms each. The others were read or come from reviews.

1. **Four tests of `Nx.UI.Tests` fail on a busy thread pool.**
   - `Composer/ComposerDropHeadlessTests.TheAnswerIsCopy_NeverMove` (offered Copy|Move, answered Copy): 2 of 2 runs, expected 1, got 0. `SettleAsync` waits a fixed 100 ms and pumps once, while the dropped file is read off the thread.
   - `Timeline/MessageMediaHydrationTests.FailedDownload_IsNotRepeated`: 1 of 2 runs, after a 10 s real-time wait. Its check that the count "stays at one" is a 200 ms window, so it can also pass without proving anything.
   - `Timeline/ThumbnailDecodingTests.FillingThumbnail_CoversTheTileWithoutScalingUp(1000x4000)` and `Cache_KeepsTheFittingAndTheFillingSizeOfOneObjectApart`: 1 of 2 runs, a 10 s bound on a decode off the thread.
2. **Most of `Rooms/RoomMembersLiveUpdateTests` assumes that a read ran after 20 yields.** With a temporary 200 ms thread hop before the read in `RoomMembersRefresh` they fail, and `AReadTheServerDidNotAnswer_WithNothingStored_DoesNotShowAnEmptyGroup` passes without having seen the read. Commit `34c40c84` holds a tested repair of the class (reachable from `refs/pull/787/head`); `7dc22499` took it out again as out of scope, and repaired one test better than it did.
3. **`SingleThreadContext.RunAsync` never completes when the body ends cancelled**: the continuation reads `t.Result`, which throws there. Such a test hangs instead of failing.
4. **Lines without a test**, from reviews of merged work:
   - 796: `MessageComposerViewModel.IsQuoteWithFileBlocked`. No test has the quote and the file both come back from a draft of a customer conversation, nor switches between such a conversation and an internal room.
   - 795: `ZaloFriendCommandHandler.IsPaused`, the `streak.Count + 1`: after one recorded block and one that could not be recorded, the pause is that of the second step.
   - 797: `GroupParticipantsViewModel.ReadAgain`, the `!IsVisible` check: with `SetConversation(id, false)`, `ReadAgain` and `NoteSender` ask for nothing.
5. **`Fixtures/PictureScene.cs`** (798) has the doc comment of `Recalled` above `Viewed`, which so carries two.

Added by the coordinator while the work ran, from CI runs of other pull requests and of this one:

6. **Tests that set `XDG_DATA_HOME` for the whole process and delete the folder run beside other tests**; `SidecarStorageHttpClientTransferTests.Upload_SlowButMoving_Succeeds` failed in CI for it.
7. **`Timeline/PhoneRoom.OpenAsync` puts UI work on the pool thread that posts it**, so a picture load can change the shared-media lists while another thread walks them ("Collection was modified").
8. **`MessageMediaHydrationTests.FailedDownload_IsNotRepeated` waits for an exact count that its own repeated calls can pass.** Behind it, `MessageMediaHydrator.Hydrate` reads the remembered failures before it takes the message, so a load that fails in between is repeated once.

## Decided

- A test waits for the thing itself: a signal the double gives, a task it can await, a condition polled with a limit of 30 s. It does not sleep a fixed time and then judge. A longer limit alone is right only where the work really runs off the thread and is already awaited (the two decode tests).
- "Nothing more happened" is asserted after something later in the same order has been seen to happen, not after a time window.
- No production change but the one of finding 8: the decision to download is taken after the message was taken, and the message is given back when nothing is started. Any other need is a `blocked` issue that names the member and why.
- Finding 6: no test changes process-wide state while another runs. Finding 7: a phone room is opened and lives on one thread.
- Finding 8: no test waits for an exact value of a counter that a repeated call can still raise.
- Take the repair of `34c40c84` for finding 2 where it is sound and keep the test that `7dc22499` repaired as it is.
- `RunAsync` passes a cancelled body on as cancelled.
- A test that turns out to prove nothing is deleted or made to prove it, and the pull request names it.

## Definition of done

- [ ] With the busy pool at 200 ms and at 1000 ms, the whole of `Nx.UI.Tests` passes, two runs each; numbers before and after are in the pull request. Whatever else fails there is repaired too when it is a test's fault, or listed with its cause when it is the product's.
- [ ] With a temporary 200 ms thread hop before the read in `RoomMembersRefresh`, that class passes, and it still fails for: a changed gap, a changed quiet window, no trailing read, a read for a room that is not open.
- [ ] A body that ends cancelled ends the test at once (a test of the fixture).
- [ ] Each test of finding 4 fails when its production line is taken out.
- [ ] With a temporary delay in the classes of finding 6, the transfer tests fail before and pass after.
- [ ] With the window of finding 7 widened, the phone-room tests fail before and pass after.
- [ ] A test fails with the old order of finding 8.
- [ ] No test is skipped, disabled or weakened; the number of tests before and after is given and any difference explained.

## Constraints

- Temporary code (the busy pool, the hop, broken production lines) is never committed.
- Follow the `testing` skill.

## Verification

```bash
dotnet build tests/app/Nx.UI.Tests/Nx.UI.Tests.csproj -c Release -p:EnableSourceLink=false -p:EnableSourceControlManagerQueries=false
dotnet test tests/app/Nx.UI.Tests/Nx.UI.Tests.csproj -c Release --no-build --verbosity minimal
dotnet test tests/satellites/Nx.Connector.Zalo.Tests/Nx.Connector.Zalo.Tests.csproj -c Release --verbosity minimal --filter "Category!=Integration"
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
```

## Out of scope

- Other test projects on a busy pool; any change of behaviour of the app or a connector.
