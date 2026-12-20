# 292 — Skip read-receipt timeline rebuilds that cannot change the seen-by pill, and resolve conversation label colours from one per-refresh index

> **Coordinator decisions (binding):**
> - Dev phase: no schema change, no wire change, `WireProtocol.Version` stays `1`. Branch name: `perf/292-skip-noop-read-receipt-rebuild-and-index-label-colors`. Never rebase: merge `origin/master` into the branch with `git merge origin/master`.
> - The executor has no Docker: run only the `.csproj` commands below (none need Docker) and say in the PR body that no Testcontainers test was run.
> - Never skip, loosen or weaken a test. Never add a per-file line-count pin or cap (owner decision, prompt 215); enforce design with structural tests only. Never write the abbreviation "Org" (write "Organization"). No `Nx` prefix on new C# type names. No default interface members.
> - Do NOT add any partial file to `WorkspaceViewModel` (the allowed set is locked by `tests/architecture/Nx.Architecture.Tests/ContactsRebuildGateStructureTests.cs:55-65` and `WorkspaceViewModelStructureTests.cs`).
> - Siblings 291, 293 and 294 own server paths only; this prompt touches no `server/` file and no `app/Nx.Shell/Services` file.

> **Type:** perf
> **Scope:** `ui/timeline`, `ui/workspace` (client view-model refresh paths) and their tests
> **Depends on:** none (prompts 274 and 275 are merged; this prompt does not touch `TimelineEntryProjector`, `ContactsInputSignature` or `FoldedQuery`)
> **Declared paths:**
> - `ui/Nx.UI.ViewModels/Timeline/SeenByProjector.cs`
> - `ui/Nx.UI.ViewModels/Workspace/RoomPresenceViewModel.cs`
> - `ui/Nx.UI.ViewModels/Workspace/ConversationLabelManagerViewModel.cs`
> - `ui/Nx.UI.ViewModels/Workspace/WorkspaceViewModel.Sidebar.cs`
> - `tests/app/Nx.UI.Tests/SeenByProjectorTests.cs`
> - `tests/app/Nx.UI.Tests/RoomPresenceViewModelTests.cs`
> - `tests/app/Nx.UI.Tests/ConversationListLabelColorTests.cs` (new)
> - `tests/architecture/Nx.Architecture.Tests/ClientRefreshHotPathStructureTests.cs` (new)

## Context

Two client paths do work proportional to the whole timeline or to rooms x labels x tagged-rooms for events that change nothing visible. (1) Every read-receipt push in a small group room replaces the whole `TimelineEntries` list (a `Reset` notification that makes the `ListBox` discard and rebuild every realized container and re-run the full per-message projection), even when the receipt cannot change the "Seen by ..." pill of the caller's latest message. (2) `RefreshConversationList`, which runs on every incoming message push (`WorkspaceViewModel.Timeline.cs:326`), resolves each visible room's primary label colour with a nested label-by-room-id linear scan, so one refresh costs rooms x (sum of tagged rooms over all labels). Both fixes keep behaviour and visual output identical; they only avoid redundant work.

## Findings

