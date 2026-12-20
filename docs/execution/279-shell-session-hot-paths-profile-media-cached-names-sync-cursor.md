# 279 — Shell session hot paths: parallel profile media download, allocation-free cached names, pure conversation sync cursor policy

> **Type:** refactor
> **Scope:** `app/shell` (session collaborators in `app/Nx.Shell/Services`); tests in `tests/app` and `tests/architecture`
> **Depends on:** none
> **Declared paths:**
> - `app/Nx.Shell/Services/WorkspaceObjectTransferService.cs`
> - `app/Nx.Shell/Services/MemberDirectoryService.cs`
> - `app/Nx.Shell/Services/OmnichannelRoomSessionService.cs`
> - `app/Nx.Shell/Services/ConversationSyncCursor.cs` (new)
> - `tests/app/Nx.UI.Tests/Session/ProfileMediaDownloadTests.cs` (new)
> - `tests/app/Nx.UI.Tests/Session/MemberDirectoryServiceTests.cs`
> - `tests/app/Nx.UI.Tests/Session/ConversationSyncCursorTests.cs` (new)
> - `tests/architecture/Nx.Architecture.Tests/ClientSyncHotPathStructureTests.cs` (new)

## Context

Owner standing request: refactor (DDD/SOLID), optimise, delete dead code, lock everything with tests. A survey of `client/Nx.Socket`, `client/Nx.Client.Sessions` and `app/Nx.Shell/Services` found those areas already tight. The reconnect backoff is already a pure static policy (`ReconnectBackoff`, locked by `ReconnectBackoffTests`). The unused-declaration scanner (`DeadCodeGuardTests.NoProductionDeclaration_IsUnreferencedAnywhere`) already guards dead code. Packet copy helpers in `SocketSession.Chat.cs` are already pooled. Three provable defects remain, all in the shell collaborators, and all behaviour-neutral:

1. A profile load downloads the avatar and the cover one after the other. The two ticket round trips are independent, so the profile screen waits for the sum instead of the maximum.
2. `MemberDirectoryService.CachedNames()` allocates a new empty `Dictionary` on every call while no directory has been loaded. It is called on every omnichannel message push and every conversation push, so it allocates per packet.
3. The omnichannel delta-sync cursor rule (where paging starts, when to continue) is inlined in `OmnichannelRoomSessionService.LoadMessagesAsync` and has no unit test of its own. It belongs in a pure static policy.

Logout, TOFU pinning, wire contracts and the schema are untouched. Logout still never deletes local data. `WireProtocol.Version` stays 1 and nothing goes in `wire-manifest.v1.txt`. This prompt adds no migration.

## Findings

- Verified: `WorkspaceObjectTransferService.DownloadProfileMediaAsync` awaits the avatar download and then the cover download, in sequence. — `app/Nx.Shell/Services/WorkspaceObjectTransferService.cs:144-156`
- Verified: `DownloadBytesAsync` is safe to run concurrently. It registers its `TaskCompletionSource` in a `ConcurrentDictionary` synchronously via `GetOrAdd`. A second request for the same object id gets the first task, so avatar == cover costs one ticket request. A failure removes only its own entry. — `WorkspaceObjectTransferService.cs:84-142`
- Verified: the only callers are `ProfileSessionService.GetMemberProfileAsync` and `UpdateOwnProfileAsync`. Both destructure the `(byte[]? AvatarBytes, byte[]? CoverBytes)` tuple, so the signature stays. — `app/Nx.Shell/Services/ProfileSessionService.cs:52-54`, `:92-94`
- Verified: `CachedNames()` returns `_names ?? new Dictionary<Guid, string>()`. A fresh allocation on every call is the steady state until `GetMemberNamesAsync` first loads a directory. — `app/Nx.Shell/Services/MemberDirectoryService.cs:33-39`
- Verified: `CachedNames()` is called once per channel message push and once per conversation push. — `app/Nx.Shell/Services/OmnichannelPushMapper.cs:36`, `:44`
- Verified: the return type is `IReadOnlyDictionary<Guid, string>`, and the existing test only asserts `Assert.Empty` before a load. — `tests/app/Nx.UI.Tests/Session/MemberDirectoryServiceTests.cs:91-100`
- Verified: the cursor rule is inline. A cached message list with a maximum `RoomSeq` starts at that maximum. An empty cache starts at `Math.Max(0, room.LastSeq - CachedMessageLimit)`. A non-empty cache whose `RoomSeq` values are all 0 starts at 0 and does not use the `LastSeq` fallback. A page continues only while `HasMore` is true and the page is non-empty. — `app/Nx.Shell/Services/OmnichannelRoomSessionService.cs:91-105`, `:107-145`
- Verified: existing behaviour tests pin the paging calls (`SyncConversationAsync(s_omni, 0, …)` then `(s_omni, 2, …)`). They must stay green unchanged. — `tests/app/Nx.UI.Tests/SocketWorkspaceOmnichannelTests.cs:101-121`
- Verified: the collaborator structure tests forbid collaborators from mentioning each other, and `OmnichannelRoomSessionService` may mention only `ChannelAccountRegistry` and `MemberDirectoryService`. They also pin the comment "Fall through to the cached omnichannel rooms." A new static class named `ConversationSyncCursor` does not collide with either rule. — `tests/architecture/Nx.Architecture.Tests/SocketWorkspaceSessionStructureTests.cs:215-250`, `:360-378`
- Suspected, not acted on: reading 200 cached messages only to find the maximum `RoomSeq` (`OmnichannelRoomSessionService.cs:91`) costs one extra store load. Removing it needs a new `ILocalWorkspaceStore` member and three implementations. That is out of scope.

