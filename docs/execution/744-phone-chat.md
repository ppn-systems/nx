# 744 — Make the chat screen easy to read and touch on a phone

> **Type:** feat
> **Scope:** `ui/timeline`, `ui/composer`
> **Depends on:** none; runs beside 743 and 745 to 749
> **Declared paths:**
> - `ui/Nx.UI.Components/Views/Composer/`
> - `ui/Nx.UI.Components/Views/Timeline/`, except `PollCardView*` and `MessageActionsBar*`
> - `ui/Nx.UI.Components/Views/Details/ConversationDetailsView.axaml`: the row for labels
> - `ui/Nx.UI.Components/Controls/RichMessageTextControl*`, `QuoteReplyCardControl*`, `ReactionBarControl*`
> - `ui/Nx.UI.Components/Themes/ThemeResources.axaml`, `Icons.axaml`
> - `ui/Nx.UI.ViewModels/Workspace/Composer/`, `ui/Nx.UI.ViewModels/Workspace/Timeline/`, and the view models of the chat head
> - `ui/Nx.UI.Core/Resources/Strings.resx`, `ui/Nx.UI.Core/Resources/Strings.en.resx`, `ui/Nx.UI.Core/Localization/LocalizationService.Strings.cs`
> - `tests/app/Nx.UI.Tests/`, `.agents/skills/avalonia-client/`

## Context

The owner asked on 2026-12-31: "nghiên cứu lại UI/UX mobile làm tốt hơn". Prompts 743 to 748 answer it and run at the same time. This one is the screen people look at all day: head, bubbles, composer.

Short names below: V = `ui/Nx.UI.Components/Views`, C = `ui/Nx.UI.Components/Controls`, Th = `ui/Nx.UI.Components/Themes`, VM = `ui/Nx.UI.ViewModels`, T = `tests/app/Nx.UI.Tests`. "The skill" is `avalonia-client`.

## Findings

Read in the source at 20c14f31 and seen in headless pictures of the app; no real phone was used. Look lines up again by name.

- **(1) Note mode unclear, switch beside Send.** `V/Composer/ComposerInputView.axaml`: the toggle switches at once and stands 4 px from Send. The lock chip is in ComposerToolbarView, which is hidden on compact. The skill requires a reply and a note to differ in colour and label.
- **(3) Text too small.** Real (body 14, time 10.5, quote 11.5/12). The sizes are local values and must move into styles first.
- **(4) Composer buttons and field.** Buttons 32, Send 34. `ComposerInput` itself must stay without frame or fill (`TheComposerBox_HasNoFrameOrFill...`), so the visible field is a Border around it.
- **(5) Header targets, name not tappable.** Real. The label panel opens only from this header and from the CRM record; the details pane has no entry. Add a label row there **before** removing the tag button.
- **(6) Own bubble hard to tell apart.** Own bubble #E5EFFF against the page #EBEDF0 has contrast 1.01. But #D4E5FF is exactly today's `Nx.QuoteBgMine`, so the quote card would vanish: change both. Values in task 3.
- **(9) Mention list opens after Reply.** `StartQuoteReply` writes `@Name ` and only calls `Pick`.
- **(10) No button back to the newest.** Confirmed. It deliberately changes one pinned rule, see the tests below.
- **(14) Attachment tray, reply cancel, reaction chips.** Tray remove 18x18, cancel 28x28 and the chips are too small.

## Tasks

