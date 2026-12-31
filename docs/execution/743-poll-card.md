# 743 — Make the poll card, its voters and the create dialog look right

> **Type:** feat
> **Scope:** `ui/timeline`, polls
> **Depends on:** none; runs beside 744 to 749
> **Declared paths:**
> - `ui/Nx.UI.Components/Views/Timeline/Poll*.axaml`, `Poll*.axaml.cs`
> - `ui/Nx.UI.Components/Views/Workspace/CreatePollDialogView.axaml`, `.axaml.cs`, a new `PollVotersDialogView` beside it
> - `ui/Nx.UI.Components/Views/WorkspaceView.axaml`, `.axaml.cs`: the host of the voters list
> - `ui/Nx.UI.Components/Themes/ThemeResources.axaml`, `Icons.axaml`
> - `ui/Nx.UI.ViewModels/Workspace/Timeline/`, `Composer/CreatePollModalViewModel.cs`, `Rooms/` for the question before ending, the view models that own them in `ui/Nx.UI.ViewModels/Workspace/`
> - `ui/Nx.UI.Showcase/`: polls and voters with invented names
> - `ui/Nx.UI.Core/Resources/Strings.resx`, `ui/Nx.UI.Core/Resources/Strings.en.resx`, `ui/Nx.UI.Core/Localization/LocalizationService.Strings.cs`
> - `tests/app/Nx.UI.Tests/`, `.agents/skills/avalonia-client/`

## Context

The owner sent a picture of the poll card on 2026-12-31 and wrote: "làm này UI đẹp hơn nha". It shows a grey box in a box, grey options with a small bar under each, "Ai đã chọn" three times, and an ended poll that does not say what won. `mock/poll-card.png` and `mock/poll-create.png` on the picture branch show the look to reach. D13 names polls. Read `docs/execution/566-real-polls.md` first and keep its rules: a closed poll is final, counts are visible before voting, 2 to 10 options.

Short names below: V = `ui/Nx.UI.Components/Views`, C = `ui/Nx.UI.Components/Controls`, Th = `ui/Nx.UI.Components/Themes`, VM = `ui/Nx.UI.ViewModels`, T = `tests/app/Nx.UI.Tests`. "The skill" is `avalonia-client`.

## Findings

Read in the source at 20c14f31 and seen in headless pictures of the app; no real phone was used. Look lines up again by name.

What is wrong and what to do about it stand together below.

### Rebuild the poll card: no box inside the bubble, one 44-high row per option with the share drawn behind the text
ui/Nx.UI.Components/Views/Timeline/PollCardView.axaml:6-9 draws a second rounded surface (Nx.Surface, padding 10) inside the bubble (IncomingMessageRow.axaml:55-60, padding 13,8). The option at :22-27 is a Button with no colours of its own, so Fluent's grey fill shows in every state, open polls too, in dark and light. Each option is three stacked parts: button :22, 4 px ProgressBar :45, 'Ai đã chọn' :51. I rendered it headlessly and it matches the owner's screenshot. A 3-option open poll is a 249-high card; options are 31 high.
CHANGE Remove the outer Border. Option = Button.poll-option: MinHeight 44, Padding 0, CornerRadius Nx.Radius (10), BorderThickness 1, 6 px between rows. Set Background Nx.SidebarBg and BorderBrush Nx.BorderStrong on /template/ ContentPresenter#PART_ContentPresenter for the normal AND :disabled states (hover Nx.SurfaceHover). Behind the text, a Border CornerRadius 9 ClipToBounds holds the existing ProgressBar, stretched, Background Transparent, AccessibilityView=Raw, Foreground = new key Nx.PollFill. Above it a Grid 'Auto,*,Auto' Margin 10,6: 20 px mark, text 14 wrapping, right column with the percent (13 SemiBold) over the count (11 Nx.TextSecondary). New theme keys: Nx.PollFill dark #1F4273 / light #CFE2FF; Nx.PollFillQuiet dark #323944 / light #E6EAEF. Computed contrast: TextPrimary on PollFill 8.5 / 13.7, TextSecondary on PollFill 5.5 / 7.7. Add these pairs, and TextSecondary on BubbleMine (6.3 / 8.7), to ThemeContrastTests. The same card then works in both bubbles.

