# 117 — Remove the omnichannel "Trạng thái hỗ trợ" (open / pending / resolved) control from the client, and make sure no conversation stays stuck in a status nobody can change

> **Type:** refactor
> **Scope:** `client/omnichannel-ui` + the `SetConversationState` command chain end-to-end — the "TRẠNG THÁI HỖ TRỢ" card, its commands, view-model/session/socket plumbing, resx keys, the packet `SetConversationState` (`0x401A`) with its golden-manifest line, handler, service, store method and SQL, and tests; plus ONE server SQL statement (`UpdateConversationAfterMessage`) so a conversation left in `Pending` is reopened by the customer's next message like a `Resolved` one. The `state` column, `ConversationState` enum, `ConversationWire.State` and `ConversationQueryWire.States` stay (server routing/load/reopen still use the column; their removal is the specified follow-up below). No migration or schema change.
> **Depends on:** none. Conflict risks (rebase, keep both hunks): prompt 114 (`refactor/114-remove-dead-client-code-and-unused-resx-keys`) and 115 also delete resx keys / dead client code (`Strings.resx`, `Strings.en.resx`, `LocalizationService.Strings.cs`); prompt 87 (PR #126) squashes migrations (this prompt adds none).
> **Branch:** `refactor/117-remove-omnichannel-support-status-control`
> **Migration:** none. Do not add or edit any file under `server/Nx.Infrastructure/Migrations/`.
> **Contracts:** the owner lifted the append-only rule (project still in dev). DELETED: `contracts/Nx.Contracts.Omnichannel/C2S/SetConversationState.cs`, `OmnichannelOpCode.SetConversationState` (`0x401A`, the number is not reused), and its line `tests/contracts/Nx.Contracts.Tests/wire-manifest.v1.txt:106`. KEPT: `ConversationState`, `ConversationWire.State`, `ConversationQueryWire.States`. `WireProtocol.Version` stays `1` (dev, nothing released; see Owner questions).
> **Declared paths:** see the end of this file.

## Context

The owner (Vietnamese): "trạng thái hỗ trợ này làm gì cần nè? nghiên cứu bỏ đi" — the agent sees a card "TRẠNG THÁI HỖ TRỢ" (current value "Đang mở", buttons "Đang mở", "Chờ phản hồi", "Hoàn tất") in the omnichannel conversation side panel and sees no need for it. The owner delegated the decision on what to do with the rest ("decide yourself") and later lifted the rule that contracts are never deleted. Decision made by this prompt: remove the status from the UI AND delete the now-caller-less `SetConversationState` command chain end-to-end (client sender, packet, manifest, handler, service, store, SQL); keep the `state` column and everything the server still computes from it (routing/load/reopen) and the read-only wire field/filter; fix the one server behaviour that would otherwise leave old `Pending` rows stuck. Why not delete the column and the read-side now: `Open` is still the routing/load/claim predicate, so the column is not useless; removing `ConversationWire.State`/`States` is a wire-shape change across handlers, mapper, SQL filter and many tests and would make this PR unreviewable.

## Findings

All "Verified" items were read on `origin/master`.

1. Verified: the only UI for the status is one `Border` in `ui/Nx.UI.Components/Views/ConversationDetailsView.axaml:329-359` (comment `Support status (open / pending / resolved)`): header `L.OmnichannelStatusHeader` (`:333`), current value `ActiveOmnichannelStateText` (`:339`), three buttons bound to `SetOmnichannelStateOpenCommand` / `...PendingCommand` / `...ResolvedCommand` (`:346-353`). The other cards of the same `StackPanel` (merged profile, assignee) are not part of this change.
2. Verified: view-model side, all in `ui/Nx.UI.ViewModels/Workspace/`: `WorkspaceViewModel.Omnichannel.cs:71-88` (`ActiveOmnichannelStateText`), `:205-215` (`CanSetOmnichannelState` + three `[RelayCommand]`s), `:217-234` (`ApplyOmnichannelStateAsync`, which calls `_session.SetOmnichannelStateAsync` and `_cache.UpdateRoom(current with { ChannelState = state })`), `:253` (`OnPropertyChanged(nameof(ActiveOmnichannelStateText))` inside `OnSessionOmnichannelConversationChanged`); `WorkspaceViewModel.cs:395-400` (`[NotifyPropertyChangedFor(nameof(ActiveOmnichannelStateText))]` and three `[NotifyCanExecuteChangedFor(...)]` on `ActiveRoomId`).
3. Verified: nothing else in the client reads the status. `ConversationRoomItem.ChannelState` (`ui/Nx.UI.Core/Models/ConversationRoomItem.cs:86-89`, persisted JSON name `OmniState`) is read only by `ActiveOmnichannelStateText` and written by `OmnichannelModelMapper.cs:54` (`ChannelState = s.State`), `SocketWorkspaceSession.Omnichannel.cs:101`, `ShowcaseWorkspaceSession.Omnichannel.cs:83`, `ShowcaseSeedCatalog.cs:458,523`. There is no inbox filter/tab/badge/sort/unread-count/quick-filter/notification keyed on state in `app/`, `client/`, `ui/` (`git grep -n "ChannelState\|ConversationState" origin/master -- app client ui wasm` lists only the files above and the plumbing in item 4). The client never sends `ConversationQueryWire.States` (`git grep "States\s*=" origin/master -- app client ui` finds nothing; the only producer is the server mapper `OmnichannelWireMapper.cs:197`). The Blazor portal `wasm/` has no omnichannel conversation status (`git grep -n -i "ConversationState\|Trạng thái hỗ trợ" origin/master -- wasm` is empty; its "Status" strings are member status, `wasm/Nx.Web/Pages/Members.razor:32-34`).
4. Verified: client plumbing that exists only for this control: `IOmnichannelWorkspaceSession.SetOmnichannelStateAsync` (`ui/Nx.UI.Core/Abstractions/IOmnichannelWorkspaceSession.cs:50-54`), `SocketWorkspaceSession.Omnichannel.cs:92-105`, `ShowcaseWorkspaceSession.Omnichannel.cs:71-87`, `IOmnichannelSocketClient.SetConversationStateAsync` (`client/Nx.Socket/Abstractions/IOmnichannelSocketClient.cs:50-55`), `SocketSession.Omnichannel.cs:101-106`, `ConversationSnapshot.State` (`client/Nx.Socket/Omnichannel/ConversationSnapshot.cs:20`, filled at `SocketSession.Omnichannel.cs:194-205` from `w.State`, read only by `OmnichannelModelMapper.cs:54`). Resx keys `OmnichannelStatusHeader|Open|Pending|Resolved` exist in `ui/Nx.UI.Core/Resources/Strings.resx:1635-1646` ("TRẠNG THÁI HỖ TRỢ", "Đang mở", "Chờ phản hồi", "Hoàn tất") and `Strings.en.resx:1635-1646`, with accessors in `ui/Nx.UI.Core/Localization/LocalizationService.Strings.cs:1154-1163`; their only users are the axaml and `WorkspaceViewModel.Omnichannel.cs:79-81`.
5. Verified: the server handler `HandleSetConversationStateAsync` (`server/Nx.Handlers/Omnichannel/OmnichannelHandlers.cs:374-384`) -> `ConversationWorkflowService.SetStateAsync` (`server/Nx.Application/Omnichannel/Conversations/ConversationWorkflowService.cs:139-180`, gated by `OmnichannelConversationRead` + assign-or-assignee-with-handle, publishes `PublishConversationChangedAsync`) -> `IConversationStore.SetConversationStateAsync` -> `OmnichannelSql.SetConversationState` (`OmnichannelSql.cs:731-735`). After this change nothing calls it, so Task 8 deletes the whole chain. There is no audit entry or report keyed on state (`git grep -n "state" origin/master -- server/Nx.Application/Omnichannel` shows only the checks listed below).
6. Verified: server behaviour that depends on `state`:
   - Routing/auto-assign only consider `Open`: `RoutingSql.cs:167` (`AssignConversation ... state = Open AND no assignees`), `:176` (`AddEscalationAssignee`), `:191` (`ListQueuedConversations`), `:212` (`ListEscalationCandidates`), `PostgresAutoAssignStore.cs:98` (`open = state == Open`), `RoutingEngine.cs:138,206`.
   - Agent load counts only `Open`: `RoutingSql.cs:134-135` (`GetLoads`: `COUNT ... FILTER (WHERE c.state = Open)` and the `waiting_since IS NOT NULL` variant). `omnichannel` skill: "`pending` = awaiting customer, excluded from agent load".
   - "Take conversation" (`ConversationClaim.cs:30`): for a non-`Open` conversation it assigns directly without the auto-assign path; for `Open` it uses `TryAutoAssignAsync`.
   - Inbound customer message reopens only `Resolved`: `OmnichannelSql.cs:266-293` (`UpdateConversationAfterMessage`: lines `:277,:280,:288,:289` all test `state = Resolved`; `:289` is `state = CASE WHEN $5 AND state = Resolved THEN Open ELSE state END`). Pinned for Resolved by `tests/server/Nx.Application.Tests/PostgresOmnichannelStoreIntegrationTests.cs:155-174` (`ApplyInboundMessage_ResolvedConversation_Reopens`). **A `Pending` conversation is not reopened by a new customer message.**
   - Inbox query (`InboxQuerySql.cs:61`) filters by state only when `States` is non-empty; with the client sending none, conversations in every state are listed. Ordering is not by state.
   - New conversations are inserted `Open` (`OmnichannelSql.cs:228`).
7. Verified consequence for existing rows: with the control gone, an agent can no longer move a conversation out of `Pending`/`Resolved`. Existing `Resolved` rows are fine (the next customer message reopens them, `:289`). Existing `Pending` rows are the stuck case: still listed, but a new customer message leaves them `Pending`, so routing never queues them (`ListQueuedConversations` needs `Open`), `GetLoads` never counts them for their assignee, and escalation ignores them. Nothing is hidden from lists. This prompt fixes that by making the inbound reopen apply to every non-`Open` state (Task 1). It does NOT bulk-flip old rows (a blanket `UPDATE ... SET state = Open` would flood agent load and routing with historical resolved rows whose `waiting_since` may be non-null) and needs no migration.
8. Verified: agent load after the change is unchanged in definition: still `Open` assigned conversations (`RoutingSql.cs:134-135`). Because no client can resolve a conversation any more, every conversation created from now on stays `Open` forever, so load grows monotonically for assignees. This is the owner's consequence of removing the control; it is stated in Owner questions, not "fixed" here (a new auto-close policy would be a feature and a new contract).
9. Verified guards: `tests/architecture/Nx.Architecture.Tests/WorkspaceViewModelStructureTests.cs:20-22,26-36,81-121`: caps are `MeasuredTotalLines = 3899`, `MeasuredObservableProperties = 64`, `MeasuredRelayCommands = 53`, per-file caps `WorkspaceViewModel.Omnichannel.cs = 348`, `WorkspaceViewModel.cs = 1205`, `WorkspaceViewModel.Timeline.cs = 360` (the file counts `\n`). This change only removes lines/commands; it lowers the caps (never raise). `WorkspaceViewModel.Timeline.cs` is not touched. Port method counts: `IConversationStore` is pinned by `OmnichannelPersistenceStructureTests.cs:103-118` and is NOT touched (server port keeps `SetConversationStateAsync`). SQL guards that apply to the touched statement: `SqlTenantIsolationGuardTests`, `SqlEnumLiteralLintTests`, PREPARE smoke test (`UpdateConversationAfterMessage` already contains `organization_id = $1`, uses `SqlEnumValues` fragments).

Suspected (not verified, check while implementing): the in-memory inbound store (`tests/server/Nx.Server.TestDoubles/InMemoryOmnichannelStore.cs`, state only seen at `:343`) may not mirror the Resolved reopen at all; if it does not, Task 3 only needs a mirror for what its own tests exercise.

## Tasks

Commit order: (A) characterization tests first, (B) the removal and server fix, (C) tests that pin the new behaviour. Keep tests of A green in every later commit unless Task 4 says a test is deleted.

### A. Characterization (commit first; must pass on unchanged master)

1. In `tests/server/Nx.Application.Tests/PostgresOmnichannelStoreIntegrationTests.cs` (Docker-gated like its neighbours) add `ApplyInboundMessage_PendingConversation_StaysPendingTodayCharacterization`: seed like `ApplyInboundMessage_ResolvedConversation_Reopens` (`:155-174`) but `UPDATE ... SET state = 2`, apply a second inbound message, assert the state is still `ConversationState.Pending`. (This test is flipped in Task 3; its only purpose is to prove the before-state in the first commit.)
2. In `tests/app/Nx.UI.Tests` the existing `OmnichannelDetailsAndToolbarTests` already covers the side panel; add `OmnichannelDetailsPane_Characterization_ListsTheOtherCardsAndCommands` (new file `OmnichannelSidePanelCharacterizationTests.cs`) asserting what must NOT change: for the showcase omnichannel room, `vm.IsOmnichannelRoom` is true, `vm.DetailsDrawer.ToggleMergedProfileCommand`, `vm.CopyCustomerHandleCommand`, `vm.BeginEditCustomerInfoCommand`, `vm.OmnichannelAssignment` are non-null and `vm.L.OmnichannelUnassignedLabel` / `OmnichannelAssignToMeButton` resolve to non-empty vi and en strings. Use only members that exist on master (re-check the names in `WorkspaceViewModel.Omnichannel.cs`, `ConversationDetailsView.axaml` and `OmnichannelAssignmentViewModel`; if one is named differently, use the real name).

### B. Removal and server fix

3. **Server (the only non-test server edit).** In `server/Nx.Infrastructure/Persistence/Omnichannel/OmnichannelSql.cs` change only the `state = CASE ...` line of `UpdateConversationAfterMessage` (`:289`) to reopen from any non-open state: `state = CASE WHEN $5 AND state <> {{ConversationStateOpen}} THEN {{ConversationStateOpen}} ELSE state END`. Leave `previous_assignee_member_ids`, `assignee_member_ids` (unassign-for-redistribution) and `escalation_count` conditions exactly as they are (`Resolved` only): a `Pending` conversation keeps its assignees and becomes `Open`; an unassigned `Pending` one becomes `Open` with `waiting_since` set and is therefore queued by `ListQueuedConversations`. No new `SqlEnumValues` fragment, no new statement, no parameter change (so no PREPARE/param-count churn). Update the comment above the statement (`:262-265`) to say "a non-open conversation (pending or resolved, rows that predate the removal of the support-status control) is reopened by the customer".
4. **Client — UI.** Delete the whole status `Border` (`ConversationDetailsView.axaml:329-359`, including its comment). Keep the surrounding `StackPanel IsVisible="{Binding IsOmnichannelRoom}"` and the other cards untouched.
5. **Client — view models.** In `WorkspaceViewModel.Omnichannel.cs` delete `ActiveOmnichannelStateText`, `CanSetOmnichannelState`, the three `SetOmnichannelState*Async` commands, `ApplyOmnichannelStateAsync` and the `OnPropertyChanged(nameof(this.ActiveOmnichannelStateText))` line in `OnSessionOmnichannelConversationChanged`; in `WorkspaceViewModel.cs:395-400` delete the four now-dangling attributes (`NotifyPropertyChangedFor(ActiveOmnichannelStateText)`, three `NotifyCanExecuteChangedFor`). Remove `using`s that become unused (warnings are errors).
6. **Client — session and socket.** Delete `SetOmnichannelStateAsync` from `IOmnichannelWorkspaceSession`, `SocketWorkspaceSession.Omnichannel.cs`, `ShowcaseWorkspaceSession.Omnichannel.cs`; delete `SetConversationStateAsync` from `IOmnichannelSocketClient` and `SocketSession.Omnichannel.cs`. Delete `ConversationRoomItem.ChannelState` (and its `OmniState` JSON attribute and doc) and `ConversationSnapshot.State` (adjust the positional `new(...)` in `CopyConversation`, `SocketSession.Omnichannel.cs:194-205`, and `OmnichannelModelMapper.cs:54`); remove the two `ChannelState = ConversationState.Open,` lines in `ShowcaseSeedCatalog.cs:458,523`. Old SQLite cache rows contain an `OmniState` property: `System.Text.Json` ignores unknown members and no `JsonUnmappedMemberHandling.Disallow` exists in `ui`/`app`/`client` (verified by grep), so no local-store schema bump is needed; Task 7 pins this. Remove `using Nx.Contracts.Omnichannel;` from files that no longer need it only if the compiler/analyzers say so.
7. **Resx.** Delete `OmnichannelStatusHeader`, `OmnichannelStatusOpen`, `OmnichannelStatusPending`, `OmnichannelStatusResolved` from BOTH `ui/Nx.UI.Core/Resources/Strings.resx` and `Strings.en.resx`, and their four accessors from `ui/Nx.UI.Core/Localization/LocalizationService.Strings.cs:1154-1163` (with their `/// <summary>` lines). Do not touch any other key.
8. **Delete the command chain end-to-end (server + contracts).** Remove: `contracts/Nx.Contracts.Omnichannel/C2S/SetConversationState.cs`; `OmnichannelOpCode.SetConversationState` (leave a gap, do not reuse `0x401A`); the manifest line `wire-manifest.v1.txt:106` (and anything else the contracts tests derive from it, e.g. an opcode count); `HandleSetConversationStateAsync` (`OmnichannelHandlers.cs:374-384`) and `OmnichannelWireMapper.ToDomainState`; `SetStateAsync` from `IOmnichannelService` (`:68`), `OmnichannelService.cs:111`, `IConversationWorkflowService` (`:25`) and `ConversationWorkflowService.cs:139-180`; `SetConversationStateAsync` from `IConversationStore` (`:63`), `PostgresConversationStore.cs:209-`, `tests/server/Nx.Server.TestDoubles/InMemoryOmnichannelStore.cs:743`; `OmnichannelSql.SetConversationState` (`:731-735`) and its entry in `SqlTenantIsolationGuardTests.cs:80`. Lower any architecture-test port method count that pins `IConversationStore` or the workflow/service ports (search `tests/architecture` for the counts; `IConversationStore` is documented as 7 methods -> 6) — lower only, never raise. Remove now-unused `using`s and the `omnichannel` skill's `contract-names.md:77` row for `SetOmniConversationState`/`SetConversationState` if it lists current packets (docs-only edit in `.agents/skills/omnichannel/reference/contract-names.md`). KEEP (follow-up, not here): `ConversationState` enum, `ConversationWire.State`, `ConversationQueryWire.States` + `InboxService.IsValid` states check + `InboxQuerySql.cs:61` filter, `omni_conversation.state` column, `Open`-only routing/load SQL.
9. **Architecture caps.** In `WorkspaceViewModelStructureTests.cs` set `MeasuredTotalLines`, `MeasuredObservableProperties`, `MeasuredRelayCommands` (53 -> 50) and the per-file caps for `WorkspaceViewModel.Omnichannel.cs` and `WorkspaceViewModel.cs` to the new measured values (count `\n` exactly as the test does). Never raise any value; update the "measured at" comment.

### C. Pin the new behaviour

10. Flip the Task 1 test: rename to `ApplyInboundMessage_PendingConversation_Reopens` and assert `ConversationState.Open`. Add `ApplyInboundMessage_PendingAssignedConversation_KeepsAssigneesAndReopens` (assignee array unchanged, `Open`) and `ApplyInboundMessage_ResolvedAndPendingReopenRowsAreOrganizationScoped` (organization B's conversation with the same state stays untouched when A's message arrives; use the existing `SeedAccountAsync` two-org pattern). Keep `ApplyInboundMessage_ResolvedConversation_Reopens` unchanged. Add a Docker-gated routing test next to `RoutingStoreIntegrationTests.cs:270` (`GetLoadsAsync`): a formerly-`Pending` unassigned conversation that received a customer message appears in `ListQueuedConversations` for its account and is auto-assigned by the existing routing pass (`RoutingEngine` with `RoundRobin`), and the assignee's `AgentLoad` counts it after the reopen.
11. New `tests/app/Nx.UI.Tests/OmnichannelSupportStatusRemovedTests.cs` (deterministic: `FakeTimeProvider`, `SynchronousUIDispatcher`, no sleeps):
    - `DetailsView_HasNoSupportStatusSection`: load `ConversationDetailsView.axaml` text (same approach existing axaml tests in that project use; if none, read the file from the repo path) and assert it contains none of `OmnichannelStatusHeader`, `OmnichannelStatusOpen`, `OmnichannelStatusPending`, `OmnichannelStatusResolved`, `ActiveOmnichannelStateText`, `SetOmnichannelState`.
    - `ResxKeys_AreGoneInBothCultures`: neither `Strings.resx` nor `Strings.en.resx` contains the four key names; `LocalizationService` has no property with those names (compare `typeof(LocalizationService).GetProperty(...)` null; test code may use reflection, product code may not).
    - `WorkspaceViewModel_HasNoStatusCommandsOrText`: `typeof(WorkspaceViewModel)` has no public member whose name starts with `SetOmnichannelState` or equals `ActiveOmnichannelStateText`.
    - `LegacyCachedRoomPayload_WithOmniState_StillDeserializes`: deserialize a `ConversationRoomItem` JSON that contains `"OmniState":2` using the same source-generated context the local store uses (find it from `LocalStoreSchema` usage; use the real context type) and assert it succeeds and the other fields round-trip.
    - `FormerlyPendingAndResolvedConversations_StillAppearAndAreSelectable`: a `ShowcaseWorkspaceSession`-backed (or substitute-session-backed, as in `OmnichannelDetailsAndToolbarTests.cs:335-365`) conversation list that previously carried `Pending`/`Resolved` shows both rooms in `vm.Conversations` after `SwitchSectionCommand(WorkspaceSection.Omnichannel)`; since `ChannelState` is gone, the test feeds the rooms via `OmnichannelConversationChanged` and asserts `vm.Conversations` contains them (identical to `OmnichannelConversationChanged_NewRoom_AppearsInOmnichannelSection`).
12. Update or delete existing tests that referenced removed members. Server/host: `OmnichannelServiceTests.cs:68,712,757-762` (delete the `SetStateAsync` tests or the state part of them), `OmnichannelDeferredSessionAdoptionIntegrationTests.cs:149-160,306-307` (delete the two `SetConversationState_*` tests), `PostgresOmnichannelStoreIntegrationTests.cs:516-527` (delete the cross-org `SetConversationStateAsync` assertions; where a test only needs a row in `Pending`/`Resolved`, seed with raw `UPDATE omni_conversation SET state = N WHERE organization_id = ...` through the existing `ExecAsync`), `InboxQueryStoreIntegrationTests.cs:604` and `RoutingStoreIntegrationTests.cs:237` (replace the store call with the same raw `UPDATE`, org-scoped), `tests/server/Nx.Host.Tests/OmnichannelWebSocketIntegrationTests.cs:981,1097-1104` (delete the `SetConversationState` forbidden/ok/invalid calls and any opcode lists that include `0x401A`), `SqlTenantIsolationGuardTests.cs:80`. Client/app (list found on master): `OmnichannelDetailsAndToolbarTests.cs:305-324` (delete `SetOmnichannelStateResolvedCommand_UpdatesActiveRoomState`) and `:356` (drop `ChannelState = ...`); `OmnichannelTagsWiringTests.cs:96,146` (drop the `ConversationState.Open` argument/property); `Session/ChannelRoomStateBehaviourTests.cs:122-255` (delete the `SetOmnichannelState_*` tests and any assertions on `room.ChannelState`; keep the other tests of that class); `Session/SessionTestDoubles.cs:369` and `SocketWorkspaceOmnichannelTests.cs:55,645` (drop the state argument/assertion, keep the rest of the assertions); `SettingsViewModelTests.cs:761-766` (delete the stub member). Do not weaken any other assertion.
13. If `tests/server/Nx.Server.TestDoubles/InMemoryOmnichannelStore.cs` backs a test that exercises inbound-after-Pending or Resolved, make its inbound update reopen from any non-`Open` state with the same semantics as Task 3; otherwise leave it.

## Constraints

- Skills: `omnichannel` (conversation states, routing, load rules), `avalonia-client` (compiled bindings, no reflection in product code, ViewModels without Avalonia types), `csharp-aot`, `do-not-do`, `review-gates`, `testing`, `chat-domain` only for `client_msg_id` semantics (untouched).
- Contract deletion limited to `SetConversationState`/`0x401A`; no other contract edited; no new packet; `WireProtocol.Version` unchanged; the golden manifest only loses the `0x401A` line.
- No schema change and no migration (prompt 87 squashes migrations; the `state` column stays). Do NOT write a data-fix `UPDATE` anywhere (startup, sweep or migration).
- Most plausible wrong fixes: (a) deleting `ConversationWire.State`, `ConversationQueryWire.States` or the column in the same PR (follow-up, not this one) or leaving a half-deleted chain (packet gone but handler/service/store left); (b) leaving `Pending` rows stuck and calling it "server logic unchanged"; (c) flipping all old rows to `Open` in bulk; (d) raising an architecture cap or adding the removed commands back as private no-ops; (e) hiding the card with `IsVisible=false` and leaving the commands and resx keys; (f) removing only the `vi` resx keys and forgetting `Strings.en.resx`.
- SQL touched keeps `organization_id = $1` in the `WHERE`, one standalone statement, enum values only through `SqlEnumValues`.
- `WorkspaceViewModel.cs` and `WorkspaceViewModel.Omnichannel.cs` must end smaller than before; `WorkspaceViewModel.Timeline.cs` must not be edited.
- No message text, names, phones in logs. No new dependencies.

## Definition of done

- [ ] `ConversationDetailsView.axaml` contains none of the strings `OmnichannelStatus`, `ActiveOmnichannelStateText`, `SetOmnichannelState` (asserted by `DetailsView_HasNoSupportStatusSection`).
- [ ] `git grep -n -E "OmnichannelStatus(Header|Open|Pending|Resolved)|SetOmnichannelState|ActiveOmnichannelStateText|ApplyOmnichannelStateAsync|SetConversationStateAsync" -- app client ui wasm tests/app tests/client` is empty. `git grep -n -E "SetConversationState|SetStateAsync|ToDomainState|0x401A" -- contracts server app client ui tests` is empty (the opcode number also absent from the manifest).
- [ ] `git grep -n -E "ChannelState|OmniState" -- app client ui tests/app` is empty.
- [ ] `Strings.resx` and `Strings.en.resx` each lost exactly the four keys; no other key changed; `LocalizationService.Strings.cs` lost exactly four properties.
- [ ] `ApplyInboundMessage_PendingConversation_Reopens` passes: a conversation with `state = 2` that receives a customer message has `State == ConversationState.Open` afterwards; `ApplyInboundMessage_ResolvedConversation_Reopens` still passes; the assigned-pending test shows the assignee list unchanged; the cross-organization test shows organization B's row unchanged.
- [ ] The routing test shows a formerly-`Pending` unassigned conversation, after one customer message, is returned by `ListQueuedConversations`, assigned by the routing pass, and counted in that agent's `AgentLoad` (Open count +1).
- [ ] `LegacyCachedRoomPayload_WithOmniState_StillDeserializes` passes (no cache schema bump).
- [ ] `WorkspaceViewModelStructureTests` passes with every cap lowered to the new measured value; `MeasuredRelayCommands == 50`; no value is higher than on master.
- [ ] The characterization test of Task A2 passes before (commit A) and after (final tree) unchanged, proving the rest of the side panel did not change.
- [ ] `tests/contracts/Nx.Contracts.Tests` passes; the only diff in `wire-manifest.v1.txt` is the deletion of the `0x401A` line (no other line changed or reordered); `ConversationWire`, `ConversationQueryWire` and `ConversationState` are byte-identical to master.
- [ ] After the change a client sending a packet with opcode `0x401A` gets the same result as for any unregistered opcode (assert in `OmnichannelWebSocketIntegrationTests` if an unknown-opcode helper exists there; otherwise skip this item and say so).

## Verification

Run sequentially (never `Nx.sln`, never in parallel), each with `-c Release -p:EnableSourceLink=false -p:EnableSourceControlManagerQueries=false`:

1. `dotnet build ui/Nx.UI.Components/Nx.UI.Components.csproj`
2. `dotnet build app/Nx.Shell/Nx.Shell.csproj`
3. `dotnet build client/Nx.Socket/Nx.Socket.csproj`
4. `dotnet test tests/app/Nx.UI.Tests/Nx.UI.Tests.csproj`
5. `dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj`
6. `dotnet test tests/contracts/Nx.Contracts.Tests/Nx.Contracts.Tests.csproj`
7. `dotnet build server/Nx.Host/Nx.Host.csproj`, then `dotnet test tests/server/Nx.Host.Tests/Nx.Host.Tests.csproj`, then `dotnet test tests/server/Nx.Application.Tests/Nx.Application.Tests.csproj` (Docker-gated Postgres tests run only on Ubuntu CI; run the rest locally and say which were skipped).
8. If a `tests/client/Nx.Socket.Tests` project builds the touched client interface, run it too.

## Out of scope

- Follow-up prompt (specified, not done here): delete `ConversationWire.State`, `ConversationQueryWire.States` (+ `InboxService.MaxStates`/`IsValid` check, `InboxQuerySql.cs:61` filter, `InboxQuery.States`), the `ConversationState` enum and the `omni_conversation.state` column with all `Open`-only routing/load/claim/reopen SQL (routing would then treat every conversation as open), via a schema change coordinated with the `0001_baseline.sql` squash (prompt 87). Only worth doing if the owner wants the concept gone for good.
- Any new auto-close / auto-resolve policy, snooze, "close conversation" button, or a different load measure.
- Bulk data fix of old rows; migration edits.
- Blazor portal changes (it has no such UI).
- Showcase demo content other than removing the two `ChannelState` initializers.

## Owner questions

- `WireProtocol.Version` is left at 1 because the project is unreleased; if any client build with the old `0x401A` sender is in the field, bump it (review-gates: removal is breaking). Confirm.
- Because nobody can resolve a conversation any more, an assigned conversation counts toward the agent's load forever (round-robin and load-balanced routing use the `Open` count). If agent lists grow too large, a separate prompt can add an automatic close (for example after N days without messages); not done here. Say so if you want it.
- Existing `Resolved` conversations stay `Resolved` until the customer writes again; they are still listed and claimable. Confirm that no "resolved" view is wanted for reports.

## Declared paths

- `ui/Nx.UI.Components/Views/ConversationDetailsView.axaml`
- `ui/Nx.UI.ViewModels/Workspace/WorkspaceViewModel.cs`
- `ui/Nx.UI.ViewModels/Workspace/WorkspaceViewModel.Omnichannel.cs`
- `ui/Nx.UI.Core/Abstractions/IOmnichannelWorkspaceSession.cs`
- `ui/Nx.UI.Core/Models/ConversationRoomItem.cs`
- `ui/Nx.UI.Core/Localization/LocalizationService.Strings.cs`
- `ui/Nx.UI.Core/Resources/Strings.resx`
- `ui/Nx.UI.Core/Resources/Strings.en.resx`
- `ui/Nx.UI.Showcase/ShowcaseWorkspaceSession.Omnichannel.cs`
- `ui/Nx.UI.Showcase/ShowcaseSeedCatalog.cs`
- `app/Nx.Shell/Services/SocketWorkspaceSession.Omnichannel.cs`
- `app/Nx.Shell/Services/OmnichannelModelMapper.cs`
- `client/Nx.Socket/Abstractions/IOmnichannelSocketClient.cs`
- `client/Nx.Socket/Session/SocketSession.Omnichannel.cs`
- `client/Nx.Socket/Omnichannel/ConversationSnapshot.cs`
- `contracts/Nx.Contracts.Omnichannel/C2S/SetConversationState.cs` (delete)
- `contracts/Nx.Contracts.Omnichannel/OmnichannelOpCode.cs`
- `tests/contracts/Nx.Contracts.Tests/wire-manifest.v1.txt`
- `server/Nx.Handlers/Omnichannel/OmnichannelHandlers.cs`
- `server/Nx.Handlers/Internal/OmnichannelWireMapper.cs`
- `server/Nx.Abstractions/Omnichannel/IOmnichannelService.cs`
- `server/Nx.Abstractions/Omnichannel/IConversationWorkflowService.cs`
- `server/Nx.Abstractions/Persistence/Omnichannel/IConversationStore.cs`
- `server/Nx.Application/Omnichannel/OmnichannelService.cs`
- `server/Nx.Application/Omnichannel/Conversations/ConversationWorkflowService.cs`
- `server/Nx.Infrastructure/Persistence/Omnichannel/PostgresConversationStore.cs`
- `server/Nx.Infrastructure/Persistence/Omnichannel/OmnichannelSql.cs`
- `.agents/skills/omnichannel/reference/contract-names.md` (only the `SetConversationState` row, if it lists live packets)
- `tests/architecture/Nx.Architecture.Tests/*` (only a method-count pin that fails after the deletion, lowered)
- `tests/server/Nx.Application.Tests/OmnichannelServiceTests.cs`, `OmnichannelDeferredSessionAdoptionIntegrationTests.cs`, `InboxQueryStoreIntegrationTests.cs`, `SqlTenantIsolationGuardTests.cs`
- `tests/server/Nx.Host.Tests/OmnichannelWebSocketIntegrationTests.cs`
- `tests/architecture/Nx.Architecture.Tests/WorkspaceViewModelStructureTests.cs`
- `tests/app/Nx.UI.Tests/OmnichannelDetailsAndToolbarTests.cs`
- `tests/app/Nx.UI.Tests/OmnichannelTagsWiringTests.cs`
- `tests/app/Nx.UI.Tests/Session/ChannelRoomStateBehaviourTests.cs`
- `tests/app/Nx.UI.Tests/Session/SessionTestDoubles.cs`
- `tests/app/Nx.UI.Tests/SocketWorkspaceOmnichannelTests.cs`
- `tests/app/Nx.UI.Tests/SettingsViewModelTests.cs`
- `tests/app/Nx.UI.Tests/OmnichannelSidePanelCharacterizationTests.cs` (new)
- `tests/app/Nx.UI.Tests/OmnichannelSupportStatusRemovedTests.cs` (new)
- `tests/server/Nx.Application.Tests/PostgresOmnichannelStoreIntegrationTests.cs`
- `tests/server/Nx.Application.Tests/RoutingStoreIntegrationTests.cs`
- `tests/server/Nx.Server.TestDoubles/InMemoryOmnichannelStore.cs`
