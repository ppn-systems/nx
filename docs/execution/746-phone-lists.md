# 746 — Make the lists, filters and contacts clear on a phone

> **Type:** feat
> **Scope:** `ui/lists`, `ui/contacts`
> **Depends on:** none; runs beside 743 to 745 and 747 to 749
> **Declared paths:**
> - `ui/Nx.UI.Components/Views/ConversationListView*`, `InboxFilterPanelView*`, a new shared sheet view
> - `ui/Nx.UI.Components/Views/Contacts/`
> - `ui/Nx.UI.Components/Views/WorkspaceView.axaml`, `.axaml.cs`: border of the list and host of the sheet
> - `ui/Nx.UI.Components/Views/Customers/`: only the filter button and its panel, so that CRM uses the same sheet
> - `ui/Nx.UI.Components/Themes/FilterPanelStyles.axaml`, `ThemeResources.axaml`, `Icons.axaml`
> - `ui/Nx.UI.ViewModels/`: the list, contacts, filter and mute view models
> - `ui/Nx.UI.Core/Resources/Strings.resx`, `ui/Nx.UI.Core/Resources/Strings.en.resx`, `ui/Nx.UI.Core/Localization/LocalizationService.Strings.cs`
> - `tests/app/Nx.UI.Tests/`, `.agents/skills/avalonia-client/`

## Context

The owner asked on 2026-12-31: "nghiên cứu lại UI/UX mobile làm tốt hơn". Prompts 743 to 748 answer it and run at the same time. This one is what a member sees first: the conversation list, the customer inbox, the filters and the contacts.

Short names below: V = `ui/Nx.UI.Components/Views`, C = `ui/Nx.UI.Components/Controls`, Th = `ui/Nx.UI.Components/Themes`, VM = `ui/Nx.UI.ViewModels`, T = `tests/app/Nx.UI.Tests`. "The skill" is `avalonia-client`.

## Findings

Read in the source at 20c14f31 and seen in headless pictures of the app; no real phone was used. Look lines up again by name.

- **(15) Unread rows look read.** Real: title always SemiBold, preview always muted. The "@" pill is already blue, so leave it.
- **(16) List text sizes.** Confirmed (14/12.5/11/10). Bounded by two 320 px tests.
- **(17) Small buttons.** `+` 32x32, friend row "..." 30x30, request chat button 28x28, list "..." 26 wide.
- **(18) Filter as floating popup.** Possible, but tests reach the panels through `Button.Flyout`. Desktop keeps the flyout. One tap still applies (698 decision 2), so "Xong" only closes.
- **(21) Inbox marks need hover.** The step dot and clock explain themselves only by tooltip. Not pressable (700.5).
- **(23) Swipe on rows, mute from the list.** Swipe as in 8; besides, 688.4 allows only "Xong việc" and "Dời hẹn" on CRM rows.
- **(24) Friends list sparse.** Six people fill the screen; each letter costs a full line.
- **(25) Request cards 310 wide.** `V/Contacts/FriendRequestsTabView.axaml:30,138`, `GroupInvitationsTabView.axaml:31`.
- **(27) Plus menu, wording.** `MobileListPlusButton`'s menu holds "mark all read" and oversight beside create actions: move them to "...". Names fixed by owner decisions stay: the oversight wording (676), "CRM" (700), "Tất cả khách" (705).
- **(28) Empty states, stray line, greys.** `ListPaneHost` BorderThickness 0,0,1,0 (`V/WorkspaceView.axaml:52-57`) and `CustomerRecordRoot` 1,0,0,0 also draw on a phone. `HasNoFilteredFriends` also covers a search without a hit. The colours of the safe area belong to 748.

## Tasks

1. **Rows (15, 16, 21).** Class `unread`: title Bold, preview Medium in TextPrimary, time in Accent (4.61 light, 4.78 dark on a selected row).
   - Compact sizes: name 16, preview 14, time 12, badge 11-12, picture 48, row about 72.
   - Muted rooms: grey count. SidebarBg text on TextMuted gives 5.38/5.56; add the pair.
   - Customer rows get a third line with step and due time instead of hover marks, built through LazyPart/KeptPart.
2. **Targets and menus (17, 27).** 44 minimum. "+" holds only create actions; "mark all read" and oversight move to "...". `CustomerListHeadHeadlessTests` pins which buttons stand in the head.
3. **Filter sheet (18), compact only.** Title, close 44, footer "Xóa lọc" and "Xong". Each tap still applies at once. Inbox, CRM list and customer book share it.
   - Host it in WorkspaceView so that it also covers the tab bar.
   - A Button with a Flyout opens it on every click, so on compact the flyout must be taken off the button.
   - Drop-downs and date pickers inside close before the sheet on Back.