## Tasks

1. **Parallel profile media.** In `WorkspaceObjectTransferService.DownloadProfileMediaAsync` (same signature and tuple return), start both downloads before awaiting either.
   - For each non-empty id, call `this.DownloadBytesAsync(id, ct)`. For an empty id use `Task.FromResult<byte[]?>(null)`.
   - Then `await Task.WhenAll(avatarTask, coverTask).ConfigureAwait(false)` and return `(await avatarTask.ConfigureAwait(false), await coverTask.ConfigureAwait(false))`.
   - Do not use `.Result`, and do not fire-and-forget either task. `WhenAll` observes both, so a faulted cover is never left unobserved.
   - Do not add a new socket or sidecar call. Update the XML doc to say the two downloads run concurrently.
2. **Allocation-free cached names.** In `MemberDirectoryService.CachedNames()`:
   - Return `_names ?? s_noNames`, where `private static readonly IReadOnlyDictionary<Guid, string> s_noNames = System.Collections.Frozen.FrozenDictionary<Guid, string>.Empty;`.
   - Keep the lock and the semantics exactly as they are.
   - Leave the catch-path `new Dictionary<Guid, string> { [_state.Account.MemberId] = ... }` at line 115 alone. It is not on the push path.
3. **Pure cursor policy.** Create `app/Nx.Shell/Services/ConversationSyncCursor.cs`, `internal static class ConversationSyncCursor`, with exactly three members:
   - `internal static long Start(IReadOnlyList<ChatMessageItem> cached, long roomLastSeq, int pageLimit)`.
     - Non-empty `cached`: return the maximum `RoomSeq`, starting from 0, so an all-zero or negative list yields 0 and never the fallback.
     - Empty `cached`: return `Math.Max(0, roomLastSeq - pageLimit)`.
   - `internal static long Advance(long cursor, long roomSeq)`: returns the larger value, never moves backwards.
   - `internal static bool HasNextPage(bool hasMore, int receivedCount)`: `hasMore && receivedCount > 0`.
   - The class has no `async`, no `ISocketSession`, no `ILocalWorkspaceStore`, no clock and no I/O. Use the 2-line header, XML docs and explicit types (`no var`).
   - In `OmnichannelRoomSessionService.LoadMessagesAsync`, replace the inline max loop, the `cached.Count == 0` branch, the `if (item.RoomSeq > afterSeq)` update and the `!outcome.HasMore || outcome.Messages.Count == 0` break with calls to these three members.
   - Behaviour must be identical: same `SyncConversationAsync` arguments, same page cap `MaxPages`, same fall-through catch and the same comment "Fall through to the cached omnichannel rooms.".
