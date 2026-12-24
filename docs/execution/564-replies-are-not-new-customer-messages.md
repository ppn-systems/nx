# 564 — A reply to a customer is not announced as a new customer message

> **Type:** fix (client)
> **Scope:** `ui/Nx.UI.Core`, `ui/Nx.UI.ViewModels`, `app/Nx.Shell`
> **Depends on:** 553 (merged). 555, 557, 559 and 563 run at the same time; none changes these files on purpose, 562 follows this prompt
> **Declared paths:**
> - `ui/Nx.UI.Core/Models/ChatMessageItem.cs`
> - `ui/Nx.UI.Core/Services/IncomingNotificationPolicy.cs`
> - `ui/Nx.UI.ViewModels/Workspace/State/RoomList.cs`
> - `ui/Nx.UI.Showcase/` (only if its customer messages need the new value)
> - `app/Nx.Shell/Services/Omnichannel/OmnichannelModelMapper.cs`
> - `app/Nx.Shell/Services/Omnichannel/OmnichannelPushMapper.cs`, and in the same folder the room store and the push handling that call it
> - `tests/app/Nx.UI.Tests/`
> - `tests/server/Nx.Application.Tests/NotificationPolicyClientParityTests.cs` (only if it stops compiling)
> - `docs/execution/564-replies-are-not-new-customer-messages.md`

## Findings (master 815a1154)

1. The server counts only the customer's messages as unread in a customer conversation (`InboxQuerySql.cs:52-63`, the `unread_sub` part).
2. The client counts everything that is not the member's own: `RoomList.ApplyMessage` (`State/RoomList.cs`, `news.Counted` for a running reload and `incrementUnread` for the row) asks only `IsMine`. A colleague's reply, an internal note and a reply typed on the phone or in the Facebook Page inbox therefore raise the badge of every colleague, until the next list load takes it away again.
3. `IncomingNotificationPolicy.ShouldNotify` returns `!muted` for every customer conversation, so the same messages raise a toast with sound (`TimelineRowIntake.cs`, `onIncomingNotificationCandidate`). A reply typed in the provider's own app has no member and so an empty name: the toast reads "Tin nhắn mới từ " and nothing after it.
4. A second place counts wrongly, and it wins: a conversation push replaces the row (`RoomList.UpsertRoom`) with `UnreadCount = LastSeq - LastReadSeq` (`OmnichannelPushMapper.cs:55`), which counts replies and notes too, the member's own included. For a conversation the app did not know it takes `LastSeq` (`:64`). The server sends no read state on such a push.
5. `ChatMessageItem` cannot tell such a reply from a customer's message: `IsMine`, `IsAgentSent` and `IsInternalNote` are false for both. `OmnichannelModelMapper.MapMessage` knows the direction (`inbound`).
6. Prompt 554 stages replies from the Page inbox, so what Zalo phone replies already did now happens for Messenger too.

## Tasks

1. `ChatMessageItem` says that the customer wrote the message; the mapper sets it from the direction. No other place derives it.
2. In a customer conversation only a message of the customer raises unread, in both places of Finding 2, with one shared rule. Internal rooms do not change.
3. In a customer conversation a notification candidate is a message of the customer, or an internal note of a colleague (as today: a note is written for colleagues). A reply to the customer, from a colleague or from the account itself, is none. Mute stays as it is.
4. The conversation push stops deriving unread from the head sequence. For a known conversation the session keeps the count it has and raises it by the customer's messages it is pushed, each once, only above the read position; a mark or a list load sets it as today. The message push and the conversation push may arrive in either order, and a message may be pushed twice: the row and the session's room must end with the same number. For a conversation the app did not know, take what the snapshot itself can say about a waiting customer, never the head sequence; name the remaining inexactness in the PR.
5. The preview, the order of the list, the head sequence and the counter of new messages below the reader do not change.

## Definition of done

- [ ] Mapper test: true for inbound (direct and group), false for an agent's reply, a reply without a member, an internal note and an own message.
- [ ] Room list tests in a customer conversation that is not open: a customer's message raises unread by one; a colleague's reply, a reply without a member and an internal note leave it; all four move the preview as before. The same four while a list reload is running, asserted after the reload is applied.
- [ ] Session and workspace tests with both pushes, in both orders and with the message pushed twice: a customer's message ends at one unread; an own reply, a colleague's reply, a note and a reply without a member end at the number before; a mark in between ends at zero.
- [ ] A new conversation that begins with the account's own message shows no unread; one that begins with the customer's shows it.
- [ ] An internal room: a colleague's message raises unread as before.
- [ ] Policy tests: notify for the customer and for a note, not for either kind of reply, nothing when muted.
- [ ] A workspace test that pushes a reply without a member gives no notification candidate, and a customer's message right after it gives one with the customer's name.
- [ ] Each new test fails when its change is reverted. Existing tests that built a customer message without the new value are corrected at the message, not by loosening the assertion; the PR lists them.

## Constraints

- D15: no branch on the platform.
- Do not decide by an empty sender name or an empty member id: a customer of a group can have both.
- If `ChatMessageItem` is written to the local store for customer conversations, a row read back must not count again; check it and say in the PR what you found.

## Verification

`Nx.UI.Tests`, then `Nx.Architecture.Tests`, as `AGENTS.md` says.

## Out of scope

Push to phones for customer messages (556); a mention in a note; the wording of toasts; sending the read position (562); the server.
