# 631 — Customer conversations show the right picture, name and side

- Type: `fix(ui)`
- Scope: the chat client only (rows of the timeline, the avatar click, the composer's text box, the availability panel)
- Depends on: nothing. 632 (server) runs in parallel; 627, 628 and 630 are open and touch `ActiveRoomViewModel` and `WorkspaceViewModel`: keep edits there small.
- Declared paths:
  - `app/Nx.Shell/Services/Omnichannel/**`, `app/Nx.Shell/Services/Session/SocketWorkspaceSession*.cs`, `app/Nx.Shell/Services/Session/WorkspaceModelMapper.cs`
  - `ui/Nx.UI.Core/Text/MessageBodyDisplay.cs`, `ui/Nx.UI.Core/Text/RoomPreviewText.cs`, `ui/Nx.UI.Core/Models/ChatMessageItem.cs`, `ui/Nx.UI.Core/Resources/*.resx`, `ui/Nx.UI.Core/Services/IncomingNotificationPolicy.cs`
  - `ui/Nx.UI.ViewModels/Workspace/Timeline/**`, `ui/Nx.UI.ViewModels/Workspace/State/**`, `ui/Nx.UI.ViewModels/Workspace/Rooms/ActiveRoomViewModel.cs`, `ui/Nx.UI.ViewModels/Workspace/WorkspaceViewModel.cs`
  - `ui/Nx.UI.Components/Views/Timeline/**`, `ui/Nx.UI.Components/Views/MessageEntryTemplateSelector.cs`, `ui/Nx.UI.Components/Views/Composer/ComposerInputView.axaml`, `ui/Nx.UI.Components/Views/AgentAvailabilityPanelView.axaml`, `ui/Nx.UI.Components/Themes/ControlStyles.axaml`
  - `ui/Nx.UI.Showcase/**` where a screen needs data for it
  - `tests/app/**`
  - `docs/execution/631-customer-rows-show-the-right-person.md`

## Findings (master bd2cbf21; the owner reported them with two screenshots of 0.0.5)

1. No message row ever shows a picture. `IncomingMessageRow.axaml` gives `AvatarBadgeControl` initials and a colour but no `ImageBytes`; `MessageEntryViewModel` has no picture. This holds for internal rooms too.
2. A direct customer's name is copied into each message when it is mapped (`OmnichannelModelMapper.MapMessage`: `senderName = room.Title`). A row mapped while the contact still had the provider id as its name keeps showing that number after the conversation has its real name.
3. A message the account's owner sent from the phone (`Direction = Outbound`, `SenderMemberId` empty) is neither `IsMine` nor from the customer. `MessageEntryViewModel.IsOutgoing` asks `IsMine` only, so it is drawn on the customer's side, with no name and the placeholder initials "NX". An agent reads it as the customer's words. A colleague's reply is on the customer's side too.
4. A click on a customer's avatar calls `OpenMemberProfileAsync` with the contact id. The server knows no such member, so the member dialog opens empty with "Chưa thực hiện được. Vui lòng thử lại." and a "Nhắn tin" button.
5. The composer's text box draws its own black background and blue frame while focused, and the text touches the frame: `ComposerInputView.axaml` sets `Background="Transparent"` and `BorderThickness="0"`, but the theme's `:focus` and `:pointerover` styles of the template part win.
6. The two choices of `AgentAvailabilityPanelView` have a wide gap between the circle and its text.
7. The conversation list shows the raw text `[unsupported]`: `OmnichannelModelMapper.MapConversation` copies `LastMessagePreview` from the wire without `MessageBodyDisplay.Resolve`. The timeline translates it.
8. Italic lines ("Tin nhắn đã được thu hồi", "Tin nhắn chưa hỗ trợ — xem trên điện thoại") lose the right part of their last letter in both row views: the slanted glyph reaches past the measured width and is clipped.

## Decided

1. In a customer conversation the side says who speaks: the customer is on the left; everything the organization sent (me, a colleague, the phone) is on the right. Internal notes keep their present form. One property on the message answers it (`ChatMessageItem` already has a similar question near line 160); no view compares sections.
2. A right-hand row that is not mine names its sender above the text: the colleague's name, or, for a message with no member, "Gửi từ điện thoại hoặc ứng dụng khác" / "Sent from the phone or another app". Being on the right gives no new rights: edit, recall, retry and read marks still follow `IsMine` and the present policy.
3. A direct customer's name, colour and picture in a row come from the conversation as it is now, not from the moment of mapping. Rows on screen follow a change of either without reopening the room. Names of senders in a provider group stay as they are.
4. Left-hand rows show the picture: the conversation's own for a direct customer, the member's for a colleague in internal rooms. Pictures go through the existing avatar loader and its cache; one id is requested once however many rows show it; without a picture the initials stay. Senders of a provider group keep initials.
5. A click on a customer's avatar opens the customer details pane (on a phone, the details screen), the same as the existing action for it. It never opens the member dialog. A provider group's sender opens nothing.
6. A message sent from the phone counts as no unread message and raises no notification. Check `RoomList` near 633 and `TimelineEntryProjector` near 131, which ask `!IsMine`, and the "new messages" divider.
7. The composer's text box has no frame and no background of its own in any state (normal, hover, focus, disabled), light and dark. The bar around it shows the focus, so the keyboard user still sees it.
8. The gap in the availability panel is the usual 8, and both choices stay whole at the narrowest list width in both languages.
9. Every place that shows a customer conversation's last message translates the connector's tokens: list, notification, search. The raw text stays in the model where copy or search needs it. The connector also stores the type in brackets when a file could not be fetched (`[chat.photo]`, `[chat.gif]`, `[chat.video.msg]`, `[share.file]`, `[chat.voice]`): these read as "Không tải được ảnh — xem trên điện thoại" and the like for a video, a file and a voice message, in both languages.
10. Italic lines are whole in both rows, at every text length up to the bubble's width.

## Definition of done

1. Each decision has a test that fails without it, through the mapper and the view (headless) and not the rule alone.
2. A row mapped with the provider id as name shows the real name after the conversation changes, with the row on screen the whole time.
3. A picture that arrives after the rows are drawn appears in all of them, with one request.
4. A colleague's message, a phone message, my message, a customer's message and a note, in one conversation: side, name, avatar and menu of each.
5. The avatar click: customer, colleague in an internal room, provider group sender; desktop and compact layout.
6. Screenshots of the customer conversation in dark and light with synthetic names, composer focused, desktop and phone width, attached to the PR or described with what they show.

## Constraints

- No wire, server or SQL change. No contact name or phone in any log.
- Scrolling a long conversation must not decode a picture per row again; reuse the decoded picture as the conversation list does.
- Nothing new is stored on disk.

## Verification

`Nx.UI.Tests`, the shell's tests and `Nx.Architecture.Tests`, each with its result; a CRLF copy built once (IDE0055).

## Out of scope

Pictures of members of a provider group; who fetches and announces the customer's picture (632).
