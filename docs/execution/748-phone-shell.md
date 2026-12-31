# 748 — Make sign-in, Me and settings fit a phone

> **Type:** feat
> **Scope:** `ui/shell`, `app/shell`
> **Depends on:** none; runs beside 743 to 747 and 749
> **Declared paths:**
> - `ui/Nx.UI.Components/Views/ChooseServerView*`, `RequiredPasswordView*`, `AppShellView*`, `MobileMeView*`, `MobileTabBarView*`, `SettingsModalView*`, `Settings/`, `ProfileModalView*`
> - `ui/Nx.UI.Components/Views/Workspace/CreateGroupDialogView*`, `NewDirectChatDialogView*`, `WorkspaceRailView*` (sign-out only)
> - `ui/Nx.UI.Components/Themes/ControlStyles.axaml` (only this prompt edits it), `ThemeResources.axaml`, `ui/Nx.UI.Components/Behaviors/DialogBehavior.cs`
> - `ui/Nx.UI.ViewModels/`: shell, settings, choose-server, group and new-chat view models
> - `app/Nx.Shell/`
> - `ui/Nx.UI.Core/Resources/Strings.resx`, `ui/Nx.UI.Core/Resources/Strings.en.resx`, `ui/Nx.UI.Core/Localization/LocalizationService.Strings.cs`
> - `tests/app/Nx.UI.Tests/`, `.agents/skills/avalonia-client/`

## Context

The owner asked on 2026-12-31: "nghiên cứu lại UI/UX mobile làm tốt hơn". Prompts 743 to 748 answer it and run at the same time. This one is what surrounds the chats: sign-in, "Cá nhân", settings, the two dialogs that start a chat, and the edges of the screen.

Short names below: V = `ui/Nx.UI.Components/Views`, C = `ui/Nx.UI.Components/Controls`, Th = `ui/Nx.UI.Components/Themes`, VM = `ui/Nx.UI.ViewModels`, T = `tests/app/Nx.UI.Tests`. "The skill" is `avalonia-client`.

## Findings

Read in the source at 20c14f31 and seen in headless pictures of the app; no real phone was used. Look lines up again by name.

- **(29) Sign-in keyboards.** No `TextInputOptions` in `V/ChooseServerView.axaml:212,305,319,333`. Url, Alpha, Email, Password, `ReturnKeyType` and `TextBox.RevealPassword` exist in 12.1.6.
- **(30) iPhone edge swipe.** `OnBackRequested` excludes iOS and `GoBack()` exists. The rule can be tested as a pure function, the gesture itself only on an iPhone.
- **(31) Group and new-chat dialogs.** Floating cards (MaxWidth 440 and 410), close 30x30, list cut at 220.
- **(32) Settings show desktop things.** "Khởi động ứng dụng cùng hệ thống" is not gated by `HasTray` and shows on phones. `EnableNotifications` is read in `ShellToastRouter`, not in the push registration, so the switch does not stop push. Hide and reword now; really turning push off is an owner decision.
- **(33) Small shell buttons.** Back 36, close 30, language button about 30.
- **(34) Cut labels.** Seen: "Thay đổi ngôn ngữ hiển", "Khóa màn hình phiên làm".
- **(35) Safe-area bands, dimming.** Grey bands above white headers; dialogs do not dim the bands.
- **(36) Card in a card at sign-in.** Seen; the server name shows as "chat....".
- **(37) No busy sign, error far away.** `IsBusy` exists, but the view uses it only to disable. The error banner stands above the form (235-246).
- **(38) Me and Settings duplicate.** `SettingsViewModel.OpenAt` always leads Back to a menu nobody opened. Fix that; keep Me's rows. The rename is the owner's.
- **(39) Me search bar.** `FocusMobileGlobalSearchAsync` (AppShellViewModel:624) only switches the tab.
- **(40) Sign-out without a question.** Four entries: AppShellView:202, WorkspaceRailView:93 and 337, SettingsMobileMenuView:149. Ask in all four.
- **(41) Settings text sizes.** 11.5-13.5 today.
- **(42) Second-rank buttons invisible.** Real ("Xem thử thông báo" has no visible frame). The pair Accent on AccentSoft is already in the contrast test.

## Tasks

1. **Shared classes (33, 41, 42).** Class `phone` on AppShellView from the compact layout. Opt-in classes `tap` (44), `primary` (48), `secondary` (AccentSoft/Accent), `row-title`, `row-hint`, `section-head`, `field-label`. Opt-in only: a rule for every Button would change the screens of 743 to 747.
2. **Sign-in (29, 36, 37).**
   - No card in a card on compact; server name whole on its own line; fields 48/16.
   - Keyboard types and return keys; show-password button; Enter moves on and then signs in (KeyBinding as in `V/Customers/CustomerCloseDealView.axaml:30-32`).
   - Progress in the button while `IsBusy`; the error directly above the button, announced and scrolled into view.
   - Same field settings in RequiredPasswordView and AccountSettingsView. Key confirmation unchanged.
3. **Sign-out question (40).** One question at shell level for all four entries, wording from the string files, Danger look, no `Confirm`. Check the texts against `SignOutActiveScopeAsync`: only the session goes, not the local data.
4. **Settings on a phone (32, 34, 38, 39).**
   - Set a "phone" flag in the `ISingleViewApplicationLifetime` branch (`ShellApplication.cs:189`), **not** from width and not from `!HasTray`. It hides autostart, sound and shortcut blocks and replaces the laptop pictures by a switch row.
   - The text must not promise that push stops.
   - Shorter or wrapping labels. Me: title "Cá nhân", no fake search, delete `FocusMobileGlobalSearch`.
   - A section opened from Me closes back to Me; one opened from the menu goes back to the menu.
