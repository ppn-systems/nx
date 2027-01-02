# Nx admin portal (`wasm/Nx.Web`)

Blazor WebAssembly static site for organization administration. See `.agents/skills/admin-portal` for scope, session rules, CSP,
service worker and update behaviour. This file documents the presentation layer: brand assets, the CSS design system and how
to add a page.

## Brand assets

Sources (never edited): `docs/assets/logo-transparent.png` (white glyph on transparent), `docs/assets/logo.png`, `docs/assets/logo.ico`.
The glyph is white, so it is always drawn on a dark ground: the `--brand-tile` ink in the portal (`.brand-mark`). The committed icon
files (favicons, app icons) keep their own navy `#0b1220` background.

Generated files are committed under `wwwroot/img/` (no runtime image processing). Tool: ImageMagick `convert` 6.9.12-98.

```bash
T='#0b1220'
convert docs/assets/logo-transparent.png -fuzz 8% -trim +repage trimmed.png            # 601x354 glyph
# logo.png: transparent glyph on a 256x256 canvas (glyph width 154 px)
convert trimmed.png -resize 154x -background none -gravity center -extent 256x256 -strip -define png:compression-level=9 logo.png
# tile SIZE GLYPH_PERCENT OUT: glyph centred on the brand tile
tile() { convert -size $1x$1 xc:"$T" \( trimmed.png -resize $(( $1*$2/100 ))x \) -gravity center -composite -strip \
         -define png:compression-level=9 PNG24:$3; }
tile 16 70 favicon-16.png;  tile 32 70 favicon-32.png;  tile 48 70 favicon-48.png
tile 180 60 apple-touch-icon.png;  tile 192 60 icon-192.png;  tile 512 60 icon-512.png
tile 512 52 icon-maskable-512.png                                                       # glyph inside the central 80 % safe zone
convert favicon-16.png favicon-32.png favicon-48.png favicon.ico                        # 16, 32, 48 embedded
```

Every PNG stays under 40 KB (the splash loads before the bundle). `manifest.webmanifest` is Vietnamese only (one manifest, no
per-language variants).

`js/boot.js` is the first script of `index.html`, so that it hears a later script that does not load. The splash then says
that the app did not load and offers a reload; `Program.cs` calls the same (`nxBoot.fail`) when the start throws.

## Design system

One coloured surface (the menu of areas, and half of the sign-in page), white cards with a thin edge on a cool light grey,
the brand colour for what can be pressed or is chosen, and tints only for a state. What is chosen is never drawn with a
shadow: a shadow is a focus ring.

Plain CSS in `wwwroot/css/`, loaded in this order by `index.html`: `fonts.css`, `boot.css` (splash), `tokens.css`,
`brands.css` (generated), then one sheet per group of pieces, each with its narrow-screen rules beside it: `base.css`
(type, focus, page chrome, cards), `controls.css` (buttons, fields, menus), `lists.css` (tables, filters, states, badges),
`dialogs.css`, `overview.css`, `audit.css`, `auth.css`, `crm.css`, `setup.css`, `people.css`, `access.css` (roles, staff groups, reminders), `person.css`, `files.css`, and last `layout.css` (the frame and the screens before
sign-in). `legal.css` styles the two static legal pages, which carry their own copy of the palette. No framework, no
preprocessor, no icon font.

**Brand colours.** `tokens.css` holds the colours of the `nx` brand. Every other brand states `portalColors` (light and dark)
in `brands/<name>/brand.json`; `scripts/generate-brand-assets.py` writes them to `css/brands.css` under
`:root[data-brand="<name>"]`, and `js/brand.js` sets that attribute from the host name. Never edit `brands.css` by hand.

**Fonts.** IBM Plex Sans and Be Vietnam Pro (400, 500, 600), self-hosted in `wwwroot/fonts/` with their OFL texts and loaded with
`font-display: swap`. `--font-sans` leads with Be Vietnam Pro in both languages, for its Vietnamese diacritics.

**Tokens** (`tokens.css`, custom properties on `:root`):

- Surfaces, lightness only: `--surface-page`, `--surface-1` (panels), `--surface-2`, `--state-hover`; `--border-subtle` between
  rows, `--control-border` around anything that can be operated.
- Text and meaning: `--text-primary`, `--text-secondary`, `--accent` (ink), `--link`, and `--success`, `--warning`, `--danger`,
  `--info`, each with a `-soft` tint.
- Chosen and brand: `--accent-soft` (ground of what is chosen), `--brand-tile`, `--hero-*` (menu and sign-in).
- Shape and space: `--radius-sm` 8, `--radius` 10, `--radius-lg` 16, `--radius-pill` (badges, counters, switches and
  avatars only); `--space-1..7` (4 px base); `--control-height` 36 px (44 px for a coarse pointer).
- Type: `--font-sans`, `--font-mono`; `--text-xs` 12 px (badges, area names, chart scales and permission notes only),
  `--text-label` 13, `--text-sm` 14, `--text-md` 16, `--text-lg` 18 (h2), `--text-xl` 24 (h1), `--text-2xl` 28 (figures).
  Headings are 600; no letter spacing and no all-capitals text.
