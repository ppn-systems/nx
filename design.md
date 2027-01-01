# Admin portal: the new design standard, and what changes on each page

Base: `f3e20273`. Pictures and the changed CSS: `mock/`. Findings are numbered A1–A55 and B1–B52 in the order of the two UI reviews
(a list with one line each stands at the end). Names, numbers and addresses in all pictures are invented.

What was and was not checked: `mock/shoot.mjs` measured all pictures of the pages at 390, 768, 1366, 1440 and 1920 px (the widest pages also at 1000 and 1280), light and
dark, under a strict content policy, without page script. Result: no control out of line, no sideways scroll, no text under the contrast limit. Cut with an
ellipsis are only very long names, each with the whole text as title. On top of that `mock/trials.mjs` draws what a mock-up likes to hide:
nothing yet, nothing found, 1000 rows, names and numbers at their limits, a member with one area and no right to add, English, and the second brand
(`trial-*.png`). `mock/check.mjs` repeats the rules of `PortalStyleTests` over the changed sheets: no second rule, both dark blocks equal. Not run: the .NET
tests and `smoke.mjs`; the mock-up is not the Blazor site, and "class used in markup" can only be proved once the pages are changed. 1000 rows were only laid out as HTML; how fast Blazor draws them is not known (the list loads in portions, as today).

Drawn are twelve pages and six states; the other pages (tasks, steps, figures, reminders, groups, rooms, storage, announcements, requests, devices, sharing, duty, tags, replies, proxies) are described in words and use the same parts.

## 1. The ideas, in order of weight

1. **One line of controls is one component.** The fault the owner saw ("Lọc" at label height) came from each page laying out its own bar. There is now one bar, and no page can misalign it.
2. **Data starts high.** First row: people 416 → 217 px, audit 380 → 217, customers 217, channels 169 (1440 px). On a phone: audit 170, customers 226 (was about 859), people 279.
3. **One yellow button instead of two yellow strips.** "7 mục cần xem" in the bar opens a short list. Its number is the sum of the red numbers in the menu, so the page never shows two counts that disagree.
4. **The menu shows pages, not only areas**, where there is room (from 1280 px).
5. **Colour means something is wrong.** One solid blue button per view; red buttons only for what cannot be taken back; coloured badges only for what needs attention.
6. **Folding stays** where the owner asked for it, with one arrow everywhere, and a closed part says in one line what is in it.
7. **The same act looks, reads and sits the same everywhere.**

Kept as it is: the font of the Vietnamese portal, the blue of the brand and its white mark, the light grey page, white cards, the two themes, the native popover menu, the dialog with its focus rules, the phone bar at the bottom, and all privacy rules of D12/D17.

## 2. Tokens

| Group | Values | Change |
|:--|:--|:--|
| Type | 12 badge · 13 label, table head, help · 14 text · 16 card title · 18 dialog title · 24 page title and figures · 28 first figure only | card title 18 → 16 |
| Font | Be Vietnam Pro first in both languages | the English portal led with IBM Plex Sans, which misplaces the marks of "Tổ", "Đỗ", "tiếp", while all names there are Vietnamese too. The Plex files stay as a fallback |
| Weight | 400 text · 500 button, value · 600 title, name | only the name of a row is 600 |
| Spacing | 4 · 8 · 12 · 16 · 24 · 32 · 48 | none; used by rule (below) |
| Control height | 36 px; 44 px for a finger (`pointer: coarse`) | search, select, button, segmented control and "…" all have exactly this height |
| Row | 48 px; 56 px with two lines; head 40 px | was 58–77 |
| Radius | 6 small · 8 control · 12 card | was 8 · 10 · 16 |
| Widths | `--content-max` 1600 · `--detail-max` 1200 · `--form-max` 640 · `--side-width` 232 · `--rail-width` 88 | was 1360 for all |
| Edge of a button | new `--button-border` `#c3ccd6` / `#46525f` | fields keep the 3:1 edge, buttons become quiet |
| Shadow | cards none; only what floats | |

Spacing rule: 4 inside a group of words, 8 between controls of one line, 12 between bar and table, 16 between cards, 20 inside a card, 24 between parts of a form. A parent sets the gap (`gap`); children have no outer margin. That is what ends "dính nhau".

Measured contrast (limit 4.5 for text, 3 for edges). `--surface-page` is not changed, because the legal pages, the manifest and `index.html` repeat it. Both brands of `brands.css` were looked at, light and dark: the side menu takes the brand's own `--hero-*`.