### An ended poll does not show its result: no winner, no tie, empty circles still invite a tap
PollCardViewModel.cs:63-66 only adds the word 'Đã kết thúc' to the detail line. PollOptionViewModel.cs has no notion of a leading option. PollCardView.axaml:29-32 always draws the empty ring. With no votes it shows '0 phiếu · 0%' on each row and '0 người đã bình chọn'.
CHANGE New IsTop on the option = closed && count > 0 && count == max(Counts). A tie marks every top option the same way. Top: text SemiBold, fill Nx.PollFill, 13 px Nx.Icon.Trophy (new geometry in Icons.axaml) before the percent. Others: fill Nx.PollFillQuiet, normal weight. No empty marks when closed; the member's own choice keeps its check and accent border. Keep the 28 px mark column on all rows only when the member voted, so texts stay aligned. Nobody voted: no percent, no trophy, footer 'Không có ai bình chọn' (open: 'Chưa có ai bình chọn'). Append to the accessible name of a top option: 'nhiều phiếu nhất' (tie: 'cùng nhiều phiếu nhất').

### Below about 358 px wide the card is cut off on both sides
PollCardView.axaml:9 MinWidth=240, but the incoming bubble leaves 202 px at 320 and 242 at 360 (measured). At 320 the options are laid out 220 wide in 202: rings are cut on the left, '33%' touches the edge, 'Ai đã chọn' reads 'i đã chọn'. PhoneMessageLayoutHeadlessTests.cs:24-49 tests 320/360/390 but its kinds include no poll.
CHANGE Drop MinWidth. Override MeasureOverride in PollCardView.axaml.cs: width = min(available, 340), used for both measuring and the returned size. The card then fills a phone bubble, is 340 on desktop, and does not change width when counts change. Add 'poll', 'pollLong' (10 options, one of 120 characters) and 'pollEnded' to PhoneRoom.Messages and to that theory at 320, 360 and 390.

### While a vote is on its way nothing says so, and a second tap is lost
PollCardViewModel.cs:45 and :100-118: _busy disables every option until the answer. Headless run: both options were disabled while sending, and a second option chosen meanwhile sent nothing (1 VotePollAsync call). IsMine changes only when the server's state arrives (:13-14).
CHANGE Add a small per-message PollVoteState, kept in MessageRowActions beside _pollVoters (it outlives the rebuilt row) and dropped in DropPollVoters. It holds int? WantedMask. A tap computes the next mask from WantedMask ?? ViewerMask. If nothing is running, send, and repeat until the mask sent equals WantedMask, so there is still one request at a time. Options stay enabled. The mark shows WantedMask: a choice not yet confirmed has the accent ring with an 8 px accent dot instead of the filled check, and its name says 'đang gửi'. Counts and bars never move before the server's answer. Refused or unanswered: clear WantedMask, so the mark returns to the server's choice. The existing action banner and refresh (MessageOperations.cs ChangePollAsync) tell the reason; add no second message on the card. Keep ARefusedVote_LeavesTheShownChoice green, and test that two quick ticks end as mask 3 after two requests in order.

### Who voted: replace the 20-high links under each option with one list, with pictures
PollCardView.axaml:51-71: 'Ai đã chọn' is 57x20 (measured), 11 px. Names come as one comma-joined line (PollVoterList.cs:101). An opened list has no way to close. It repeats for each option.
CHANGE The card footer becomes one Button x:Name=PollVotersButton: '9 người đã bình chọn' 12.5 Nx.Link + 9 px ChevronRight, MinHeight 44 in the compact layout and 32 on desktop. It is plain text for an anonymous poll, with zero votes, offline or in oversee. It opens a new PollVotersDialogView (KeptPart in WorkspaceView, DialogBehavior with Close and CloseOnTapBeside). Phone: sheet at the bottom, full width, CornerRadius 16,16,0,0, max 80% of the height. Desktop: centred, MaxWidth 420. Header: 'Ai đã bình chọn' 17 Bold, question 12.5 on one line, 44x44 close. Then one 48-high header button per option ('5 phiếu · 56%' + chevron) that expands. The option with most votes is open at the start; the others are read only when expanded. Voter row 48: AvatarBadgeControl 32 + name 14.5. Then 'Xem thêm' 44. States: loading line, 'Chưa có ai chọn', a failed read keeps the names and offers 'Thử lại'. Pictures: map MemberId through MessageTimelineViewModel.MemberPictureIds/SenderPicture (:687, :663-685), initials otherwise; no wire change. Keep PollVoterList and its paging, add IReadOnlyList<PollVoterItem> Items. Close the list on room change, recall, expiry and cleared history, like MessageDetailsModalViewModel.CloseIfShowing/CloseIfHidden.