- Layout: `--page-gutter`, `--content-max`, `--rail-width`, `--side-width` (set by `layout.css` on the shell), `--bar-height`, `--tabbar-height`, `--focus-ring`,
  `--duration`, `--duration-dialog`, `--scrim`, `--shadow-card`, `--shadow-float`. The frame changes at 900 and 1280 px;
  the sheets, the row menu and the bulk bar change at 900 px; only the customer board keeps its own width.

**Light/dark:** light in `:root`. The account menu and the screens before sign-in offer the system's theme (default), light or dark; `js/theme.js` sets
`<html data-theme>` before the first paint, and without the attribute `prefers-color-scheme` decides. The dark values stand in two
blocks of `tokens.css` (chosen, and following the system): change both, `PortalStyleTests` compares them. The legal pages keep
following the system.

**Accessibility:** text >= 4.5:1, control borders and focus >= 3:1 in both themes (`PortalStyleTests` computes the pairs);
`:focus-visible` ring on every interactive element; `prefers-reduced-motion` stops animation; `forced-colors` keeps borders on
controls.

**CSP rule.** `wwwroot/_headers` sends

```
Content-Security-Policy: default-src 'self'; script-src 'self' 'wasm-unsafe-eval'; style-src 'self'; img-src 'self' data:; connect-src 'self' wss: ws://localhost:*; worker-src 'self'; manifest-src 'self'; frame-ancestors 'none'; object-src 'none'; base-uri 'self'; form-action 'self'
```

The repository policy keeps `ws://localhost:*` for development only; `deploy-admin.yml` deletes that token so production sends `connect-src 'self' wss:`. The user may type any `wss://` server (owner decision 2026-12-20); `ADMIN_WEBSOCKET_URL` is only the default server and is optional (like `ADMIN_SERVER_PUBLIC_KEY`): when unset the portal opens the choose-server screen on first visit and remembers the choice in the browser. Production should still set both.

**The one storage address.** `wwwroot/js/transfer.js` is the one exception to "no `HttpClient`" and to "do not relax the CSP": it sends
and reads the organization's logo and the files of staff records directly to and from the origin in `Storage:Origin`, reads from it, but
never uploads, the pictures members set of themselves and the files of the file library, and moves no other file. When the GitHub Variable
`ADMIN_STORAGE_ORIGIN` is set, `deploy-admin.yml` writes it there and production sends exactly `connect-src 'self' wss: <origin>`;
otherwise `connect-src 'self' wss:` and the portal sends nothing. A link is a credential that lasts 5 minutes: our code writes it
nowhere, but the browser may print its own line about a failed request.

**The file library** (`Pages/Organization/Files.razor`, only with `compliance.file.read`). `library.js` watches the cards on screen;
`LibraryTileLoader` asks links for those that are pictures of at most 3 MB and may be opened, 12 to a packet, three transfers at once,
200 MB for a sign-in. Every other file takes a press. Every link is audited, so it is used once and kept nowhere. `decode.js`, shared with
`portraits.js`, reads one picture at a time into pixels; the small copies (240 px, at most 200) live in memory only. Each user of
`transfer.js` has a group of its own, so stopping one leaves the others running.
With `compliance.file.delete` too, `LibraryChoice` holds what is ticked and `LibraryDeletionRun` sends it (`LibraryDeleteDialog`).
A card starts with the file's name. A file that may not be opened has none anywhere, whatever the reply carries: its kind and size
stand in its place (`LibraryRules.ShownName`). The detail of a file and the figures ("Số liệu") open in a panel at the side
(`.panel-side` in `files.css`), which the data requests page uses for the detail of a request too. Closing the figures or a detail
changes nothing about the list, and pressing a sender or a place there narrows it and closes the panel.

**Files of a staff record** (`Components/StaffRecords/RecordFiles/StaffFilesTab.razor`). Nothing is fetched without a press: showing the tab asks the server for the
list only, and there are no thumbnails. A picture is put into a dialog by `transfer.js`; its bytes never pass through .NET. A PDF or Word
file has no preview, only a download: a frame or object needs a wider CSP; a `blob:` address opened in a new tab puts the document on the
portal's origin and outlives the sign-out; and a bundled PDF library would parse a file from outside inside the page that holds the token.

So: no `<style>`, no `style="…"` attribute (not even from Razor), no inline script or event-handler attribute, no remote
stylesheet, font, image or script. A state is a CSS class from a fixed set; a dynamic value is a CSS custom property set through
the CSSOM by a file in `wwwroot/js/`. `tests/wasm/Nx.Web.Tests/Guards/CspGuardTests.cs` enforces this.

### Components

