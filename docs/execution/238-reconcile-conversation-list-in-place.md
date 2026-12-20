# 238 — Reconcile the conversation list in place instead of rebuilding every row on reorder

> **Type:** perf
> **Scope:** `ui/viewmodels` (sidebar conversation list)
> **Depends on:** none
> **Declared paths:**
> - `ui/Nx.UI.ViewModels/Collections/ObservableRangeList.cs`
> - `ui/Nx.UI.ViewModels/Workspace/ConversationListItemViewModel.cs`
> - `ui/Nx.UI.ViewModels/Workspace/WorkspaceViewModel.Sidebar.cs`
> - `tests/app/Nx.UI.Tests/ObservableRangeListSynchronizeTests.cs`
> - `tests/app/Nx.UI.Tests/ConversationListReconcileTests.cs`
> - `tests/architecture/Nx.Architecture.Tests/ClientPerformanceStructureTests.cs`

## Context

The sidebar conversation list is refreshed on every incoming message, read-state change, label change, filter or search keystroke. Rooms are sorted pinned-first then newest activity, so a single incoming message in a lower room changes the order. When the order (or membership) changes, `RefreshConversationList` throws away every `ConversationListItemViewModel`, constructs a new one per visible room (initials extraction, label lookup, avatar cache lookup and a fresh avatar request for each room with an avatar) and publishes one `Reset`, which makes the virtualizing `ListBox` discard all realized row containers and its scroll anchor. For a user with hundreds of rooms this is the dominant per-push UI cost, and it fires on the busiest path (new message). Only the "same sequence" case is updated in place today. This prompt makes the order-changed case reuse the existing row view-models and publish minimal `Move`/`Insert`/`Remove` notifications. Time formatting, sorting and filtering stay as they are (see Out of scope).

## Findings

- Verified: `RefreshConversationList` has two branches. When the visible RoomId sequence is identical it calls `UpdateInPlace` per row; otherwise it allocates a new `ConversationListItemViewModel` for every visible room, re-requests avatars and calls `this.Conversations.ReplaceAll(items)` — `ui/Nx.UI.ViewModels/Workspace/WorkspaceViewModel.Sidebar.cs:178-258` (sequence check at 178-190, in-place branch 192-212, rebuild branch 213-258, `ReplaceAll` at 253).
- Verified: `ObservableRangeList<T>.ReplaceAll` clears the backing list and raises a single `NotifyCollectionChangedAction.Reset` — `ui/Nx.UI.ViewModels/Collections/ObservableRangeList.cs:17-33`. It is the only method on the type.
- Verified: an incoming message updates the room's `LastActivityAtUtc` in the cache (`ui/Nx.UI.ViewModels/Workspace/RoomStateCache.cs:374`) and then `AppendOrReplaceMessage` calls `RefreshConversationList()` — `ui/Nx.UI.ViewModels/Workspace/WorkspaceViewModel.Timeline.cs:281-289`. The sort is pinned first, then `LastActivityAtUtc` descending — `ui/Nx.UI.ViewModels/Workspace/ConversationSidebarFilter.cs:120-124`. So a message in any non-top room changes the order and takes the rebuild branch.
- Verified: `ConversationListItemViewModel` mutable (observable) state is only `AvatarBytes`, `TimestampText`, `PreviewPrefix`, `PreviewText`, `DraftPreviewText`, `UnreadCount`, `MentionCount`, `IsSelected`, `HasPrimaryLabel`, `PrimaryLabelColorIndex`; `UpdateInPlace` sets all but `AvatarBytes`. Everything else is constructor-only or `init`-only: `RoomId`, `Kind`, `Title`, `AvatarInitials`, `AvatarColorIndex`, `IsPrivateChannel`, `ChannelBadgeText` (derived from `ExternalChannelKind`), `IsOnline`, `IsPinned`, `IsOverseeReadOnly`, `AvatarObjectId`, `UnitBadgeText` — `ui/Nx.UI.ViewModels/Workspace/ConversationListItemViewModel.cs:16-174`. Therefore a row can only be reused when those immutable fields are unchanged; otherwise a new instance is required (a renamed, re-pinned or presence-flipped room must still show the new value).
- Verified: after the rebuild the code re-resolves the selected row via `FindConversationItem(this.ActiveRoomId)` under `_suppressSelectionCallback`, and `OnSelectedConversationChanged` returns early for `null` — `WorkspaceViewModel.Sidebar.cs:252-258`, `:66-70`.
- Verified: existing test seam — `NotifyLevelWorkspaceHarness` (internal, builds a `WorkspaceViewModel` over an NSubstitute session; `Push(ChatMessageItem)` raises `MessageReceived`; `Incoming(roomId, seq)` builds a message with `CreatedAtUtc = Now`; `Room(...)` builds a room with `LastActivityAtUtc = Now`) — `tests/app/Nx.UI.Tests/WorkspaceNotificationCandidateTests.cs:25-85`. Rooms can be tweaked with `with { LastActivityAtUtc = ... }` (record, used at `ConversationSidebarBadgeTests.cs:47`).
- Verified: `ClientPerformanceStructureTests` is the existing file-based home for client hot-path shape locks (reads source via `RepositoryLayout.Root`) — `tests/architecture/Nx.Architecture.Tests/ClientPerformanceStructureTests.cs:11-60`.
- Verified: `WorkspaceViewModel.Sidebar.cs`, `ObservableRangeList.cs`, `ConversationListItemViewModel.cs` and the three test files above are not in the in-flight list. `Nx.UI.Tests.csproj` and `Nx.Architecture.Tests.csproj` are in flight and must NOT be edited (new `.cs` files under the test project folder are compiled by the default SDK globbing).
- Suspected: other `ObservableRangeList` callers (about 25 view-models) also rebuild whole lists; not touched here. Confirm none relies on `SynchronizeTo` (it is new) — `grep -rn "SynchronizeTo" ui` must only hit the Sidebar file and the list type after the change.

