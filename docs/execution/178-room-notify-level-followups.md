# 178 — Room mute/notify-level follow-ups: timed-mute expiry on the client and multi-device sync of preference changes

> **Coordinator decisions (binding, override anything below):**
> - Owner directive: never abbreviate "Org". Every NEW identifier, file, test, SQL object, resx key or packet name spells "Organization". Do not rename existing `Org*` names: prompt 180 does that.
> - D1–D8 approved as written. There is no wire change: if one turns out to be needed, open a blocked issue instead of adding it.
> - Start only after #239 (168) and #232 (170) are on master. Both edit `SocketWorkspaceSession.cs`, and their line counts change the budgets.
> - Re-measure every budget after each merge of master. Pay for added lines by collapsing lines in place. Never raise a budget and never add a partial. If the budget cannot be met, open a blocked issue.
> - Merge origin/master and never rebase.


> **Type:** fix
> **Scope:** `app/session` + `ui/workspace` (client only; no wire, server, migration or satellite change)
> **Depends on:** 172 (merged as PR #234, commit `1498f8d8`). No dependency on 168/169/170/175/177 or PRs #235/#237/#239, but those touch overlapping files: see Constraints, "Merge discipline".
> **Declared paths:**
> - `ui/Nx.UI.Core/Services/RoomMuteState.cs` (new)
> - `ui/Nx.UI.Core/Abstractions/IRoomPreferenceWorkspaceSession.cs`
> - `ui/Nx.UI.ViewModels/Abstractions/IRoomMuteStore.cs` (new)
> - `ui/Nx.UI.ViewModels/Workspace/RoomMuteCoordinator.cs` (new)
> - `ui/Nx.UI.ViewModels/Workspace/RoomStateCache.cs`
> - `ui/Nx.UI.ViewModels/Workspace/MuteConversationModalViewModel.cs`
> - `ui/Nx.UI.ViewModels/Workspace/RoomActionsViewModel.cs`
> - `ui/Nx.UI.ViewModels/Workspace/WorkspaceViewModel.cs` (edit existing lines only)
> - `ui/Nx.UI.ViewModels/Workspace/WorkspaceViewModel.Details.cs` (edit existing lines only)
> - `ui/Nx.UI.ViewModels/Workspace/WorkspaceViewModel.RoomModals.cs` (edit existing lines only)
> - `ui/Nx.UI.ViewModels/Workspace/WorkspaceViewModel.Sidebar.cs` (edit existing lines only)
> - `app/Nx.Shell/Services/RoomListPushService.cs` (new)
> - `app/Nx.Shell/Services/SocketWorkspaceSession.cs`
> - `app/Nx.Shell/Services/WorkspaceModelMapper.cs`
> - `tests/app/Nx.UI.Tests/RoomMuteStateTests.cs` (new)
> - `tests/app/Nx.UI.Tests/WorkspaceModelMapperMuteTests.cs` (new)
> - `tests/app/Nx.UI.Tests/RoomStateCacheMuteTests.cs` (new)
> - `tests/app/Nx.UI.Tests/RoomMuteCoordinatorTests.cs` (new)
> - `tests/app/Nx.UI.Tests/WorkspaceMuteExpiryTests.cs` (new)
> - `tests/app/Nx.UI.Tests/RoomListPushServiceTests.cs` (new)
> - `tests/app/Nx.UI.Tests/SocketWorkspaceRoomPreferencesPushTests.cs` (new)
> - `tests/app/Nx.UI.Tests/MuteConversationModalViewModelTests.cs`
> - `tests/app/Nx.UI.Tests/RoomActionsViewModelTests.cs` (constructor gains a `TimeProvider`; add the two pin/hide expiry tests here)
> - `tests/server/Nx.Host.Tests/ChatWebSocketIntegrationTests.cs` (one added test method)
> - `tests/architecture/Nx.Architecture.Tests/SocketWorkspaceSessionStructureTests.cs` (register the new collaborator name and its measured line count only)
> - `tests/architecture/Nx.Architecture.Tests/WorkspaceViewModelStructureTests.cs` (register the new collaborator file name only)
> - `.agents/skills/chat-domain/reference/message-lifecycle.md` (one sentence at the notify-level paragraph, around line 105)

## Context

Prompt 172 shipped the per-member `NotifyLevel` and listed two follow-ups it deliberately skipped (172 "Out of scope" and D10): a timed mute ("1 hour", "until 8 AM") never turns itself off in the client's own state until something else reloads the rooms, and a change made on device A (mute, unmute, pin, hide or notify level) is not shown on device B until B's next `SyncRooms`. The server already does its half of the second item: both preference writes publish `RoomListChangeKind.MetadataUpdated` to the caller's `m:{org}:{member}` group, which every session of that member joins. Only the client throws the push away. So this prompt is client-only and reuses the existing push; it allocates no opcode and does not touch `WireProtocol.Version` or any golden manifest.

## Findings

Verified at `origin/master` = `000cf598`.

**Item 1: timed-mute expiry**

- Verified: the client computes `IsMuted` once, when it maps a `SyncRooms` summary, and ignores expiry although the mapper already receives `nowUtc`: `IsMuted = s.MutedUntilUnixMs != 0` and `MutedUntilUtc = MuteTimestampCodec.FromWireUnixMs(...)` — `app/Nx.Shell/Services/WorkspaceModelMapper.cs:109-133`. The server returns the stored timestamp unfiltered, so an expired mute arrives as a positive past value — `server/Nx.Domain/Chat/ChatDomainPolicy.cs:278-281`, `server/Nx.Infrastructure/Persistence/Chat/ChatDataReaderMapper.cs:144,176`.
- Verified: the only mute indicator in the UI is the bell/bell-off quick action of the details drawer, bound to `WorkspaceViewModel.IsActiveRoomMuted` — `ui/Nx.UI.Components/Views/ConversationDetailsView.axaml:249-255,349-355`. That property is a stored `[ObservableProperty]` (`ui/Nx.UI.ViewModels/Workspace/WorkspaceViewModel.Details.cs:51-53`) assigned from `room.IsMuted` in exactly two places: `WorkspaceViewModel.Details.cs:90` (room selected) and `WorkspaceViewModel.RoomModals.cs:49-54` (`ApplyRoomMuteChanged`). Nothing re-evaluates it when the deadline passes. **There is no bell on the sidebar row today**: `ConversationListItemViewModel` (`ui/Nx.UI.ViewModels/Workspace/ConversationListItemViewModel.cs`) has no mute member and `ConversationListView.axaml` references no `Nx.Icon.Bell*`. "Sidebar bell" in 172 means this drawer indicator. This prompt does not add a row indicator.
- Verified: the same stale flag drives behaviour. `MuteConversationModalViewModel.OpenOrUnmuteAsync` branches on `room.IsMuted` (`ui/Nx.UI.ViewModels/Workspace/MuteConversationModalViewModel.cs:70`), so after an expiry the "Mute" action sends an unmute (`0`) instead of opening the duration picker. `RoomActionsViewModel.TogglePinAsync` and `ToggleHideAsync` re-send the stored `room.MutedUntilUtc` — an expired timestamp — on every pin/hide toggle (`ui/Nx.UI.ViewModels/Workspace/RoomActionsViewModel.cs:116,139`).
- Verified (already correct, do not change): the desktop-notification gate compares `MutedUntilUtc` with the message time and only falls back to `IsMuted` when there is no timestamp — `ui/Nx.UI.Core/Services/IncomingNotificationPolicy.cs:25`, called from `ui/Nx.UI.ViewModels/Workspace/RoomStateCache.cs:280`. Sidebar aggregates ignore mute by design (172 D8, `tests/app/Nx.UI.Tests/ConversationSidebarBadgeTests.cs:41-47`).
- Verified: the wire sentinel codec is `0` = unmuted, `-1` = indefinite, positive = UTC Unix ms — `ui/Nx.UI.Core/Models/MuteTimestampCodec.cs:15-29`. The client already uses `Task.Delay(delay, TimeProvider, ct)` for UI timers, so `FakeTimeProvider` tests are the norm — `ui/Nx.UI.ViewModels/Workspace/ContactsViewModel.cs:422`, `ui/Nx.UI.ViewModels/Workspace/RateLimitBannerViewModel.cs:72`; `NotifyLevelWorkspaceHarness` (inside `tests/app/Nx.UI.Tests/WorkspaceNotificationCandidateTests.cs:25`) already exposes a `FakeTimeProvider` and a `SynchronousUIDispatcher`.

**Item 2: multi-device sync**

- Verified: `SetRoomPreference` and `SetRoomNotifyLevel` both publish `RoomListChangeKind.MetadataUpdated` with the caller's member id — `server/Nx.Application/Chat/RoomPreferenceService.cs:100-105,131-136`; the existing test asserts it — `tests/server/Nx.Application.Tests/RoomNotifyLevelServiceTests.cs:75-91`. The notifier multicasts to `RealtimeGroupNames.Member(org, member)` — `server/Nx.Handlers/Realtime/ChatRealtimeNotifier.cs:84-86` — and a second session of the same member already receives pushes from the first (`alice2` receives `ReadStateUpdated` in `tests/server/Nx.Host.Tests/ChatWebSocketIntegrationTests.cs:273-338`).
- Verified: the push carries only `RoomId`, `ChangeKind`, `LastReadSeq`, `MentionCount`, `MetadataVersion` — `contracts/Nx.Contracts.Chat/S2C/RoomListChangedEvent.cs:22-44` (opcode `0x2801`, `contracts/Nx.Contracts.Chat/ChatOpCode.cs:187`). No message text, no preference values.
- Verified: the client subscribes (`app/Nx.Shell/Services/SocketWorkspaceSession.cs:93`, `client/Nx.Socket/Session/SocketSession.Chat.cs:272-283`) but `OnListPush` handles only `ReadStateUpdated` (`SocketWorkspaceSession.cs:551-557`), so `MetadataUpdated` is dropped. The same kind is also published by room moderation and org-unit code (`server/Nx.Application/Chat/RoomModerationService.cs:189,259,316,389`, `server/Nx.Application/Identity/OrgUnitService.cs:116-120`), so the client reaction must tolerate it arriving for non-preference reasons.
- Verified: there is no per-room fetch. The only way to read the caller's preferences is `SyncRoomsAsync` (`client/Nx.Socket/Abstractions/IChatSocketClient.cs:62`), which returns the whole room list including `IsPinned`, `MutedUntilUnixMs`, `IsHidden` and `NotifyLevel` (`client/Nx.Socket/Chat/ChatRoomSummarySnapshot.cs:29-38`).
- Verified (budget): `SocketWorkspaceSession.cs` is pinned at 559 lines (currently 558) — `tests/architecture/Nx.Architecture.Tests/SocketWorkspaceSessionStructureTests.cs:20-34`; collaborators may not contain `SocketWorkspaceSession`, `Subscribe`, `Dispatcher`, `Task.Run`, `ConfigureAwait(true)` (same file, `s_forbiddenInCollaborators`). `WorkspaceViewModel*.cs` caps are `.cs` 1201 (currently 1197), `.Details` 297 (297), `.RoomModals` 298 (297), `.Sidebar` 277 (277), total 3840 (currently 3833), 64 `[ObservableProperty]` — `tests/architecture/Nx.Architecture.Tests/WorkspaceViewModelStructureTests.cs:19-33`; VM collaborators may not contain `WorkspaceViewModel`, `RoomStateCache`, `IUIDispatcher`, `Dispatcher`, `Task.Run` (same file, `s_forbiddenInCollaborators`).
- Verified: `IRoomPreferenceWorkspaceSession` already uses a default interface member for `SetRoomNotifyLevelAsync` — `ui/Nx.UI.Core/Abstractions/IRoomPreferenceWorkspaceSession.cs`. The same technique lets a new event be added without editing `ShowcaseWorkspaceSession`, the `SecondScopeSession` decorator in `tests/app/Nx.UI.Tests/SettingsViewModelTests.cs:464` or `SessionTestDoubles`.
- Suspected: `SyncRooms` for a large org may be slow enough that bursts of `MetadataUpdated` (an org-unit edit publishes one per member) must be coalesced. Confirm by reading `RoomListPushServiceTests` results; the coalescing in Task 3 is required either way.
- Suspected: whether `SocketSession.Subscribe<T>` allows several subscribers for one packet type. This prompt does not depend on it (one subscription, fan-out inside the collaborator).

## Tasks

### Decisions (binding defaults; owner may overrule in review, record the outcome in the PR description)

- **D1 — reuse `RoomListChangedEvent` / `MetadataUpdated` (`0x2801`).** No new opcode, no new enum value, no server change, `WireProtocol.Version` stays `1`, `wire-manifest.v1.txt` and `wire-dto-manifest.v1.txt` stay byte-identical. Rejected: a new `RoomPreferencesChangedEvent` S2C (would need a free opcode from the unallocated range, a manifest update and a server publisher for no gain, since the existing push already reaches exactly the right sessions and carries no text). If the executor believes the reuse is insufficient, open a `blocked` issue; do not allocate an opcode.
- **D2 — the push is a hint, the state comes from `SyncRooms`.** On `MetadataUpdated` the client runs one coalesced `SyncRoomsAsync` and merges only the member-preference fields (`IsPinned`, `IsMuted`, `MutedUntilUtc`, `NotifyLevel`, `IsHidden`) of rooms that already exist in the local cache. Unread counts, `LastSeq`, previews, titles and every omnichannel room are never touched by this path (they have their own flows, and a stale snapshot must not overwrite a fresher timeline push).
- **D3 — coalescing.** A burst of pushes produces one sync: the first push starts a 300 ms delay (`RoomListPushService.CoalesceDelay`, `TimeSpan`), pushes arriving during the delay or during the in-flight sync set a dirty flag and cause exactly one follow-up sync. Failures are swallowed (best effort; the next push or the next full load repairs the state). The originating device also receives its own push; the merge is idempotent and produces no change event when nothing differs.
- **D4 — expiry is evaluated, not stored.** `RoomMuteState.IsActive(room, nowUtc)` is `room.MutedUntilUtc is { } until ? until > nowUtc : room.IsMuted` (identical rule to `IncomingNotificationPolicy.cs:25`, but against the clock instead of a message time). `WorkspaceViewModel.IsActiveRoomMuted` becomes a computed `bool` property (no longer `[ObservableProperty]`; the `[ObservableProperty]` count drops from 64 to 63; do not edit the number).
- **D5 — one timer per workspace, never per room, no polling loop.** `RoomMuteCoordinator` owns a single `Task.Delay(delay, TimeProvider, token)` armed for the earliest future expiry among cached rooms. `delay = Clamp(nextExpiry - now, 1 second, 24 hours)`. The 24-hour cap keeps `Task.Delay` inside its range and the coordinator re-arms when it fires; the 1-second floor prevents a tight loop on a stale past timestamp. Every re-arm cancels the previous timer.
- **D6 — what the expiry changes.** When the timer fires the cache clears `IsMuted` (keeping `MutedUntilUtc` so the history of the value is not lost) for every room whose deadline passed, the drawer bell flips, the conversation list is refreshed. It does not change unread badges (172 D8), and it does not raise a notification retroactively.
- **D7 — wire values for expired mutes.** `TogglePin`/`ToggleHide` send `0` (unmuted) when the stored mute has expired and the real timestamp when it is still active (`RoomMuteState.ToWireUnixMs(room, nowUtc)`); `-1` stays `-1`. No server change (the server keeps accepting past timestamps).
- **D8 — no row indicator, no new strings, no AXAML change.** The bell binding in `ConversationDetailsView.axaml` is unchanged because `IsActiveRoomMuted` keeps its name and raises `PropertyChanged`.

### Item 1 — timed-mute expiry

1. **`ui/Nx.UI.Core/Services/RoomMuteState.cs`** (new, `public static class RoomMuteState`, namespace `Nx.UI.Core.Services`): `bool IsActive(ConversationRoomItem room, DateTimeOffset nowUtc)` (D4), `bool IsIndefinite(DateTimeOffset until)` (true when `until >= DateTimeOffset.MaxValue.AddDays(-1)`, the same threshold as `MuteTimestampCodec.ToWireUnixMs`), `long ToWireUnixMs(ConversationRoomItem room, DateTimeOffset nowUtc)` (D7: `IsActive ? MuteTimestampCodec.ToWireUnixMs(room.MutedUntilUtc) : 0L`). Null-check `room`.
2. **`app/Nx.Shell/Services/WorkspaceModelMapper.cs`** `MapRoomSummary` (line 132): `IsMuted` becomes `MuteTimestampCodec.FromWireUnixMs(s.MutedUntilUnixMs) is { } mutedUntil && mutedUntil > nowUtc`. Keep line 133 (`MutedUntilUtc`) as is.
3. **`ui/Nx.UI.ViewModels/Abstractions/IRoomMuteStore.cs`** (new, `public interface IRoomMuteStore`): `bool ApplyPreferences(IReadOnlyList<ConversationRoomItem> fresh)`, `bool ExpireMutes(DateTimeOffset nowUtc)`, `DateTimeOffset? NextMuteExpiry(DateTimeOffset nowUtc)`.
4. **`ui/Nx.UI.ViewModels/Workspace/RoomStateCache.cs`**: implement `IRoomMuteStore`.
   - `ApplyPreferences`: for each `fresh` room with `Section == WorkspaceSection.InternalChat` that exists in the cache, copy only the five D2 fields; return `true` only if at least one cached room changed. Rooms absent from `fresh` stay untouched; rooms absent from the cache are ignored.
   - `ExpireMutes`: for each room with `IsMuted && MutedUntilUtc is { } u && !RoomMuteState.IsIndefinite(u) && u <= nowUtc`, replace it with `room with { IsMuted = false }`; return whether any changed.
   - `NextMuteExpiry`: minimum `MutedUntilUtc` among rooms with `IsMuted`, a non-null, non-indefinite `MutedUntilUtc`; `null` when none. A value `<= nowUtc` is returned as is (the coordinator clamps it).
5. **`ui/Nx.UI.ViewModels/Workspace/RoomMuteCoordinator.cs`** (new, `public sealed class RoomMuteCoordinator : IDisposable`; add the file name to `s_collaboratorFiles` in `WorkspaceViewModelStructureTests.cs`). Constructor `(IRoomPreferenceWorkspaceSession session, IRoomMuteStore store, TimeProvider time, Action<Action> post, Action onChanged)`, all null-checked; it subscribes `session.RoomPreferencesChanged` (Task 7) and unsubscribes in `Dispose`.
   - `void Rearm()`: cancel and dispose the previous `CancellationTokenSource`, read `store.NextMuteExpiry(time.GetUtcNow())`, return if `null`, otherwise start `WaitAsync(delay, token)` (fire-and-forget with `_ =`; catch `OperationCanceledException`) which does `await Task.Delay(delay, time, token)` and then `post(() => { if (store.ExpireMutes(time.GetUtcNow())) onChanged(); this.Rearm(); })`.
   - on `RoomPreferencesChanged(fresh)`: `post(() => { if (store.ApplyPreferences(fresh)) onChanged(); this.Rearm(); })`.
   - It must not contain the tokens listed in `s_forbiddenInCollaborators` (so no `Dispatcher`, no `RoomStateCache`, no `WorkspaceViewModel`; the `Action<Action> post` delegate is how the facade supplies `_dispatcher.Post`). Do not call `Task.Run`.
6. **Facade wiring** (no new partial; edit existing lines only):
   - `WorkspaceViewModel.cs`: add `private readonly RoomMuteCoordinator _muteCoordinator;`, construct it in the constructor after `_cache` and `_session` exist as `_muteCoordinator = new RoomMuteCoordinator(_session, _cache, _time, _dispatcher.Post, this.OnRoomMuteStateChanged);`, and call `_muteCoordinator.Dispose();` in `DisposeAsync` next to the other unsubscriptions (`WorkspaceViewModel.cs:1105-1117`).
   - `WorkspaceViewModel.Details.cs`: replace the `[ObservableProperty] public partial bool IsActiveRoomMuted` declaration (lines 51-53) with `public bool IsActiveRoomMuted => _cache.FindRoom(this.ActiveRoomId) is { } room && RoomMuteState.IsActive(room, _time.GetUtcNow());` (keep a one-line `<summary>`), change line 90 to `this.OnPropertyChanged(nameof(this.IsActiveRoomMuted));`, and add `private void OnRoomMuteStateChanged()` that raises the same `PropertyChanged` and calls `this.RefreshConversationList()`.
   - `WorkspaceViewModel.RoomModals.cs` `ApplyRoomMuteChanged` (lines 49-54): replace the two lines that assign `IsActiveRoomMuted` and refresh with `this.OnRoomMuteStateChanged();`.
   - `WorkspaceViewModel.Sidebar.cs` `RefreshConversationList()` (line 137): add `_muteCoordinator.Rearm();` as the last statement so every cache change (initial load, local mute, push merge) re-arms the single timer.
   - **Budget accounting (issue #211 rule).** Count with `grep -c ''` before and after. Net additions must fit the measured slack (`.cs` +4, `.Details` 0, `.RoomModals` +1, `.Sidebar` 0, total +7); the property conversion and the `ApplyRoomMuteChanged` collapse free lines in `.Details`/`.RoomModals`. Any remaining overage must be paid for by collapsing or removing lines in the same file (adjacent blank lines, single-use locals). Never edit a number in `tests/architecture/**`; if it cannot be met, open a `blocked` issue.
7. **`MuteConversationModalViewModel.cs:70`**: `if (RoomMuteState.IsActive(room, _time.GetUtcNow()))` instead of `room.IsMuted` (`_time` is already a constructor parameter). **`RoomActionsViewModel.cs:116,139`**: `long mutedUntilMs = RoomMuteState.ToWireUnixMs(room, _time.GetUtcNow());`. Verified: that class has no clock today (its constructor takes `session, localization, room, canManage, applyRoom, refreshConversationList, historyCleared, removeFromList`, `RoomActionsViewModel.cs:30-38`), so add a `TimeProvider time` constructor parameter (null-checked, stored as `_time`) and pass `_time` at its construction site in `WorkspaceViewModel.cs` (search `RoomActions = new`); that edit must stay within the same line (no new line in the facade). Update any test that constructs `RoomActionsViewModel` directly (`tests/app/Nx.UI.Tests/RoomActionsViewModelTests.cs:56` is the only direct construction on master).

### Item 2 — multi-device sync

8. **`ui/Nx.UI.Core/Abstractions/IRoomPreferenceWorkspaceSession.cs`**: add `event Action<IReadOnlyList<ConversationRoomItem>>? RoomPreferencesChanged { add { } remove { } }` as a default no-op interface event (documented: "Raised with freshly synchronized internal rooms when another device of the caller changed a room preference"). `ShowcaseWorkspaceSession`, `SecondScopeSession` and the test doubles inherit the no-op; do not edit them.
9. **`app/Nx.Shell/Services/RoomListPushService.cs`** (new, `internal sealed class RoomListPushService : IDisposable`, namespace `Nx.Shell.Services`; register the file name and its measured `'\n'` count in `s_collaboratorLines` in `SocketWorkspaceSessionStructureTests.cs`, with a cap equal to the measured count). Constructor `(IChatSocketClient socket, LocalizationService loc, TimeProvider time, Action<Guid, long, int> onReadState)`.
   - `public static readonly TimeSpan CoalesceDelay = TimeSpan.FromMilliseconds(300);`
   - `public event Action<IReadOnlyList<ConversationRoomItem>>? PreferencesChanged;`
   - `public void OnPush(ChatRoomListPush push)`: `ReadStateUpdated` calls `onReadState(push.RoomId, push.LastReadSeq, push.MentionCount)` (exactly what `OnListPush` does today) and returns; `MetadataUpdated` marks dirty and starts the single refresh loop if none is running (D3); every other kind (`Joined`, `Left`, `RoomDeleted`) is ignored.
   - refresh loop: `await Task.Delay(CoalesceDelay, time, token)`; clear dirty; `SyncRoomsOutcome outcome = await socket.SyncRoomsAsync(token)`; if `outcome.IsOk` map each summary with `WorkspaceModelMapper.MapRoomSummary(snapshot, loc, time.GetUtcNow())` and raise `PreferencesChanged` once; repeat while dirty; catch everything except `OperationCanceledException` and drop it (best effort). Guard the state with a private lock object (no `Task.Run`, no `ConfigureAwait(true)`, no `Subscribe`, no `SocketWorkspaceSession` token).
   - `Dispose()` cancels the loop and detaches nothing else.
10. **`app/Nx.Shell/Services/SocketWorkspaceSession.cs`**: add field `_roomList` (type `RoomListPushService`), construct it in the constructor before line 93 as `_roomList = new RoomListPushService(socket, _loc, _time, (id, seq, mentions) => this.RoomReadStateUpdated?.Invoke(id, seq, mentions));`, change line 93 to `_listSub = _socket.SubscribeRoomListChanges(_roomList.OnPush);`, **delete** `OnListPush` (lines 551-557) and any `using` that becomes unused, call `_roomList.Dispose();` in the dispose block, and add the forwarded event in the style of `RateLimited` (lines 144-149):
    ```csharp
    /// <inheritdoc />
    public event Action<IReadOnlyList<ConversationRoomItem>>? RoomPreferencesChanged
    {
        add => _roomList.PreferencesChanged += value;
        remove => _roomList.PreferencesChanged -= value;
    }
    ```
    Net effect on the pinned 559 should be about zero; measure and collapse if it is over. Do not create a new `SocketWorkspaceSession*.cs` file.
11. **Docs.** `.agents/skills/chat-domain/reference/message-lifecycle.md` (around line 105): one sentence that the caller's other sessions converge on `RoomListChangeKind.MetadataUpdated` via a coalesced `SyncRooms`, and that timed mutes are evaluated against the clock on the client.

### Tests (xunit, `testing` skill; `FakeTimeProvider` from `Microsoft.Extensions.Time.Testing`, NSubstitute doubles like the neighbouring fixtures; no real delays)

12. `RoomMuteStateTests`: `IsActive_TimedMuteBeforeExpiry_IsTrue`, `IsActive_TimedMuteAtExactExpiry_IsFalse`, `IsActive_IndefiniteMute_IsTrue`, `IsActive_NoTimestampAndLegacyFlagSet_FallsBackToIsMuted`, `ToWireUnixMs_ExpiredMute_IsZero`, `ToWireUnixMs_ActiveTimedMute_IsTheTimestamp`, `ToWireUnixMs_IndefiniteMute_IsMinusOne`.
13. `WorkspaceModelMapperMuteTests`: `MapRoomSummary_ExpiredMutedUntil_IsNotMutedButKeepsTimestamp`, `MapRoomSummary_FutureMutedUntil_IsMuted`, `MapRoomSummary_MinusOneSentinel_IsMuted`, `MapRoomSummary_ZeroSentinel_IsNotMuted`.
14. `RoomStateCacheMuteTests`: `ApplyPreferences_ChangedLevelMutePinHide_UpdatesOnlyThoseFieldsAndReturnsTrue`, `ApplyPreferences_KeepsUnreadLastSeqAndPreview`, `ApplyPreferences_IdenticalPreferences_ReturnsFalse`, `ApplyPreferences_RoomMissingFromCacheOrFromFresh_IsLeftAlone`, `ApplyPreferences_OmnichannelRoom_IsIgnored`, `ExpireMutes_ClearsOnlyExpiredTimedMutes`, `ExpireMutes_IndefiniteMute_IsKept`, `NextMuteExpiry_ReturnsEarliestTimedAndIgnoresIndefiniteAndUnmuted`.
15. `RoomMuteCoordinatorTests`: `Rearm_ArmsOneTimerAtTheEarliestExpiry_AndExpiresThroughPost`, `Rearm_Twice_OnlyTheLastTimerFires`, `Rearm_NoTimedMutes_NeverCallsExpire`, `Rearm_ExpiryBeyondOneDay_ClampsToOneDayThenRearms`, `Rearm_PastTimestamp_WaitsAtLeastOneSecond`, `PreferencesChanged_Merged_RaisesOnChangedOnce`, `PreferencesChanged_NothingChanged_DoesNotRaiseOnChanged`, `Dispose_CancelsTimerAndUnsubscribes`.
16. `WorkspaceMuteExpiryTests` (reuse `NotifyLevelWorkspaceHarness`; if its `internal` visibility blocks reuse, move nothing, add a thin subclass or helper in the new file): `IsActiveRoomMuted_OneHourMute_BecomesFalseAfterClockAdvancesAndRaisesPropertyChanged`, `IsActiveRoomMuted_IndefiniteMute_StaysTrueAfterManyDays`, `ExpiredMute_OpenOrUnmute_OpensTheDurationPickerInsteadOfUnmuting`, `TogglePin_ExpiredMute_SendsZeroMutedUntil`, `TogglePin_ActiveMute_SendsTheStoredTimestamp`, `PreferencesPush_FromAnotherDevice_UpdatesLevelMutePinAndHideAndRaisesPropertyChanged`, `IncomingMessage_AfterMuteExpiry_RaisesNotificationCandidate`. Add `OpenOrUnmute_ExpiredMute_OpensPicker` to the existing `MuteConversationModalViewModelTests` if that class is where the modal is already tested.
17. `RoomListPushServiceTests`: `OnPush_MetadataUpdated_SyncsRoomsOnceAfterCoalesceDelay`, `OnPush_BurstOfThree_CoalescesIntoOneSync`, `OnPush_PushDuringInFlightSync_RunsExactlyOneFollowUpSync`, `OnPush_SyncFails_DoesNotThrowAndNextPushRetries`, `OnPush_SyncNotOk_RaisesNothing`, `OnPush_ReadStateUpdated_ForwardsToCallbackWithoutSync`, `OnPush_JoinedLeftAndRoomDeleted_AreIgnored`, `Dispose_CancelsPendingSync`.
18. `SocketWorkspaceRoomPreferencesPushTests` (follow the socket-stub pattern of `tests/app/Nx.UI.Tests/SocketWorkspacePushCursorTests.cs:136`): `MetadataUpdatedPush_RaisesRoomPreferencesChangedWithMappedRooms`, `ReadStateUpdatedPush_StillRaisesRoomReadStateUpdated`.
19. `tests/server/Nx.Host.Tests/ChatWebSocketIntegrationTests.cs`: add `SetRoomNotifyLevel_MetadataUpdatedPushReachesTheCallersSecondSession` following the `alice`/`alice2` pattern at lines 242-338: session A calls `SetRoomNotifyLevelAsync`, session B (same member) receives a `ChatRoomListPush` with `ChangeKind == RoomListChangeKind.MetadataUpdated` and the room id, and a following `SyncRoomsAsync` on B returns that room with the new `NotifyLevel`; a third session of another member in the same org receives no such push.

## Constraints

- **Skills to load first:** `do-not-do`, `avalonia-client`, `chat-domain`, `csharp-aot`, `nalix-core` (only to confirm no wire change is needed), `testing`, `review-gates`.
- **No wire change.** Do not add or renumber any opcode, packet, enum member or field; `WireProtocol.Version` stays `1`; `tests/contracts/Nx.Contracts.Tests/wire-manifest.v1.txt` and `wire-dto-manifest.v1.txt` must be unchanged (the manifest tests are the proof). The push stays message-text-free. If a new S2C ever becomes necessary, the opcodes `0x2014`, `0x2016`, `0x2070-0x2076`, `0x2080-0x2083`, `0x2090`, `0x2804`, `0x2805`, `0x103C-0x1052` are taken, `0x2801` is the reused one, and the choice must be re-checked against `git ls-remote origin "refs/heads/*/[0-9]*-*"` and `docs/execution/` at that time; that is a separate prompt.
- **Architecture tests are binding (issue #211 rule).** No new `WorkspaceViewModel*.cs` or `SocketWorkspaceSession*.cs` file; never raise or edit a numeric budget; the only permitted edits under `tests/architecture/**` are registering `RoomMuteCoordinator.cs` and `RoomListPushService.cs` (name plus measured line count for the latter). Forwarding partials (`SocketWorkspaceSession.Management.cs` and the others in `s_forwardingPartials`) must contain no logic; all logic lives in `RoomListPushService`, `RoomMuteCoordinator` and `RoomStateCache`. Pay for added lines in pinned files by collapsing lines in place (see Task 6) or open a `blocked` issue.
- **Plausible wrong fixes.** (a) A `DispatcherTimer` or `Task.Delay` loop per room or a periodic sweep: wrong, D5 requires one timer armed at the earliest expiry. (b) Adding a new S2C "room preferences changed" packet: wrong, `MetadataUpdated` already reaches the right sessions. (c) Calling `LoadRoomsAsync` on the push: wrong, it replaces the whole cache and the local store and would clobber unread counts and omnichannel rooms; use the preference-only merge. (d) Fixing expiry only in the view (a converter on `IsActiveRoomMuted`): wrong, the mute modal and pin/hide toggles read the same stale flag. (e) Changing the server to hide expired mutes or to push the preference values: out of scope and would add wire surface. (f) Making `IncomingNotificationPolicy` or the sidebar aggregates mute-aware: they are already correct / intentionally mute-agnostic.
- **Merge discipline.** In-flight work touches the same files: branch `feat/170-internal-chat-typing-and-read-receipts` edits `app/Nx.Shell/Services/SocketWorkspaceSession.cs` (constructor and dispose block, `SendTypingAsync`), `tests/architecture/.../RealtimeStructureTests.cs` and `tests/app/Nx.UI.Tests/SettingsViewModelTests.cs`; PR #237 (169) edits `SocketWorkspaceSession.cs`, `WorkspaceModelMapper.cs`, `RoomStateCache.cs`, `IChatWorkspaceSession.cs`, `WorkspaceViewModelStructureTests.cs`; PR #239 (168) edits `SocketWorkspaceSession.cs`, `WorkspaceModelMapper.cs`; PR #235 (165) edits `WorkspaceModelMapper.cs`; 175 and 177 currently carry only their prompts (177 will touch `contracts/Nx.Contracts.*/C2S/*`, no overlap). **Merge `origin/master` into the work branch often (at least before the first push and before opening the PR); never rebase.** On conflicts keep both sides; after each merge re-measure the pinned line counts, because those PRs consume budget too, and re-apply Task 6/10 offsets against the new numbers.
- C# 14 / Native AOT: 2-line PPN Systems Apache-2.0 header, explicit types (no `var`), `this.` on instance members, `_fields` for private state, no `Nx`/`Nalix`/`Avalonia` type prefixes, no reflection, `ConfigureAwait(false)` in `app/Nx.Shell/Services` collaborators; `TreatWarningsAsErrors` is on, so `RoomPreferencesChanged` must be used or have explicit accessors (CS0067).
- Stay strictly inside `Declared paths`; any other required edit is a `blocked` issue, not an ad-hoc change.

## Definition of done

- [ ] `WorkspaceModelMapper.MapRoomSummary` with `MutedUntilUnixMs` = `now - 1 s` returns `IsMuted == false` and `MutedUntilUtc == now - 1 s`; with `now + 1 h` returns `IsMuted == true`; with `-1` returns `IsMuted == true` (`WorkspaceModelMapperMuteTests`).
- [ ] With a 1-hour mute on the active room, `WorkspaceViewModel.IsActiveRoomMuted` is `true` at `T+59m59s` and `false` after `FakeTimeProvider.Advance` to `T+1h`, and `PropertyChanged` for `IsActiveRoomMuted` fires exactly once on that transition (`IsActiveRoomMuted_OneHourMute_BecomesFalseAfterClockAdvancesAndRaisesPropertyChanged`); an indefinite mute (`-1`) stays `true` after 400 days.
- [ ] After expiry, `MuteConversationModalViewModel.OpenOrUnmuteCommand` opens the picker (`IsOpen == true`) and does not call `SetRoomPreferenceAsync(..., 0L, ...)`; `RoomActionsViewModel.TogglePinCommand` calls `SetRoomPreferenceAsync(roomId, true, 0L, hidden)`.
- [ ] `RoomMuteCoordinator` arms exactly one timer: with three timed mutes expiring at `+10 m`, `+20 m`, `+30 m`, advancing the clock to `+10 m` calls `IRoomMuteStore.ExpireMutes` once and re-arms for `+20 m`; a mute 3 days away is armed for 24 h then re-armed (`Rearm_ExpiryBeyondOneDayClampsToOneDayThenRearms`); no per-room timers and no periodic polling exist (`grep -n "PeriodicTimer\|DispatcherTimer" ui/Nx.UI.ViewModels/Workspace/RoomMuteCoordinator.cs` returns nothing).
- [ ] A `ChatRoomListPush` with `ChangeKind == RoomListChangeKind.MetadataUpdated` makes `RoomListPushService` call `IChatSocketClient.SyncRoomsAsync` exactly once, 300 ms later, however many such pushes arrive inside that window; one more push during the in-flight sync causes exactly one follow-up call (`OnPush_BurstOfThree_CoalescesIntoOneSync`, `OnPush_PushDuringInFlightSyncRunsExactlyOneFollowUpSync`).
- [ ] After that sync, a cached internal room whose `NotifyLevel`, `IsPinned`, `IsHidden` or mute changed on the server shows the new values in `WorkspaceViewModel`'s conversation list and drawer, while its `UnreadCount`, `LastSeq` and preview are unchanged (`PreferencesPush_FromAnotherDevice_UpdatesLevelMutePinAndHideAndRaisesPropertyChanged`, `ApplyPreferences_KeepsUnreadLastSeqAndPreview`).
- [ ] End to end: two `SocketSession`s of the same member, A calls `SetRoomNotifyLevelAsync(room, NotifyLevel.None)` and B receives `RoomListChangeKind.MetadataUpdated` for `room`, then `B.SyncRoomsAsync()` reports `NotifyLevel.None`; a session of a different member gets no push (`SetRoomNotifyLevel_MetadataUpdatedPushReachesTheCallersSecondSession`). `ChatRoomListPush` has no text field.
- [ ] `ReadStateUpdated` behaviour is unchanged (`ReadStateUpdatedPush_StillRaisesRoomReadStateUpdated`, `OnPush_ReadStateUpdated_ForwardsToCallbackWithoutSync`).
- [ ] `git diff origin/master -- tests/contracts contracts server` is empty; `WireProtocol.Version` is still `1`.
- [ ] `tests/architecture/Nx.Architecture.Tests` passes with no numeric budget changed (`git diff origin/master -- tests/architecture` shows only the two registered names and the new collaborator's measured line count); the PR description lists before/after line counts of `SocketWorkspaceSession.cs`, each edited `WorkspaceViewModel*.cs` and the total.
- [ ] All Verification commands exit `0` with `0 Warning(s), 0 Error(s)`.
- [ ] The PR description records D1-D8, the alternatives not built (new opcode; per-room timers; full `LoadRoomsAsync` on push; server-side expiry filtering), that the sidebar row has no bell (Findings), and which merges of `origin/master` happened.

## Verification

```pwsh
# Run sequentially — never run dotnet build/test in parallel, and target .csproj directly:
dotnet build ui/Nx.UI.Core/Nx.UI.Core.csproj -c Release
dotnet build ui/Nx.UI.ViewModels/Nx.UI.ViewModels.csproj -c Release
dotnet build app/Nx.Shell/Nx.Shell.csproj -c Release
dotnet test tests/app/Nx.UI.Tests/Nx.UI.Tests.csproj -c Release --verbosity minimal
dotnet test tests/server/Nx.Host.Tests/Nx.Host.Tests.csproj -c Release --verbosity minimal --filter "FullyQualifiedName~ChatWebSocketIntegrationTests"
dotnet test tests/contracts/Nx.Contracts.Tests/Nx.Contracts.Tests.csproj -c Release --verbosity minimal
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
```

## Out of scope

- Any server, contract, migration, opcode, `WireProtocol.Version`, golden manifest, satellite, push-payload or outbox change; a new "preferences changed" S2C packet.
- A mute or notification-level indicator on sidebar rows, new localized strings or AXAML changes (172 follow-up, separate prompt if wanted).
- Reacting to `Joined`, `Left` or `RoomDeleted` pushes, or applying room title/topic/policy changes from `MetadataUpdated` (this path merges only the five member-preference fields).
- Omnichannel rooms (Zalo/Messenger) and the Blazor portal (`wasm/Nx.Web`).
- Changing `IncomingNotificationPolicy`, `ConversationSidebarFilter` badge aggregates, `NotificationPolicy` on the server, or the retroactive "missed while muted" behaviour.
- Persisting preference merges to `workspace.db` (the next full `LoadRoomsAsync` does it, as for pin and mute today).