| Class / component | Use | Markup |
|:--|:--|:--|
| `PersonPortrait`, `PortraitWatch`, `.portrait` | The circle of a person: initials, and over them the picture they set once `portraits.js` has drawn it. `PortraitWatch` beside an element with an id has the circles inside it watched | `<PersonPortrait Member="id" Name="@name" />` |
| `StaffFilePick`, `StaffFileUploads`, `.file-list`, `.file-bare`, `.file-camera` | The files of a staff record: a part for each kind that holds a file, one part for the kinds without any, the input that chooses a file (and on a touch screen the camera), and the run that sends them with progress and "Hủy" | `<StaffFilePick Files="files" Kind="kind" />` |
| `StaffFilePreview`, `StaffFileDialog`, `.file-preview` | The picture in a dialog with enlarge and download; the form that corrects a file and the question before deleting it | `<StaffFilePreview Screen="Screen" />` |
| `BrandMark` (Razor) | Logo on the brand tile, `sm` 40 px (rail, or top bar on a phone) or `lg` 72 px (sign-in family) | `<BrandMark Size="lg" />` |
| `AuthPage` (Razor) | Every screen before the shell: the brand half and the form half with the language and theme choices. Below 900 px the brand is a strip with logo and name (at most 96 px), the form follows at once and the choices come after it. The sign-in page puts the server's name and "Change server" at the very bottom (`.auth__server`). One text answers a wrong organization code, email or password, and "Hiện" shows what is typed in the password | `<AuthPage><form class="card">…</form></AuthPage>` |
| `.btn` + `--primary` `--secondary` `--danger` `--link` `--sm` `--block` `--icon` | Buttons. `btn--danger btn--solid` is the filled destructive action; `btn--icon` is a round one-glyph button and needs an `aria-label` | `<button class="btn btn--primary" type="submit">Save</button>` |
| `.btn--add` | The one solid button of a page header that adds something: a plus is drawn before its label | `<button class="btn btn--primary btn--add">Thêm thẻ</button>` |
| `.back-link` | The way back, above the page title (a member, a customer, a unit's members, a channel's routing). It stands on the title's left edge and is only as wide as its words; `css/layout.css` places it, so a page adds no wrapper and no class. Going back from the page of a person, a customer or a room (by the link or the browser) puts the focus on the row that was opened and brings it into view (`js/return.js`); a row that is no link names what it opens in `data-return`. Where the way back stays on the page (a room), the title takes the focus when the room closes, and the row takes it once drawn | `<a class="back-link" href="members">…</a>` |
| `.tabs` | The parts of one page (a staff record, roles), drawn like the line of pages; the current button has `aria-pressed="true"` | `<div class="tabs" role="group" aria-label="…"><button aria-pressed="true">…</button></div>` |
| `ListToolbar` (Razor) | A line of controls over a list is `ListToolbar`, nothing else: `Search`, `Quick` (filters that stay in the line; drawn again in the panel on a phone, so the fragment takes a suffix for its ids), `Panel` (behind "Lọc", a popover `role="dialog"` placed by `js/menu.js`), `End`, `ActiveCount`, `Chips` and `OnClear`. Only `css/lists.css` has rules for `.toolbar`. No search text or person's name goes into the address | `<ListToolbar ButtonId="room-filter" PanelId="room-filters" ActiveCount="n" Chips="chips" OnClear="Clear">…</ListToolbar>` |
| `.field__unit-row` | A short number with its unit beside it | `<span class="field__unit-row"><input type="number" />ngày</span>` |
| `.btn.is-loading` | Spinner in place of the label, keeps width; add `aria-busy="true"` and `disabled` | `<button class="btn btn--primary is-loading" aria-busy="true" disabled>Save</button>` |
| `ActionMenu` (Razor) | The "…" button of a row that has more than two actions. A native popover in the top layer, so no scrolling box clips it; Escape and a click outside close it; arrow keys move in it (`js/menu.js`). It also closes when focus leaves it. Without the popover API the items lie in the row instead. A list whose rows hold one needs `@key`, or an open menu can pass to another row. A bottom sheet below 900 px | `<ActionMenu Id="member-menu-…" Label="…"><button class="menu__item">…</button></ActionMenu>` |
| `.field` | Label, control, help and error. `.field--invalid` outlines the control. Keep `role="alert"` on the error and link it with `aria-describedby` | `<div class="field"><label class="field__label" for="x">Name</label><input id="x" /><p class="field__help">…</p></div>` |
| `label.check`, `.check--switch`, `fieldset` / `legend` | Checkbox rows, an on/off setting, groups | `<label class="check check--switch"><input type="checkbox" /><span>Label</span></label>` |
| `fieldset.choices` > `.choice` | One of several options that each need a sentence of explanation | `<fieldset class="choices"><legend>…</legend><div class="choice"><label class="check">…</label><p class="field__help">…</p></div></fieldset>` |
| `.segmented` | A small one-of-a-few control: buttons, the current one with `aria-pressed="true"`, or `label` > radio + `span` | the language and theme choices in the account menu and in `AuthPage` |
| `.table-wrap` > `table.grid` | `td.actions` right-aligned buttons; `.cell-name`, `.cell-date`, `.cell-mail`, `.cell-num` (right-aligned; give the `th` the same class), `.cell-mono`, `.cell-sub` (a second line). An empty cell with a `data-label` shows "—"; delete is the last item of a row menu. `.table-wrap--fit` keeps the head in view where every column fits. Below 900 px each row is a card: give a cell `data-label` with its column name; a cell without one spans the card | `<div class="table-wrap"><table class="grid">…</table></div>` |
| `.state` `--empty` `--loading` `--error` | Empty, loading (with `.skeleton--row`) and error (with a retry `.btn`) blocks, placed inside `.table-wrap` or a `.card` | `<div class="state state--empty"><p class="state__title">Nothing here</p></div>` |
| `.skeleton` `--row` | Shimmer placeholder; shown while the screen's `IsLoading` is true | `<span class="skeleton skeleton--row"></span>` |
| `ListState` (Razor) | The three texts of a list, over the `.state` blocks: nothing yet (`EmptyText`, with `Hint` and one action), nothing found (`IsFiltered` offers "Xóa lọc", `OnClear`) and failed (`ErrorKey` with "Thử lại") | `<ListState IsLoading="…" ErrorKey="…" OnRetry="ReloadAsync" IsEmpty="…" EmptyText="@L["Roles_Empty"]" />` |
| `FieldError` (Razor) | The error under a field: the field splats the attributes it is given (`aria-invalid`, `aria-describedby`), and the first wrong field takes the focus. A field with a help text passes its id as `HelpId` and writes no `aria-describedby` of its own, so that an error never takes the help away | `<FieldError For="au-to" Error="@error" Context="wrong"><input id="au-to" @attributes="wrong" /></FieldError>` |
| `ConfirmDialog` (Razor) | The one question before an act: an `alertdialog` with a `Title`. `Danger` (red) only where the act cannot be taken back | `<ConfirmDialog Title="…" Message="…" ConfirmText="…" Danger OnConfirm="DeleteAsync" OnCancel="_screen.CancelDelete" />` |
| `.figure` | The one big number a page is about, with its label in the line below | `<p class="figure">3</p><p>agents ready</p>` |
| `Fold`, `FoldGroup`, `PageFolds` | A part that folds: the title is the toggle, `Summary` says in one line what a folded part holds, the count and the actions stand beside it, and pressing an action opens the part. Only on a page with two or more parts of real length; with three or more, `FoldGroup` adds one "fold all" button. Folding only hides what is drawn and asks the server nothing. What was folded is remembered in memory by kind of part, never by who, and is gone at sign-out. `Needs` keeps a part with a form or an error open; `Newest` shows five rows of a long list and then "more" | `<Fold Kind="staff.pay" Title="…" Count="n"><Actions>…</Actions><ChildContent>…</ChildContent></Fold>` |
| `.badge` `--neutral` `--success` `--warning` `--danger` `--info` | Status text (the text carries the meaning) | `<span class="badge badge--success">Active</span>` |
| `.backdrop` > `.dialog` `--sm` `--md` `--lg` | `role="dialog" aria-modal="true" aria-labelledby`; `.dialog__header` / `__body` / `__footer`. A bottom sheet below 900 px | `<div class="backdrop"><form class="dialog dialog--md" role="dialog" aria-modal="true" aria-labelledby="t">…</form></div>` |
| `js/dialog.js` | Keyboard behaviour of every `aria-modal="true"` dialog: focus moves to the first field (to Cancel in a `.dialog--confirm`), Tab stays inside, Escape presses the button marked `data-dialog-cancel` unless something in the dialog has `aria-busy="true"`, and focus returns to the opener (a row menu's button, or the page heading when the opener is gone). A dialog writes no focus or key code of its own, only the two attributes | `<button type="button" class="btn btn--secondary" data-dialog-cancel>` |
| `.dialog--confirm` | Confirm variant: cancel on the left of `.dialog__footer`, the act on the right | `<div class="dialog dialog--sm dialog--confirm" role="alertdialog">…</div>` |
| `ToastHost` + `ToastService` (Razor / C#) | `ToastHost` sits once in the shell. `Toasts.Show("Toast_Key")` (key resolved from both resx files; gone after 8 s, later while the pointer or focus is on it). A `ToastAct` adds one button, such as undo | `@inject ToastService Toasts` … `Toasts.Show("Toast_RoleDeleted");` |
| `.toast-region` `.toast--success\|--error\|--info` | CSS behind `ToastHost` (`aria-live="polite"`); on a phone, and while a dialog is open, only the newest message shows | rendered by `ToastHost` |
| Audit log: `.audit-chip`, `.person-filter` > `.person-results` (`PersonFilter`, `js/combobox.js`), `tr.audit-day`, `.audit-person`, `.audit-mark`, `.audit-entry`, `.audit-values` | One member search that ignores accents; the ready questions and the action in the line, "Lọc" with the side (did it or was done to) and the dates. The people found are walked with the arrow keys and chosen with Enter. Active filters can be removed; one heading per day; one page at a time, "Mới hơn", "Cũ hơn" and "Về mới nhất" with the total. A row with more opens a panel at the side that shows only what the row holds. The filters and the place live in the page address, as ids only | `<button class="btn btn--sm" aria-pressed="true">…</button>` |
| `table.grid.people-grid`, `PersonSignIn`, `MemberRoleNames` | The one list of people (`PeopleList`, numbered with `Pager`), for readers of records and of accounts. Columns: name with job, e-mail (from 1400 px), highest role and "+N" ("Thành viên" only when alone), start date (readers of records), last sign-in, what needs attention. From 900 px each row is a grid with the same tracks and 56 px high; below, a row is the name, position (or e-mail) and only what is unusual. A badge marks only an account that is locked, never signed in or still on its first password (the badge says which), without a sign-in or long unseen | `<table class="grid people-grid people-grid--admin">` |
| `.person-page`, `.person-head-facts`, `.person-columns`, `.person-form`, `.person-papers` (`css/person.css`) | A person's page, at most 1200 px: the name, one line of facts, up to four facts asked most, one main button and "…"; five tabs (an old tab address opens the tab that holds its part). The profile has the account and "Cần chú ý" beside it. A form is at most 640 px with short fields two in a row, its refusal under the field (`FieldError`), "Hủy" then "Lưu" at the right; the focus goes into an opened form and back to its button. A menu item drawn by another component tells the account view to redraw, which draws the dialogs. On a phone the facts and fields stand in fewer columns and the tabs are one row that scrolls sideways | `<div class="person-columns">…</div>` |
| `MemberBulkBar`, `.bulk-bar`, `td.cell-select`, `.bulk-list` | The actions on a selection of rows: a `.notice` that stays at the bottom of the view, shown only with a selection. A row that cannot be selected has a disabled box whose label is the reason (`MemberSelectBox`), and once every other row is selected the bar says how many were left out and why. Ticks stay when the page turns; "all who match" takes at most 500, and locking more than 50 asks for the number | `<td class="cell-select"><label class="check"><input type="checkbox" />…</label></td>` |
| `BulkProgress`, `.progress-figure`, `.progress` | A run of many requests in a dialog: the big figure "done / all" over a native `<progress>` | `<BulkProgress Runner="…" />` |
| `.board` > `.board__col` > `.crm-card` (`CustomerCard`, `CustomerClosedCard`), `.board-steps` | The customers in care of one pipeline, one column per step, and last the two `.board__col--closed` columns of the deals won or lost in the last 30 days (`.board__period`); `js/board.js` lets Firefox start the drag. Below 700 px one column shows and `.board-steps` chooses it; until somebody does, it is the first that holds someone. A card also moves through its "…" menu, and a drop on a closing column opens a dialog before anything is sent | `<div class="board"><section class="board__col" data-stage="…">…</section></div>` |
| `table.grid.book` (`CustomerBookView`), `CustomerTagBadge` (`.tag-chip`), `.birthday` | All customers ("Tất cả khách"): seven columns and sortable heads; below 900 px each row is name, phone and one line of step, person and date. A tag is its colour with its name. `.birthday` holds day, month and an optional year | `<CustomerTagBadge Tag="tag" />` |
| `.record`, `.stepper`, `details.more`, `.color-grid`, `CareChart` (`.chart__col`) | Two columns of a customer's page where they fit, with the steps of its deal as a line of buttons; a block that is closed until asked for, also what is seldom needed ("Tùy chỉnh thêm", "Đổi giới hạn", "Chi tiết"); colours offered as a grid with names; bars whose day and value are said as text by tap or keyboard, with the values over the bars for a week or less | `<details class="more"><summary>…</summary>…</details>` |
| `.task-list` > `.task-row`, `table.grid.tasks` | History and the customers behind the board: what it is on the left, its buttons on the right. The tasks page is a table with a `tbody` per day | `<li class="task-row"><div class="task-row__text">…</div></li>` |
| `Pager` (Razor), `.pager` | The one foot of a list, in three forms ("Lists"). Nothing else writes `class="pager"` | `<Pager MoreText="@L["Common_LoadMore"]" IsLoading="_screen.IsLoading" OnMore="LoadMoreAsync" />` |
| `SortHead` (Razor), `.grid__sort` | The whole head cell of a column that orders the list: `scope`, `aria-sort` and the button. Nothing else writes `aria-sort` | `<SortHead Id="book-sort-Name" Sorted="true" OnSort="…">Tên</SortHead>` |
| `.notice` `--warning` `--info` | Message strip (in-page warnings and "changed elsewhere" hints); use `role="alert"` for a problem, `role="status"` for a hint | `<div class="notice notice--warning" role="alert">…</div>` |
| `.swatch` + `--red` … `--indigo` | A tag colour of the app's palette (`TagColor.Palette`). Decorative: always `aria-hidden` with the colour's name beside it | `<span class="swatch swatch--teal" aria-hidden="true"></span>` |
| `.message-preview` `--box` | Message text with its line breaks kept; `--box` sets it on a tinted block | `<div class="message-preview">…</div>` |
| `.qr` | 264 px white square for the login QR (`<img>` only; stays white in dark mode because a QR needs dark on light) | `<img id="qr-login-image" class="qr" src="data:image/png;base64,…" alt="…" width="240" height="240" />` |
| `.page-header`, `.page-header__count`, `.page-header__actions` | The head of a page: title, how many there are (only where the page holds them all: a number the server does not send is not written), then at most one secondary action, one main action and "…". "Fold all" stands there too: `FoldGroup` hands its button to its `Head` | `<div class="page-header"><h1>Title</h1><span class="page-header__count" role="status">11 …</span><div class="page-header__actions">…</div></div>` |
| `.save-bar`, `.save-bar__text` | A page with several parts and one save (the settings): it appears with the first change, names what is unsaved, offers to drop it and holds the one Save button. A part that failed stays named there with its reason. It sticks above the bottom bar, and the page scrolls a focused field clear of it | `<div class="save-bar"><p class="save-bar__text">…</p><button class="btn btn--primary">Lưu</button></div>` |
| `.steps`, `.steps__title` | What to do in order, in a dialog (connecting an account by access code) | `<ol class="steps"><li><p class="steps__title">…</p>…</li></ol>` |
| `.facts` > `div` > `dt` + `dd` | The facts about one thing (the member page): a label over each value, as many columns as fit. `dd.facts__figure` draws a count as a big figure | `<dl class="facts"><div><dt>Devices</dt><dd class="facts__figure">2</dd></div></dl>` |
| `MemberDialogs` (Razor) | The dialogs of the actions on one member, shared by the member list and the member page | `<MemberDialogs Screen="_screen" OnStateChanged="StateHasChanged" />` |
| `AuditSentence` (Razor) | One audit entry as a sentence, with the target name as escaped text | `<AuditSentence Row="row" />` |
| `.card`, `.form-column` | Surface panel; a long form kept to a readable width | `<section class="card">…</section>` |
| `.verdict` `--ok` `--attention`, `.verdict-list`, `.verdict-quiet` | The one large line at the top of the overview, its troubles (the whole line is the link) and a quiet line for what only waits. The green line names what was checked, no more | `<p class="verdict verdict--ok">…</p>` |
| `.figures` > `OverviewFigure` (`.stat`, `.stat--warning`) | Large numbers with short labels, in a definition list; `IsWarning` for a figure that asks for somebody | `<dl class="figures"><OverviewFigure Label="…" Value="12" IsWarning="true" /></dl>` |
| `.card__head` | A card heading with something on its right, such as the time a figure was read and a reload button | `<div class="card__head"><h2>…</h2><button class="btn btn--icon">↻</button></div>` |
| `.activity` | A short list of dated sentences, such as the latest administrative actions | `<ul class="activity"><li>…</li></ul>` |
| `PermissionLabel` (Razor), `.perm`, `.perm__name\|text\|risk\|needs-yes`, `.perm-list`, `.check--perm`, `details.perm-group`, `.perm-group__count` | A permission: name, what it allows, why it needs care. Groups are closed and say how many are held. Permission nodes are listed only under "Nâng cao" (`PermissionNodes`, `.perm__node`) | `<PermissionLabel Entry="@node" />` |
| `table.compare` | Items as columns, facts as rows; the first column stays put while the rest scrolls sideways, so it keeps its shape on a phone. `.compare__group` is a heading row | `<div class="table-wrap" tabindex="0"><table class="compare">…</table></div>` |
| `.stack` `.stack--sm\|--lg`, `.cluster` `--between` | Spacing helpers | `<div class="stack"><p>…</p><p>…</p></div>` |

A page that adds an account of a platform has one button, "Kết nối tài khoản": with one platform in
`ChannelPresentationTable` it connects at once, with more it opens a menu whose entries keep the ids
`#channels-add-<Kind>`. A page shows only the settings that the current choice uses (sharing customers out depends on its
mode), and saving sends what is hidden as it was loaded.

The pages of the channels area (`css/channels.css`): an account's name opens how its customers are shared out, and a row
shows one line of reason and the button that repairs it. Sharing has a save bar and asks before it is left with changes.
On duty, a row shows the one state that decides (`AvailabilityScreen.StateOf`), and the figures above filter by it; who
can receive now is not given as a number while the reading is loading or may be old. Accounts and duty are paged over what
the browser holds, accounts by 20, 50 or 100 and duty by 100.

`PortalStyleTests` fails on a class that no markup or script uses, a custom property that is not both defined and used, and a
`url(…)` that points to no file.

## Lists

The foot of a list is `Pager` (`Components/Pager.razor`) and nothing else, so that every list reads alike. A second foot
for "load more", or a sheet other than `css/lists.css` with a `.pager` rule, fails `PagerGuardTests`.

| The list | `Form` | What it shows |
|:--|:--|:--|
| The browser holds it whole, or the server says a total and can open any page | `Pager.Kind.Numbers` | range and total, size (20, 50, 100), "Trước", page numbers, "Tiếp", "Đến trang" from 10 pages; below 900 px "Trước", "Trang x/y", "Tiếp" |
| The server gives the next part only, without a total | `Pager.Kind.More` (the default) | one button |
| It grows at its top, so a page number would not stay on the same rows | `Pager.Kind.Directions` | the total, and two directions in the words of the page |

Never cut a list before its search or filters: they look through all of it. Never turn a server list into pages by
reading all of it first.

**Parameters of `Pager`.** All forms: `Form`, `IsLoading`, `Class` (further classes) and any other attribute (a `data-*`
mark; never `class`).

- More: `MoreText`, `OnMore`, `ButtonId`, `ButtonClass`, `ChildContent` (what stands before the button).
- Numbers: `Page` (from 1), `Size`, `FixedSize`, `Total`, `TotalIsMore` ("hơn 10.000"), `One` and `Many` (the words of
  what is counted, `Noun_*`), `PageChanged`, `SizeChanged`, `Href` (the address of a page, where the address holds it:
  a page is then a link; `null`: a button) and `ListId` (the id of the table: after a change of page its head takes the
  focus and is brought into view). It draws nothing at a total of 0, and the number alone up to 20.
- Directions: `Total`, `TotalIsMore`, `Many`, `PreviousText`, `NextText`, `FirstText`, `HasPrevious`, `HasNext`,
  `PreviousHref`, `NextHref`, `FirstHref`, `OnPrevious`, `OnNext`, `OnFirst`, `ListId`.

The foot stands below the card or table of its list, never inside it. A press of the page that is shown asks for
nothing. A press while a page is on its way is taken and wins. The words of the foot are the `Pager_*` strings; a button that reads
more keeps the words of its page.

**`PageState`** (`Nx.Web.ViewModels/Screens/PageState.cs`) is page, size, order and direction of one numbered list:
`new PageState(defaultOrder, defaultDescending, orders…)`, then `Turn`, `Resize` (the first row shown stays on the page),
`OrderBy` and `Restart` (both back to page 1; call `Restart` for a new filter or search). The address holds `page`,
`size`, `sort` and `dir`, defaults left out, and never a name or a search text. A page that keeps it there:

1. `_pages.Read(Address)` before it loads, and again on `LocationChanged` for its own path; it loads nothing again for that.
2. `Nav.NavigateTo(_pages.Write(Address, freeText))` after a press, so that Back returns to the page before.
3. After a render with loaded data, replaces the address when `Write` says another one.
4. Passes `freeText: true` while the question holds typed words, and gives `Href` as `null` then.
5. A list held whole calls `Fit(total)` only once it is loaded: before that the total is 0, which would drop the page of
   the address. A list the server pages calls `Correct(rows, total)` after each answer instead, and asks again when it
   says true. Neither asks beyond 10,000 rows.

The size is not kept between visits. A list whose rows lead to a record puts its place into the link as `list-page`,
`list-size` (and its filters likewise, as fixed words or numbers), and the record's way back reads them again
(`Units.razor`, `UnitMembers.razor`).

**`PageItems.Of(page, pages)`** gives the numbers of the foot: at most seven items, the first and last always among them,
`PageItems.Gap` for what is left out.

**`SortHead`** takes `Id`, `Class` (of the button, such as `act-sort-…`), `Cell` (of the `th`), `Sorted`, `Descending`,
`OnSort` and the words.

## Navigation

The frame has three widths. The bar holds the organization's name, the button for what waits and the account menu.

| Width | Areas | Pages of the open area |
|:--|:--|:--|
| from 1280 px | a side menu on the brand's colour, a line each (`--side-width`) | under the open area (`.area-pages`) |
| 900 to 1279 px | a fixed rail, each an icon over its name (`--rail-width`) | a line of their own under the bar (`.strip`) |
| below 900 px | a bar at the bottom, clear of the home indicator | the same line, under the organization's name |

`.strip` and `.area-pages` are both in the markup and only one is drawn (`display: none` takes the other out of the tab
order). The line does not wrap: it scrolls by itself, and `js/menu.js` brings the present page into view without moving
the page. Below 1280 px the bar scrolls away with the page. A member with one area has no menu: the line is the whole
navigation at every width. Every page starts on the same left edge. The legal links are in the account menu (and on the
sign-in pages).

**What is announced.** The number of the button is said to a screen reader once per change by a visually hidden polite region
(`#alerts-live`) that stays on every page; the button itself carries no live role.

**What waits.** One yellow button in the bar (`.alerts`) replaces the strips that stood over the pages: its list names the
channel accounts that need attention (`#relogin-notice`) and the staff matters that are over (`#reminder-notice`), and
each line leads to its page. It is not drawn while nothing waits, nor on the overview, which says the same.

**The red numbers** count only what is late or broken and what this member can act on, and are read from one place
(`NavAlerts`): the accounts that need attention on the channels, the overdue staff matters (`Reminders.Over`, not all that
is due) on the reminders and on People. "99+" above 99. The number of the button is the sum of what its list names and of
the red numbers of the menu. In the side menu the number stands beside the page it is about, on the area only while that
area is closed.

Areas are defined in `Nx.Web.ViewModels/Screens/NavArea.cs`, and the pages of an area stand in the order of its array there:
overview (the landing page of a member who may open an administration page), customers (customers, tasks, figures, sales
steps at `deal-stages`), people (employees, reminders of what is due for them at `staff-reminders`, roles, staff groups), channels (channel accounts, availability, customer tags,
quick replies, proxies), company (settings, announcements, chat rooms, storage, file library), log (activity log, personal data). An area
is shown only when the member may open one of its pages and links to the first such page. Every area name fits one line of
the bottom bar at 360 px.

**Titles.** The title of a page of the menu is its menu word (`Nav_*`, `PortalTitleTests`). Below 900 px, where the line of pages
already names the page, `MainLayout` marks the content `content--named` and the title is hidden from sight only: it stays in
the document and takes focus. A page of an area with one page has no line of pages and keeps its title in sight. An address that is
no page shows "There is no such page" inside the frame (`App.razor`).

## The overview

Two columns from 1100 px, one below it. At the left: what needs attention, worst first, five lines and then "Xem thêm N
mục" (with the open data requests that are not yet overdue as a quiet line); on a first day, while there is no channel
account, the first steps the member may take, a done one ticked, and no line says that all is well; the three latest
administrative actions, asked for last. At the right: for `report.read`, the customers of this moment, which load and fail
on their own, never poll and are no part of the verdict (`CareDays` gives them the day bounds of the figures page;
"unassigned" counts conversations and so has no link to the customer book); channels and employees as one card. A block that
fails names itself under its heading. The button for what waits is not drawn on this page. It shows no contact, message or
phone number. Area icons are `mask-image` files `wwwroot/img/nav-*.svg`, selected in `layout.css` by area class
(`.area--{key}`).

The markup stands in the order of the wide frame (brand, menu, line of pages, button, account), so from 1280 px Tab follows
what is seen in every browser. Below that `order` moves the button and the account above the line of pages, and
`reading-flow: source-order` with `reading-order` keeps Tab in the order seen. A browser without `reading-flow` follows the
markup there; that limit is accepted.

## The CRM's pages

The customers page shows the board or all customers ("Tất cả khách", the book). Both have one `ListToolbar`. The board
has no search of its own: typing shows the hits of the book as the list, and clearing the words brings the board back
with its choices; the words never reach the address. The customers with a task and no step stand in no column: their
list is behind the board, under `#crm-without-step`. That list is a detour, not a view: coming back from a customer
opened out of it shows the list again, any other visit opens the board, or the book if that was the view last chosen.
An address with `view=list` opens the book. On the board, with several pipelines, a chooser picks one and its id is in
the address (`?pipeline=`), never its name; the list behind it also offers every pipeline, the board shows the default
when the address names none. The book is numbered, 50 a page (`page`, `size` in the address, neither while searching);
a live change reads the page shown again and never moves to another. The columns of the board, the closed deals, the
list behind the board and the tasks keep "Tải thêm".

A record has the next task, the care and what was done on the left, and who the customer is at the side. The step is a
line of buttons (`aria-current="step"`); past seven steps, and on a phone when a name is long, it is the choice list. An
amount and a phone number are shown on a press only and are never kept. Closing a deal is `CustomerCloseDialog`
wherever it is asked. The tasks page is one table with a part per day and never filters by pipeline; a finished task
cannot be reopened, so there is no undo. `deal-stages` opens on the steps of the one pipeline, with tabs when there are
several, and one line of help under the table; archiving a step names how many customers stand on it, as far as the
member sees them. What may be changed follows what the server says (`CanChange`). A record shows the pipeline and step
of its deal and can move it to another pipeline. A change event of the pipelines is only a signal to read them again.

## Roles and personal data requests

The role list shows name, main permissions (made from its permission groups), whether it is built in and how many people
hold it, and is searched by role or permission name; the comparison is the second tab and opens with three roles. A role is made, changed, copied or read on its own page (`roles/new`,
`roles/new/{slug}`, `roles/role/{slug}`). The code is made from the name (`RoleSlug`) and the rank follows the question
"Có quản lý tài khoản của người khác không?"; a save never changes the rank of a present role unless the answer changed.
Code, rank, inherited roles and permission nodes are under "Nâng cao". A bar at the foot appears once something is
unsaved, and leaving then asks (`Components/Access/LeaveQuestion.razor`). Saving takes two presses: the first names what
people gain and lose.

## Staff groups and staff reminders

The page of a group lists its members only; "Thêm người" opens a picker with a search and ticks. Adding and removing are
a draft, saved or discarded from the bar at the foot, and leaving the group with a draft asks. Reminders are grouped by
how near they are, counted from the server's date (`StaffReminderListScreen.Groups`); a group's number is shown only when
all its rows are loaded. Each row offers its next step, and "Tạm ẩn" is in its "…" menu.

The data requests list shows kind, subject, due time and state, overdue ones first; a row opens to show when it was
asked, its size and until when it can be downloaded. The server lists newest first only, so opening or reloading reads up to
`DataRequestsScreen.LoadPages` pages before ordering; while older ones remain the page says so above the list.

## Adding a page

1. Add the route page under `Pages/`, in the folder of its feature (`Crm`, `Omnichannel`, `Organization`, `People`); its view model and its tests go in folders of the same feature name. Add a `NavItem` in `Nx.Web.ViewModels/Screens/NavItem.cs` and its route, at its place, to an
   area in `NavArea.cs`. Its title is the same `Nav_*` word. A new area needs an `img/nav-*.svg` file and its `.area--<key>` rule in `layout.css`.
2. A page that loads data inherits `ReconnectingPage`: it reloads once after a reconnect; override `CanReload` when a reload would lose unsaved input. A line of controls is `ListToolbar`, nothing else. Build the page from the components above (`ListState`, `ConfirmDialog`, `.page-header`, `.table-wrap`, `.state`, `.badge`, `.dialog`, `ToastService`); do not write new one-off CSS for something a component covers. Put
   at most two buttons in a table row; the rest go in an `ActionMenu`.
3. Every visible string, `aria-label`, `title` and `alt` is a new `Prefix_Name` key in **both** `Resources/Strings.resx` and `Resources/Strings.en.resx` (Vietnamese is the default).
4. No `style="…"`, `<style>`, inline script or remote asset; do not touch the CSP (see "The one storage address").
5. No new HTTP endpoint and no `HttpClient` (`transfer.js` above is the only other way out): talk to `Nx.Host` only through the `Nx.Web.ViewModels` screens and `socket/Nx.Socket`.
6. A dialog has `role="dialog"` or `alertdialog`, `aria-modal="true"`, a Cancel or Close button marked `data-dialog-cancel` and `aria-busy` on its busy button (`DialogBehaviorTests`; a dialog that submits nothing is named there, by file and title, with its reason).
7. Keep element ids and `act-*` classes that `e2e/smoke.mjs` uses, and run `dotnet test tests/wasm/Nx.Web.Tests` (the file-based guards check CSP, assets, localization parity and tokens).

Screenshots of every screen (light and dark, 1280 / 900 / 899 / 400 / 360 px) come from the smoke script:
`NX_SMOKE_SHOTS=<dir> node wasm/Nx.Web/e2e/smoke.mjs`.
