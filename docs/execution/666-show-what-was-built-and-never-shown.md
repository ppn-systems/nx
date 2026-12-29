# 666 — The app shows what was built and never shown

- **Type:** fix (client)
- **Scope:** members of the chat app that work and that no view uses
- **Depends on:** PR #876 (merged). 667 to 670 run at the same time; each deletes its own lines of `DeadMemberAllowList.cs`.
- **Declared paths:** `ui/`, `app/Nx.Shell/`, `tests/app/`, `tests/architecture/Nx.Architecture.Tests/DeadMemberAllowList.cs`

## Findings

The list of unread members made by prompt 660 shows features without a way in:

- `OverseeViewModel.LoadMoreCommand`: a page of the oversee list holds 50 rooms and no view has the button, so an overseer cannot reach the 51st room.
- `OverseeViewModel.StatusText`: when there is no room to oversee, pressing the entry in `ConversationListView.axaml` does nothing a person sees.
- `ReactionChoiceViewModel.IsSelected`: the picker does not mark the reaction the member already gave.
- `FriendRequestItem.PeerAvatarObjectId` and `RoomInvitationItem.RoomAvatarObjectId`: the server sends a picture, the row does not draw it.
- `QuickReplyFill.Missing`: the composer does not say which placeholders it could not fill.
- `QuickReplyTemplate.IsMine`, `SharedMediaSenderOption.IsMine`, `AppUpdateSnapshot.ReleaseNotesUrl`, `ChannelAccountNoticeItem.ChannelAccountId`.

## Decided

1. Oversee: an overseer reaches every room, and is told when there is none. "Load more" stands at the end of the list in oversee mode and only while there is more. Every page is asked from the server, as today, so that the audit is unchanged.
2. The reaction picker marks the member's own reaction, by more than colour, also for a screen reader.
3. Both rows draw the picture through the control and cache other rows use, with initials as the fallback. No new way of loading pictures.
4. For each other member: check what a person loses today. If a small addition to an existing view is clearly right, make it; otherwise delete the member and what only feeds it. `Missing` first: look at what the composer shows for an unfilled placeholder.
5. Every member handled leaves the allow-list.

## Definition of done

- For each thing now shown: a headless test through the view (the button is there, pressing it brings the next page; the empty message is visible; the mark is there), not only through the view model.
- Pictures of the changed views, light and dark, desktop and phone width, in a comment on the PR.
- Texts in both resx files, short, without parentheses. Existing strings (`OverseeRoomListEmpty`) are reused.

## Constraints

- The blue palette of the app does not change. D13: oversee stays read-only and audited. No new packet.

## Verification

`Nx.UI.Tests` in parts, `Nx.Architecture.Tests`.

## Out of scope

The portal (667), the socket client's outcomes (668).
