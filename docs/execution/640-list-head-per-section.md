# 640 — The head of the list belongs to its section, and search text sits in the middle

- **Type:** fix (client)
- **Scope:** `ui/Nx.UI.Components`, `ui/Nx.UI.ViewModels`, `ui/Nx.UI.Core`
- **Depends on:** nothing. 639 and 641 run at the same time and touch other parts of the same files; keep the edits small.
- **Declared paths:** `ui/Nx.UI.Components/Views/ConversationListView.axaml` (the head row only), every view under `ui/Nx.UI.Components/` that holds a search box, `ui/Nx.UI.Components/Themes/ControlStyles.axaml`, `ui/Nx.UI.Components/Views/ChannelFriendRequestModalView.axaml(.cs)`, `ui/Nx.UI.ViewModels/Workspace/Omnichannel/ChannelFriendRequestModalViewModel.cs`, `ui/Nx.UI.ViewModels/Workspace/Omnichannel/CustomerInfoViewModel.cs`, `ui/Nx.UI.ViewModels/Workspace/SessionEvents/CustomerAccessSessionEvents.cs`, `ui/Nx.UI.ViewModels/Workspace/WorkspaceViewModel.cs` (wiring), `ui/Nx.UI.ViewModels/Workspace/Conversations/CreateGroupModalViewModel.cs` (only if its section rule moves), `ui/Nx.UI.Core/Channels/FriendRequestAvailability.cs`, `ui/Nx.UI.Core/Resources/Strings*.resx`, `ui/Nx.UI.Core/Localization/LocalizationService.Strings.cs`, `ui/Nx.UI.Showcase/` (demo data only), `tests/app/`

## Findings

- The head of `ConversationListView.axaml` offers "new direct chat", "create group" and "browse groups", and the compact "+" menu the same, in the customer section too. All three are about colleagues.
- The search text stands too high. The Fluent `TextBox` is at least 32 high and aligns its content to the top; the box has `Padding="0,5"` and a 12.5 font, so the text is a few pixels above the icon, which is centred. Other search boxes in the app are built by the same hand and need the same check.
- "Kết bạn qua SĐT" exists (`ChannelFriendRequestModalViewModel`, D16) but opens only from the details of an open conversation, for that conversation's account: `Open` needs `_room.ActiveRoom`, `_openedFor` is that room, and other code closes the dialog by it.
- An agent has no list of channel accounts. The client knows an account from the conversations it holds (`ConversationRoomItem.ChannelAccountId`, `ExternalChannel`) and its name from `IOmnichannelWorkspaceSession.FindChannelAccountName`.

## Decided

The owner asked for this on 2026-12-25.

1. In the customer section the three colleague actions are gone, on the desktop head and in the compact menu. In the internal section nothing changes.
2. In their place the customer section has one button: add a friend by phone number. It shows when at least one account that the member can reach offers friend requests (`ChannelCapabilitiesTable`, never a platform name in code), the permission is held and the client exists. On a phone the same action is one direct button, not a menu with one entry. When it cannot show, the search box takes the room.
3. The dialog opened from the head is not tied to a conversation. The candidates are the distinct accounts of the customer conversations the client holds that offer friend requests. With one the dialog uses it and names it; with several the member picks one first, with no guess made for them, except that the account of the open conversation is preselected. A name that is not known shows a neutral text with a number, never an id.
4. Opened from a conversation it stays as it is: that account, no choice. The reasons that close it there stay. Opened from the head it closes when the permission goes or its account is no longer reachable, and not because another conversation is opened.
5. Changing the account clears what was found: a lookup of one account is never sent with another. While a call runs the account cannot be changed.
6. Everything of D16 stays: one manual request at a time, the server's limits, the phone number only in the box and cleared as now, nothing in logs.
7. Search boxes: text, placeholder and icon share one centre line. One shared style class for the search field in `ControlStyles.axaml` replaces the copied settings where the look is the same; boxes with a look of their own only get the alignment.

## Definition of done

- In a headless render of the list head the centre of the placeholder, of typed text and of the icon differ by at most 1 px, at scale 1 and 1.5; the same test covers every search box that was changed. Vietnamese letters with two marks ("Ễ", "ợ") are not cut.
- Switching the section changes the buttons at once, on the wide and the compact layout.
- With two accounts the request goes out with the chosen one; changing the account after a lookup needs a new lookup. A test for each.
- Both openings have tests through the real view, and the closing rules of point 4 each have one that fails without its line.
- Keyboard: the button has a name and a tooltip, and focus returns to it after the dialog.
- `vi-VN` and `en-US` texts; no new colour.

## Constraints

- D15: no branch on `ChannelKind`. D16 and its limits as written in the `omnichannel` skill. No server or wire change: if one seems needed, stop and raise it.

## Verification

`Nx.UI.Tests` and `Nx.Architecture.Tests` in full.

## Out of scope

The receive-status row (639), the speed of the section switch and any motion (641), friend requests on a new account without a single conversation.