- Verified: `RoomPresenceViewModel.OnReadReceived` always ends in a full rebuild. It copies the member-position dictionary (`RoomPresenceViewModel.cs:240-243`), assigns `ReadSummary` and calls `this.RebuildActiveTimeline()` (`:244-245`), which invokes the `rebuildTimeline` delegate (`:281-287`) = `WorkspaceViewModel.RebuildTimeline` (`WorkspaceViewModel.cs:218`; `WorkspaceViewModel.Timeline.cs:55-84`: full `TimelineEntryProjector.Project` + `TimelineEntries.ReplaceAll`). There is no check that the receipt changes anything: a duplicate or lower position (`Math.Max` at `:242`) still rebuilds.
- Verified: the only output of the read positions is `SeenByProjector.Project` (`SeenByProjector.cs:28-76`): it finds the caller's latest own message (non-system, `IsMine`, non-internal-note; `:41-51`) and counts/names readers whose position satisfies `reader.Value >= latest.RoomSeq` (`:62`). So a receipt changes the result only when a member's position crosses `latest.RoomSeq` (old `< latest.RoomSeq` and new `>= latest.RoomSeq`; positions never decrease because of `Math.Max`). `ApplySeenState` and `FormatInlineLabel` depend only on that result (`:79-117`).
- Verified: `RoomPresenceViewModel.ApplySeen` runs on every rebuild (`WorkspaceViewModel.Timeline.cs:67`) and already calls `SeenByProjector.Project` for the loaded room (`RoomPresenceViewModel.cs:120-129`), so it is the single place that can record the latest own message's `RoomSeq`. The same "latest own message" predicate is also written out in `TimelineEntryProjector.cs:76-85` (not touched by this prompt).
- Verified: aggregate (large-room) summaries already return early (`RoomPresenceViewModel.cs:235`), and the existing tests lock that path: `RoomPresenceViewModelTests.LargeRoom_LoadsAggregateOncePerOpenAndNeverOnPush` (`RoomPresenceViewModelTests.cs:111-127`). The small-room path is locked by `ReadReceiptPush_UpdatesSeenWithoutReload` (`:90-108`), which must keep passing unchanged.
- Verified: `RefreshConversationList` calls `manager.TryResolvePrimaryLabel(r.RoomId, out int labelColor)` once per visible room (`WorkspaceViewModel.Sidebar.cs:195-198`). `TryResolvePrimaryLabel` scans every label option and, inside it, every `RoomIds` entry until a match (`ConversationLabelManagerViewModel.cs:218-235`): O(labels x tagged rooms) per room, so O(visible rooms x labels x tagged rooms) per refresh, with no match short-circuit for the (common) unlabelled rooms.
- Verified: `TryResolvePrimaryLabel` has exactly one caller, `WorkspaceViewModel.Sidebar.cs:198` (`git grep -n TryResolvePrimaryLabel`), and its semantics are "the first label option in `Items` order that lists the room wins; its `ColorIndex` is the result". `ConversationLabelOptionViewModel.ColorIndex` is a mutable observable property (`ConversationLabelOptionViewModel.cs:62`), so an index must be built per refresh, never cached across refreshes.
- Verified: all rooms in `visibleRooms` already satisfy `r.Section == activeSection` (`ConversationSidebarFilter.cs:91`), so a refresh needs the label index of one manager (`this.OmnichannelLabels` for `WorkspaceSection.Omnichannel`, otherwise `this.Labels`, exactly as `WorkspaceViewModel.Sidebar.cs:195-197` chooses today); build it lazily on first use so unused scopes cost nothing.
- Verified: test scaffolding to reuse, not edit: `NotifyLevelWorkspaceHarness` (`tests/app/Nx.UI.Tests/WorkspaceNotificationCandidateTests.cs:22-130`, stubbed `IWorkspaceSession`, `FakeTimeProvider`, `SynchronousUIDispatcher`) as used by `ConversationListReconcileTests.cs:17-34`; `Vm.Labels.ApplyLabels(IReadOnlyList<ConversationLabelItem>)` is public (`ConversationLabelManagerViewModel.cs:158`) and calls the label-changed callback that refreshes the list (`:187`). `RoomPresenceViewModelTests` already counts rebuilds in `_rebuilds` (`RoomPresenceViewModelTests.cs:28`, `:143-152`). `Nx.UI.ViewModels` has no `InternalsVisibleTo`; `SeenByProjector` is `public static`, `RoomPresenceViewModel` and `ConversationLabelManagerViewModel` are `public`.
- Suspected: none.

## Tasks

1. `ui/Nx.UI.ViewModels/Timeline/SeenByProjector.cs`: add `public static ChatMessageItem? FindLatestOwn(IReadOnlyList<ChatMessageItem> messages)` (null-checked) that returns the last message that is not `IsSystem`, is `IsMine` and is not `IsInternalNote` (the exact predicate now at `:44-45`), or `null`. Make `Project` call it instead of its inline backwards loop (`:41-46`), so there is one definition; behaviour of `Project` is unchanged. No LINQ.
2. `ui/Nx.UI.ViewModels/Workspace/RoomPresenceViewModel.cs`:
   - Add a field `private long? _latestOwnRoomSeq;`. In `ApplySeen`, after the existing `_lastResult` assignment and only when `room.RoomId == _loadedRoomId`, set it to `SeenByProjector.FindLatestOwn(messages)?.RoomSeq ?? long.MaxValue` (`long.MaxValue` = "no own message: no member can have seen anything"); when `room.RoomId != _loadedRoomId` leave it unchanged. Reset it to `null` in `OnActiveRoomChanged` next to `_lastResult = null` (`:170`).
   - Add `private static bool CrossesLatestOwn(long? latestOwnRoomSeq, long? previousPosition, long newPosition)`: returns `true` when `latestOwnRoomSeq` is `null` (unknown, rebuild to be safe), otherwise `(previousPosition ?? long.MinValue) < latestOwnRoomSeq.Value && newPosition >= latestOwnRoomSeq.Value`. This mirrors the `>=` predicate at `SeenByProjector.cs:62`.
   - In `OnReadReceived` (`:231-246`) keep the early-return guards, then compute `bool known = summary.MemberReadSeqs.TryGetValue(memberId, out long previous)`, `long next = known ? Math.Max(previous, lastReadSeq) : lastReadSeq`. If `known && next == previous`, return (a duplicate or lower receipt changes nothing: no dictionary copy, no `ReadSummary` assignment, no rebuild). Otherwise build the new dictionary and assign `ReadSummary` exactly as today (`:240-244`), then call `this.RebuildActiveTimeline()` only when `CrossesLatestOwn(_latestOwnRoomSeq, known ? previous : null, next)`. The summary is still updated when no rebuild is needed, so the next rebuild (any other trigger) projects the fresh positions.
   - Leave `LoadAsync`'s `this.ReadSummary = summary; this.RebuildActiveTimeline();` (`:265-266`) unchanged: the first load must always rebuild.