### Single and multiple choice look the same, and the own choice is a blue dot
PollCardView.axaml:29-32: a 14 px circle for both kinds, filled blue when chosen, no check. PollCardViewModel.cs:52-70 says nothing for a named single-choice poll with no end time.
CHANGE Mark 20x20: circle for single choice, square with Nx.RadiusSmall for multiple. Empty: 1.5 px ring Nx.TextMuted (3.5 / 4.1 on PollFill). Chosen: fill Nx.PrimaryButtonBg, 1.5 px border Nx.Accent, 12 px Nx.Icon.Check in Nx.TextOnAccent, and the row border becomes Nx.Accent. Draw the empty ring only when rights.CanVote; the column keeps its width, so nothing moves when offline. Detail line: 14 px Nx.Icon.Poll in Nx.Link + text 12 Nx.TextSecondary: 'Chọn một phương án' or 'Chọn nhiều phương án', then ' · Ẩn danh', then ' · Kết thúc lúc …'. When ended: only 'Đã kết thúc' plus ' · Ẩn danh'. A choice can always be changed or taken back while the poll is open, so there is no separate 'changeable' state: set AutomationProperties.HelpText and a desktop tooltip 'Chạm lại để bỏ chọn' on the chosen option.

### Create poll on a phone: 'Tạo bình chọn' scrolls out of reach when the keyboard is open or options are added
CreatePollDialogView.axaml:23 puts everything, buttons included (:76-79), in one ScrollViewer. With 6 options and 360 px of height the button lies at y=575 of a 360-high window (measured). Fields are 32 high, close and remove buttons 28x28 (:27, :40). The scroll bar overlaps the question field. MaxWidth 420 with Margin 16 is used in every layout.
CHANGE Card = Grid 'Auto,*,Auto': header, ScrollViewer, fixed footer. Header: title 17 Bold + 44x44 close. Footer: 1 px Nx.Border line on top, Padding 16,10, the error text, then the full-width primary button, 44 high, VerticalContentAlignment Center. Remove 'Hủy' in the compact layout (the cross and Back do it) and keep it on desktop. Compact class as in AgentStatusDialogView.axaml:11-24: Margin 0,24,0,0, CornerRadius 16,16,0,0, stretched. Desktop: MaxWidth 420, Margin 16, centred. TextBox and ComboBox MinHeight 44, radius Nx.RadiusMedium. Remove button 44x44 inside the right end of its field (field padding right 44). CheckBox MinHeight 44. A label 'Phương án' above the options. The question wraps, MaxLines 4, AcceptsReturn stays false. Order: question, options, deadline, multiple, anonymous. Keep the names PollMultipleCheckBox, PollAnonymousCheckBox, PollEndComboBox, PollCreateError, the class 'primary', the combo box's AutomationProperties.Name, and the question as the first TextBox: tests read them.

