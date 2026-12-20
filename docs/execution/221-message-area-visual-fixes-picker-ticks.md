# 221 — Fix message-area visuals: horizontal reaction picker, drawn delivery ticks

> **Type:** fix
> **Scope:** `ui/components` (message timeline), `ui/viewmodels` (delivery tick kind), client-only
> **Depends on:** none
> **Declared paths:**
> - `ui/Nx.UI.Components/Controls/ReactionPickerControl.axaml`
> - `ui/Nx.UI.Components/Controls/ReactionPickerControl.axaml.cs`
> - `ui/Nx.UI.Components/Controls/DeliveryTickIconControl.axaml`
> - `ui/Nx.UI.Components/Controls/DeliveryTickIconControl.axaml.cs`
> - `ui/Nx.UI.Components/Themes/Icons.axaml`
> - `ui/Nx.UI.Components/Views/ConversationTimelineView.axaml`
> - `ui/Nx.UI.ViewModels/Timeline/DeliveryTickKind.cs`
> - `ui/Nx.UI.ViewModels/Timeline/MessageEntryViewModel.cs`
> - `ui/Nx.UI.ViewModels/Timeline/TimelineEntryProjector.cs`
> - `tests/app/Nx.UI.Tests/ZaloReactionPickerTests.cs`
> - `tests/app/Nx.UI.Tests/DeliveryTickIconTests.cs`
> - `tests/architecture/Nx.Architecture.Tests/MessageAreaVisualStructureTests.cs`

## Context

Owner feedback (screenshots 6-8) on the Avalonia chat client: (1) the six-reaction Zalo picker opens as a vertical column and (2) the delivery ticks look like two uneven separate checks. This is client-only: no contract, server, migration or localization-resource change (`AGENTS.md` Clients; `WireProtocol.Version` untouched). The orange border around internal notes (`GHI CHÚ NỘI BỘ`) is intentional (private-note marker) and must not be touched.

## Findings

- Verified: the picker is a `MenuFlyout` with six hand-written `MenuItem`s, which Avalonia lays out as a vertical menu — `ui/Nx.UI.Components/Views/ConversationTimelineView.axaml:659-680` (incoming bubble) and `:1080-1100` (outgoing bubble); the two copies are byte-for-byte equivalent apart from indentation, `Placement="TopEdgeAlignedRight"`, no collision handling.
- Verified: picker data is `MessageEntryViewModel.ReactionChoices` (`IReadOnlyList<ReactionChoiceViewModel>`, `Emoji`, `Command`, `AccessibleName`) — `ui/Nx.UI.ViewModels/Timeline/MessageEntryViewModel.cs:187`; existing picker tests assert six choices in contract order — `tests/app/Nx.UI.Tests/ZaloReactionPickerTests.cs:36-48`.
- Verified: delivery state is a plain text glyph, not an icon: `FormatDeliveryGlyph` returns `"✓"`/`"✓✓"`/`"!"` (`ui/Nx.UI.ViewModels/Timeline/TimelineEntryProjector.cs:345-355`) and `FormatBottomDeliveryLabel` prefixes the pill text with `"✓✓ "`/`"✓ "`/`"! "` (`:357-365`). Rendered via `TextBlock` in the bubble footer (`ConversationTimelineView.axaml:1035`) and the pill (`:1113-1123`). Two U+2713 characters in a bold system font fallback is exactly the uneven look in screenshot 7.
- Verified: no double-check geometry exists; `ui/Nx.UI.Components/Themes/Icons.axaml:21` only has the single `Nx.Icon.Check` (`M9 16.17L4.83 12l-1.42 1.41L9 19 21 7l-1.41-1.41z`), used by unrelated views (modals, details) that must keep their look.

## Tasks