| Front | On | Light | Dark | Limit |
|:--|:--|--:|--:|--:|
| text-primary | surface-page | 14.92 | 16.23 | 4.5 |
| text-primary | surface-1 | 16.46 | 14.43 | 4.5 |
| text-primary | state-hover | 15.47 | 13.14 | 4.5 |
| text-secondary | surface-page | 6.47 | 8.96 | 4.5 |
| text-secondary | surface-1 | 7.14 | 7.97 | 4.5 |
| text-secondary | surface-2 | 6.07 | 6.73 | 4.5 |
| text-secondary | state-hover | 6.71 | 7.26 | 4.5 |
| link | surface-1 | 7.75 | 9.95 | 4.5 |
| link | surface-page | 7.02 | 11.19 | 4.5 |
| link | accent-soft | 6.63 | 8.27 | 4.5 |
| accent-contrast | accent | 6.35 | 9.02 | 4.5 |
| accent-contrast | accent-hover | 8.57 | 11.29 | 4.5 |
| surface-1 | danger | 6.47 | 6.81 | 4.5 |
| success | success-soft | 5.72 | 8.83 | 4.5 |
| warning | warning-soft | 6.11 | 9.17 | 4.5 |
| danger | danger-soft | 5.59 | 6.12 | 4.5 |
| danger | surface-1 | 6.47 | 6.81 | 4.5 |
| info | info-soft | 5.43 | 7.47 | 4.5 |
| hero-text | hero-bg | 10.48 | 15.63 | 4.5 |
| hero-muted | hero-bg | 7.31 | 8.80 | 4.5 |
| hero-text | hero-active | 6.63 | 8.88 | 4.5 |
| control-border | surface-1 | 3.97 | 4.69 | 3 |
| control-border | surface-page | 3.60 | 5.27 | 3 |
| control-border | accent-soft | 3.39 | 3.90 | 3 |
| accent | surface-1 | 6.35 | 8.29 | 3 |
| accent | surface-page | 5.76 | 9.32 | 3 |
| button-border | surface-1 | 1.62 | 2.13 | - |

The edge of a button may be under 3:1: its words name it, and the words have the contrast (WCAG 1.4.11 asks 3:1 only of what is needed to find the control). Fields, boxes and switches keep the strong edge.

## 3. Anatomy of a page

```
bar 56:   organization ............................. [7 mục cần xem]  (NM) name
menu 232  title 24  count                            [second] [+ main] […]
          search 360 | choice | choice | Lọc (n)      ............ [sort / view]
          chips of the filters in use (only when there are any)
          card: head 40 (sticky) · rows 48/56 · foot "Đang hiện 12 trên 60 khách" [Tải thêm]
```

Everything starts on one left edge at every width. At most one solid blue button. The second line under a title is only for what must be known (as on the file library).

Three forms of the frame: from 1280 px the side menu with the pages of the open area; 900–1279 px the icon rail of today, and the pages on a line of their own under the bar; below 900 px the bar at the bottom and the pages on one line that scrolls with the present page in view. On a phone the page line names the page, so the title is only for the screen reader and the count takes its place. A member with one area has no side menu and the whole width; the pages of the area stand in the bar (`trial-one-area-1366-light.png`). Who may not add or change sees no button for it, not a grey one. Without work waiting there is no yellow button, and on the overview it is left out, because the overview lists the same.

## 4. The shared parts

Picture: `mock/components-1440-light.png`, `-dark.png`. In brackets the class or component.

**Page head** (`.page-header`): title, `.page-header__count`, actions at the right: at most one secondary, one main, "…". "Thu gọn tất cả" is a quiet button here and no longer a line of its own.

**Search and filter bar**, settles A6 (`ListToolbar`, grown from `CustomerFilterBar`; class `.toolbar`). Always on one line, by construction:
- only `ListToolbar.razor` may write the class `toolbar`; a guard test says so. Pages hand over parts (`Search`, `Quick`, `Panel`, `End`), never a layout;
- every control in it has the one height; labels are hidden from the eye inside it, for the screen reader they stay. The default of a choice names it ("Mọi hành động");
- results, help and errors of the search float (`.search__found`), so nothing can push a neighbour down. There is no wrap between search and "Lọc";
- below 900 px only search and "Lọc" remain; the quick choices move into the panel;
- the browser check measures it on every page (plan, prompt 1).
States: a choice in use is tinted (`.is-set`); "Lọc" carries the number; chips appear under the bar only when the panel is in use; "Xóa lọc" in one place.
Filters are in a 360 px panel under the button (`.menu.filter-panel`), a sheet from below on a phone. The list stays visible and changes at once. Foot: "Xóa lọc" · "Xong" (no number: the server sends none for people).

