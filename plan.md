# Plan: the redesign of the portal as prompts

Standard: `design.md`. Pictures: `mock/*.png`. CSS to take over: `diff -ru repo/wasm/Nx.Web/wwwroot/css mock/css` (without `mock-only.css`). Base `f3e20273`.
Take the next free numbers from `docs/execution` at the time of writing (the highest at the base is 827). Names below: R1–R9.

## Order

```
R1 shared parts ──► R2 frame ──► R3 people   R4 one person   R5 roles, groups, reminders
                                 R6 customers   R7 channels   R8 organization   R9 overview, audit, sign-in
```

R1 and R2 one after the other, because both touch every page. R3–R9 may run at the same time. R1 alone already removes the fault the owner showed, on all pages; it can go out by itself.
Nothing here needs a packet, a migration or a server change (checked against the contracts for what the pictures show: people have no total, the board has no text search, the list of customers no filter by due date; the design does without). Later and separate, with a new wire version: totals, sort, department and role filter for people.

## How the groups stay out of each other's way

| Shared file | Rule |
|:--|:--|
| CSS | R1 splits `setup.css` by area, so each group owns one sheet: R3 `people.css` · R4 new `person.css` · R5 new `access.css` · R6 `crm.css` · R7 new `channels.css` · R8 `setup.css`, `files.css` · R9 `overview.css`, new `audit.css`, the sign-in part in new `auth.css`. A new sheet is added to `index.html` and to the list in `PortalStyleTests` in R1 (add `files.css` there too, it is missing today). After R1/R2 nobody edits tokens, base, controls, lists, dialogs, layout. Something missing there: put the rule in your own sheet and say so in the PR |
| Unused classes | `Css_EveryClassIsUsedByMarkupOrScript` fails for a class that no page uses yet. So R1 brings only the shared rules it uses; each group brings the rules of its sheet with its pages |
| Both `Strings*.resx` | R1 adds the shared words. Each group adds its keys directly after the last key with its own prefix, never at the end of the file, and removes only keys with its prefix. Order of merging then does not matter |
| `smoke.mjs` | R1 puts the page list of the layout check into one table, one line per page. A group changes only the flows of its pages and removes its own lines from `pending` |
| `README.md` of the portal, skill `admin-portal` | R1 and R2 write the standard. A group changes only the paragraph of its pages, or nothing |
| Shared components | only R1 and R2. `PeopleList` belongs to R3 and is used by R5: R5 uses it, R3 changes it |

`owners.py` (beside this file) names for each of the 381 `.razor` and `.cs` files the one group that may change it after R1 and R2, and fails on a file with no owner, two owners, or a path that does not exist. At the base it finds no fault. **Where a path below and `owners.py` differ, `owners.py` holds**; copy its lines into the prompts. What it lists under R1 (services, session, shared parts) nobody touches after R1.
Three places where a wide pattern would have taken a file of another group: `MemberAccountView` is one person (R4), `RevokeSessionDialog` goes with the devices (R8), `OverviewFigure` with the figures of customers (R6), and the overview (R9) only uses it.

## R1 — Shared parts, and the controls in line

Paths: `wasm/Nx.Web/wwwroot/css/**`, `wwwroot/img/**`, `wwwroot/index.html`, `wasm/Nx.Web/Components/*.razor`, `Components/Crm/CustomerBookFilters.razor`, `Components/People/PersonFilter.razor`, `Components/Crm/CustomerBookView.razor`, `Components/FileLibrary/LibraryFilters.razor`, `Components/People/{PeopleList,MemberSearchBox,MemberSearchStatus}.razor`, `Components/People/Bulk/MemberBulkDialog.razor`, `Nx.Web.ViewModels/Screens/People/Bulk/MemberBulk.cs`, the users of `ConfirmDialog` under `Components` (`MemberAccountView`, `PersonPage`, `RevokeSessionDialog`, `MemberDialogs`, `StaffSignInTab`, `StaffRowDialog`, `StaffDeleteSection`, `StaffFileDialog`), `wwwroot/js/menu.js`, `Layout/ToastHost.razor`, `Services/ToastService.cs`, every page under `Pages/**` that holds a `toolbar` or a `ConfirmDialog` (only that part), `Resources/Strings*.resx`, `e2e/smoke.mjs`, `README.md`, `.agents/skills/admin-portal/**`, `tests/wasm/**`.

