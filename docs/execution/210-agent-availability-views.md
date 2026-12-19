# 210 — Show agent availability in the omnichannel inbox: own status control and supervisor team panel

> **Coordinator decisions (binding):**
> - Dev phase: no wire, server, contract or migration change. `WireProtocol.Version` stays `1`.
> - Never rebase: merge `origin/master` into the branch. Branch name: `feat/210-agent-availability-views`. Starts only after prompt 209 is merged (it consumes `WorkspaceViewModel.AgentStatus` and `AgentAvailabilityViewModel`).
> - #211: no new partial on `WorkspaceViewModel`/`SocketWorkspaceSession`, no raised budget. This prompt touches neither file.
> - The executor has no Docker; none of the commands below needs it. Never skip/weaken a test. Never write "Org" (write "Organization"). No `Nx`/`Core`/`Admin` affix on new type names.
> - Out of scope: `DeliveryState`/`PartiallySent`, local-store `RemoveRoomAsync`.

> **Type:** feat
> **Scope:** `ui/components` (one view + host edit), `ui/core` (localization), headless test
> **Depends on:** 209
> **Declared paths:**
> - `ui/Nx.UI.Components/Views/AgentAvailabilityPanelView.axaml`
> - `ui/Nx.UI.Components/Views/AgentAvailabilityPanelView.axaml.cs`
> - `ui/Nx.UI.Components/Views/ConversationListView.axaml`
> - `ui/Nx.UI.Core/Resources/Strings.resx`
> - `ui/Nx.UI.Core/Resources/Strings.en.resx`
> - `ui/Nx.UI.Core/Localization/LocalizationService.Strings.cs`
> - `tests/app/Nx.UI.Tests/AgentAvailabilityPanelViewTests.cs`

## Context

Prompt 209 added `AgentAvailabilityViewModel` (own status with optimistic set, team list for holders of `omnichannel.conversation.assign`, live push, reconnect resync) and exposed it as `WorkspaceViewModel.AgentStatus`. Nothing renders it yet. This prompt adds one compact panel at the top of the omnichannel conversation list: for every agent a two-option status control (Available / Away) with an "Offline" hint, and, for supervisors, a team list with status dot, online/offline text and the unreplied count. Strings come from the shared resx files (`vi-VN` default, `en-US`), all bindings are compiled, and the panel needs no converters because 209 exposes boolean flags.

## Findings

- Verified (from 209, re-check after it merged): `WorkspaceViewModel.AgentStatus` is `AgentAvailabilityViewModel` with `IsSupported`, `CanUse`, `CanViewTeam`, `IsOwnAvailable`, `IsOwnAway`, `IsOwnLocked`, `CanChangeOwn`, `IsBusy`, `LastFailure` (`AgentAvailabilityFailure { None, Forbidden, Failed }`), `Team` (rows with `DisplayName`, `HasName`, `IsOnline`, `Unreplied`, `IsSelf`, `IsAvailable`, `IsAway`, `IsLocked`), `AvailableCount`, `AwayCount`, `LockedCount`, commands `StartCommand`, `SetAvailableCommand`, `SetAwayCommand`. If any name differs, use 209's actual name and note it in the PR body.
- Verified: there is no `Offline` enum value; offline is `IsOnline == false` (`contracts/Nx.Contracts.Omnichannel/Routing/AgentAvailabilityWire.cs:26-28`). A `Locked` agent cannot self-change (server `Forbidden`), so the control is disabled and shows a "locked by a manager" line.
- Verified: host is `ui/Nx.UI.Components/Views/ConversationListView.axaml` (`x:DataType="vm:WorkspaceViewModel"` at `:6`). Its lower region is `<Grid Grid.Row="2" RowDefinitions="Auto,Auto,*">` (`:364`) whose row 0 is the manager notice `Border` visible when `HasChannelAccountNotice` and `IsOmnichannelSection` (`:366-381`), row 1 the strangers button (`:384`), row 2 the list (`:453`). The omnichannel flag is `IsOmnichannelSection` (`:374`).
- Verified: views reach localization through `{Binding L.<Key>}` on the workspace VM (`ConversationListView.axaml:26`, `WorkspaceViewModel.cs:265`); keys are `Strings.resx`/`Strings.en.resx` entries plus a typed property in `ui/Nx.UI.Core/Localization/LocalizationService.Strings.cs` (e.g. `OverseeAccessDenied` at `:1432-1433`, resx `OverseeBannerText` at `Strings.resx:384`). A nested control must bind `L` through the workspace, so the panel is declared with `x:DataType="vm:WorkspaceViewModel"` and uses `{Binding AgentStatus.<Prop>}` and `{Binding L.<Key>}` (no second DataContext, so no ancestor-binding tricks).
- Verified: theme resources used by the neighbouring banner: `Nx.OverseeBannerBg`, `Nx.OverseeBannerBorder`, `Nx.TextPrimary`, `Nx.TextMuted`, `Nx.Accent` (`ConversationListView.axaml:24,367-369`); pick existing dynamic resources only, add no new theme dictionary.
- Verified: headless view tests exist (`tests/app/Nx.UI.Tests/HeadlessWorkspaceViewTests.cs`, `HeadlessCollection.cs`) and `SynchronousUIDispatcher` is in `ui/Nx.UI.Showcase/Fakes/`.
- Suspected: the executor must choose between showing `Strings.resx` Vietnamese diacritics inline in the XML (the file is UTF-8) — follow the neighbouring entries in the same file for encoding and entry shape; confirm by reading 10 lines around `OverseeBannerText` in both resx files.