**Table** (`table.grid`): head stays in view from 900 px; text left, numbers right, `.cell-fix` for what never wraps; only the name is bold. The name opens the row and the whole row can be pressed. At most one secondary button per row, only where it is the next step; all else in "…", delete last and red. Never two looks for row actions. Times in words ("Hôm nay 15:10"), full date as title. On a phone a row is a short card; short facts share a line ("Loại Có sẵn  Số người 2", `.grid--brief`), and a long name takes a second line, since nobody can ask a title there.
Where columns do not fit, one goes: people lose the email below 1400 px, customers "Đã mua" and channels the proxy below 1280.

**Bulk bar** (`.bulk-bar`): number · "Bỏ chọn" · actions · the locking one last · "…". On a phone one line: number, "Bỏ chọn", first action, "…".

**Foot of a list** (`.pager`): inside the card. Numbered pages are not used.

**Head of one thing** (`.detail-head`, `.head-facts`): back link with the word of the menu, portrait 56, name, one line, actions; then up to four facts. Tabs (`.tabs`) are underlined words.

**Parts and folding** (`Fold`, `.fold__summary`, `.setting`): one arrow (right = closed, down = open), also for `details.more`. Closed shows a summary. A part that is never closed has no arrow. The title lines of cards side by side are level: each card begins with a line as high as a control.

**Form**: at most 640 px wide; short values in short fields (`.field--short`), two to a row where they belong together. Label above, help under. Optional fields say "(không bắt buộc)"; the rest must be filled. An error stands under its field, the field is marked and named by `aria-describedby`, and focus goes to the first one. What the server says stands between body and buttons (`.dialog__error`), always in view.

**Save bar** (`.save-bar`): only when something changed: "Chưa lưu: Tên tổ chức, Đăng nhập. Có 1 ô cần sửa" · "Bỏ thay đổi" · "Lưu". Leaving asks (`NavigationLock`). For settings, one role, members of a group, customer sharing. Pages with an edit mode in a card keep "Hủy" · "Lưu" at the right, like a dialog.

**Dialog** (`.dialog`): the title is a sentence of the act ("Thêm nhân viên", "Xóa vai trò “Trưởng ca”?") and is required; the button repeats the verb. Blue by default, red only for what cannot be taken back. Head and foot stay in view, a thin line shows that the body goes on.

**Side panel** (`.dialog--side`, 480 px): the same dialog at the right edge, for reading without losing the place in a list: one audit entry, one file. Never for forms.

**Notice** (`.notice`) in a page: only for what changes what one does next. **Toast**: one sentence, about 8 s, "Hoàn tác" where a real way back exists.

**Nothing, loading, failed** (`ListState`): *nothing yet* says what it is for and has the button that starts; *nothing found* says so and has "Xóa lọc"; *failed* says what failed ("Chưa tải được danh sách thẻ"), that nothing is lost if that is true, and "Thử lại". Loading shows grey rows of the real height.

**Badge**: green works, amber soon, red now, blue not started, grey off. One or two words, always with words. A kind or category is plain grey text.

**Words**: Nhân viên for people who work there, Khách for customers, "Quá hạn" everywhere, "Tải lại", "Tải tệp CSV", "Đóng" only closes. Buttons: verb first, "…" at the end when a dialog follows.

## 5. Page by page

### Frame (`frame`, every picture)
Side menu with pages; company name in full (up to 48 characters); "7 mục cần xem" instead of two strips. Its list says "3 tài khoản kênh cần đăng nhập lại" and "4 giấy tờ nhân viên đã quá hạn", so it is no longer confused with customer tasks ("Việc cần làm").
**The red numbers count only what is late or broken and what this member can act on.** Today "Việc cần nhắc" shows all that is due (10) while the strip says 4. The menu now shows the 4 (`Reminders.Over`); what comes due in 30 days stays on the page and on the overview. On a phone only the number and only the circle of the account; above 99 it reads "99+". The badge stays one line.
Settles A4, A51, A54, B1–B6.

