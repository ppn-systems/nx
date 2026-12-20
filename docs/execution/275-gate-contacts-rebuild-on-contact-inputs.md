# 275 — Rebuild the Contacts projections only when a contacts input changed, not on every conversation-list refresh

> **Coordinator decisions (binding):**
> - Dev phase: no schema change, no wire change, `WireProtocol.Version` stays `1`. Branch name: `perf/275-gate-contacts-rebuild-on-contact-inputs`. Never rebase: merge `origin/master` into the branch.
> - The executor has no Docker: run only the `.csproj` commands below (none need Docker) and say in the PR body that no Testcontainers test was run.
> - Never skip, loosen or weaken a test. Never add a per-file line-count pin or cap (owner decision, prompt 215); enforce design with structural tests only. Never write the abbreviation "Org" (write "Organization"). No `Nx` prefix on new C# type names.
> - Do NOT add any partial file to `WorkspaceViewModel` (the allowed set in `tests/architecture/Nx.Architecture.Tests/WorkspaceViewModelStructureTests.cs:19-31` stays exactly as is).
> - Prompt 274 is open and owns `FoldedQuery`/`VietnameseTextFolder`, `JoinedGroupsViewModel`, `AddRoomMembersModalViewModel`, `MemberDirectoryPicker`, `ShareMessageModalViewModel`, `QuickReplyLibraryViewModel`, `OmnichannelAssignmentViewModel`/`OmnichannelMergeViewModel`, `ComposerAutocompleteEngine`, `ComposerEmojiPickerViewModel`, `TimelineEntryProjector`, `TimelineLabels`, `ReactionBarBuilder`, `MentionSpanResolver`, `ClientPerformanceStructureTests.cs`, `SettingsAndContactsViewModelStructureTests.cs` and `ContactsFriendsProjectionTests.cs`. This prompt must not touch any of them (hence the new structure-test file and new behaviour-test file below).

> **Type:** perf
> **Scope:** `ui/workspace` (client view-model refresh path) and its tests
> **Depends on:** none (disjoint from 274)
> **Declared paths:**
> - `ui/Nx.UI.ViewModels/Workspace/ContactsInputSignature.cs` (new)
> - `ui/Nx.UI.ViewModels/Workspace/WorkspaceViewModel.Sidebar.cs`
> - `ui/Nx.UI.ViewModels/Workspace/WorkspaceViewModel.Contacts.cs`
> - `tests/app/Nx.UI.Tests/ContactsRebuildGateTests.cs` (new)
> - `tests/architecture/Nx.Architecture.Tests/ContactsRebuildGateStructureTests.cs` (new)

## Context

`WorkspaceViewModel.RefreshConversationList` runs on every incoming message push (`OnSessionMessageReceived` → `AppendOrReplaceMessage` → `RefreshConversationList`, `WorkspaceViewModel.Timeline.cs:359-366`, `:326`) and on ~29 other call sites. Its body calls `this.Contacts.RebuildViews()` unconditionally (`WorkspaceViewModel.Sidebar.cs:169`). `RebuildViews` re-fills the label list and rebuilds the Friends, Joined groups and Requests projections (`ContactsViewModel.cs:159-167`), including allocating one `JoinedGroupContactItemViewModel` per channel and re-resolving label filters, for a change (a new message) that no Contacts projection displays. This prompt gates that call on a cheap signature of exactly the inputs the Contacts projections read, so a plain message in an existing room no longer rebuilds Contacts, while every relevant change still does, in the same refresh.

## Findings