Decided:
1. Tokens of `design.md` §2; `--button-border` stands in `:root` and in both dark blocks. Page colour unchanged. `--font-sans` leads with Be Vietnam Pro and the rule for `:lang(vi)` goes; README, "Fonts", says so. Look at both brands.
2. `CustomerFilterBar` becomes `ListToolbar` with the parts `Search`, `Quick`, `Panel`, `End`, `ActiveCount`, `Chips`, `OnClear`. Every bar of today uses it. Written by hand: Audit (two), Units, UnitMembers, Rooms, Statistics, Members, QuickReplies, Availability. Through `CustomerFilterBar`: Customers, Members, CustomerBookView, PeopleList. And the files page. `Quick` takes a suffix for ids, since it is drawn again in the panel on a phone.
3. The panel is a `.menu` opened by `js/menu.js`, with `role="dialog"`: there the arrow keys belong to the fields and a press inside does not close it, unlike a menu of acts. It is placed by the right edge of its button today; near the left edge it must turn to the other side. Focus goes in and comes back; Escape and a press outside close it. If `smoke.mjs` looks for the open panel in the flow, the script changes, not the design.
4. `ConfirmDialog`: title required; `Danger` false by default. Go through every use and set it only where the act cannot be taken back.
5. `ListState` has three texts (nothing yet, nothing found with "Xóa lọc", failed with "Thử lại"); one arrow for folding; `Fold` takes a summary.
6. Field errors: a small component that draws the error under the field and sets `aria-invalid` and `aria-describedby`; focus to the first one. Used in the forms R1 touches; the groups bring the rest.
7. Toast: optional action and 8 s, paused on hover and focus.
8. Small faults: role of several starts empty with the button off until chosen (A2 — do this first, it is a real danger: `MemberBulk.cs` preselects the first role one may give, and again after the chosen one disappears); numbers in tables right (B34); badge cut at 390 on Duty (B44); "Quá hẹn" → "Quá hạn" (B14); English file button (A52); sideways scroll of the figures of files at 390 (A42).

Wrong way out: another `align-items` in `setup.css`. That is how the fault came about.

Done when:
- [ ] A guard test fails when `class="toolbar` is written anywhere but in `ListToolbar.razor`, and when a sheet gives `.toolbar` a rule outside `lists.css`
- [ ] The layout check (below) runs over every page; the ten bars have no entry in `pending`
- [ ] A test: the bulk role dialog cannot be confirmed before a role is chosen, also after the chosen role disappears
- [ ] `Nx.Web.Tests`, the architecture tests and `smoke.mjs` pass; pictures of the ten bars at 1366 and 390

### The layout check in `smoke.mjs`
Take the function from `measure.mjs` (`measurePage`) into `measureLayout()`. For every page of the table, with seeded data, at 1440, 1366, 1000 and 390 px:
- *in line*: controls with one parent row that overlap in height have equal top and equal height (1 px allowed). Left out: what is inside `.menu`, `.segmented`, `.search__found`;
- *nothing sideways*: `scrollWidth` ≤ `clientWidth` of the page, and no table wider than its card;
- *nothing cut* without a `title`;
- *not stuck*: neighbours that are cards, bars or buttons at least 8 px apart;
- *high enough*: first row ≤ 230 px at 1366 (≤ 275 with tabs), ≤ 300 at 390. A page that cannot, says why in the table.
`pending` holds the pages not redone yet; the check then prints and does not fail. A check that `pending` shrinks to nothing closes R9's last merge. Prove that it bites: give one button a 20 px margin, see it fail, take it back, and say so in the PR.

## R2 — The frame

Paths: `Layout/MainLayout.razor`, `Layout/BrandMark.razor`, `wwwroot/css/layout.css`, `wwwroot/js/**` only for the page line on a phone, `wasm/Nx.Web.ViewModels/Screens/Nav*.cs`, every page for `.page-header` (title, count, actions, fold all; only the head), resx, `smoke.mjs`, README, skill, `tests/wasm/**`.

