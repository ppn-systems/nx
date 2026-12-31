# 745 — Give phones a message sheet, clean photos and a clear details page

> **Type:** feat
> **Scope:** `ui/timeline`, `ui/details`
> **Depends on:** none; runs beside 743, 744 and 746 to 749
> **Declared paths:**
> - `ui/Nx.UI.Components/Views/Timeline/MessageActionsBar*`, `BubbleHold.cs`, new views beside them, and in `IncomingMessageRow*`, `OutgoingMessageRow*`, `MessageListView*` only what the menu and photos need
> - `ui/Nx.UI.Components/Views/Details/`
> - `ui/Nx.UI.Components/Views/WorkspaceView.axaml`, `.axaml.cs`: the host of the sheet, if it needs one
> - `ui/Nx.UI.Components/Controls/AttachmentPreviewControl*`
> - `ui/Nx.UI.Components/Themes/ThemeResources.axaml`, `Icons.axaml`
> - `ui/Nx.UI.ViewModels/Workspace/`
> - `ui/Nx.UI.Core/Resources/Strings.resx`, `ui/Nx.UI.Core/Resources/Strings.en.resx`, `ui/Nx.UI.Core/Localization/LocalizationService.Strings.cs`
> - `tests/app/Nx.UI.Tests/`, `.agents/skills/avalonia-client/`

## Context

The owner asked on 2026-12-31: "nghiên cứu lại UI/UX mobile làm tốt hơn". Prompts 743 to 748 answer it and run at the same time. This one is what opens from a message, how a photo or file looks, and the page about a group or a customer.

Short names below: V = `ui/Nx.UI.Components/Views`, C = `ui/Nx.UI.Components/Controls`, Th = `ui/Nx.UI.Components/Themes`, VM = `ui/Nx.UI.ViewModels`, T = `tests/app/Nx.UI.Tests`. "The skill" is `avalonia-client`.

## Findings

Read in the source at 20c14f31 and seen in headless pictures of the app; no real phone was used. Look lines up again by name.

- **(7) Long-press menu covers the message, two trash icons.** Confirmed in `V/Timeline/MessageActionsBar.axaml`. Largest test change in B.
- **(11) Photo shown with a file card.** `C/AttachmentPreviewControl.axaml` always shows the info row; download is 28x26.
- **(12) Group details.** Two pencils for one command, 34 px header buttons, wrapping 11 px labels, both board rows run `OpenBoardCommand`.
- **(13) Customer details.** The cross is 24x24 and removes at once: `OmnichannelAssignmentViewModel.RemoveAgentAsync` (380) goes straight to `ApplyAssigneesAsync`. Ask first; undo would be a second write that may be refused.

## Tasks

1. **Message menu (7), compact only.** Bottom sheet with a preview of the message, reactions 48, rows 48. Recall gets an undo icon; "delete for me" stands apart in Danger. The pointer menu stays.
2. **Photos and files (11), compact only.** No file card under a picture that rendered; time on a `Nx.MediaScrim` pill; saving stays in the viewer. Files: name 15, download 44, storage state only when it matters. An undecodable or failed picture keeps its card.
3. **Details (12, 13).**
   - Same title as on desktop; one pencil, 44; rows 48 with 16 px text; one row "Thành viên (5)".
   - The two board rows must not look like two places: use one row unless they get different targets.
   - Quick actions 48 with one-line labels.
   - "Phân công" 44; the cross 44 with a question; "Gộp khách hàng" last.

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

Look at `before/` first, and at your own pictures at full size before you call a step done: nothing cut, nothing overlapping, one left edge, texts centred in their buttons. Put before and after, light and dark, on the branch `pictures/745-phone-message-menu` (pictures only, no parent), and show the main ones in the PR. If something looks wrong although this prompt asks for it, make it look right and say so in the PR.

What to show: the menu on an own and another message; photo, file, broken photo; group details; customer details; 360 and 390, light and dark; desktop 1366 details.

## Constraints

- A sheet opened by a long press must not be closed by the release of the same finger.
- The plausible wrong result is removing an agent from a conversation at the first touch, as today: it asks first.
- An undecodable or failed picture keeps its card, so that nothing disappears.
- The label row in the details panel is added by 744; colours of bubbles, head and composer are its work too.
- No server, wire or database change (D1, D5). No message text, name or phone number in a log (D17).
- The other prompts of this series change neighbouring files: 743 polls, 744 chat head, bubbles and composer, 745 message menu, photos and details, 746 lists and contacts, 747 CRM, 748 sign-in, Me and settings. Keep to your own lines in shared files. The number of scrims in `DialogKeyboardHeadlessTests` can merge without a conflict and still be wrong: after each merge of master count again and run that class.
- Stay strictly inside `Declared paths`; an edit outside them is a blocker issue.

## Definition of done

- [ ] On a phone the message menu is a sheet that shows the message it is about; recall and delete have different icons; the desktop menu is unchanged.
- [ ] A photo that rendered has no file card under it on a phone; a photo that failed still has.
- [ ] Removing an agent asks first; a test proves that nothing is sent before the answer.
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

- Head, bubbles, composer (744), polls (743).
- Swipe gestures on rows and messages: they need a trial on a real phone first.