- Verified: the unconditional call is the only one in the hot path — `ui/Nx.UI.ViewModels/Workspace/WorkspaceViewModel.Sidebar.cs:169`. The other two callers of `Contacts.RebuildViews()` are `OnLocaleChanged` (`WorkspaceViewModel.cs:1293`, correct: strings change) and `LeaveGroupFromContactsAsync` (`WorkspaceViewModel.Contacts.cs:284`, immediately followed by `RefreshConversationList()` at `:285`).
- Verified: `ContactsViewModel.RefreshAsync` (`ContactsViewModel.cs:150-157`) applies the friend/request snapshot, calls `RebuildViews()` itself, then invokes `onSnapshotApplied` = `OnContactsSnapshotApplied` (`WorkspaceViewModel.Contacts.cs:213-219`), which calls `RefreshConversationList()`. Today that is a second, redundant rebuild per snapshot. Friend changes (add/remove/accept/cancel, `ContactsChanged` push → `ReloadRoomsAndContactsFromPushAsync`, `WorkspaceViewModel.Contacts.cs:298-303`) therefore never depend on the sidebar call to reach the friend list.
- Verified: inputs the Contacts projections read outside their own snapshot:
  - Joined groups (`JoinedGroupsViewModel.RebuildJoinedGroups`, `JoinedGroupsViewModel.cs:108-185`): from `_cache.Rooms`, only rooms with `Section == InternalChat` and `Kind` PublicChannel/PrivateChannel; reads `RoomId`, `Title`, `MemberCount`, `AvatarColorIndex`, `AvatarBytes`, `AvatarObjectId`, and `LastActivityAtUtc` (sort key when not sorted by name, `:140-146`); plus the personal labels (`RoomIds`, `Name`, `ColorIndex`).
  - Friends (`FriendsListViewModel.RebuildFriendGroups`, `FriendsListViewModel.cs:251-`): own `_allFriends` (set by `Apply`) plus `ContactLabelLookup.ResolveFriendIdsForLabel` (`ContactLabelLookup.cs:20-55`), which reads personal labels and, for `Kind == Direct` rooms, `RoomId` and `PeerMemberId`. Presence (`IsOnline`) and profile data come from the friend snapshot, not from rooms.
  - Requests (`ContactRequestsViewModel.RebuildRequests`/`RebuildGroupInvitations`, `ContactRequestsViewModel.cs:152-215`): own snapshot only, plus `RelativeTimeFormatter.FormatShort(createdAt, now, loc)` (minute granularity, `ui/Nx.UI.Core/Text/RelativeTimeFormatter.cs:17-36`).
  - `ContactsViewModel.AvailableLabels.ReplaceAll(_labelsProvider())` (`ContactsViewModel.cs:161`): personal labels, built from `this.Labels.Items` (`WorkspaceViewModel.cs:166-181`).
  - Locale: handled by `OnLocaleChanged`, not by the sidebar refresh.
- Verified: `RoomStateCache` mutates `_rooms` in place in many places (`AppendOrReplaceMessage`, `RemoveMessageLocal`, `ApplyPreferences`, `ExpireMutes`, `UpdateRoom`, ...; `RoomStateCache.cs:96-377`), so a mutation counter on the cache would bump on every message and gate nothing. The gate must be a value signature of the contact-relevant fields, not a cache version.
- Verified: a plain incoming message changes only `LastSeq`, `LastReadSeq`, `UnreadCount`, `MentionCount`, preview fields and `LastActivityAtUtc` (`RoomStateCache.cs:360-376`). Of these only `LastActivityAtUtc` of a channel can matter to Contacts (group sort order), and only through the activity-descending order of the channels, so the signature hashes that order, not the timestamps.
- Verified: DM room creation goes `StartDirectChatAsync` → `_cache.InsertRoom` → `RefreshConversationList` (`WorkspaceViewModel.Modals.cs:91-113`); channel creation/leave also reaches `RefreshConversationList`. Label changes reach it via `OnLabelsOrFiltersChanged` (`WorkspaceViewModel.cs:1245`). So every non-friend input change already funnels into `RefreshConversationList`, which is why gating there is sufficient.
- Verified: `RebuildViews` always raises `PropertyChanged` for `ContactsViewModel.ActiveTabTitle` (`ContactsViewModel.cs:166`), giving the tests a side-effect-free rebuild counter.
- Verified: test scaffolding to reuse, not edit: `NotifyLevelWorkspaceHarness` (`tests/app/Nx.UI.Tests/WorkspaceNotificationCandidateTests.cs:20-130`: `FakeTimeProvider`, `SynchronousUIDispatcher`, NSubstitute `IWorkspaceSession`, `Room(...)`, `Incoming(...)`, `Push(...)`, `Vm.InitializeAsync()`). `Nx.UI.ViewModels` has no `InternalsVisibleTo` (only the two public-for-tests hydrators, `AvatarBytesHydrator.cs:17`), so `ContactsInputSignature` stays `internal` and is verified through `WorkspaceViewModel` behaviour.
- Suspected: presence flips and profile edits of members never reach the Contacts views through the sidebar refresh today either (they arrive via the friend snapshot). Confirm by `git grep -n "IsOnline" ui/Nx.UI.ViewModels/Workspace/FriendsListViewModel.cs ui/Nx.UI.ViewModels/Workspace/JoinedGroupsViewModel.cs ui/Nx.UI.ViewModels/Workspace/ContactRequestsViewModel.cs`; expected zero hits. If a hit appears, add that field to the signature and a test for it.