1. **Delivery icons (single source of truth).** In `ui/Nx.UI.Components/Themes/Icons.axaml` add two new `StreamGeometry` resources, `Nx.Icon.DeliverySent` (single check) and `Nx.Icon.DeliveryDouble` (double check), drawn on the same 24x24 grid as the other icons: both checks use one identical check sub-shape (same stroke thickness, same height), and in the double icon the second check is the first translated right so the two overlap/join like the Zalo reference (screenshot 8). Leave `Nx.Icon.Check` untouched.
2. Add `ui/Nx.UI.ViewModels/Timeline/DeliveryTickKind.cs` (`public enum DeliveryTickKind { None, Sent, Delivered, Alert }`). In `MessageEntryViewModel.cs` add optional trailing ctor parameters `DeliveryTickKind deliveryTick = DeliveryTickKind.None` and `DeliveryTickKind bottomDeliveryTick = DeliveryTickKind.None` exposing `DeliveryTick` and `BottomDeliveryTick`. Keep `DeliveryGlyph` as the accessible/plain-text fallback.
3. In `TimelineEntryProjector.cs` map `MessageDeliveryState` to the kind (`Sent`->`Sent`, `Seen`->`Delivered`, `Failed`/`PartiallySent`->`Alert`, default `Sent`, non-mine ->`None`) and make `FormatBottomDeliveryLabel` return the label WITHOUT the leading `"✓✓ "`/`"✓ "`/`"! "` text prefix (the icon now carries it); pass both kinds to the ctor at the existing construction site (`:149`, `:191-192`, `:317`).
4. Create `Controls/DeliveryTickIconControl.axaml(.cs)` (pattern: `LabelTagIconControl`): a `UserControl` with a `Kind` `StyledProperty<DeliveryTickKind>` rendering one `PathIcon` bound to `Nx.Icon.DeliverySent` / `Nx.Icon.DeliveryDouble` / `Nx.Icon.Warning`-equivalent already used for alerts (reuse an existing alert geometry; do not add a third check shape), hidden for `None`. Replace `TextBlock Text="{Binding DeliveryGlyph}"` (`ConversationTimelineView.axaml:1035`) and the pill's `TextBlock` (`:1119`) with a `Grid`/`StackPanel Orientation="Horizontal" Spacing="4"` of `DeliveryTickIconControl` (size 14x14 in the pill, 12x12 in the bubble footer) + the label `TextBlock`.
5. **Reaction picker.** Create `Controls/ReactionPickerControl.axaml(.cs)`: `x:DataType="tl:MessageEntryViewModel"`, the 24x24 round trigger `Button` currently at `ConversationTimelineView.axaml:645-686` and `:1066-1108` (same `IsVisible`/`IsEnabled`/`AutomationProperties.Name` bindings, `PathIcon Nx.Icon.ThumbUp`) with a `Button.Flyout` = `Flyout` (`Placement="TopEdgeAlignedRight"`, `FlyoutPresenterTheme="{DynamicResource Nx.FlyoutPresenter.Flush}"`, `ShowMode`/default dismiss) whose content is a rounded `Border` (`Nx.SurfaceRaised`, `Nx.BorderStrong`) containing an `ItemsControl x:Name="ReactionChoicesList"` bound to `ReactionChoices` with `ItemsPanel` = `StackPanel Orientation="Horizontal" Spacing="2"` and an item template of one `Button` (`Content=Emoji`, `Command`, `AutomationProperties.Name=AccessibleName`, 32x32, FontSize 20, Transparent, hover `Nx.SurfaceHover`). Set `Flyout.PlacementConstraintAdjustment="SlideX,FlipY"` (verify the exact `PopupPositioning` flag names against the Avalonia 12 package in use before writing) so it slides inside the window instead of clipping at the edge. Replace both `MenuFlyout` blocks in `ConversationTimelineView.axaml` with `<controls:ReactionPickerControl ... />` (keep `HorizontalAlignment`, `VerticalAlignment`, `Margin="0,0,6,-9"` on the control).
6. **Tests** (all headless where noted, `[Collection("Headless")]`, copy the harness from `ZaloReactionPickerTests.cs` / `HeadlessWorkspaceViewTests.cs:480`):
   - `ZaloReactionPickerTests.PickerControl_ChoicesPanelIsHorizontal` — instantiate `ReactionPickerControl` with an entry from the existing `WithEntryAsync` helper, open its flyout (`FlyoutBase.ShowAttachedFlyout`/`Button.Flyout.ShowAt`), find `ReactionChoicesList`, assert `ItemsPanel` template produces a `StackPanel` with `Orientation.Horizontal` and 6 buttons whose `Content` equals the six emojis in contract order; and `PickerControl_PlacementKeepsInsideWindow` asserting the flyout's `PlacementConstraintAdjustment` includes the slide flag.
   - `DeliveryTickIconTests.DeliveredAndSentIcons_ShareCheckGeometry` — parse `Nx.Icon.DeliverySent` and `Nx.Icon.DeliveryDouble` from `Icons.axaml` via the application resources; assert equal `Bounds.Height`, `Double.Bounds.Width > Sent.Bounds.Width`, and `Double` has exactly two closed figures each equal in size to the `Sent` figure. `DeliveryTickIconTests.Projector_MapsStatesToTickKinds` — Seen->`Delivered`, Sent->`Sent`, Failed->`Alert`, non-mine->`None`; pill text no longer starts with `✓` or `!`. `DeliveryTickIconTests.TimelineView_UsesSharedTickControlForPillAndFooter` — load `ConversationTimelineView` and assert no `TextBlock` in the delivery pill/footer binds `DeliveryGlyph`, and `DeliveryTickIconControl` instances exist.
   - Architecture `MessageAreaVisualStructureTests` (source-text structural tests, no line counts): `ConversationTimelineView.axaml` contains no `MenuFlyout` and no `ReactionChoices[`; exactly two `ReactionPickerControl` usages; no `Text="{Binding DeliveryGlyph}"`; `TimelineEntryProjector.cs` contains no `"✓"` string literal; `Icons.axaml` defines `Nx.Icon.DeliverySent` and `Nx.Icon.DeliveryDouble` exactly once.