### Enter in an option field creates the poll at once; a new option gets no focus; equal options grey the button without a reason
CreatePollDialogView.axaml:12 sets DialogBehavior.Confirm on the root; DialogBehavior.cs:464-477 runs it for Enter in any TextBox below. CreatePollModalViewModel.cs:129-145 adds an option and moves no focus. CanCreate (:92-101) is false for equal options and no text says why.
CHANGE Enter in an option goes to the next option; in the last one, when it has text and fewer than 10 exist, it adds an option and focuses it. Do nothing during an IME composition (rules in .agents/skills/avalonia-client/reference/vietnamese-ime.md). Enter in the question goes to the first empty option and confirms only when the form is complete: DialogKeyboardHeadlessTests.cs:326-345 pins that Enter in the question of a complete form creates. AddOption focuses the new field and scrolls it into view. When two filled options are equal, show 'Hai phương án đang giống nhau.' in the footer text line. At 10 options replace the add button with 'Tối đa 10 phương án'.

### 'Kết thúc bình chọn' ends the poll for everybody on one tap
PollCardView.axaml:83-88: a grey 125x28 button (measured) beside the voter count. PollCardViewModel.cs:75 closes directly. No client command or packet reopens a poll (contracts/Nx.Contracts.Chat/Polls/C2S holds Create, Vote, Close, Get, ListVoters).
CHANGE Text button 'Kết thúc' (12.5 Nx.TextSecondary, no fill, Padding 8,6, MinHeight 44 compact / 32 desktop) at the right end of the footer, AutomationProperties.Name 'Kết thúc bình chọn'. It asks first through the existing DangerConfirmViewModel (Room.RoomActions.Confirmation): add AskClosePoll with title 'Kết thúc bình chọn?', text 'Sẽ không ai bình chọn hay đổi lựa chọn được nữa.' and button 'Kết thúc'. The question must close when the message is recalled or ends. Close_IsOfferedToWhoMay then goes through the confirmation.

### After a vote by keyboard the focus is gone
Headless run: Tab to an option, Space, answer arrives: the option button is another object and nothing has the focus. Causes: the focused button is disabled while sending (PollCardViewModel.cs:45), and the row is built again for each poll state (MessageTimelineViewModel.cs:315-323).
CHANGE Not disabling while sending (other finding) removes the first cause. For the second, PollVoteState remembers the option that had the focus when the card was detached; the new PollCardView focuses it with NavigationMethod.Tab once loaded, only if nothing else took the focus. The reader then says the new name. Set AutomationProperties.ControlTypeOverride to RadioButton or CheckBox (the property exists in the Avalonia 12.1.6 used here). Name: '{option}, bạn đã chọn, 12 phiếu, 60%, nhiều phiếu nhất'. Marks, percent, count and ProgressBar are AccessibilityView=Raw. Test that the focus is on the same option after the answer.

### Big numbers and long options squeeze each other
PollCardView.axaml:28-42: '12045 phiếu · 98%' takes about 97 px of the row, so 'Thứ Bảy, 11:30' breaks into two lines at 360; the long test option breaks into 8 lines (150 high). PollOptionViewModel.cs:27 and PollCardViewModel.cs:51 format numbers without group separators.
CHANGE The two-line right column solves the width: at 360 the same option stays on one line and the long one takes 6. Format counts with N0 in labels.Culture (12.345 in vi-VN, 12,345 in en-US). Split PollOptionResultFormat into PollOptionCountFormat '{0:N0} phiếu' and a percent text; use {0:N0} in PollVoterCountFormat. The percent stays the share of voters, so a multiple-choice poll may pass 100 in sum. Never truncate or collapse options: the server allows at most 10 (contracts CreatePoll.cs:26), so '10+' cannot occur, and a hidden option would get fewer votes. PollCardTests.cs:102 asserts the old combined text and changes with this.

## Tasks

Each finding above ends with its change; carry them out in this order: vote state; card; ended poll; the question before ending; voters list; create dialog; Enter in an option. Where a finding and this list differ, this list wins.

1. Text on `Nx.PollFill` is `Nx.TextPrimary` or `Nx.TextSecondary` only. `Nx.TextMuted` and `Nx.Accent` there are under 4.5 to 1: use them for marks, never for text.
2. The voters read is limited in rate: read a section when it is opened, never all at once.
3. A push that arrives while a wish is on its way must not undo the wish that is shown.
4. In the mock the texts of the 44 px buttons and "Thêm phương án" are not centred. Set `VerticalContentAlignment="Center"` and check it in your pictures.
5. New tests: two quick taps in a poll with several choices end with both, sent one after the other; a refusal puts the mark back; the focus is on the same option after a vote by keyboard; a tie; a poll nobody voted in; the kinds `poll`, `pollLong`, `pollEnded` at 320, 360 and 390 with nothing cut; the voters list closes when the room changes; ending asks first and sends nothing before the answer.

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

