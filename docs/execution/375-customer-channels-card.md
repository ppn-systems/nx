# 375 — Customer channels card: list every linked conversation and open it

> **Type:** feat
> **Scope:** `ui`
> **Depends on:** none (runs in parallel with 374 and 376)
> **Declared paths:**
> - `ui/Nx.UI.ViewModels/Workspace/**`
> - `ui/Nx.UI.Components/Views/ConversationDetailsView.axaml`, and a new view next to it if the card is extracted
> - `ui/Nx.UI.Core/Localization/LocalizationService.Strings.cs`, `ui/Nx.UI.Core/Resources/Strings*.resx`
> - `tests/app/Nx.UI.Tests/**`

## Context

The details pane of a customer conversation has a card "Hồ sơ hợp nhất". Agents can merge the Zalo contact and the Facebook contact of one person, but the card still shows only the channel of the open conversation, so nobody understands what a merged profile is. The owner decided: rename the card to "Kênh liên hệ của khách", list all channels of that customer, and open a conversation by clicking its row.

## Findings

- Verified: `ConversationDetailsView.axaml` (about lines 447 to 530) shows one logo, `DetailsLinkedChannels` and `DetailsCustomerHandle`. `WorkspaceViewModel` sets `DetailsLinkedChannels = ChannelDisplayName(room)` in two places, for the open room only.
- Verified: a merge keeps the conversations apart and gives them the same contact. Each cached room has `ChannelContactId`, `ChannelAccountId`, `ExternalChannel`, title and last activity. The linked conversations are therefore the cached omnichannel rooms with the same non-empty `ChannelContactId`; no packet and no server change is needed.
- Verified: `OmnichannelMergeViewModel` already receives the loaded rooms and groups them by `ChannelContactId`. `SelectRoomAsync(roomId)` opens a room.
- Verified: the cache holds only conversations that the server let this member see, so a list built from it cannot reveal others.
- Suspected: after a merge the rooms change contact through `OnSessionOmnichannelConversationChanged`; confirm that the open card updates from it.

## Tasks

1. Add a small view model for the card (own file, for example `CustomerChannelsViewModel`), created like the other details view models. It exposes one row per linked conversation: channel logo, channel name, last activity, unread count, and whether it is the open conversation. The open conversation comes first, the others by latest activity.
2. If two rows have the same platform, tell them apart by the channel account name, when an existing client session API already gives it; otherwise by the last activity alone. Add no server or socket call.
3. Clicking a row opens that conversation, also on the compact (mobile) layout, where the chat must become visible. The open conversation's row is marked "Đang xem" and does nothing.
4. With only one channel, show its row and one short hint that other channels can be linked with the existing merge action. Show the hint only to members who may merge.
5. Keep the phone line with the copy button, once per card. Leave out the copy button when the phone is empty.
6. Refresh the rows on: room opened, conversation changed or added, contact merged, language changed. Update rows in place; do not rebuild the list when nothing changed.
7. Rename the strings (`vi-VN` "Kênh liên hệ của khách", `en-US` "Customer channels"), rename the resource key and the members named after the merged profile, and delete `DetailsLinkedChannels` and everything else left unused.

## Constraints

- `avalonia-client`, `omnichannel`, `csharp-aot`, `testing`, `do-not-do`. Platform names and logos come from the existing presentation table; no branch on a platform.
- A group conversation, or a room with an empty contact id, never lists other rooms.
- No phone number and no customer name in logs. Rows have an accessible name and a touch target of at least 44 px on the compact layout. Compiled bindings only.
- Plausible wrong results: matching by name or phone instead of `ChannelContactId`; listing rooms of the empty contact id together; a stale list after switching rooms quickly; adding a packet.
- Stay strictly inside `Declared paths`; any required edit outside them is a blocker issue, not an ad-hoc change.

## Definition of done

- [ ] Tests: two merged channels give two rows, the open one first; clicking the other opens it; a merge while the pane is open adds the row; a single channel shows the hint only with the merge permission; group rooms and empty contact ids list no others; a removed or no longer visible conversation disappears.
- [ ] A headless UI test shows the card in the wide and the compact layout.
- [ ] No "Hồ sơ hợp nhất" and no `MergedProfile` name is left in the repository outside `docs/execution`.
- [ ] Every `Verification` command exits `0` with `0 Warning(s), 0 Error(s)`.

## Verification

```pwsh
dotnet build app/Nx.Desktop/Nx.Desktop.csproj -c Release
dotnet test tests/app/Nx.UI.Tests/Nx.UI.Tests.csproj -c Release --verbosity minimal
```

## Out of scope

- Unmerging contacts, one joined timeline over all channels, the merge flow itself, the admin portal.