4. **Contacts (24, 25).** Margins 16, small letter headers, rows 64, letter index from about 30 friends, no repeated heading. Requests in one stretched column with two equal 44 px buttons; a title in the empty band beside the icons.
5. **Empty states (28).** Different text for "no friends" and "nothing found"; no pane border on compact; same search field in the book.
6. **Mute from the list menu (23).** The modal and its unmute shortcut use the active room today; give them the row's room. Drop this step if it grows.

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

- `RowPartsHeadlessTests:74` (8x8 dot; no hidden parts built), `OverseeViewHeadlessTests`, `ConversationListEmpty*`, `MobileZaloLayoutTests`.
- `InboxFilterHeadlessTests`: `TheLine_FitsWithThreeDigitCounts_AndNothingIsCut` at 320 in both languages; helper `Panel()` reads `Button.Flyout`; the page test lists `ConversationMoreButton`.
- `CustomerSectionHeadlessTests`: `At320_AllFourChipsAreInSight...`; `OnAPhone_EveryButtonOfEachPage_IsTallEnoughToTouch` (reads the flyout); `TheChooser_FitsAPhoneWithALongName...`; `TheMembersOwnPipelines_AreAPage...` (drags `Border.handle` in `PipelineStepLines`); the 200 and 500 row tests.
- `CustomerListHeadHeadlessTests`, `CustomerBookHeadlessTests`, `CustomerCareCardHeadlessTests`, `CustomerCarePictureTests`, `CustomerPipelinePictureTests`, `InboxFilterPictureTests`.
- `ContactsFriendsProjectionTests`, `ContactRequestPictureTests`, `CompactContacts_InvitationTabs_HideSearch`, `SearchFieldAlignmentHeadlessTests`, `BackHeadlessTests` (order of layers; the sheet becomes one), `DialogKeyboardHeadlessTests` (+1).

## Pictures

The branch `pictures/743-phone-tool` holds `before/` (all phone pictures of today, light and dark), `mock/` (trial pictures of the poll card) and `tool/shoot.sh`. Take it out beside your checkout, not inside it:

```bash
git fetch origin pictures/743-phone-tool && mkdir -p ../phone && git archive FETCH_HEAD | tar -x -C ../phone
```

```bash
bash ../phone/tool/shoot.sh "$PWD" "$(mkdir -p ../phone/after && cd ../phone/after && pwd)" chat
```

It copies a project into `tests/app/Nx.MobPics` and removes it again. **Never commit that project.** The last argument is a part of the picture names; about a minute. Add scenes to your copy for what you change. The status bar, the home indicator and the grey keyboard block are the tool's, not the app's, and so is the black heart. A long press sent by the tool does not open the message menu; the tool opens it by the method the press calls.

Look at `before/` first, and at your own pictures at full size before you call a step done: nothing cut, nothing overlapping, one left edge, texts centred in their buttons. Put before and after, light and dark, on the branch `pictures/746-phone-lists` (pictures only, no parent), and show the main ones in the PR. If something looks wrong although this prompt asks for it, make it look right and say so in the PR.

What to show: chats with read, unread, muted and mentioned rows; customer inbox; filter sheet; contacts, requests, invitations; empty states; 320 and 390, light and dark; desktop 1440 list.

## Constraints

- 320 px with English text and three-digit counts.
- Scrolling speed with a third line in the row.
- The phone number must not reach logs, tooltips or accessible names.
- The names decided earlier stay: the oversight entry (676), "CRM" (700), "Tất cả khách" (705).
- Rows, head and record of the CRM belong to 747.
- No server, wire or database change (D1, D5). No message text, name or phone number in a log (D17).
- The other prompts of this series change neighbouring files: 743 polls, 744 chat head, bubbles and composer, 745 message menu, photos and details, 746 lists and contacts, 747 CRM, 748 sign-in, Me and settings. Keep to your own lines in shared files. The number of scrims in `DialogKeyboardHeadlessTests` can merge without a conflict and still be wrong: after each merge of master count again and run that class.
- Stay strictly inside `Declared paths`; an edit outside them is a blocker issue.

## Definition of done

- [ ] An unread row differs from a read one in weight and colour, not only by its badge; a muted room has a grey count; a test covers read, unread and muted.
- [ ] On a phone the three filters open one and the same sheet from the bottom, Back closes it first, and a tap in it still applies at once.
- [ ] "+" holds only what creates something.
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

- CRM rows, head, record, pipelines page (747).
- Swipe gestures on rows and messages: they need a trial on a real phone first.