## Tasks

1. Create `ui/Nx.UI.ViewModels/Workspace/ContactsInputSignature.cs` (`internal static class ContactsInputSignature`, PPN header, no `var`, `this.` rules as per `csharp-aot`) with one method:
   `public static int Compute(IReadOnlyList<ConversationRoomItem> rooms, IReadOnlyList<ConversationLabelOptionViewModel> labels, DateTimeOffset nowUtc)`, returning a `HashCode`-combined value of:
   - channel rooms (`Section == WorkspaceSection.InternalChat` and `Kind` is `PublicChannel` or `PrivateChannel`), visited in `LastActivityAtUtc` descending then `RoomId` order (collect into a small array/`List` and sort with a static comparison; no LINQ): `RoomId`, `Title`, `MemberCount`, `AvatarColorIndex`, `AvatarObjectId`, `AvatarBytes is not null`. Do NOT add `LastActivityAtUtc` itself, only the visiting order (so a message in the already-newest channel does not change the signature, while one that reorders channels does);
   - direct rooms (`Kind == ConversationKind.Direct`), combined order-insensitively (sum of per-room `HashCode.Combine(RoomId, PeerMemberId)` with `unchecked` addition) so the set changing (DM created/deleted) changes the value but cache reordering does not;
   - every label in `labels`: `LabelId`, `Name`, `ColorIndex`, `RoomIds.Count` and each room id, in list order;
   - the minute bucket `nowUtc.UtcTicks / TimeSpan.TicksPerMinute` (keeps the request timestamps as fresh as they are today, at most once a minute under message traffic).
2. In `WorkspaceViewModel.Sidebar.cs` add `private int? _contactsInputSignature;` (a field in the existing partial, no new partial file) and replace line 169 `this.Contacts.RebuildViews();` with a call to a new private method `RefreshContactsIfInputsChanged(DateTimeOffset now)` declared in the same file: compute `ContactsInputSignature.Compute(_cache.Rooms, this.Labels.Items, now)`, return when it equals `_contactsInputSignature`, otherwise store it and call `this.Contacts.RebuildViews()`. The first call (`null`) always rebuilds. Reuse the `now` already read at the top of `RefreshConversationList`. `this.Labels.Items` must be the same collection the Contacts label provider reads (`WorkspaceViewModel.cs:166-181`); if its element type differs from `ConversationLabelOptionViewModel`, adapt the parameter type, not the semantics.
3. In `WorkspaceViewModel.Contacts.cs`:
   - `OnContactsSnapshotApplied` (`:213`): before `this.RefreshConversationList();` store the current signature in `_contactsInputSignature` (compute with the same arguments and `_time.GetUtcNow()`), because `ContactsViewModel.RefreshAsync` has just rebuilt every projection; this removes the redundant second rebuild per friend/request snapshot.
   - `LeaveGroupFromContactsAsync` (`:284`): delete the explicit `this.Contacts.RebuildViews();`; the removed room changes the signature and `RefreshConversationList()` on the next line rebuilds exactly once.
   - Leave `OnLocaleChanged` (`WorkspaceViewModel.cs:1293`) untouched (that file is not declared): locale text is not in the signature and the explicit rebuild there is the intended path.