## Tasks

1. `ui/Nx.UI.ViewModels/Collections/ObservableRangeList.cs`: add `public void SynchronizeTo(IReadOnlyList<T> target)` (XML doc: "Makes the list equal to `target` using the fewest `Remove`/`Move`/`Insert` notifications; elements must be distinct; equality is `EqualityComparer<T>.Default`"). Algorithm, no allocation when nothing changes beyond one `HashSet<T>` built from `target`: (a) `CheckReentrancy` is performed by the inherited `RemoveItem`/`MoveItem`/`InsertItem` paths, so just call `this.RemoveAt(i)` for every current element not contained in the target set (iterate from the end); (b) for `i` from 0 to `target.Count - 1`: if `i < this.Count` and `EqualityComparer<T>.Default.Equals(this[i], target[i])` continue; else find `j > i` with `this[j]` equal to `target[i]` — if found `this.Move(j, i)` else `this.Insert(i, target[i])`. Leave `ReplaceAll` untouched (other callers use it). Identical input must raise zero notifications.
2. `ui/Nx.UI.ViewModels/Workspace/ConversationListItemViewModel.cs`: add `internal bool HasSameImmutableShape(ConversationRoomItem room, string unitBadgeText)` returning true only when `Kind`, `Title`, `AvatarColorIndex`, `IsOnline`, `IsPinned`, `IsOverseeReadOnly`, `AvatarObjectId`, `UnitBadgeText` and the channel badge (`ChannelBadgeText` vs the same `ExternalChannelKind` -> `"Z"`/`"M"`/`""` mapping used by the constructor; extract that mapping into one `private static string ChannelBadge(ExternalChannelKind)` used by both the constructor and this method so they cannot drift) all equal the room's values. No new public surface.
3. `ui/Nx.UI.ViewModels/Workspace/WorkspaceViewModel.Sidebar.cs`, `RefreshConversationList`: replace the `sameSequence` / rebuild split with one pass. Build `Dictionary<Guid, ConversationListItemViewModel>` of the current `this.Conversations` once. For each `visibleRooms[i]`: compute `unitBadge = UnitBadgeFormatter.Format(r.ManagedUnitKind, _loc)`; if an existing item has the same RoomId and `HasSameImmutableShape(r, unitBadge)` call `UpdateInPlace(...)` with exactly the arguments the in-place branch passes today and reuse it; otherwise construct a new item exactly as the rebuild branch does today (including the avatar `TryGetAvatar`/`RequestAvatar` block). Collect the resulting items in a `List<ConversationListItemViewModel>` in visible order. Then, inside the existing `_suppressSelectionCallback` try/finally, call `this.Conversations.SynchronizeTo(items)` and `this.SelectedConversation = this.FindConversationItem(this.ActiveRoomId)` (skip the assignment when it already references the same item to avoid a redundant property change). Remove the `sameSequence` code and the `ReplaceAll` call from this file. Do NOT add any member, property or field to `WorkspaceViewModel` and do NOT create a new partial file; all new logic lives inside `RefreshConversationList`, the list type and the item type.
4. `tests/app/Nx.UI.Tests/ObservableRangeListSynchronizeTests.cs` (new, `public sealed class ObservableRangeListSynchronizeTests`, 2-line header, explicit types, no `var`): record `CollectionChanged` actions, then assert per test:
   - `SynchronizeTo_Identical_RaisesNoNotifications`.
   - `SynchronizeTo_ItemMovedToFront_RaisesSingleMove`: `[A,B,C]` -> `[C,A,B]` yields exactly one event, action `Move`, `OldStartingIndex == 2`, `NewStartingIndex == 0`.
   - `SynchronizeTo_ItemRemoved_RaisesSingleRemove` (`[A,B,C]` -> `[A,C]`), `SynchronizeTo_ItemAdded_RaisesSingleAdd` (`[A,C]` -> `[A,B,C]`).
   - `SynchronizeTo_NeverRaisesReset` and `SynchronizeTo_RandomPermutationsAndSubsets_ConvergeToTarget`: with a fixed-seed `Random(238)` run 200 iterations over distinct `int` ids, mixing removals, insertions and permutations, asserting the list equals the target after each call and no event has action `Reset`.