## Constraints

- Skills: `avalonia-client`, `csharp-aot`, `testing`, `do-not-do`, `review-gates`. 2-line PPN Systems Apache-2.0 header on every new `.cs`, explicit types (no `var`), `this.` on instance members, no `Nx`/`Avalonia`-prefixed type names, no reflection; compiled bindings with `x:DataType` on every new AXAML.
- Wrong fix 1: swapping the `MenuFlyout` for a different vertical `MenuFlyout` or restyling `MenuItem` padding — `MenuFlyout` always lays out vertically; use a plain `Flyout` with a horizontal panel.
- Wrong fix 2: replacing the glyph with a different Unicode string (e.g. `✔✔`) — font-fallback unevenness returns; icon must be vector geometry.
- Wrong fix 3: editing `Nx.Icon.Check` — other views depend on it.
- No new localization keys, no `.resx` edits; no line-count assertions.
- Stay strictly inside `Declared paths`; any required edit outside them is a blocker issue.

## Definition of done

- [ ] The six-reaction picker flyout contains a `StackPanel` with `Orientation == Horizontal` holding six buttons in order `👍 ❤️ 😆 😮 😭 😡`; verified by `ZaloReactionPickerTests.PickerControl_ChoicesPanelIsHorizontal`.
- [ ] `ConversationTimelineView.axaml` has zero `MenuFlyout` and zero `ReactionChoices[` occurrences; both bubbles use `ReactionPickerControl` (arch test).
- [ ] Delivered pill and footer render `DeliveryTickIconControl` with `Nx.Icon.DeliveryDouble`; sent renders `Nx.Icon.DeliverySent`; both icons have equal height and the double one is wider; `DeliveryGlyph` is no longer bound in any view (`DeliveryTickIconTests`).
- [ ] `BottomDeliveryPillText` for `Seen` equals the bare `DeliveryPillSeenLabel` text (no `✓` prefix).
- [ ] Internal-note orange border in `ConversationTimelineView.axaml` is unchanged (`git diff` shows no hunk in `InternalNoteTemplate`).
- [ ] All Verification commands exit `0` with `0 Warning(s), 0 Error(s)`.

## Verification

```pwsh
# Run sequentially — never in parallel:
dotnet build ui/Nx.UI.ViewModels/Nx.UI.ViewModels.csproj -c Release
dotnet build ui/Nx.UI.Components/Nx.UI.Components.csproj -c Release
dotnet test tests/app/Nx.UI.Tests/Nx.UI.Tests.csproj -c Release --verbosity minimal
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
```

## Out of scope

- The orange internal-note border (intentional; owner confirmed it marks private notes — mention in the PR description, do not change).
- The conversation-list "Phân loại" dropdown border/focus style (shot5 shows no yellow border; clarify with owner first).
- Screenshot-block feature and notification-placement items from the same feedback batch (separate prompts); in-conversation search scoping.
- Changing `Nx.Icon.Check` or other icons; contracts, server, migrations, localization resources, `WireProtocol.Version`.
- Any line-count pin or cap.
