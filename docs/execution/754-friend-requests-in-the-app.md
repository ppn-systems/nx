# 754 — The app shows received Zalo friend requests and lets an agent answer them

> **Type:** feat
> **Scope:** `ui`
> **Depends on:** 753 (merged): contracts, server, connector and `IChannelFriendSocketClient`. In parallel: 763 (start of the app; owns `Shell/`, `Workspace/Loading`, contacts, the stored rooms), 767 (reused rows; owns the list panels), 769 (CRM). Keep edits in their files to your own lines
> **Declared paths:**
> - `app/Nx.Shell/Services/Omnichannel/`, `app/Nx.Shell/Services/Session/SocketWorkspaceSession*.cs`, `CustomerStoreGate.cs`
> - `ui/Nx.UI.Core/` (models, one new optional session interface, texts in both `.resx` and `LocalizationService.Strings.cs`)
> - `ui/Nx.UI.Storage/LocalStore/`, `ui/Nx.UI.Showcase/`
> - `ui/Nx.UI.ViewModels/Workspace/` (`Timeline/`, `Conversations/`, `Omnichannel/`, `State/`, `Composer/` only where a request must not be quoted), the files that raise a toast or a desktop notification
> - `ui/Nx.UI.Components/Views/Timeline/`, `Views/ConversationListView.axaml`, the header of the open conversation, the quick actions of a customer
> - `tests/app/`, `.agents/skills/omnichannel/`, `.agents/skills/avalonia-client/` where they become wrong

## Context

Owner (2026-12-31): a friend request that somebody sends to a connected Zalo account appears as in the tool he uses today: the person stands in the inbox with the mark "Người lạ", the conversation says "Bạn nhận được lời mời kết bạn: …", and under it is a card with "Từ chối" and "Đồng ý". 753 brought all of this to the socket client; an app without this prompt shows the greeting as an ordinary message.

## Findings

- `ChannelMessageSnapshot.FriendInvite` holds state (`Waiting`, `Accepting`, `Declining`, `Accepted`, `Declined`, `NoLongerOpen`) and note (`None`, `OutcomeUnknown`, `Refused`). The greeting is the body of the message; it may be empty. The conversation says whether the person is a stranger, the account list whether answering is on, the capability table whether the platform has it.
- `SubscribeChannelFriendInviteChanged` gives a changed card. It is no new message.
- `ConversationRoomItem.IsStranger` belongs to internal chat, is made by the client and stays set (`RoomList.cs`). Do **not** use it for customers.
- `ChatMessageItem.IsSystem` items raise no unread, no notification and no preview. The card must not be one.
- The poll of a Zalo group (`ChannelPollItem`, `ChannelPollSessionService`, `ChannelPollCardView`, `ChannelPollActState`) is the pattern for item, session service, store, card and state that outlives a rebuilt row.
- A guard bans the word `FriendRequest` in `ui/Nx.UI.Storage`: use `FriendInvite` for the new names.

## Tasks

1. **Data.** A nullable invite on the message item and a new flag on the conversation (`IsCustomerStranger`; false means friend or not known), through mapper, push, both stores and `RoomFacts`. Old stored rows still load. The app only repeats what the server says and never guesses that somebody is a stranger. A closed state is final: a late older one never replaces it.
2. **Row of the inbox.** A pill "Người lạ" beside the name. The name shortens first, the pill keeps its width. Accent on its soft colour, a pair the contrast test already knows. The accessible name of the row is "{name}, Người lạ" and the pill itself is not read. The same mark in the header of the open conversation. It goes as soon as the server says so, also for a conversation that is not open. The "Tin nhắn từ người lạ" row and filter of the internal chat are not touched.
3. **Timeline.** One entry type of its own: the centred line "Bạn nhận được lời mời kết bạn: {greeting}" (without colon and greeting when it is empty) and below it the card. No reply, reaction, forward, copy as own message, recall or pin; the next message is not grouped with it. History gaps, the reader's place and a jump from a search hit know the type. The greeting is a stranger's text: plain, wrapped, limited in height, no active link, and not repeated in the card.
4. **Card.** Title "Lời mời kết bạn", picture and name of the conversation, the state, "Từ chối" and "Đồng ý" in two equal columns. At most 340 wide and never wider than the list at 320; buttons at least 44 high; no text under 12.

   | State | Text |
   |:--|:--|
   | Waiting | Đang chờ xác nhận, with both buttons |
   | Accepting, Declining | Đang đồng ý… / Đang từ chối…, no button works, for everybody |
   | Accepted | Đã đồng ý kết bạn |
   | Declined | Đã từ chối lời mời |
   | NoLongerOpen | Lời mời này không còn hiệu lực |
   | Waiting, OutcomeUnknown | Không rõ câu trả lời đã đến nơi hay chưa. Hãy kiểm tra trong {platform}. |
   | Waiting, Refused | {platform} không nhận câu trả lời này. Hãy kiểm tra trong {platform}. |

   - With a note the agent may answer again when the server allows it, and may close the card without a call ("Đóng lời mời"), if the server's request has that answer.
   - The platform's name comes from `ChannelPresentation`. No text says who answered or where: Zalo does not tell. No dialog asks again.
   - Without the right, with answering off, or on an account that is not active: the state and one line with the reason, no buttons. Offline: the buttons are off.
   - Refusals of the server have a text about **answering**; do not reuse texts that speak of sending a request. The card then shows the state the reply brought.
   - A press is sent once. No answer to the packet gives the unknown text, and nothing is sent again by itself.
   - Pressed state and focus survive a rebuilt row; state changes are announced politely; the buttons are named "Đồng ý lời mời kết bạn của {name}" and "Từ chối lời mời kết bạn của {name}".
5. **Around it.** While a card waits, the quick action "Kết bạn" is not offered for this person. The composer stays open. The preview of the row and the desktop notification show the greeting as any customer text, under the same privacy setting; an empty one gives "Đã gửi lời mời kết bạn", and with the text hidden the notification does not claim "tin nhắn mới" (D17). A first request of an unknown person notifies exactly once.
6. **Showcase** has one person with a waiting request and answers the buttons, so that the screen can be looked at. Invented names.
7. Both languages. The portal is not touched.

## Definition of done

- Tests: the mark appears, goes after an acceptance and stays gone after a reload and a restart; it never comes from the internal flag; the line with and without a greeting; the next message is not grouped; every row of the table; no buttons for each of the three reasons; a press sends one packet, a second press none; a packet without an answer gives the unknown text and nothing more is sent; an answer of another agent updates an open card without moving unread or raising a notification; a late older state changes nothing; the first request of an unknown conversation notifies once, and with hidden text neither name of the text nor greeting is shown; no "Kết bạn" while a card waits; old stored rows load.
- Headless layout at 320, 360, 412 and 1320 with a long name and a long greeting. Pictures of the list and of each state in both themes, looked at by you, with invented names.
- UI tests (in parts, one after another) and `tests/architecture/Nx.Architecture.Tests` pass. A draft pull request with green `CI gate`.
