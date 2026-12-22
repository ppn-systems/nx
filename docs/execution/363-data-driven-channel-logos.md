# 363 — Channel logos and badges come from the presentation table

> **Type:** refactor
> **Scope:** `ui/channels`
> **Depends on:** none
> **Declared paths:**
> - `ui/Nx.UI.Core/Channels/*`
> - `ui/Nx.UI.Core/Models/ConversationRoomItem.cs`
> - `ui/Nx.UI.Core/Models/ZaloReactionCatalog.cs`
> - `ui/Nx.UI.Core/Models/ReactionCatalog.cs`
> - `ui/Nx.UI.ViewModels/Workspace/WorkspaceViewModel.cs`
> - `ui/Nx.UI.Components/Controls/*`
> - `ui/Nx.UI.Components/Media/ChannelLogoAssets.cs`
> - `ui/Nx.UI.Components/Views/ConversationDetailsView.axaml`
> - `ui/Nx.UI.Components/Views/ConversationTimelineView.axaml`
> - `ui/Nx.UI.Showcase/ShowcaseSeedCatalog.cs`
> - `tests/app/Nx.UI.Tests/**`
> - `tests/architecture/Nx.Architecture.Tests/ClientChannelKindGuardTests.cs`
> - `tests/architecture/Nx.Architecture.Tests/ChannelKindProductionGuardTests.cs`

## Context

The client already has one presentation table per platform, but logos bypass it: the workspace view model has one boolean per platform, two views have one image block per platform, and the avatar badge compares letters. A new platform would need edits in five places. The table must be the only one.

## Findings

- Verified: `WorkspaceViewModel.cs` sets `ActiveRoomHasZaloIdentity` and `ActiveRoomHasFacebookIdentity` from `ExternalChannel` or from words inside `LinkedChannelsSummary`. `ConversationDetailsView.axaml` and `ConversationTimelineView.axaml` bind one image block to each.
- Verified: `ConversationRoomItem.LinkedChannelsSummary` is assigned only in `ShowcaseSeedCatalog.cs`. With a real server it is always empty, so `DetailsLinkedChannels` shows nothing. It is demo-only code.
- Verified: `AvatarBadgeControl.UpdateChannelBadge` compares the badge text with `Z`, `M` and `F` to choose logo, corner radius and brush. No row has the badge `F`.
- Verified: `ClientChannelKindGuardTests` and `ChannelKindProductionGuardTests` exempt `WorkspaceViewModel.cs` as "follow-up debt" for these flags.
- Verified: `ZaloReactionCatalog` is also the palette of internal chat (`ChannelPresentationTable.InternalReactions`), so its name is wrong.
- Suspected: other views may bind `ChannelBadgeText`. Search before changing the control.

## Tasks

1. Extend the `ChannelPresentation` row with `LogoAsset` (asset URI string), `BadgeBrushKey` and `HasSquareLogo`. Fill both rows with today's values. Add `ChannelPresentationTable.ForBadge(string badgeText)`, returning `Neutral` for an unknown text.
2. `ChannelLogoAssets` exposes one cached `TryGet(string assetUri)` and names no platform.
3. Add `ChannelLogoControl` in `ui/Nx.UI.Components/Controls` with a `BadgeText` property; it shows the row's logo with the right shape and is hidden for `Neutral`. Use it in both views in place of the per-platform blocks, with the same sizes (20 and 15). Use the table in `AvatarBadgeControl` too, and drop the letter comparisons.
4. Delete `ActiveRoomHasZaloIdentity`, `ActiveRoomHasFacebookIdentity` and `LinkedChannelsSummary`. `DetailsLinkedChannels` becomes the localized name of the active room's channel (`NameKey` of the row), empty for internal rooms.
5. Rename `ZaloReactionCatalog` to `ReactionCatalog`.
6. Remove the `WorkspaceViewModel.cs` entry from both guard allow-lists, and an allow-list with its liveness test when it becomes empty.
7. Tests in `Nx.UI.Tests`: `ChannelPresentationTableTests` (badge texts unique; every row has an existing logo asset and brush key; `ForBadge` of an unknown text is `Neutral`) and `ChannelLogoControlTests` (logo shown for each row, hidden for an empty badge). Update the assertions on the deleted flags in `PhotoViewerAndScreenSnipTests` to check the control.

## Constraints

- `avalonia-client`, `csharp-aot`, `testing`, `do-not-do`: compiled bindings, no reflection, images decoded once.
- Appearance stays the same for a room with one channel. A demo room that listed two channels now shows its own channel only; that is intended.
- Plausible wrong fix: replacing the two booleans by a `switch` on `ChannelKind` in the view model or a converter.
- Leave `ChooseServerView.axaml` (marketing artwork) and the Messenger 24-hour window notice as they are.
- Stay strictly inside `Declared paths`; any required edit outside them is a blocker issue, not an ad-hoc change.

## Definition of done

- [ ] `git grep -nE "ActiveRoomHas(Zalo|Facebook)Identity|LinkedChannelsSummary|ZaloReactionCatalog" -- ui app tests` prints nothing.
- [ ] `git grep -nE "ChannelKind\.(ZaloPersonal|FacebookPage)" -- ui app client` lists only `ChannelPresentationTable.cs` and `ShowcaseSeedCatalog.cs`.
- [ ] `ConversationDetailsView.axaml` shows the localized channel name for an omnichannel room built without demo-only data.
- [ ] The tests named in task 7 pass.
- [ ] Every `Verification` command exits `0` with `0 Warning(s), 0 Error(s)`.

## Verification

```pwsh
dotnet build app/Nx.Desktop/Nx.Desktop.csproj -c Release
dotnet test tests/app/Nx.UI.Tests/Nx.UI.Tests.csproj -c Release --verbosity minimal
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
```

## Out of scope

- The portal, contracts, linked contacts from the server, and new artwork.