## Tasks

1. Strings (add the same keys to `Strings.resx` Vietnamese and `Strings.en.resx` English, in the file's existing order style, and a typed `/// <summary>` property for each in `LocalizationService.Strings.cs`): `AgentAvailabilityTitle` ("Trạng thái nhận khách" / "Receiving status"), `AgentAvailabilityAvailable` ("Sẵn sàng" / "Available"), `AgentAvailabilityAway` ("Tạm vắng" / "Away"), `AgentAvailabilityLocked` ("Bị khóa" / "Locked"), `AgentAvailabilityOffline` ("Ngoại tuyến" / "Offline"), `AgentAvailabilityOnline` ("Trực tuyến" / "Online"), `AgentAvailabilityLockedByManager` ("Quản lý đã khóa nhận khách. Liên hệ quản lý để mở lại." / "A manager locked your receiving status. Ask a manager to unlock it."), `AgentAvailabilityForbidden` ("Bạn không được phép đổi trạng thái này." / "You are not allowed to change this status."), `AgentAvailabilityFailed` ("Không đổi được trạng thái. Thử lại." / "Could not change the status. Try again."), `AgentAvailabilityTeamTitle` ("Đội ngũ" / "Team"), `AgentAvailabilityUnreplied` ("Chưa trả lời" / "Unreplied"), `AgentAvailabilityUnknownMember` ("Thành viên không rõ tên" / "Unnamed member"). The three counts are shown as three small `TextBlock`s (`AvailableCount`, `AwayCount`, `LockedCount`) each preceded by the matching label key above (no composite format string). Never write "Org" in a key or text.
2. `AgentAvailabilityPanelView.axaml` + `.axaml.cs` (new `UserControl`, `x:DataType="vm:WorkspaceViewModel"`, namespace like `ConversationListView`; `x:Class` matches the code-behind; header comment-free beyond the 2-line licence in the `.cs`): a `Border` with `IsVisible="{Binding AgentStatus.CanUse}"` containing (a) a header row: title text (`L.AgentAvailabilityTitle`) and, right-aligned, a status dot + text for the caller — three mutually exclusive `TextBlock`s bound to `AgentStatus.IsOwnAvailable` / `IsOwnAway` / `IsOwnLocked` showing `L.AgentAvailabilityAvailable`/`Away`/`Locked`; (b) two `ToggleButton`s or `RadioButton`s ("Available" / "Away") with `IsChecked="{Binding AgentStatus.IsOwnAvailable, Mode=OneWay}"` / `IsOwnAway`, `Command="{Binding AgentStatus.SetAvailableCommand}"` / `SetAwayCommand`, `IsEnabled="{Binding AgentStatus.CanChangeOwn}"`, `AutomationProperties.Name` equal to the localized label; (c) a one-line `TextBlock` shown when `AgentStatus.IsOwnLocked` with `L.AgentAvailabilityLockedByManager`, and a failure line: two `TextBlock`s bound to `AgentStatus.LastFailure` through boolean flags — since 209 exposes only the enum, add NO converter: use `IsVisible="{Binding AgentStatus.LastFailure, Converter={x:Static ObjectConverters.Equal}, ConverterParameter={x:Static vm:AgentAvailabilityFailure.Forbidden}}"` style bindings (Avalonia built-in `ObjectConverters.Equal`, compiled-binding safe); (d) the supervisor block, `IsVisible="{Binding AgentStatus.CanViewTeam}"`: title `L.AgentAvailabilityTeamTitle`, the three counts, and an `ItemsControl` over `AgentStatus.Team` with a `DataTemplate x:DataType="vm:AgentAvailabilityRowViewModel"` showing `DisplayName` (when `!HasName` show `L.AgentAvailabilityUnknownMember`: two `TextBlock`s with `IsVisible="{Binding HasName}"` / `"{Binding !HasName}"`; if `L` is not reachable from the item template with a compiled binding, bind it through a named element of the panel, never `ReflectionBinding`), the online/offline text, and `Unreplied` (hidden when 0). The team list is a plain `ItemsControl` with a `MaxHeight` of 160 in a `ScrollViewer`; team sizes are small. Use only existing `Nx.*` dynamic resources. Code-behind: only `InitializeComponent()` and an `OnAttachedToVisualTree` override that, when `DataContext is WorkspaceViewModel workspace`, runs `workspace.AgentStatus.StartCommand.Execute(null)`; no other logic, no `Dispatcher.UIThread`.
3. `ConversationListView.axaml`: inside the `Grid Grid.Row="2"` add the panel without disturbing row indices: change `RowDefinitions="Auto,Auto,*"` to `RowDefinitions="Auto,Auto,Auto,*"`, shift the existing row-1 strangers button to row 2 and the list to row 3 (update every `Grid.Row` in that grid and any `Grid.Row` of its direct children), and insert `<views:AgentAvailabilityPanelView Grid.Row="0" IsVisible="{Binding IsOmnichannelSection}" />` (add the `xmlns:views` mapping only if the file lacks one) with the manager notice staying at row 1. The panel must not be created for the internal-chat section (`IsVisible` false means `OnAttachedToVisualTree` still fires, so guard `StartCommand` itself: it is idempotent and returns when `!CanUse`, so this is safe).
4. `tests/app/Nx.UI.Tests/AgentAvailabilityPanelViewTests.cs` (headless, model on `HeadlessWorkspaceViewTests.cs`, a fake `IAgentAvailabilityClient` and `Substitute.For<IWorkspaceSession>()` with permissions `Read` only, then `Read+Assign`): `Panel_Hidden_WhenSessionHasNoClient`; `Panel_ShowsOwnStatusAndOffersTwoChoices` (the Available `ToggleButton`/`RadioButton` is checked, Away is not, both enabled); `Panel_Locked_DisablesChoicesAndShowsLockedText` (`IsEnabled == false` on both, the locked `TextBlock` visible with the vi-VN string); `Panel_ClickAway_CallsClientOnceWithAway`; `Panel_TeamHidden_WithoutAssignPermission` (no team `ItemsControl` rows realised); `Panel_TeamShown_ForAssignHolder_WithRowsAndCounts`; `Panel_Strings_ResolveInBothCultures` (every new key is non-empty and different from its key name for `vi-VN` and `en-US`; `LocalizationService` culture switch as in existing localization tests — search `tests/app/Nx.UI.Tests` for `LocaleChanged`/`SetCulture`). No `Task.Delay`/`SpinWait`: pump with `Dispatcher.UIThread.RunJobs()` as in `HeadlessChatSearchFlowTests.Pump()`.
5. Run the Verification commands and a localization parity check: for the 12 new keys `git diff --stat` shows the same key set added to both resx files (paste `git diff -U0 -- ui/Nx.UI.Core/Resources | grep -c '^+  <data name="AgentAvailability'` twice, expected 12 per file or the number you ended with, equal for both).

## Constraints

- Follow `avalonia-client` (compiled bindings, `x:DataType` everywhere, no `ReflectionBinding`, no view locator, mobile-friendly: the panel must fit a 360 px wide column, so no fixed widths above 320), `csharp-aot`, `testing`, `review-gates`, `do-not-do`. Vietnamese is the default culture; every string visible to the user comes from resx, none is hard-coded in AXAML or code-behind.
- Accessibility: every interactive control has `AutomationProperties.Name`; the status dot is never the only carrier of state (text accompanies it).
- Wrong fix 1: calling `StartCommand` from `WorkspaceViewModel` or editing it (it is at its pin); the view starts it. Wrong fix 2: hiding the team list only with `Opacity`/`IsEnabled` (use `IsVisible`). Wrong fix 3: adding an `Offline` button — the server has no such state; offline is a read-only indicator. Wrong fix 4: new theme brushes or converter classes for four booleans.
- Stay strictly inside `Declared paths`; any required edit outside them (including 209's VM) is a blocker issue, not an ad-hoc change.

## Definition of done

- [ ] With a session whose `AgentAvailabilityClient` is `null` the panel is not visible (`AgentAvailabilityPanelView.IsVisible`/`Border.IsVisible == false`); with `Read` permission and an `Available` caller row it is visible, shows `L.AgentAvailabilityAvailable` ("Sẵn sàng" in vi-VN) and the Available toggle is checked while Away is not.
- [ ] Clicking the Away control invokes `SetAwayCommand` exactly once and the fake client receives `AgentAvailability.Away` once (`Panel_ClickAway_CallsClientOnceWithAway`).
- [ ] A `Locked` caller sees both controls disabled and the text "Quản lý đã khóa nhận khách. Liên hệ quản lý để mở lại." (en-US: "A manager locked your receiving status. Ask a manager to unlock it.").
- [ ] A member with only `omnichannel.conversation.read` sees no team block even when the list returns teammates; with `omnichannel.conversation.assign` the block lists every teammate row and the three counts equal the VM's `AvailableCount`/`AwayCount`/`LockedCount`.
- [ ] Every new key exists in `Strings.resx`, `Strings.en.resx` and `LocalizationService.Strings.cs` (equal key sets; `Panel_Strings_ResolveInBothCultures` passes); `git grep -n "Org" -- ui/Nx.UI.Core/Resources` adds no line.
- [ ] `ConversationListView` still builds with compiled bindings and every existing `HeadlessWorkspaceViewTests` test still passes; no `Grid.Row` collision remains in the edited grid.
- [ ] All Verification commands exit `0` with `0 Warning(s), 0 Error(s)`.

## Verification

```pwsh
# Run sequentially, never in parallel, target .csproj directly:
dotnet build ui/Nx.UI.Core/Nx.UI.Core.csproj -c Release
dotnet build ui/Nx.UI.Components/Nx.UI.Components.csproj -c Release
dotnet test tests/app/Nx.UI.Tests/Nx.UI.Tests.csproj -c Release --verbosity minimal
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
```

## Out of scope

- Changing `AgentAvailabilityViewModel` or `WorkspaceViewModel` (209), the Showcase demo, mobile-specific navigation of the panel, and any desktop notification about availability.
- Setting another agent's status, locking an agent, an "Offline" choice, auto-away on idle.
- Narrowing the server audience of availability events (separate server prompt) and the Blazor admin portal.
- `DeliveryState`/`PartiallySent` and local-store `RemoveRoomAsync` work.