5. **Full pages (31).** Create group and new chat fill the screen on compact, with the same pattern as `Border#SettingsDialogCard.mobile`. The greeting field shows only when someone in the list can be added as a friend.
6. **Safe area (35, 28).** Paint the top and bottom bands in the colours of header and tab bar; let the dialog scrim cover them. `ShellContent.Margin` is the keyboard lift and Padding the safe area: change neither.
7. **iPhone edge swipe (30), optional.** A pure function: iOS, starts within 20 px of the left edge, at least 60 px to the right, mainly horizontal, then `GoBack()`. Pass the platform in, so it can be tested. The PR says that no iOS build and no device was used. Drop it if it conflicts with horizontal scrolling.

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

- `PhoneKeyboardHeadlessTests`: both `SignIn_TheFocusedFieldStaysInView...` tests take the **last visible TextBox** as the password and need it to start below 300; also `Composer_EndsWhereTheKeyboardBegins`, `SafeAreaThatArrivesLater_IsNotLiftedTwice`; `KeyboardLiftTests`, `KeyboardWiringHeadlessTests`.
- `MobileZaloLayoutTests.MobileSettings_OpensFromMeTab_NavigatesTwoStepDetail_AndReturnsCleanly`; `BackHeadlessTests.APageInsideADialog_GoesBackBeforeTheDialogCloses` (sets the flags directly: keep "detail, then menu" as the default), `TheTrustQuestion_IsRejectedBefore...`, `OnADesktop_NothingIsClosed`.
- `SplitViewsHeadlessTests.RoomNameTopicAndGreetingInputs_AreBounded` (finds the greeting box in the logical tree: hide it, do not remove it); `NewDirectChatModalViewModelTests` (greeting preset on open); `CreateGroupModalViewModelTests`.
- `ControlsFitHeadlessTests`, `StartupBuildHeadlessTests:75`, `SignInFailureTextTests`, `ChooseServerViewModelTests`, `SettingsViewModelTests`, `ShellToastRouterTests`, `DialogKeyboardHeadlessTests` (+1 for the sign-out question).

New tests to add: buttons at least 44 at 380 px; no cut text at 360 in both languages; the phone flag off in a narrow desktop window; sign-out sends nothing before the answer.

## Pictures

The branch `pictures/743-phone-tool` holds `before/` (all phone pictures of today, light and dark), `mock/` (trial pictures of the poll card) and `tool/shoot.sh`. Take it out beside your checkout, not inside it:

```bash
git fetch origin pictures/743-phone-tool && mkdir -p ../phone && git archive FETCH_HEAD | tar -x -C ../phone
```

```bash
bash ../phone/tool/shoot.sh "$PWD" "$(mkdir -p ../phone/after && cd ../phone/after && pwd)" chat
```

It copies a project into `tests/app/Nx.MobPics` and removes it again. **Never commit that project.** The last argument is a part of the picture names; about a minute. Add scenes to your copy for what you change. The status bar, the home indicator and the grey keyboard block are the tool's, not the app's, and so is the black heart. A long press sent by the tool does not open the message menu; the tool opens it by the method the press calls.

Look at `before/` first, and at your own pictures at full size before you call a step done: nothing cut, nothing overlapping, one left edge, texts centred in their buttons. Put before and after, light and dark, on the branch `pictures/748-phone-shell` (pictures only, no parent), and show the main ones in the PR. If something looks wrong although this prompt asks for it, make it look right and say so in the PR.

What to show: server, confirmation, sign-in empty, filled, busy, failed, with keyboard; Me; settings menu, general, account, notifications, theme; create group, new chat, sign-out question; 360 and 390, light and dark; desktop settings and sign-in at 1366.

## Constraints

- `ControlStyles` reaches the whole app.
- The rail's sign-out also changes the desktop.
- Android and iOS keyboards treat content types differently; needs a person with a phone.
- The plausible wrong result is a phone recognised by its width: a narrow desktop window is not a phone.
- The switch for notifications keeps its present effect; its text must not promise more. Real switching off of push is a question for the owner.
- No server, wire or database change (D1, D5). No message text, name or phone number in a log (D17).
- The other prompts of this series change neighbouring files: 743 polls, 744 chat head, bubbles and composer, 745 message menu, photos and details, 746 lists and contacts, 747 CRM, 748 sign-in, Me and settings. Keep to your own lines in shared files. The number of scrims in `DialogKeyboardHeadlessTests` can merge without a conflict and still be wrong: after each merge of master count again and run that class.
- Stay strictly inside `Declared paths`; an edit outside them is a blocker issue.

## Definition of done

- [ ] The four ways to sign out ask the same question, and nothing is sent before the answer: tested for each.
- [ ] On a phone the settings show no autostart, sound or shortcut; a narrow desktop window still does.
- [ ] Server and sign-in fields declare their keyboard type and return key; the password can be shown; while signing in the button shows it, and a failure stands directly above the button.
- [ ] Back from a settings page opened in "Cá nhân" returns there.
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

- Switching off push on a phone, new names for the menu entries: questions for the owner.
- Swipe gestures on rows and messages: they need a trial on a real phone first.