4. **Tests that fail on regression.**
   - `ProfileMediaDownloadTests` (new, in `tests/app/Nx.UI.Tests/Session/`). Build `WorkspaceObjectTransferService` exactly as `ProfileSessionServiceTests.cs:56-60` does, with a substituted `ISocketSession`, `FakeSidecarHandler` and `SessionHarness.RandomScope()`.
     - `DownloadProfileMedia_StartsCoverTicketWhileAvatarTicketIsPending`: the avatar `RequestObjectDownloadAsync` returns a `TaskCompletionSource` task that is not yet completed. The cover call returns an immediate `ObjectDownloadTicketOutcome(OpStatus.Fault, …)` and sets a `coverRequested` signal. Start `DownloadProfileMediaAsync`, then `await coverRequested.Task.WaitAsync(TimeSpan.FromSeconds(5))` BEFORE completing the avatar gate. Then complete the gate with a `Fault` outcome and assert both byte arrays are `null`. A sequential implementation times out here.
     - `DownloadProfileMedia_SameObjectId_RequestsOneTicket`: avatar id equals cover id, so `Received(1)` on `RequestObjectDownloadAsync`.
     - `DownloadProfileMedia_EmptyIds_MakeNoSocketCall`: both ids `Guid.Empty` returns `(null, null)` and `ReceivedCalls()` is empty.
     - `DownloadProfileMedia_AvatarTicketThrows_PropagatesTheSameException`: the avatar call throws `InvalidOperationException`, the cover completes normally, and the awaited call throws `InvalidOperationException`, not an `AggregateException`.
   - `MemberDirectoryServiceTests`: add `CachedNames_BeforeALoad_ReturnsTheSameEmptyInstanceEveryTime`. Assert `Assert.Same(f.Service.CachedNames(), f.Service.CachedNames())`, `Assert.Empty(...)`, and that after a load `CachedNames()` is no longer that instance.
   - `ConversationSyncCursorTests` (new), a pure `[Theory]`/`[Fact]` set with no mocks:
     - `Start`: empty cache with `roomLastSeq` 500 and limit 200 gives 300. Empty cache with `roomLastSeq` 50 gives 0. Empty cache with `roomLastSeq` 0 gives 0. Cached `RoomSeq` {3, 1, 7} gives 7 (order independent). Cached `RoomSeq` {0, 0} with `roomLastSeq` 900 gives 0, no fallback.
     - `Advance`: `Advance(5, 3)` is 5, `Advance(5, 9)` is 9, `Advance(5, 5)` is 5.
     - `HasNextPage`: the four combinations of `(hasMore, receivedCount)` in {true, false} × {0, 3}; only `(true, 3)` is `true`.
     - Build `ChatMessageItem` values with the required members (`MessageId`, `RoomId`, `RoomSeq`, `SenderId`, `SenderName`; see `ui/Nx.UI.Core/Models/ChatMessageItem.cs`). Reuse an existing test helper if one exists in the folder; otherwise add a private `Item(long seq)` helper to the test class.
   - `ClientSyncHotPathStructureTests` (new, file-based like `ClientPerformanceStructureTests`, using `RepositoryLayout.Root`). Slice method bodies out by `IndexOf`, keeping each assertion small.
     - `ProfileMediaDownload_StartsBothTransfersBeforeAwaiting`: the `DownloadProfileMediaAsync` body in `WorkspaceObjectTransferService.cs` contains `Task.WhenAll(` and does NOT contain `await this.DownloadBytesAsync(`.
     - `CachedNames_NeverAllocatesAnEmptyMap`: the `CachedNames()` body in `MemberDirectoryService.cs` contains `s_noNames` and does NOT contain `new Dictionary`. Also assert the file contains `FrozenDictionary<Guid, string>.Empty`.
     - `ConversationSyncCursor_IsPureAndOwnsTheRule`:
       - `ConversationSyncCursor.cs` contains none of `async `, `await `, `ISocketSession`, `ILocalWorkspaceStore`, `TimeProvider`, `Task`.
       - `OmnichannelRoomSessionService.cs` contains `ConversationSyncCursor.Start(`, `ConversationSyncCursor.Advance(` and `ConversationSyncCursor.HasNextPage(`.
       - `OmnichannelRoomSessionService.cs` does NOT contain `Math.Max(0, room.LastSeq`.
     - Do not assert any line count or file size.
5. Run the verification commands below sequentially. If any pre-existing structure or dead-code test fails because of the new file, fix the new code (not the test) unless the failure is a genuine allow-list that the new file must join. In that case stop and report a blocker, because those test files are not in `Declared paths`.

## Constraints