5. `tests/app/Nx.UI.Tests/ConversationListReconcileTests.cs` (new, `public sealed class ConversationListReconcileTests`) using `NotifyLevelWorkspaceHarness` (same assembly, internal): three internal-chat rooms (use `NotifyLevelWorkspaceHarness.Room`, then `with { LastActivityAtUtc = Now - 3h/2h/1h }`; `Title`/ids distinct; one with a non-empty `AvatarObjectId` is NOT needed). After `InitializeAsync`, capture `Conversations` instances and subscribe to `CollectionChanged`; then:
   - `IncomingMessageInLowerRoom_ReordersWithSingleMove_AndKeepsEveryRowInstance`: `h.Push(Incoming(bottomRoomId, seq))` (not the active room); assert exactly one collection event, action `Move`, no `Reset`; every pre-existing row is `ReferenceEquals` to the same room's row afterwards; the bottom room is now at index 0; the moved row's `UnreadCount` reflects the message (updated in place).
   - `RoomWhoseImmutableFieldChanged_GetsFreshRow`: upsert a changed room (use an existing public seam that ends in `RefreshConversationList`, e.g. the oversee/omnichannel apply path already covered by tests, or push a room-list update through the existing session event used in `RoomListPushServiceTests.cs`; pick whichever the harness session already exposes and name it in the test) so one room has `IsPinned = true` or a new `Title`; assert that room's row is a NEW instance showing the new value and the other rows keep their instances. If no public seam can change an immutable field without edits outside Declared paths, instead assert `HasSameImmutableShape` directly via `[InternalsVisibleTo]` if the test assembly already has it, otherwise declare a blocker (do not weaken the test).
   - `SelectedConversation_StaysOnActiveRoom_AfterReorder`: `Conversations`' `SelectedConversation` is the row for `ActiveRoomId` before and after the push, and `SelectedConversation.IsSelected` is true.
   Old behaviour (all rows rebuilt + `Reset`) must make the first test fail on both the `Reset`/count and `ReferenceEquals` assertions.
