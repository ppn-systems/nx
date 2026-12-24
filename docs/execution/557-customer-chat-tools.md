# 557 — A customer conversation offers no internal-chat tool and receives no staff contact card or internal note

> **Type:** fix (client)
> **Scope:** `ui/` composer, forwarding, room board
> **Depends on:** none. 553 to 560 run in parallel; `Strings.resx` and `Strings.en.resx` may be shared with them, so only add the two new keys.
> **Declared paths:**
> - `ui/Nx.UI.ViewModels/Workspace/Composer/MessageComposerViewModel.cs`
> - `ui/Nx.UI.ViewModels/Workspace/Composer/QuickBoardModalViewModel.cs`
> - `ui/Nx.UI.ViewModels/Workspace/Composer/SendContactModalViewModel.cs`
> - `ui/Nx.UI.ViewModels/Workspace/Rooms/RoomBoardViewModel.cs`
> - `ui/Nx.UI.ViewModels/Workspace/Timeline/MessageForwarder.cs`
> - `ui/Nx.UI.Core/Localization/LocalizationService.cs`
> - `ui/Nx.UI.Core/Resources/Strings.resx`
> - `ui/Nx.UI.Core/Resources/Strings.en.resx`
> - `ui/Nx.UI.Components/Views/Composer/ComposerToolbarView.axaml`
> - `ui/Nx.UI.Components/Views/Composer/ComposerMobileToolsView.axaml`
> - `tests/app/Nx.UI.Tests/`
> - `docs/execution/557-customer-chat-tools.md`

## Findings (master 9dffd7c5)

A customer conversation is a room whose `Section` is `Omnichannel`, Zalo groups included.

1. `ComposerToolbarView.axaml` (contact card at line 148, poll, reminder and note under "more tools" from line 265) and `ComposerMobileToolsView.axaml` (lines 34 to 71) show these four tools in every room. `OpenCreatePoll`, `OpenReminder`, `OpenNote` and `SendContactModalViewModel.OpenAsync` check only that the composer is visible.
2. Reminder and note cannot work in a customer conversation: `room_board_item` references `room` (`0001_baseline.sql:447`), and `RoomBoardService` answers `NotFound` for a conversation id.
3. A poll is no board entry. `CreatePollModalViewModel.ConfirmCreateAsync` sends plain numbered text, so a customer gets it and nothing counts an answer.
4. A contact card carries the colleague's email address: `WorkspaceModelMapper.MapDirectoryMember` sets `RoleLabel = member.Email` (line 235) and `SendCardAsync` writes it in parentheses (`SendContactModalViewModel.cs:126`). In public reply mode this goes to the customer. An internal note stays inside Nx.
5. Forwarding is a second way. `ShareMessageModalViewModel.Open` lists customer conversations as targets, and `MessageForwarder.ForwardAsync` sends the body to them as a public reply. It already stops one kind of content before anything goes out: quick-reply placeholders (line 163).
   Forwarding also turns an internal note into a public reply: `MessageEntryViewModel.CanShare` (line 356) looks only at the sharing block, `ForwardAsync` never looks at `IsInternalNote`, and the note goes to the chosen customer.
6. The card starts with `ContactCardPrefix`, written in the language of whoever sent it (`📇 Danh thiếp:` or `📇 Contact card:`). `LocalizationService.Get` reads the active language only.
7. The board cards of the details pane are hidden for a customer conversation (`OverviewPaneView.axaml:27`). But `ActiveRoomViewModel.ShowIdentity` makes the new room active before `ShowDetails` puts the drawer back to the overview, so an open board page can stay over a customer conversation while it loads, and `RoomBoardViewModel.CreateAsync` does not check the room.
8. No slash command or key shortcut opens any of these: `/` lists quick replies only.

## Tasks

1. In a customer conversation, in both reply modes, hide poll, reminder and note on the desktop toolbar and the mobile grid, and make their three open commands do nothing. The desktop "more tools" button has nothing else, so hide it too.
2. In a customer conversation show the contact card only in internal-note mode, and make its open command do nothing in public reply mode. Visibility follows the mode switch at once. A dialog opened in note mode keeps sending a note, as today.
3. `RoomBoardViewModel.CreateAsync` stores nothing in a customer conversation.
4. Forwarding a message whose body starts with the contact-card prefix of either language stops when any target is a customer conversation: nothing goes to any target, the dialog stays open, and a new notice (both resx files) says why. Internal targets alone get it as before.
   An internal note as the source stops in the same way, with a notice of its own, when any target is a customer conversation, the one it came from included. To internal rooms it is forwarded as before. Take the note flag from the row that is sent (`Current`), and check before anything goes out, as for placeholders.
5. Keep the guards of tasks 1 and 2 on the open commands. Do not put them in `CreatePollModalViewModel.Open` or in `ComposerSender`, whose placeholder check stays as it is.
6. Bring the existing tests in line without weakening what they prove:
   - `QuickBoardModal_Confirm_PostsTheSummaryThroughTheFacadeSendGuard` and the first half of `SendContactModal_Pick_PostsTheCardThroughTheFacadeSendGuard` open these tools in a customer conversation.
   - `Poll_OpenedAsAnInternalNote_StaysOneWhenAnotherConversationIsShown`: prove the same with a contact card.
   - `Poll_WithPlaceholdersForAConversationNotOnScreen_IsKeptAsItsDraftAndSaysSo`: open with `PollModal.Open()`, as `QuickReplyExpansionTests.PollWithAPlaceholder_IsNotSent_AndStaysAsText` does.

## Definition of done

- [ ] A test in a customer conversation: in public reply mode the four open commands leave their dialogs closed and no directory search runs. In note mode poll, reminder and note stay closed, and a picked contact card is sent with the internal-note flag. In an internal room all four open.
- [ ] A headless test reads the effective visibility of the desktop buttons and the mobile tiles in an internal room, in a customer conversation in public mode, and after switching that conversation to note mode without reopening it.
- [ ] A test shows `Board.CreateCommand` in a customer conversation makes no `UpsertRoomBoardItemAsync` call.
- [ ] Tests in `ForwardCurrentMessageTests` show for a card in each language: with an internal and a customer target selected nothing is sent, the dialog stays open and the banner shows the new text; with the internal target alone it is sent.
- [ ] A test shows the same for an internal note, with text and with a caption, for its own conversation and for another customer conversation as target; with an internal target alone it is sent.
- [ ] Each new test fails when its change is reverted.
- [ ] Every Verification command ends with 0 warnings and 0 errors.

## Constraints

- D15: tell a customer conversation by its section, never by `ChannelKind`.
- D17: no address or name from a card in a log line or in the notice.
- Do not send a card with the email removed instead: the display name falls back to the email address when a member has no name.
- No packet, contract or server change.

## Verification

`Nx.UI.Tests`, then `Nx.Architecture.Tests`, as `AGENTS.md` says. The desktop, Android and iOS screens cannot be looked at in a cloud session; the headless tests stand in for them, and the PR says so.

## Out of scope

- Hiding customer conversations in the share dialog for such a source; a server-side rule for forwarded notes.
- A staff contact card made for customers; text a member copies or types by hand; stickers and quick replies.
- The tools of internal rooms, and the server's handling of board requests.