### Overview (`overview-*`)
Two columns: what needs you, and under it the last acts; at the right customers now, channels and staff. Each line: dot, words, number, arrow; five at most, worst first, then "Xem thêm 3 mục". A new company sees three first steps with a tick for what is done, and never "ổn" without a channel. A block that fails names itself and stands under its heading.
Settles B7–B9. Left out: a row of quick buttons (each is one press away in the menu, and it asked for the eye before the work did) and charts here; the page is for acting, the figures page is for reading.

### People (`members-*`)
Columns: name with job, email, highest role ("+2" for more; "Thành viên" only when it is the only one), last sign-in, what needs attention. Rows all 56 px; a long role takes two lines and its "+2" is never cut off. The retention line leaves the head of the page: "Thời hạn lưu hồ sơ…" in the "…" of this page opens a dialog with the sentence for every reader, and the field for who may change it. (It does not go to Settings: that page needs another right, and most who read staff records could not open it.) The panel holds the filters that exist today: contract, missing details, past the time of keeping. Adding asks first "Cho đăng nhập vào Nx"; email and password appear only then, and the button is always "Thêm nhân viên". Changing roles of several starts empty.
Settles A2, A5, A11–A13, A16, A52, B49. A14 and A15 in part: **the server sends no total for people, no sort, no department and no role filter. Until it does, write "Đang hiện 16 người" and no number beside the title**, as in the picture. Department is free text today; first offer the ones in use as suggestions.

### One person (`person-*`)
Head with phone, email, end of contract, last sign-in. Main act "Đặt lại mật khẩu", the rest in "…" (roles, lock, leaving; merge and delete last). Five tabs instead of seven: Hồ sơ, Hợp đồng và lương, Quá trình, Giấy tờ, Tài khoản; old links still open the right one. Read in two to three columns, edit in place in the card. Side column: account (state, roles, groups, "Xem thiết bị"), and what needs attention, taken from `StaffMissing` and the contract. The date of the last password change is not sent, so it is not shown. "Đặt lại mật khẩu" is there only with an account and the right to do it. Leaving has a ticked "Khóa tài khoản và đăng xuất mọi thiết bị" for who may lock: first the date, then the lock, each result said. Papers as rows, not as cards. Secrets are shown only on press, as now.
Settles A7–A10, A17–A24.

### Roles and one role (`roles-*`)
List with search, kind and number of people. One role: groups at the left, a summary with warnings in the 320 px side column, save bar. Warnings of a new role wait until something is ticked. Comparing starts with the two or three roles chosen, a tick instead of a green "Có", "chỉ hiện chỗ khác nhau". `compliance.oversee.read` is never ticked for anyone and saving keeps its two presses.
Settles A25–A29. "Quyền chính" keeps listing areas; a role has no description field (A28 in part).

### Reminders
Groups "Quá hạn (4)", "Trong 7 ngày", "Trong 30 ngày"; columns person, matter, due badge; the row's button is the next step ("Thêm hợp đồng", "Cập nhật giấy tờ"); "Nhắc lại sau…" in "…", with the reason when it cannot be put off. Settles A30, A31.

### Groups of staff and their members
The name opens the members; rename and delete in "…". Members page shows members only; "Thêm người" opens the picker with search and ticks, "Thêm 5 người". Save bar and the question on leaving. Settles A3, A32, A33.

### Chat rooms
Name opens the room and is the title of its page; "Đóng nhóm" goes into "…". Bar like all others. Settles A34, A35.

### Settings (`settings-*`)
Two parts per row: words left, fields right, 1200 px at most. Three folding parts as today (organization, sign-in, internal messages). Save bar with the number of faults. A stricter sign-in rule asks in blue and says who is signed out. Settles A10, A36, A37.

### Storage and files (`files-*`)
Storage: main button "Xem và dọn tệp", names with size and share side by side, the limit is one short field behind "Đổi giới hạn". Files: kind, place, "Lọc", sort; the figures stay in the library, behind "Số liệu" in the head, and open in the side panel (`files-figures-*`): totals by kind, and the senders and places that take most, each pressed to narrow the list. (They do not move to Storage: that page needs the right to settings, the library does not, and it is the only way to the files of one person.) The number in the head stands only without a filter; "Chọn tất cả" only with the right to delete; cards start with the name, then kind, sender, time. **A file of a private channel or a 1-1 message has no name anywhere: kind and size stand in its place, with a lock.** Detail in the side panel: "Trước/Sau" at the top, "Tải xuống" main, delete in "…". Settles A38–A43. The sentence that every look is logged stays.