- `T/Timeline/PollCardTests.cs`:
  - `ATapOnAnOption...` (class `poll-option`, one click votes, combined count text: the text assertion must change);
  - `Close_IsOfferedToWhoMay` (now through the question);
  - `WhoVoted...`, `AnOpenedVoterList_StaysOpen...` (`ShowVotersCommand`, `MoreVotersCommand`, `VotersText`, `HasMoreVoters`);
  - `WhatIsTickedInTheDialog` (order of the TextBoxes, `PollMultipleCheckBox`, `PollAnonymousCheckBox`, `PollEndComboBox`, exactly one Button with class `primary`).
- `DialogKeyboardHeadlessTests`: scrims +1 and a table entry; `Enter_InASingleLineInput_Confirms...` stays (Enter in the **question** of a complete form creates).
- `RowNameHeadlessTests` (name of the combo box), `LazyRowHeadlessTests`, `LocalizationResxTests`, `ClientColorGuardTests`, `ThemeContrastTests`, `ThemeKeyTests`.
- These tests do not load ControlStyles, so the option styles live in `PollCardView`.

## Pictures

The branch `pictures/743-phone-tool` holds `before/` (all phone pictures of today, light and dark), `mock/` (trial pictures of the poll card) and `tool/shoot.sh`. Take it out beside your checkout, not inside it:

```bash
git fetch origin pictures/743-phone-tool && mkdir -p ../phone && git archive FETCH_HEAD | tar -x -C ../phone
```

```bash
bash ../phone/tool/shoot.sh "$PWD" "$(mkdir -p ../phone/after && cd ../phone/after && pwd)" chat
```

It copies a project into `tests/app/Nx.MobPics` and removes it again. **Never commit that project.** The last argument is a part of the picture names; about a minute. Add scenes to your copy for what you change. The status bar, the home indicator and the grey keyboard block are the tool's, not the app's, and so is the black heart. A long press sent by the tool does not open the message menu; the tool opens it by the method the press calls.

Look at `before/` first, and at your own pictures at full size before you call a step done: nothing cut, nothing overlapping, one left edge, texts centred in their buttons. Put before and after, light and dark, on the branch `pictures/743-poll-card` (pictures only, no parent), and show the main ones in the PR. If something looks wrong although this prompt asks for it, make it look right and say so in the PR.

What to show: open, voted, sending, several choices, ended with a winner, a tie, nobody voted; own and other bubble; 320, 390 and desktop 1366; voters as a sheet and as a dialog; create empty, filled, and with the keyboard.

## Constraints

- The card changes on the desktop too, on purpose: show it at 1366.
- A plausible wrong result is moving the counts before the server answers. They move only with its answer.
- An anonymous poll never offers the list of voters.
- No server, wire or database change (D1, D5). No message text, name or phone number in a log (D17).
- The other prompts of this series change neighbouring files: 743 polls, 744 chat head, bubbles and composer, 745 message menu, photos and details, 746 lists and contacts, 747 CRM, 748 sign-in, Me and settings. Keep to your own lines in shared files. The number of scrims in `DialogKeyboardHeadlessTests` can merge without a conflict and still be wrong: after each merge of master count again and run that class.
- Stay strictly inside `Declared paths`; an edit outside them is a blocker issue.

## Definition of done

- [ ] The card has no inner box; the share is drawn behind the option; the choice has a check; an ended poll marks the winner with a trophy and says it in the accessible name.
- [ ] The new tests of task 5 exist and fail without the change.
- [ ] Contrast pairs of the new colours stand in `ThemeContrastTests`.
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

- Small pictures of voters on the card itself: that needs a server read.
- Options added by voters, hidden results.
- Swipe gestures on rows and messages: they need a trial on a real phone first.