1. **Reply bug (9).** Close the suggestions at the end of `StartQuoteReply`. `CloseSuggestions` is private: open it up; do **not** use `Clear()`, which also forgets the picked mentions. Test in `ComposerMentionTests`.
2. **Type scale (3), compact only.** Body and input 16/22, sender and quote 13, time, status and reactions 12, nothing under 12. Desktop stays 14/20.
3. **Colours and bubble width (6).** Light `Nx.BubbleMine` #D4E5FF and `Nx.QuoteBgMine` **lighter**, about #EAF2FF.
   - Computed on the new bubble: Link 4.53, BubbleMineMuted 4.52, MentionTextMine 4.65. On the new quote: 5.14, 5.12, 5.27. All pass 4.5, the bubble only just, so go no darker.
   - A darker quote (#C3DAFF) fails with 4.08.
   - Danger on the new bubble is 4.18: enough for a mark (its pair today), **not for text**. Check whether the failed-send line (`FailedSendColourHeadlessTests`) is drawn inside the bubble.
   - Dark theme unchanged. Raise the distance floor in `OwnAndOtherBubbles_AreToldApart`. This colour also changes the desktop: show it.
   - On compact, text bubbles leave at least 56 px free on the opposite side; pictures, files and polls do not.
4. **Composer and header (1, 4, 5, 14).**
   - Composer buttons 44x44 with 24 px icons; Send a 38 circle in a 44 target; the input inside a rounded Border (`Nx.Surface`, radius 20). Placeholder "Tin nhắn" on one line; the room name stays in the accessible name.
   - Customer conversations: a two-part line above the input, "Trả lời khách | Ghi chú nội bộ", 44 high, lock icon and `Nx.InternalNoteFill` for the note. Remove the toggle beside Send. Send shows a lock in note mode. White on that fill is 4.50, exactly at the limit.
   - Header: picture 36 + name + subtitle become one button running `ToggleDetailsPaneCommand`; back, search and info 44x44. Add the label row to the details pane first, then drop pencil and tag here. The unofficial-channel badge stays a separate, permanent button.
   - Tray remove button, reply cancel and reaction chips: 44 px hit area with a small visible mark.
5. **Back to newest (10).** Round 44 button bottom right with a count once the reader is more than one viewport from the end. It must not scroll by itself.
6. The like button of a message covers the end of its time (`IncomingMessageRow.axaml`, 9 px below the bubble edge). Move one of them so that both can be read.

## Rules that hold for all of it

1. **"Phone" is `Navigation.IsCompactLayout`**: width under 780, set in `AppShellView.SyncCompactLayout`. A narrow desktop window is compact too, so never read it as "this is a phone" for platform features. The desktop layout must look the same before and after, except where a task says otherwise.
2. **Attributes in XAML beat styles.** `FontSize="14"` on a control cannot be changed by a compact style. Move the value into a base style first, then add the compact style. `MinHeight`/`MinWidth` do win over a fixed `Height`/`Width`, so touch size can be added without touching desktop values.
3. **Existing hooks:** `ListBox.compact` (TimelineListBox), `.touch` (CustomerSectionView, CustomerRecordView, FilterPanelStyles, list filter line), `MenuCard.touch`. A `.touch` ancestor reaches nested user controls: CustomerRecordView does this for the care card, and a test pins 44. A flyout is a tree of its own, so its content sets the class on its own root, as `CustomerFilterPanel` does.
4. **`Th/ControlStyles.axaml` is loaded only by `app/Nx.Shell/Theme/ClientStyles.axaml:12`.** Most headless tests do not load it (`PhoneRoom.AddTheme` adds only ThemeResources and Icons). A style that a test must see goes into the view, or the test includes the file.
5. **Dialogs and sheets use `DialogBehavior`** (IsDialog + Close): Escape, focus trap and Android Back come with it. Never set `Confirm` on a question that deletes, recalls or removes. `T/Shell/DialogKeyboardHeadlessTests.cs:319` pins `Assert.Equal(26, scrims.Length)`. Each new scrim adds 1 and needs an entry in that file's dialog table. Set the number after merging master.
6. **Colours** only through ThemeResources keys, and the app keeps its blue palette (owner, 2026-12-23). New text pairs go into `ThemeContrastTests.s_text` (4.5), marks into `s_marks` (3.0).
7. **Strings** in `Strings.resx`, `Strings.en.resx` and `LocalizationService.Strings.cs`. Short, no parentheses, no technical words, no literal in XAML or view models.
8. **Composer changes** follow `.agents/skills/avalonia-client/reference/vietnamese-ime.md`:
   - never handle Backspace;
   - Enter only without preedit;
   - a press on Send does not move focus;
   - never change the text during preedit;
   - keep the TextBox and `ComposerKeyboardBehavior`;
   - the PR lists the hand checks for Telex/VNI on a phone.
9. **Checks:** headless tests carry `[Collection("Headless")]`. One `dotnet` command at a time, on a csproj, `-c Release`. Finish with `tests/architecture/Nx.Architecture.Tests` and a build of `app/Nx.Desktop`. Say that the mobile heads were not built if so.
10. Keep as it is: tab bar height, Android Back order, keyboard lift, the 44 px CRM filter chips and the server key confirmation (D2).

## Tests that pin today's look

Change an assertion only where a task above changes what it describes, and keep what it protects. Never delete one to get green.

- `PhoneKeyboardHeadlessTests`: title 15; `InADirectChat_TheLabelIconStandsAtTheLeftEdgeOfTheName` (goes with the tag button); input at least 30 high; `OnAShortScreen_TheTextBoxStaysInView...`.
- `ComposerCompactSendTests` (320-390; finds `MobileMoreToolsButton`, `CompactPhotoButton`, `CompactSendButton`), `CustomerRowsStyleHeadlessTests`, `CustomerConversationToolsHeadlessTests`.
- `PhoneMessageTouchHeadlessTests` (`MoreButton.Flyout`; names TouchReplyButton, TouchShareButton, CopyMessageTextButton, TouchQuickReactButton; at least 44; every item closes the menu), `LazyRowHeadlessTests:521`, `MessageActionsMenuPlacementHeadlessTests`.
- `PhoneMessageLayoutHeadlessTests`, `BubblePanelHeadlessTests`, `MessageListScrollHeadlessTests`.
- `ReferencedMessageJumpTests.ScrollingUpWithoutAJump_ShowsNoPill` changes on purpose, by distance. `ThePill_AfterAJump...` and `ReferencedMessageJumpHeadlessTests.AJumpThatStaysAtTheEnd_LeavesNoPillForALaterScroll` (scrolls 250 px, under one viewport) stay. That test finds the pill with `Single(b => b.Command == ScrollToBottomCommand)`, so there may be only **one** such button.
- `AttachmentAlignmentHeadlessTests`, `AttachmentSingleActionTests`, `AttachmentSaveTruthTests`, `MessageActionsAndMentionTests:529`, `AttachmentMentionSendTests:74-79`.
- `UnofficialChannelBadgeHeadlessTests` (`MobileInfoButton`), `ServerKeyChangedHeadlessTests:178` (`MobileBackButton`), `DetailsDrawerViewModelTests.HeaderTitle_Overview...`, `ProfileAndRoomDetailsTests:328-346`, `AssigneeRemoveButtonHeadlessTests`.

## Pictures

The branch `pictures/743-phone-tool` holds `before/` (all phone pictures of today, light and dark), `mock/` (trial pictures of the poll card) and `tool/shoot.sh`. Take it out beside your checkout, not inside it:

```bash
git fetch origin pictures/743-phone-tool && mkdir -p ../phone && git archive FETCH_HEAD | tar -x -C ../phone
```

```bash
bash ../phone/tool/shoot.sh "$PWD" "$(mkdir -p ../phone/after && cd ../phone/after && pwd)" chat
```

It copies a project into `tests/app/Nx.MobPics` and removes it again. **Never commit that project.** The last argument is a part of the picture names; about a minute. Add scenes to your copy for what you change. The status bar, the home indicator and the grey keyboard block are the tool's, not the app's, and so is the black heart. A long press sent by the tool does not open the message menu; the tool opens it by the method the press calls.

Look at `before/` first, and at your own pictures at full size before you call a step done: nothing cut, nothing overlapping, one left edge, texts centred in their buttons. Put before and after, light and dark, on the branch `pictures/744-phone-chat` (pictures only, no parent), and show the main ones in the PR. If something looks wrong although this prompt asks for it, make it look right and say so in the PR.

What to show: text, quotes and reactions; composer empty, long, with reply, files and keyboard; customer reply and note; the button back to the newest; 360 and 390, light and dark; desktop 1366 before and after, because the bubble colour changes there too.

## Constraints

- Vietnamese input, see rule 8.
- Reading position and row heights in the virtualized list after the size change.
- The plausible wrong result is a composer that looks new and breaks Telex: run the hand checks of the skill as far as headless allows and list the rest.
- Rows of the message menu, photos and files, and the rest of the details panel belong to 745.
- No server, wire or database change (D1, D5). No message text, name or phone number in a log (D17).
- The other prompts of this series change neighbouring files: 743 polls, 744 chat head, bubbles and composer, 745 message menu, photos and details, 746 lists and contacts, 747 CRM, 748 sign-in, Me and settings. Keep to your own lines in shared files. The number of scrims in `DialogKeyboardHeadlessTests` can merge without a conflict and still be wrong: after each merge of master count again and run that class.
- Stay strictly inside `Declared paths`; an edit outside them is a blocker issue.

## Definition of done

- [ ] In a customer conversation the member sees and chooses "Trả lời khách" or "Ghi chú nội bộ" above the input, and a note cannot be mistaken for a reply; a test covers both modes.
- [ ] `OwnAndOtherBubbles_AreToldApart` has a higher floor and passes, and every text pair on the new colours is in `ThemeContrastTests`.
- [ ] After "Trả lời" no list of suggestions stays open: a test in `ComposerMentionTests` fails without the change.
- [ ] The button back to the newest appears once the reader is more than one viewport away and never scrolls by itself.
- [ ] In the compact layout every control this prompt touches has a hit area of at least 44 by 44 and no text under 12, asserted by a headless test at 320, 360 or 390 wide.
- [ ] Vietnamese and English texts fit at 360, asserted by a test where a line has a fixed height.
- [ ] Unless a task says so, the desktop at 1366 looks as before: shown by a before and after picture.
- [ ] The PR lists what a person must still try on a real phone.
- [ ] Every Verification command ends with 0 warnings and 0 errors.

## Verification

```bash
dotnet build app/Nx.Desktop/Nx.Desktop.csproj -c Release
dotnet test tests/app/Nx.UI.Tests/Nx.UI.Tests.csproj -c Release --verbosity minimal
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
```

## Out of scope

- The message menu, photos, files and the details panel (745), polls (743).
- Swipe gestures on rows and messages: they need a trial on a real phone first.