### Announcements, data requests, own devices
Announcements: now and planned on top, past folded with a count. Requests: badge of one or two words, reason as text and in the side panel, choice by state. Devices: this one first and plain; "Đăng xuất mọi thiết bị khác" in the head, with the number. Settles A44–A46, A49.

### Audit log (`audit-*`, `audit-search`, `audit-detail`)
Bar: who · what · when · "Lọc"; the five ready questions are the first options of "what". The people found float under the field and can be walked with the arrows. The group has its own column, only "Bảo mật" is coloured, and amber, not red: a changed password is no fault. On a phone the arrow into the detail stays. A row with more opens the side panel, which offers "Lọc theo Lê An". Settles A1 (the owner's picture), A47, A48, A55.

### Customers (`customers-*`), tasks, steps, figures
Board (`customers-board-*`), which opens first as today: "Thêm khách" and the search of the list are there too. The server cannot search a board, so what is typed shows its hits as the list, and clearing the field brings the board back; the words stay in memory, never in the address. Bar: all / late / today / no date with their numbers, pipeline, "Lọc". Card: name, what is next (late in words and red), channel and person; no boxes around "…", no underlined names. Columns are the ground, cards stand on it; six columns fit beside the menu from 1366 px. Customers outside the pipeline stand beside the count at the top, on a phone under the board. Moving and closing in the same dialogs as on the record.
List: step and pipeline in one cell, first tag with "+2". Its quick choices are step and person: the packet has no filter by date of the next task, only the board has. On a phone: name; number and last message; step and person; tags.
Settles B10, B11, B13–B19, B27.
Tasks: one table, grouped by day, "Xong" secondary and outlined; "Hoàn tác" after it. Steps: one line of help, the table starts under the tabs; archiving says how many customers stand on the step. Figures: one bar, period as a choice; numbers right, sorted column with an arrow, values over bars for 7 days. Settles B24, B26, B31–B36.

### One customer (`customer-*`)
Order: next task (the one blue button), care with a line of steps one can press, history; at the side contact, tags, closed orders. With more than seven steps or on narrow screens with long names the present choice list stays. Expected value: "Hiện giá trị" on press. Settles B28–B30.

### Channels (`channels-*`) and sharing, duty, tags, replies, proxies
Columns: account, state with one line of reason, manager ("Chưa có" when none), proxy, last activity. Troubles first. The name opens how new customers are shared out, the page one comes for most; on a phone a proxy is named only where there is one. Help about accounts nobody serves, and the way to the proxies, stay. The button in a row is the repair ("Dán mã mới", "Đăng nhập lại"). "Chia khách" shown per account where the page knows it. New code for a known Page skips the question which Page.
Sharing: save bar; people at the left, rules at the right; plain words "Nhận nhiều hơn người khác" and "Tính lại lượt từ đầu".
Duty: small figures that filter, "Nhận được ngay 1 · Chưa trực tuyến 15"; one state per row, the one that decides; "Cho nhận"/"Tạm ngừng" as the row's button and for several at once.
Tags: two columns of cards at most 1200 px; replies: title first, then shortcut and text, in list and form.
Settles B37–B49.

### Sign-in (`signin-*`)
Same look. "Mã tổ chức, email hoặc mật khẩu chưa đúng" never says which; "Người quản trị gửi mã này cho bạn"; "Hiện" for the password; what to do when it is forgotten; the server as a plain name. Settles B50, B51.

Words and states everywhere: A20, A21, A50, A53, B20–B23, B25, B52.

## 6. Left out, and why

| What | Why |
|:--|:--|
| Searching inside the board | no text in the packet of the board; the hits show as a list instead |
| Totals, sort, department and role filter for people (A14, A15) | needs a new packet field and so a new wire version: one later prompt with the client |
| Money per step on the board (B12) | the server sends it, yet values are hidden on purpose: owner |
| Ctrl+K finder, saved views, dense rows | useful for thousands of entries; more to learn and to keep now |
| Folding the side menu, remembering columns | would store more in the browser; the rail already covers narrow screens |
| Export of the audit log | personal data leaves the system: owner |
| Undo of "Xong" on a task when the server has no way back | no packet found that reopens a task. Hold the sending for 8 s, or leave it out: decide after reading the server rule |
| Numbered pages, a filter column at the left | the server pages by cursor; the panel leaves the width to the table |

## 7. New classes

`page-header__count`, `page-header__note`, `fold__summary`, `facts--rows`, `is-empty`, `detail--even`, `wide-only`, `btn__glyph`, `btn__glyph--filter`, `btn__glyph--bell`, `btn__glyph--close`, `btn__glyph--reload`, `menu__line`, `field__optional`, `field__with`, `form-grid`, `field--short`, `cell-fix`, `toolbar__quick`, `is-set`, `toolbar__end`, `search__found`, `filter-panel__body`, `filter-panel__foot`, `filter-panel__phone`, `pager--bare`, `backdrop--side`, `dialog--side`, `dialog__error`, `is-broken`, `figures--two`, `state__acts`, `grid--brief`, `person-role`, `wide-words`, `crm-card__line--late`, `board-other`, `stepper`, `setting`, `setting__words`, `setting__fields`, `setting__closed`, `audit-open`, `audit-who`, `bulk-bar__first`, `head-facts`, `file-card__name`, `alerts`, `alerts__button`, `area-group`, `area-pages`, `content--detail`, `nav__badge--folded`, `alerts__words`, `channel-proxy`

Names of the rest are as today. `css/mock-only.css` belongs to the pictures and is not taken over. New icons: `mock/img/icon-{filter,bell,close,reload}.svg`.

## 8. The findings, one line each

- A1 Audit (high): The button 'Lọc' stands at the height of the label, not of the field (the owner's complaint).
- A2 Members (bulk role) (high): 'Thêm vai trò cho nhiều tài khoản' opens with 'Chủ sở hữu' (Owner) already chosen for a signed-in owner.
- A3 UnitMembers (high): Added and removed people are lost without a question when the administrator presses the back link or a menu item.
- A4 All pages (frame) (high): Two permanent yellow notices stand above every page.
- A5 All lists (high): The first row of data starts very low.
- A6 All lists (high): Search and filter look and work differently on nearly every page, so the administrator learns each page again.
- A7 Person page (StaffRecord, Member) (high): The page has no clear main action.
- A8 Person page (medium): The head says only job, department and code.
- A9 Person page (all edit forms) (high): Forms are one column with fields about 1230 px wide.
- A10 All forms and dialogs (high): Errors are far from the field and the field is not marked.
- A11 Members (add dialog) (high): The dialog changes its meaning while you type.
- A12 Members (list) (medium): 'Thời hạn lưu thông tin sau khi nghỉ.
- A13 Members (list) (medium): Rows jump between about 58 and 77 px and are hard to scan.
- A14 Members, Rooms, Roles, Units (medium): No list says how many entries there are, and no column can be sorted.
- A15 Members (filters) (medium): The list cannot be narrowed by department or role, the two questions most asked in a company with departments.
- A16 Members (selection bar) (medium): The first and only coloured action in the bar is the red 'Khóa tài khoản', so the most dangerous one is nearest.
- A17 Person page (tabs) (medium): Seven tabs for one person; on a phone only three fit (358 of 780 px) and nothing says that more follow.
- A18 Person page (leaving) (high): Recording that somebody left does not lock the account.
- A19 Person page (rows and parts) (medium): The same row actions come in three looks on one person.
- A20 Dialogs on the person page, groups and roles (medium): Titles do not say what is being done.
- A21 Person page (buttons of forms) (medium): The main button changes side and order.
- A22 Person page (protected values) (low): 'Giữ nguyên', 'Đổi' and 'Xóa' for an ID number or salary are three radios close together and read like three commands.
- A23 Person page (files) (medium): The tab opens with up to three loose grey sentences.
- A24 Person page (delete part, not found, merge) (low): An empty card 'Xóa thông tin nhân viên' always stands at the end of the first tab with 'Chưa xóa được'.
- A25 RolePage (medium): A role uses only the left half of the screen.
- A26 RolePage (new role) (low): A new, still empty role shows a yellow warning at once ('không có quyền sử dụng ứng dụng') before anything was done.
- A27 Roles (comparison) (medium): Comparing starts with all 13 roles, so the table is wider than the screen even at 1440 (1287 of 1508 px) and on a phone shows a quarter.
- A28 Roles (list) (low): 'Dùng để làm gì' lists the names of permission groups, not what the role is for, and there is no search.
- A29 Roles, Storage, all folding parts (medium): Folding has three looks.
- A30 StaffReminders (high): The list does not help to work it off.
- A31 StaffReminders (low): Explanation and check box use about 100 px before the list, and the number of hidden items stands beside the box that already names them.
- A32 Units (medium): The main job, managing who is in a group, is not named anywhere.
- A33 UnitMembers (high): To add people you go through a second table with the rest of the company under the first one (5155 px at 1440), one press per person.
- A34 Rooms (list) (medium): 'Xem' is an outlined button on each row, while the name, the natural thing to press, does nothing.
- A35 Rooms (one room) (medium): The title stays 'Nhóm chat'; the room's name is a smaller heading inside the card.
- A36 Settings (medium): Settings use a 720 px column at the left, and the right half stays empty at 1440 and above.
- A37 Settings (confirm) (low): Saving a stricter sign-in rule asks with a solid red 'Lưu'.
- A38 Storage (medium): The next step, 'Xem và dọn tệp', is a plain link under the title.
- A39 Storage (limit form) (low): The field for one number and the button 'Lưu giới hạn' are about 1230 px wide.
- A40 Files (high): The first file starts at 775 px on desktop and 959 px on a phone.
- A41 Files (medium): A card begins with the size in bold and then prints up to four unlabelled lines; in a 1-1 message the same name can appear twice.
- A42 Files (figures, phone) (medium): With 'số liệu' open, the page is 133 px wider than a 390 px screen and scrolls sideways.
- A43 Files (detail) (low): Five buttons stand in one footer row.
- A44 Announcements (medium): Each announcement is a full-width card of five stacked lines, and past ones stay open below, so the list grows without end.
- A45 DataRequests (medium): A status badge holds a whole sentence.
- A46 DataRequests (dialog) (low): In 'Yêu cầu dữ liệu của người gửi trong nhóm' the two choices are bare browser radios stuck to their text, the account select starts with an empty line, and the technical.
- A47 Audit (filter panel) (medium): The panel mixes four kinds of things in the same button style.
- A48 Audit (list) (medium): Almost every row carries a coloured badge (orange, blue, red) for its category.
- A49 Sessions (medium): The own device list has a red outlined button on every row, this device included, where it signs you out of the portal.
- A50 All pages (empty and failed lists) (medium): The same situation is answered differently.
- A51 All pages (frame, phone) (medium): On a phone the company name is cut to 'Công ty …' while the user's full name is shown, the page strip wraps to two lines, and the badge 10 breaks into '1' over '0' and co.
- A52 All pages (import, file choice) (low): The import dialog shows the browser's own 'Choose File / No file chosen' in English, and the text speaks of 'CSV UTF-8' and the sign '|'.
- A53 All pages (words) (low): One thing has several names.
- A54 Wide screens (1920) (low): At 1920 the content stays 1360 px wide with empty sides, while tables wrap names and roles and the detail pages are long.
- A55 Keyboard, touch and screen reader (medium): The people results under the audit search cannot be walked with the arrow keys, and a screen reader is not told that a list opened.
- B1 Shell: notices on every page (high): Two stacked yellow notices stand above the title on nearly every page.
- B2 Shell: reminder notice above Việc cần làm (high): The notice says 4 tasks are overdue, but it means staff papers.
- B3 Shell: phone menu (high): The badge '10' breaks into '1' over '0' and covers the word 'Nhân sự'.
- B4 Shell: company name (medium): The company name is always cut, even at 1920 with free space beside it.
- B5 Shell: page strip on phones (medium): The strip of pages wraps to two lines.
- B6 Shell: large screens (medium): At 1920 the content stays 1360 px wide with about 280 px empty on each side, while board columns are only about 217 px and card text wraps.
- B7 Overview (medium): Eight equal rows run over the full width.
- B8 Overview: first day (low): A new company sees green 'Hệ thống đang ổn' although no channel exists and nobody can write to it.
- B9 Overview: block error (low): The red error strip touches the block heading, and 'Đã xảy ra lỗi.' does not say which figures are missing.
- B10 Customers: board head (high): The board, the default view, has neither search nor 'Thêm khách'.
- B11 Customers: board cards (medium): About 30 cards each carry an underlined name and an outlined '…' box, so links and boxes stand out more than what is due.
- B12 Customers: value by step (low): A sales lead cannot see how much money stands on each step; a column head shows only a count.
- B13 Customers: 'Chỉ của tôi' and the card menu (medium): With 'Chỉ của tôi' on, cards of other people still appear, which looks like a fault.
- B14 Customers: words for overdue (low): The filter says 'Quá hẹn', the badge on the same page says 'Quá hạn'.
- B15 Customers: phone (high): On a phone the first customer starts at about 859 px, more than one full screen down.
- B16 Customers: those without a step (low): '17 khách khác…' stands at the foot of a board of about 1700 px and opens a third list while the switch still says 'Bảng'.
- B17 Customers: book filters (high): The open filter panel is about 535 px high and pushes the first row to about 912 px, below a 900 px window, so the effect of a filter cannot be seen.
- B18 Customers: book table (medium): A table of about 4200 px has no sticky head.
- B19 Customers, Availability, QuickReplies, Proxies, Channels: nothing found (medium): An empty search result has no way out, and the customer book uses the same words for 'no match' and 'no customers yet'.
- B20 All forms and dialogs: errors (high): Saving fails and the person cannot see why.
- B21 All forms: required and optional (medium): No field says whether it must be filled; one learns it from a failed save.
- B22 Long dialogs (medium): A long dialog gives no sign that more follows.
- B23 All confirmations (medium): Every confirmation has a red button, including acts that can be undone such as archiving a tag or restarting the sharing round.
- B24 DealStages: archive a step (medium): 'Lưu trữ bước “Mới”?' does not say what happens to the 9 customers on that step, which is the one thing the administrator must know.
- B25 All lists: load errors (medium): 'Đã xảy ra lỗi.' is the whole message on most failures.
- B26 Toasts and quick acts (medium): 'Xong' on a task and a press on a lost reason take effect at once, and the toast offers no way back.
- B27 Closing a deal: board against record (medium): The same act works in two ways.
- B28 CustomerRecord: head (high): The head holds only the name.
- B29 CustomerRecord: expected value (medium): An open deal's expected value can only be seen by opening the edit form.
- B30 CustomerRecord: actions and spacing (medium): Two solid blue buttons ('Có đơn', 'Xong') compete.
- B31 Tasks (high): 31 solid blue 'Xong' buttons in one column pull more than the customers' names.
- B32 DealStages (medium): Title, intro, tabs, heading, two help lines and two add buttons come before the table, which starts at about 495 px at 1440 and 789 px at 390.
- B33 Statistics: filter row (high): The controls do not line up.
- B34 Statistics: comparison tables (high): Numbers are left-aligned, so sizes cannot be compared down a column.
- B35 Statistics: chart (medium): Only the highest value and the first and last day are written.
- B36 Statistics: figures and folds (low): '7 giờ 2 phút' breaks inside a unit on phones, no figure says whether it is better or worse than before, and the page has two kinds of fold (chevron, text triangle).
- B37 Channels: list (medium): Name, platform, manager and proxy are stacked in one cell and up to four lines in the next.
- B38 Channels: way to routing (medium): How new customers are shared out is a main setting, yet it is reached only through '…', and the list does not show how each account shares.
- B39 Channels: new Facebook access code (low): Renewing the code of a known Page shows a second step 'Cho biết Trang nào', which makes one doubt the right Page.
- B40 ChannelRouting: save (high): 'Lưu' is at about 1950 px, and nothing shows that changes are not saved.
- B41 ChannelRouting: layout (medium): Half the width is empty while the page is long.
- B42 ChannelRouting: words (medium): 'Nhận nhiều hơn (1–100)', 'Áp dụng trọng số mới ngay cho vòng hiện tại' and 'vòng xoay' need explaining to an office administrator.
- B43 Availability: top figure (high): A figure of 56 px says 16 people can receive customers, yet only 1 is online and the routing page warns nobody in its list can receive now.
- B44 Availability: phone (high): The badge 'Chưa nhận được vì không trực tuyến' is cut at the card edge at 390.
- B45 Availability: acts (medium): 'Cho nhận' and 'Khóa', the purpose of the page, are only inside '…', and changing ten people at a shift change means about twenty presses or more.
- B46 Tags (medium): One short column lies across about 1290 px with 24 outlined buttons at the far end.
- B47 QuickReplies: list (medium): The search box has no glass icon, unlike every other list.
- B48 QuickReplies: dialog (low): The form asks for the text first, then insert buttons, help and preview, and only then the title and shortcut, against the order in which one names and then writes.
- B49 All tables: row actions (medium): Each page has its own pattern.
- B50 Login (medium): After a failed sign-in the message names e-mail and password only, though the organization code may be wrong too.
- B51 Login: choosing the server (low): The address is shown in raw form, such as ws://…/ws/, and 'Hủy' weighs as much as the main button.
- B52 Words across pages (low): One act has several names.
