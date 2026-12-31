# 747 — Make the CRM screens clear on a phone

> **Type:** feat
> **Scope:** `ui/customers`
> **Depends on:** none; runs beside 743 to 746, 748 and 749
> **Declared paths:**
> - `ui/Nx.UI.Components/Views/Customers/`, except the filter button and its panel (746)
> - `ui/Nx.UI.Components/Views/Details/CustomerCareCardView*`
> - `ui/Nx.UI.Components/Themes/ThemeResources.axaml`, `Icons.axaml`
> - `ui/Nx.UI.ViewModels/`: the customer, record and pipeline view models
> - `ui/Nx.UI.Core/Resources/Strings.resx`, `ui/Nx.UI.Core/Resources/Strings.en.resx`, `ui/Nx.UI.Core/Localization/LocalizationService.Strings.cs`
> - `tests/app/Nx.UI.Tests/`, `.agents/skills/avalonia-client/`

## Context

The owner asked on 2026-12-31: "nghiên cứu lại UI/UX mobile làm tốt hơn". Prompts 743 to 748 answer it and run at the same time. This one is the CRM: list, board, book, record and the page of the member's own pipelines. Read the decisions of prompts 688, 698, 700, 705 and 710 first; they stand.

Short names below: V = `ui/Nx.UI.Components/Views`, C = `ui/Nx.UI.Components/Controls`, Th = `ui/Nx.UI.Components/Themes`, VM = `ui/Nx.UI.ViewModels`, T = `tests/app/Nx.UI.Tests`. "The skill" is `avalonia-client`.

## Findings

Read in the source at 20c14f31 and seen in headless pictures of the app; no real phone was used. Look lines up again by name.

- **(19) CRM head takes too much.** Decisions 700.2, 705.1 and 710.2 fix the three-part switch, the filter line and the chooser on a line of its own. Only spacing, and a column header that repeats the chosen step, may go. Joining title and chooser needs the owner.
- **(20) Customer record order, phone.** Phone number is a plain 12.5 px text. Copying is allowed. Calling (`tel:`) is not: the client opens only http, https and mailto. The accessible name must not contain the number (705.7).
- **(22) CRM rows cut the step.** `V/Customers/CustomerColumnView.axaml:24-29` MaxWidth 120/108; the picture shows "Tiếp ...", "Đang ..." with free room beside it.
- **(26) Pipeline steps too tall.** Two steps fill half the screen; the colours wrap to a second line. Everything in 710.10 must stay reachable.

## Tasks

1. **CRM rows and head (19, 22).** Step and task share the width: the step gets the free room, and the pipeline name is trimmed before the step name. The full text stays in the accessible name (710.11). Tighter head; drop only a header that repeats the chosen step.
2. **Record (20).** Phone row 48 with a copy button named without the number; next task first; the check becomes "Xong"; "Có đơn" is the primary button.
3. **Pipelines page (26), compact only.** One 56 px row per step, opening to rename, colours, order and archive. Drag handle, up/down and colour names stay.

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

Look at `before/` first, and at your own pictures at full size before you call a step done: nothing cut, nothing overlapping, one left edge, texts centred in their buttons. Put before and after, light and dark, on the branch `pictures/747-phone-crm` (pictures only, no parent), and show the main ones in the PR. If something looks wrong although this prompt asks for it, make it look right and say so in the PR.

What to show: list, one step, board, book, record, pipelines page closed and with a step open; 320 and 390, light and dark; desktop 1440 list and board.

## Constraints

- The phone number must not reach logs, tooltips or accessible names (D17, 705).
- 320 px with English text and three-digit counts.
- The plausible wrong result is saving height by removing something 710 needs: everything reachable today stays reachable.
- Do not join the title and the pipeline chooser, and do not open the dialer: both need the owner.
- No server, wire or database change (D1, D5). No message text, name or phone number in a log (D17).
- The other prompts of this series change neighbouring files: 743 polls, 744 chat head, bubbles and composer, 745 message menu, photos and details, 746 lists and contacts, 747 CRM, 748 sign-in, Me and settings. Keep to your own lines in shared files. The number of scrims in `DialogKeyboardHeadlessTests` can merge without a conflict and still be wrong: after each merge of master count again and run that class.
- Stay strictly inside `Declared paths`; an edit outside them is a blocker issue.

## Definition of done

- [ ] On the CRM list a step name is cut only when the row is really full, and the pipeline name gives way before it: asserted at 360.
- [ ] The number can be copied by one touch, and the button's accessible name does not contain it.
- [ ] On a phone a closed pipeline step is one row of 56, and rename, colour, order and archive are reachable from it; the test that drags the handle still passes.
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

- The filter sheet, conversation lists, contacts (746).
- Swipe gestures on rows and messages: they need a trial on a real phone first.