4. Create `tests/app/Nx.UI.Tests/ContactsRebuildGateTests.cs`: `[Collection("Headless")]`, tests wrapped in `SharedHeadlessSession.Instance.Dispatch(...)` exactly as `tests/app/Nx.UI.Tests/ComposerFilePickerInvocationTests.cs:158` does; reuse `NotifyLevelWorkspaceHarness` from `WorkspaceNotificationCandidateTests.cs` (construct with the rooms each test needs; the `NSubstitute` session stubs already return `ContactsSnapshot.Empty` and empty labels). A private helper counts rebuilds by subscribing to `h.Vm.Contacts.PropertyChanged` and counting `ActiveTabTitle` events after `InitializeAsync()` has settled (reset the counter after init). Required tests:
   - `IncomingMessage_InDirectRoom_DoesNotRebuildContacts`: DM room plus a channel; push `Incoming(dm, seq 2)`; counter stays `0`.
   - `IncomingMessage_InNewestChannel_DoesNotRebuildContacts`: two channels, push to the one with the newer `LastActivityAtUtc`; counter `0`.
   - `IncomingMessage_ThatReordersChannels_RebuildsContactsOnce`: push to the older channel with `CreatedAtUtc` later than the other channel's `LastActivityAtUtc`; counter `1` and `Vm.Contacts.Groups.JoinedGroups[0].RoomId` is that channel.
   - `UnreadAndMentionChange_DoesNotRebuildContacts`: a mention push (`mentionsMe: true`) into a DM; counter `0`.
   - `LabelsChanged_RebuildsContacts`: raise `Session.LabelsChanged` with one label (as `WorkspaceRoomLabelGuardTests.cs` does for labels); counter `>= 1` and `Vm.Contacts.AvailableLabels.Count == 1`.
   - `DirectRoomCreated_RebuildsContacts`: stub `Session.OpenDirectConversationAsync` to return a new DM `ConversationRoomItem`, `await Vm.OpenDirectConversationWithMemberAsync(peer)`; counter `>= 1`.
   - `GroupLeft_RebuildsContactsExactlyOnce`: stub `Session.LeaveRoomAsync` to return `OpStatus.Ok`, invoke the leave command of the first `Contacts.Groups.JoinedGroups` item; counter `== 1` and `JoinedGroups.Count` drops by one.
   - `ChannelRenamedOrMemberCountChanged_RebuildsContacts`: replace a channel via the session path that upserts a room (e.g. `Session.LoadRoomsAsync`-backed `ContactsChanged` is NOT acceptable here because it rebuilds by itself; use the overseen/`ApplyRoomProfileSaved`/`UpdateCachedRoom` path the executor finds, or `RoomProfileUpdated` if present), then assert the new title appears in `Contacts.Groups.JoinedGroups`.
   - `ContactsChanged_RebuildsContactsExactlyOnce`: raise `Session.ContactsChanged` with `LoadContactsAsync` returning a snapshot with one friend; await the reload (`Vm.Contacts.Friends.FriendsSearchSettled` is not needed; await a `TaskCompletionSource` completed from a `PropertyChanged` handler, no `Task.Delay`); counter `== 1` (proves the redundant second rebuild is gone) and `Contacts.IsFriend(friendId)` is `true`.
   - `MinuteBoundary_RebuildsContactsOnce`: advance `h.Time` by 61 s, push one plain DM message; counter `1`; push another; counter still `1`.
   Use `FakeTimeProvider` only; no real delays, no `Thread.Sleep`.
5. Create `tests/architecture/Nx.Architecture.Tests/ContactsRebuildGateStructureTests.cs` (file-based like `ClientPerformanceStructureTests.cs:72-73`, `RepositoryLayout.Root`; the architecture project does not reference the UI projects). Required tests:
   - `RefreshConversationList_DoesNotCallContactsRebuildViewsUnconditionally`: read `WorkspaceViewModel.Sidebar.cs`; extract the `RefreshConversationList` method body (from `private void RefreshConversationList()` to the next `private ` member at 4-space indent); assert it does not contain `Contacts.RebuildViews(` and does contain `RefreshContactsIfInputsChanged(`.
   - `ContactsRebuildViews_OnlyCalledFromGateLocaleAndFriendRefresh`: scan every `ui/Nx.UI.ViewModels/**/*.cs` for `.RebuildViews(`; the only allowed hits are `WorkspaceViewModel.Sidebar.cs` (inside `RefreshContactsIfInputsChanged`), `WorkspaceViewModel.cs` (`OnLocaleChanged`), and `ContactsViewModel.cs` (`RefreshAsync` and the definition). Fails if `WorkspaceViewModel.Contacts.cs` regains the call in `LeaveGroupFromContactsAsync`.
   - `ContactsInputSignature_CoversEveryContactsInput`: read `ContactsInputSignature.cs` and assert it mentions `LastActivityAtUtc`, `PeerMemberId`, `RoomIds`, `AvatarObjectId`, `MemberCount`, `Title`, and `TicksPerMinute`, and does NOT contain `UnreadCount`, `MentionCount`, `LastSeq`, `LastMessagePreview` (the fields a plain message changes).
   - `WorkspaceViewModel_PartialSetIsUnchanged`: assert the directory `ui/Nx.UI.ViewModels/Workspace` still holds exactly the eleven `WorkspaceViewModel*.cs` files listed in `WorkspaceViewModelStructureTests.cs:19-31` (no new partial).