Decided: three widths as in §3 of `design.md`. `.area-pages` and `.strip` are both in the markup, one shown; only the shown one is in the tab order (`display: none`). The notices become items of the list behind `.alerts`, with the ids `relogin-notice` and `reminder-notice` kept; on the overview the button is left out, as the strips are today. The red number of "Việc cần nhắc" and "Nhân sự" is `Reminders.Over` instead of `Reminders.Count` (the text `Nav_StaffReminders_Badge` and its comment change with it), "99+" above 99; the button has `role="status"` around the number, not around the list. The title stays the word of the menu and takes focus as today. On a phone the present page is scrolled into view without moving the page.
`smoke.mjs` names `.strip a` at about 20 places, most at 1280 and 1366 where the strip is no longer seen: one helper `pageLink(page, name)` that takes the visible one of `.strip a, .area-pages a`. `NavAreaTests` stay; `StaffReminderPortalTests` and `ChannelHealthPortalTests` name the notices and change with them.
Done when: every page reachable by keyboard at 1440, 1000 and 390; a member with one page or one area sees no menu, as today; with no work waiting there is no yellow button; the number equals the sum of what the list names and the sum of the red numbers in the menu (a test).

## R3 — The list of people
Paths: `Pages/People/Members.razor`, `Components/People/{PeopleList,PersonAddDialog}.razor`, `Components/People/{Bulk,Dialogs}/**` (the dialogs serve the page of one person too: R4 uses them, R3 changes them), `Components/StaffRecords/StaffRetentionLine.razor`, `Screens/People/{MembersScreen,PeopleListScreen,PersonAddForm,PersonInput,AccountCheck,AccountCheckRules,GiveSignInRequest}.cs`, `Screens/People/{Bulk,Dialogs}/**`, `Screens/StaffRecords/{StaffRetention,StaffListFilter,StaffMarks}.cs`, `people.css`, own flows, resx `Members_*`/`Bulk_*`, the tests of these.
Decided: columns and order of §5; no total in words while the server sends none; the time staff records are kept is an entry of the "…" of the page, readable for every reader of staff records, its field only for who may change it today; the box in the head is half set while some are chosen (`indeterminate` can only be set by script: a line in `js/`, asked of R1); the highest role comes from `Priority`; never the phone in the list; adding with the switch first. Email column gone below 1400 px: the flows of `smoke.mjs` at 1366 that read the email in the row must look elsewhere.
Done when: rows are 56 px with the longest names of the seed; "+2" tells all roles to a screen reader; adding without sign-in asks neither email nor password.

## R4 — One person
Paths: `Pages/People/{Member,StaffRecord}.razor`, `Components/People/{PersonPage,PersonMergeDialog,PersonPickDialog,MemberAccountView}.razor`, `Components/StaffRecords/**` without the retention line, `Screens/People/{MemberPageScreen,MemberPageState,MemberActivityScreen,PersonMerge}.cs`, `Screens/StaffRecords/**` without the three files of R3, `StaffReminderListScreen.cs` (R5) and `StaffReminderWatch.cs` (R2), `person.css`, own flows, resx `Staff*`/`Person*`, the tests of these.
Decided: five tabs; every old keyword in the address opens the tab that now holds the part; a tab nobody may read is not drawn (rights as now). Secret values only on press and gone on leaving. Leaving with the lock: date first, then lock; a failed lock is said and can be tried again; without the right the box is not there.
Done when: a test for each old address; a test for each of the three outcomes of leaving; the facts in the head never show what the reader has no right to.

## R5 — Roles, groups of staff, reminders
Paths: `Pages/People/{Roles,RolePage,StaffReminders}.razor`, `Pages/Organization/{Units,UnitMembers}.razor`, `Components/Access/**`, `Screens/Access/**`, `Screens/Organization/OrganizationUnit*.cs`, `Screens/StaffRecords/StaffReminderListScreen.cs`, `access.css`, own flows, resx `Roles_*`/`Units_*`/`Reminders_*`, tests `Access/**` and those of these screens.
Decided: saving a role keeps its two presses; the oversee permission is never ticked by choosing a group or copying a role. Members of a group: draft, save bar, question on leaving.
Done when: a test that leaving with changes asks, and that it does not after saving; reminders are grouped by the organization's day.