3. `ui/Nx.UI.ViewModels/Workspace/ConversationLabelManagerViewModel.cs`: replace `TryResolvePrimaryLabel` (`:217-235`) with `public Dictionary<Guid, int> BuildPrimaryLabelColorIndex()`: iterate `this.Items` in order and each option's `RoomIds`, `TryAdd(roomId, option.ColorIndex)` so the first label wins (identical to the old scan); presize with the sum of `RoomIds.Count` is optional. Update the XML summary ("Builds a room-id to primary-label-colour map for one list refresh; the first label in `Items` order that lists a room wins"). Delete `TryResolvePrimaryLabel`.
4. `ui/Nx.UI.ViewModels/Workspace/WorkspaceViewModel.Sidebar.cs` (inside `RefreshConversationList`, no new partial file): before the `for (int i = 0; i < visibleRooms.Count; i++)` loop declare `Dictionary<Guid, int>? internalLabelColors = null;` and `Dictionary<Guid, int>? omnichannelLabelColors = null;`. In the loop replace `manager` + `TryResolvePrimaryLabel` (`:195-198`) with: pick the dictionary for `r.Section == WorkspaceSection.Omnichannel ? omnichannelLabelColors ??= this.OmnichannelLabels.BuildPrimaryLabelColorIndex() : internalLabelColors ??= this.Labels.BuildPrimaryLabelColorIndex()`, then `bool hasLabel = colors.TryGetValue(r.RoomId, out int labelColor);` (`labelColor` is `0` when absent, as before). Everything else in the loop (`UpdateInPlace`, new item construction) is unchanged.
5. Tests, all in the declared test files (reuse the existing helpers, do not edit other tests):
   - `tests/app/Nx.UI.Tests/SeenByProjectorTests.cs`: add `FindLatestOwn_SkipsSystemInternalNoteAndOthersMessages` (own message seq 2, then an internal note of mine seq 3, a system message seq 4 and another member's message seq 5 -> returns the seq-2 message) and `FindLatestOwn_NoOwnMessage_ReturnsNull`.
   - `tests/app/Nx.UI.Tests/RoomPresenceViewModelTests.cs` (reuse `Create`, `Open`, `Member`, `Message`, `_source.RaiseRead`, `_rebuilds`; call `vm.ApplySeen(_active.ActiveRoom!, [mine])` first in each test so the threshold is recorded, then `_rebuilds.Clear()`):
     - `DuplicateReceipt_DoesNotRebuildOrReplaceSummary`: reader position `4`, own latest seq `4`; raise the same `RaiseRead(room, other, 4)` and a lower `RaiseRead(room, other, 2)`; assert `_rebuilds` is empty and `ReferenceEquals` of `vm.ReadSummary` before and after.
     - `ReceiptBelowLatestOwn_UpdatesSummaryWithoutRebuild`: own latest seq `5`, reader at `0`; raise position `3`; assert `_rebuilds` empty and `vm.ReadSummary!.MemberReadSeqs[other] == 3`; then raise position `5` and assert `_rebuilds` contains the room exactly once and `vm.ApplySeen(...)[0].DeliveryState == MessageDeliveryState.Seen`.
     - `ReceiptAlreadyAboveLatestOwn_UpdatesSummaryWithoutRebuild`: own latest seq `4`, reader at `4`; raise `9`; assert `_rebuilds` empty and `MemberReadSeqs[other] == 9`.
     - `ReceiptFromUnknownReaderBelowLatestOwn_DoesNotRebuild` and `ReceiptFromUnknownReaderReachingLatestOwn_Rebuilds` (reader id absent from the initial `Summary`).
     - `ReceiptBeforeFirstProjection_RebuildsToBeSafe`: raise a receipt before any `ApplySeen` call; assert `_rebuilds` contains the room once.
     - `NoOwnMessage_ReceiptDoesNotRebuild`: `ApplySeen` over messages that are all from others; raise a receipt; `_rebuilds` empty.
     - `NewOwnMessageRaisesThreshold`: after a skipped receipt, call `ApplySeen` with a newer own message (seq 8); a receipt at 6 then rebuilds nothing, a receipt at 8 rebuilds once.
     - Existing `ReadReceiptPush_UpdatesSeenWithoutReload` and `LargeRoom_LoadsAggregateOncePerOpenAndNeverOnPush` stay unchanged and green.
   - `tests/app/Nx.UI.Tests/ConversationListLabelColorTests.cs` (new, namespace `Nx.UI.Tests`, same style as `ConversationListReconcileTests`: `NotifyLevelWorkspaceHarness`, `await h.Vm.InitializeAsync()`, then `h.Vm.Labels.ApplyLabels([...])` with `ConversationLabelItem { LabelId, Name, ColorIndex, SortOrder, RoomIds }`):
     - `RoomInTwoLabels_UsesFirstLabelInItemsOrder`: room tagged by label A (colour 2) listed first and label B (colour 5) listed second -> `Conversations` row has `HasPrimaryLabel == true`, `PrimaryLabelColorIndex == 2`.
     - `UnlabelledRoom_HasNoPrimaryLabel`.
     - `ManyRoomsAndLabels_EveryRowGetsFirstLabelColour`: 1,200 rooms (`NotifyLevelWorkspaceHarness.Room(..., ConversationKind.PublicChannel, NotifyLevel.Default)` with distinct ids), 12 labels each tagging all 1,200 rooms with colours `i % 8`; assert every row has `PrimaryLabelColorIndex == (colour of the first label)`. (Correctness at scale; no timing assertion.)
     - `OmnichannelRoom_UsesOmnichannelLabelsNotPersonalLabels`: one `WorkspaceSection.Omnichannel` room, personal label tagging its id with colour 1 via `Labels.ApplyLabels` and an Organization label tagging it with colour 6 via `OmnichannelLabels.ApplyLabels`; after `await h.Vm.SwitchSectionCommand.ExecuteAsync(WorkspaceSection.Omnichannel)` the row shows colour `6`. If the harness session does not return Omnichannel rooms for the section switch, build the room list in the harness constructor with that room and keep the assertion.
     - `ColorEditedBetweenRefreshes_IsPickedUp`: after the first refresh, set `h.Vm.Labels.Items[0].ColorIndex = 7`, trigger another refresh (e.g. `h.Push(NotifyLevelWorkspaceHarness.Incoming(room, 2))`), assert the row shows `7` (locks "no cross-refresh cache").
   - `tests/architecture/Nx.Architecture.Tests/ClientRefreshHotPathStructureTests.cs` (new; file-based like `ContactsRebuildGateStructureTests.cs` with `RepositoryLayout.Root`, because the architecture project does not reference the UI projects):
     - `ConversationLabelManager_HasNoPerRoomLabelScan`: `ConversationLabelManagerViewModel.cs` does not contain `TryResolvePrimaryLabel` and contains `BuildPrimaryLabelColorIndex(`.
     - `RefreshConversationList_BuildsLabelIndexLazilyOncePerScope`: extract the `RefreshConversationList` body from `WorkspaceViewModel.Sidebar.cs` (same extraction as `ContactsRebuildGateStructureTests.cs:36-39`); assert it does not contain `TryResolvePrimaryLabel`, and contains `??= this.OmnichannelLabels.BuildPrimaryLabelColorIndex()` once and `??= this.Labels.BuildPrimaryLabelColorIndex()` once.
     - `RoomPresence_OnReadReceivedGatesRebuildOnCrossing`: `RoomPresenceViewModel.cs` contains `CrossesLatestOwn(` at least twice (definition + use inside the `OnReadReceived` body, extracted from `private void OnReadReceived(` to the next `private ` member) and `SeenByProjector.FindLatestOwn(`; the `OnReadReceived` body does not contain an unconditional `this.RebuildActiveTimeline();` statement (it must be inside an `if (`).
     - `SeenByProjector_HasSingleLatestOwnDefinition`: `SeenByProjector.cs` contains `FindLatestOwn(` at least twice (definition + use in `Project`) and `Project` no longer contains `for (int i = messages.Count - 1`.

## Constraints

- `avalonia-client` (view-model discipline; Vietnamese IME, unaccented search and localization are untouched), `csharp-aot` (explicit types, no `var`, `this.` on instance members, no LINQ in these paths, 2-line PPN header on new files), `testing` (deterministic `FakeTimeProvider`, no sleeps, no timing assertions), `do-not-do`, `review-gates`.
- Behaviour and visual output must be identical: the seen-by pill, the "Seen" delivery tick and every label colour render exactly as before; only redundant rebuilds disappear. Logout and local data are not involved.
- Plausible wrong fix 1: caching the label index across refreshes (stale after `ColorIndex` edits, `ApplyLabels`, quick assignment); build it per refresh, as tested by `ColorEditedBetweenRefreshes_IsPickedUp`.
- Plausible wrong fix 2: skipping the rebuild but also skipping the `ReadSummary` update (the next rebuild would then project stale positions and miss a crossing); the summary is always updated when the position changes, only the rebuild is gated. Another wrong fix is gating on "member position increased" alone: a position above the latest own message that increases again changes nothing, and a position below it that increases but stays below changes nothing; only a crossing changes the pill.
- Do not touch `TimelineEntryProjector`, `RoomStateCache`, the timeline `AXAML`, or `ObservableRangeList`; replacing `ReplaceAll` with an item-level diff is a separate, larger prompt.
- Stay strictly inside `Declared paths`; any required edit outside them is a blocker issue, not an ad-hoc change.

## Definition of done

- [ ] `RoomPresenceViewModel.OnReadReceived` rebuilds the timeline only when a member's position crosses the latest own message's `RoomSeq` (or the threshold is unknown before the first projection); `DuplicateReceipt_DoesNotRebuildOrReplaceSummary`, `ReceiptBelowLatestOwn_UpdatesSummaryWithoutRebuild`, `ReceiptAlreadyAboveLatestOwn_UpdatesSummaryWithoutRebuild`, `ReceiptFromUnknownReaderBelowLatestOwn_DoesNotRebuild`, `ReceiptFromUnknownReaderReachingLatestOwn_Rebuilds`, `ReceiptBeforeFirstProjection_RebuildsToBeSafe`, `NoOwnMessage_ReceiptDoesNotRebuild` and `NewOwnMessageRaisesThreshold` pass.
- [ ] `ReadReceiptPush_UpdatesSeenWithoutReload` and `LargeRoom_LoadsAggregateOncePerOpenAndNeverOnPush` pass unchanged.
- [ ] `SeenByProjector.FindLatestOwn` exists, `Project` uses it, and `SeenByProjectorTests.FindLatestOwn_*` pass.
- [ ] `ConversationLabelManagerViewModel.TryResolvePrimaryLabel` is deleted; `RefreshConversationList` resolves colours through one lazily built `Dictionary<Guid, int>` per scope per refresh; `ConversationListLabelColorTests` (all five) pass, including the 1,200-room x 12-label case.
- [ ] `ClientRefreshHotPathStructureTests` (all four) pass; temporarily restoring the unconditional `this.RebuildActiveTimeline();` in `OnReadReceived`, or the per-room `TryResolvePrimaryLabel` call, makes them fail (state in the PR body that you checked this, then revert).
- [ ] Existing suites stay green with no edits to them: `ConversationListReconcileTests`, `WorkspaceNotificationCandidateTests`, `ContactsRebuildGateStructureTests`, `ClientPerformanceStructureTests`, `WorkspaceViewModelStructureTests`.
- [ ] All `Verification` commands exit `0` with `0 Warning(s), 0 Error(s)`.

## Verification

```pwsh
# Run sequentially — never run dotnet build/test in parallel, and target .csproj directly:
dotnet build ui/Nx.UI.ViewModels/Nx.UI.ViewModels.csproj -c Release
dotnet test tests/app/Nx.UI.Tests/Nx.UI.Tests.csproj -c Release --verbosity minimal
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
```

## Out of scope

- Replacing the whole-list `TimelineEntries.ReplaceAll` in `RebuildTimeline` with a per-item update (reaction, edit, media-bytes pushes still rebuild the list); a separate prompt.
- Per-message O(n) scans in `RoomStateCache.AppendOrReplaceMessage` (`FindIndex`, `Exists`): measured against the full projection that follows every push they are noise, and an id index would have to track the externally mutated lists (`WorkspaceViewModel.Timeline.cs:94-103`).
- Virtualizing `ItemsControl` lists inside scroll viewers (`AddRoomMembersModalView.axaml:32`, `ConversationDetailsView.axaml:1281`): cannot be verified for identical visuals without a run.
- `VisualScreenCaptureService` (referenced only by one headless test) and any other deletion; any new packet, wire or schema change; new partial files on `WorkspaceViewModel`; line-count pins or caps.