## Constraints

- `avalonia-client` (client view-model discipline, Vietnamese localization stays untouched), `csharp-aot` (explicit types, `this.` on instance members, no LINQ in the hot path, 2-line PPN header), `testing` (deterministic `FakeTimeProvider`, no sleeps, headless collection), `do-not-do` and `review-gates`.
- The most plausible wrong fix is a version counter on `RoomStateCache` bumped in `UpsertRoom`/`RemoveRoom`: it misses in-place edits (`UpdateRoom`, `ApplyPreferences`, profile saves) or, if bumped from the in-place paths, fires on every message and gates nothing (`RoomStateCache.cs:96-377`). The other wrong fix is gating on `Section == Contacts` (visible tab only): the projections would go stale and a later tab switch would show old groups. Keep the value-signature design.
- Do not skip the rebuild on the paths that must always run: `OnLocaleChanged` and `ContactsViewModel.RefreshAsync` keep their own explicit rebuilds.
- Do not change `ContactsViewModel`, `FriendsListViewModel`, `JoinedGroupsViewModel` (owned by 274) or `ContactRequestsViewModel`; this prompt only decides when `RebuildViews` is called.
- A 32-bit signature can in theory collide (about 2^-32 per refresh); this is accepted and noted in the `ContactsInputSignature` XML summary, never as a reason to widen the type.
- Stay strictly inside `Declared paths`; any required edit outside them is a blocker issue, not an ad-hoc change.

## Definition of done

- [ ] `RefreshConversationList` no longer contains `Contacts.RebuildViews(`; it calls `RefreshContactsIfInputsChanged(now)`, which rebuilds only when `ContactsInputSignature.Compute(...)` differs from the stored `_contactsInputSignature` (first call always rebuilds).
- [ ] `ContactsRebuildGateTests.IncomingMessage_InDirectRoom_DoesNotRebuildContacts`, `IncomingMessage_InNewestChannel_DoesNotRebuildContacts` and `UnreadAndMentionChange_DoesNotRebuildContacts` pass with the `ActiveTabTitle` counter equal to `0`.
- [ ] `IncomingMessage_ThatReordersChannels_RebuildsContactsOnce` passes: counter `1` and `Contacts.Groups.JoinedGroups[0].RoomId` equals the reordered channel.
- [ ] `LabelsChanged_RebuildsContacts`, `DirectRoomCreated_RebuildsContacts`, `ChannelRenamedOrMemberCountChanged_RebuildsContacts`, `GroupLeft_RebuildsContactsExactlyOnce`, `ContactsChanged_RebuildsContactsExactlyOnce` and `MinuteBoundary_RebuildsContactsOnce` pass with the counts stated in Tasks.
- [ ] `ContactsRebuildGateStructureTests` (all four tests) pass; temporarily restoring `this.Contacts.RebuildViews();` in `RefreshConversationList` or in `LeaveGroupFromContactsAsync` makes them fail (state in the PR body that you checked this, then revert).
- [ ] Existing suites stay green with no edits to them: `ContactsFriendsProjectionTests`, `WorkspaceViewModelTests`, `WorkspaceNotificationCandidateTests`, `WorkspaceViewModelStructureTests`, `ClientPerformanceStructureTests`.
- [ ] All `Verification` commands exit `0` with `0 Warning(s), 0 Error(s)`.

## Verification

```pwsh
# Run sequentially — never run dotnet build/test in parallel, and target .csproj directly:
dotnet build ui/Nx.UI.ViewModels/Nx.UI.ViewModels.csproj -c Release
dotnet test tests/app/Nx.UI.Tests/Nx.UI.Tests.csproj -c Release --verbosity minimal
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
```

## Out of scope

- Any change to `RoomStateCache`, `ContactsViewModel`, `FriendsListViewModel`, `JoinedGroupsViewModel`, `ContactRequestsViewModel`, `WorkspaceViewModel.cs`, or any 274-owned file.
- Making the other work in `RefreshConversationList` incremental (filtering, `SynchronizeTo`, badge callbacks); a separate perf prompt if wanted.
- New packets, wire/schema changes, new partial files on `WorkspaceViewModel`, line-count pins or caps.