## R6 — Customers
Paths: `Pages/Crm/**`, `Components/Crm/**`, `Components/OverviewFigure.razor`, `Screens/Crm/**`, `crm.css`, own flows, resx `Crm_*`/`Customer*`, tests `Crm/**`.
Decided: one `ListToolbar` for board and list; `ListCustomers` has no text, so typing on the board shows the hits of the book as the list and clearing brings the board back; the words never reach the address; closing a deal is `CustomerCloseDialog` at every place; the line of steps is a list of buttons with `aria-current="step"`, pressing asks as moving does today; values only on press, never kept, never on the board. Undo of "Xong" only if the server has a true way back: read the rule first, otherwise leave it out and say so.
Done when: first customer ≤ 300 px at 390; on a phone only one column of the board, and every column, closed ones too, can be chosen; a test that searching on the board and clearing ends on the board with its filters; a step's archive question names the number of customers and what becomes of them, by the server's real rule.

## R7 — Channels
Paths: `Pages/Omnichannel/**`, `Components/Omnichannel/**`, `Screens/Omnichannel/**`, `channels.css`, own flows, resx `Channels_*`/`Routing_*`/`Availability_*`/`Tags_*`/`QuickReplies_*`/`Proxies_*`, tests `Omnichannel/**`.
Decided: the name of an account opens its sharing page; the help for an account nobody serves, the way to the proxies and the note on the code stay. Names of platforms and what they can do come only from `ChannelCapabilitiesTable` and `ChannelPresentationTable` (D15). Sharing gets a save bar and the question on leaving. "Nhận được ngay" is who is online and allowed and not away; if the screen does not know one of these, the figure is not drawn.
Done when: troubles stand first; one state per row on Duty, with a test for each pair of states.

## R8 — Organization
Paths: `Pages/Organization/{Settings,Storage,Files,Rooms,Announcements,DataRequests}.razor`, `Pages/People/Sessions.razor`, `Components/FileLibrary/**`, `Components/{StorageHolderTable,GroupSenderRequestDialogView}.razor`, `Components/People/RevokeSessionDialog.razor`, `Screens/FileLibrary/**`, `Screens/Organization/**` without `OrganizationUnit*`, `Screens/People/{DeviceSessionsScreen,DeviceSessionRevokeFailure}.cs`, `setup.css`, `files.css`, own flows, resx of these, tests `Organization/**` without the units, `FileLibrary/**`.
Decided: no name of a file of a private channel or a 1-1 message, in the card, the panel, a title or an alt text (D12), and no name or search word in the address. The figures of the library stay there, in the side panel, and their names narrow the list as today; the right to settings is not asked for them. Detail in the side panel keeps what is audited as it is: opening asks the server as today, and turning to the next file counts as one more look.
Done when: a test that a closed file shows kind and size only; the save bar names the fault and the link puts focus on it.

## R9 — Overview, audit log, sign-in
Paths: `Pages/{Overview,Login}.razor`, `Pages/Organization/Audit.razor`, `Components/{OverviewStatus,AuditSentence}.razor`, `Layout/{AuthPage,ChangePasswordForm,LoginForm,PrivacyNoticeForm,ServerChoiceForm,ServerTrustForm}.razor`, `Screens/{Overview*,LoginScreen,ChangePasswordScreen}.cs`, `Screens/AuditLog/**`, `overview.css`, `audit.css`, `auth.css`, own flows, resx of these, tests `AuditLog/**`, `Screens/Overview*`, `Session/**` where words change.
Decided: the sign-in failure is one text for all three causes; the first-run trust question and the full key stay as they are. The choice "did it / it happened to" and own dates stay in the panel. On a phone the way to the detail stays. The audit panel shows what the row already holds and fetches nothing more.
Done when: the people found can be walked with arrows, Enter and Escape and are announced (combobox with `aria-expanded`, `aria-activedescendant`); `pending` is empty.

## For every prompt
Skills `admin-portal`, `testing`; R4 and R5 also `identity-and-privacy`, R7 `omnichannel`. Ids, `act-*` classes and keywords in addresses stay. No inline style, no package, no font. Both languages. Pictures at 1366 and 390, light and dark, invented data, beside the one from `mock/`. Words in the pictures are proposals: where `admin-portal` or the README fixes a word, that word stands.

## Risks
- The largest one is `smoke.mjs`: the frame and the bar change where things are found. That is why R1 and R2 go first and alone.
- R1 is large. If it must be cut: first bars, tokens and the check; then dialogs, toast, field errors.
- While only part is merged, old and new pages stand side by side. They share tokens, bar and frame from R2 on, so they do not look broken; R3–R9 should still land close together.