- Skills: `csharp-aot` (C# 14, AOT, explicit types, 2-line PPN Systems Apache-2.0 header, `this.` on instance members, no type name prefixed `Nx`), `testing` (xUnit, NSubstitute, no Docker), `do-not-do`, `review-gates`, `avalonia-client`.
- Behaviour must be identical. Only timing (concurrent downloads) and allocation change. Do not alter the public `IWorkspaceSession` surface, the `ISocketSession` surface or any packet.
- Do NOT parallelise by wrapping calls in `Task.Run`. Collaborators are forbidden from using `Task.Run` (`SocketWorkspaceSessionStructureTests.s_forbiddenInCollaborators`). Starting two already-asynchronous calls and awaiting them with `Task.WhenAll` is enough.
- Plausible wrong fix 1: `Task.WhenAll` over the sidecar download with a new shared cancellation token. The shared download deliberately runs with `CancellationToken.None` so one waiter cancelling never cancels the others (`WorkspaceObjectTransferService.cs:102`). Keep `DownloadBytesAsync` untouched.
- Plausible wrong fix 2: caching a mutable `new Dictionary` in a static field. A caller could mutate it, so use `FrozenDictionary.Empty`.
- Plausible wrong fix 3: moving the cursor policy into `ILocalWorkspaceStore` or adding a store method. Do not touch `ui/` or the store in this prompt.
- Do not add per-file line-count tests or caps. The architecture checks above are structural only.
- No new partial files on `SocketWorkspaceSession`. No default interface members. Do not touch `ui/Nx.UI.ViewModels/Workspace/WorkspaceViewModel*.cs`.
- Do not touch server storage, retention, compliance or audit code, `satellites/Nx.FCM`, `satellites/Nx.Sidecar` or server push or notification code. Other prompts own them.
- Logout must not delete local data, and TOFU pinning is not touched. Do not edit `SessionLifecycle`, `SocketSession` or the vault.
- Stay strictly inside `Declared paths`. Any needed edit outside them is a blocker report, not an ad-hoc change.

## Definition of done

- [ ] `ProfileMediaDownloadTests.DownloadProfileMedia_StartsCoverTicketWhileAvatarTicketIsPending` passes: the cover `RequestObjectDownloadAsync` is observed while the avatar ticket task is still incomplete. It fails against the old sequential code with a `TimeoutException`.
- [ ] `ProfileMediaDownloadTests.DownloadProfileMedia_SameObjectId_RequestsOneTicket` passes: `Received(1)` on `RequestObjectDownloadAsync` for avatar id == cover id.
- [ ] `ProfileMediaDownloadTests.DownloadProfileMedia_EmptyIds_MakeNoSocketCall` and `DownloadProfileMedia_AvatarTicketThrows_PropagatesTheSameException` pass; the second asserts `InvalidOperationException`, not `AggregateException`.
- [ ] `MemberDirectoryServiceTests.CachedNames_BeforeALoad_ReturnsTheSameEmptyInstanceEveryTime` passes: two calls before any load return the same instance.
- [ ] `ConversationSyncCursorTests`: `Start` yields 300 for (empty, 500, 200), 0 for (empty, 50, 200), 7 for cached {3, 1, 7}, and 0 for cached {0, 0} with `roomLastSeq` 900. `HasNextPage` is true only for `(true, 3)`.
- [ ] The existing `SocketWorkspaceOmnichannelTests.LoadMessages_OmnichannelRoom_PagesUntilNotLimited` and `ChannelRoomStateBehaviourTests` pass unmodified.
- [ ] `ClientSyncHotPathStructureTests` (all three facts) pass. `SocketWorkspaceSessionStructureTests` and `DeadCodeGuardTests` pass unmodified.
- [ ] All verification commands exit `0` with `0 Warning(s), 0 Error(s)`.

## Verification

```pwsh
# Run sequentially. Never run dotnet build/test in parallel, and target .csproj directly:
dotnet build app/Nx.Shell/Nx.Shell.csproj -c Release
dotnet test tests/app/Nx.UI.Tests/Nx.UI.Tests.csproj -c Release --verbosity minimal --filter "FullyQualifiedName~ProfileMediaDownloadTests|FullyQualifiedName~MemberDirectoryServiceTests|FullyQualifiedName~ConversationSyncCursorTests|FullyQualifiedName~SocketWorkspaceOmnichannelTests|FullyQualifiedName~ChannelRoomStateBehaviourTests|FullyQualifiedName~ProfileSessionServiceTests"
dotnet test tests/app/Nx.UI.Tests/Nx.UI.Tests.csproj -c Release --verbosity minimal
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
```

## Out of scope

- A store API for the highest cached `RoomSeq`. It would let the omnichannel load skip reading 200 messages just to find the cursor, but it touches `ILocalWorkspaceStore` and every implementation.
- De-duplicating `OmnichannelPermissionsChanged` on reconnect. `SocketWorkspaceSession.OnLifecycleAuthenticated` raises it on every re-authentication, even when the grants are unchanged (`SocketWorkspaceSession.Connection.cs:61-76`, `SocketWorkspaceSession.ChannelGuards.cs:20-25`). Several tests use that event as their "authenticated" signal (`tests/app/Nx.UI.Tests/ServerConnectionGatewayOrganizationAdminTests.cs:115`, `tests/app/Nx.UI.Tests/SocketWorkspaceConnectionTests.cs:94`), so it needs its own prompt.
- Caching `SocketSession.BuildRequestOptions` instances. Mutability of the Nalix `RequestOptions` type could not be verified, and the saving is small.
- Any change to `SessionLifecycle`, `ReconnectBackoff`, token vault handling, wire contracts, migrations or `WorkspaceViewModel*`.