6. `tests/architecture/Nx.Architecture.Tests/ClientPerformanceStructureTests.cs`: add `ConversationList_ReconcilesInPlace_NeverResets` (file-based like its neighbours): `WorkspaceViewModel.Sidebar.cs` contains `Conversations.SynchronizeTo(` and `HasSameImmutableShape(` and does NOT contain `Conversations.ReplaceAll(` or `sameSequence`; `ObservableRangeList.cs` contains `public void SynchronizeTo(`. Add `ConversationListItemViewModel_ChannelBadgeMappingIsSingleSource`: the source contains exactly one occurrence of `ExternalChannelKind.ZaloPersonal =>`.

## Constraints

- Skills: `avalonia-client` (virtualized list, MVVM, no behaviour change visible to the user), `csharp-aot` (explicit types, no `var`, `this.` on instance members, 2-line PPN Systems Apache-2.0 header on new files, no reflection), `testing`, `do-not-do`, `review-gates`.
- Plausible wrong fix 1: sorting or caching inside `ConversationSidebarFilter.FilterRooms` or skipping refreshes — wrong: unread aggregation and filtering must still run on every refresh; only the publish step changes.
- Plausible wrong fix 2: reusing rows keyed by RoomId alone — wrong: a renamed/re-pinned/presence-flipped room would keep stale constructor-only fields; the `HasSameImmutableShape` gate is mandatory.
- Plausible wrong fix 3: making `Title`/`IsPinned`/`IsOnline` observable and always reusing rows — larger blast radius across `.axaml` bindings; out of scope.
- Do not add properties, fields or methods to `WorkspaceViewModel`, no new partial files on `WorkspaceViewModel` or `SocketWorkspaceSession`. Do not pin or cap any file line count; structure tests only (owner decision, prompt 215).
- Never weaken, skip or delete existing tests. The existing sidebar tests (`CacheFirstWorkspaceTests`, `ContactsAndStrangersTests`, `AvatarHydrationTests`, `ConversationSidebarBadgeTests`, `MentionBadgeTests`) must still pass unchanged.
- Executors have no Docker; the listed tests need none. Logout behaviour is untouched.
- Stay strictly inside `Declared paths`; any required edit outside them (including any in-flight file) is a blocker issue, not an ad-hoc change.

## Definition of done

- [ ] `ConversationListReconcileTests.IncomingMessageInLowerRoom_ReordersWithSingleMove_AndKeepsEveryRowInstance` passes: exactly 1 `CollectionChanged` event with `Action == Move`, zero `Reset`, all three row instances `ReferenceEquals` before/after, moved row at index 0.
- [ ] `ConversationListReconcileTests.RoomWhoseImmutableFieldChanged_GetsFreshRow` and `SelectedConversation_StaysOnActiveRoom_AfterReorder` pass.
- [ ] `ObservableRangeListSynchronizeTests` (all 6 tests above) pass, including 200 seeded random iterations converging to the target with zero `Reset`.
- [ ] `ClientPerformanceStructureTests.ConversationList_ReconcilesInPlace_NeverResets` and `ConversationListItemViewModel_ChannelBadgeMappingIsSingleSource` pass; they fail if `Conversations.ReplaceAll(` returns to `WorkspaceViewModel.Sidebar.cs`.
- [ ] `grep -n "ReplaceAll" ui/Nx.UI.ViewModels/Workspace/WorkspaceViewModel.Sidebar.cs` prints nothing for `Conversations`.
- [ ] `git diff --name-only` shows only Declared paths; `WorkspaceViewModel` gained no member.
- [ ] All Verification commands exit `0` with `0 Warning(s), 0 Error(s)`.

## Verification

```pwsh
# Run sequentially — never in parallel, never Nx.sln:
dotnet build ui/Nx.UI.ViewModels/Nx.UI.ViewModels.csproj -c Release
dotnet test tests/app/Nx.UI.Tests/Nx.UI.Tests.csproj -c Release --verbosity minimal
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
```

## Out of scope

- Re-formatting timestamps only for rows whose activity changed, and avoiding the full re-sort/refilter per push (separate prompts).
- Other `ObservableRangeList` callers (contacts, members, shares, search hits) and the message timeline (`MessageEntryViewModel`, `TimelineEntryProjector`, `ConversationTimelineView.axaml` — in-flight).
- Making constructor-only row fields observable; any `.axaml` change; any wire, schema or localization change.
