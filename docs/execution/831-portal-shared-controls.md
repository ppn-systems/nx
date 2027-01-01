# 831 — The portal: shared controls that are always in line

**Skills:** `admin-portal`, `testing`, `agent-instructions`, `csharp-conventions`.
**Depends on:** nothing open. Prompt 832 (the frame) starts after this one has merged.

## Why

The owner showed the audit page: the button "Lọc" stands at the height of the label instead of the field. Each page lays out its own line of controls, so each can break its own. He asked for a portal that is calmer, better looking and easier, at the level of large companies. This prompt brings the shared parts; the pages follow.

## Reference (read first, never merge)

Branch `pictures/831-portal-redesign` (an unrelated history): `design.md` is the standard, `mock/css` the finished style sheets (compare with `wasm/Nx.Web/wwwroot/css`; `mock-only.css` is not for the product), `mock/*.png` the pictures at 390, 1366 and 1440 px, `mock/*.html` their markup, `measure.mjs` the measuring script, `plan.md` the whole plan with the coming prompts (R1 is 831, R2 is 832, R3–R9 follow later). Fetch it and take files out with `git show FETCH_HEAD:<path>`; commit none of it. All names in it are invented.
Words in the pictures are proposals: where the skill `admin-portal` or the README of the portal fixes a word, that word stands.

## Findings (at `f3e20273`)

- `wwwroot/css/setup.css:45-47` aligns the fields of the audit page to the top; the button has no label above it and ends 25.5 px higher than the field. The filter panel has the same fault (22.5 px).
- "Thêm vai trò cho nhiều tài khoản" opens with the first role one may give already chosen, which for an owner is the owner role: one press makes several people owners (`MemberBulk.cs`).
- Labels like A2 or B34 below are findings listed at the end of `design.md`.

## Work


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


## Rules for the work

- No packet, migration, server change, package or new font. Owner decision D12 stands: no message text, no name of a closed file.
- Ids, `act-*` classes and keywords in addresses stay. No inline style. Both languages.
- Where a listed fault turns out to be wrong at the base, say so in the pull request and go on.
- Pages not redone yet must keep working and must not look broken beside the new parts.

## Order of work

Commit in this order, so that a part can be looked at alone: the bulk role fault; tokens and bars with the layout check; dialogs, toast, field errors and the other small faults. All in one pull request.

## Also done when

- [ ] `mock/pair-audit.png` beside the real page: the bar of the audit page is one line at 1366, 1000 and 390 px, in both themes, pictures in the pull request
- [ ] The README of the portal and the skill `admin-portal` say: a line of controls is `ListToolbar`, nothing else
