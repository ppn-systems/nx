# 794 — Portal: the way back in its column, room between blocks, parts that fold

> **Type:** feat
> **Scope:** `wasm`
> **Depends on:** 733 to 738, all merged. Another prompt, 788, deletes tests of the portal (#1044); merge `master` when it lands.
> **Declared paths:**
> - `wasm/Nx.Web/Pages/*.razor`, `wasm/Nx.Web/Components/*.razor`, one or two new files in `wasm/Nx.Web/Components/`
> - `wasm/Nx.Web.ViewModels/` for the one small class of decision 5, and `wasm/Nx.Web/Program.cs` to register it
> - `wasm/Nx.Web/wwwroot/css/*.css` except `fonts.css` and `legal.css`; `wasm/Nx.Web/wwwroot/js/` only if a fold cannot do without
> - `wasm/Nx.Web/Resources/Strings.resx`, `wasm/Nx.Web/Resources/Strings.en.resx`
> - `wasm/Nx.Web/e2e/smoke.mjs`, `wasm/Nx.Web/README.md`, `.agents/skills/admin-portal/SKILL.md`
> - `tests/wasm/Nx.Web.Tests/`

## Context

The owner looked at a person's page at 1920x1080 and said three things: the link "Về danh sách nhân viên" is in the wrong place, blocks of the interface stick to each other and are tiring to read, and where a page has many parts it must be possible to fold them.

## Findings

Read at `d07f8a00`.

- `.content > * { max-width: var(--content-max); margin-left: auto; margin-right: auto; }` (`css/layout.css:42`) centres every direct child, but `.back-link` is `inline-flex` (`css/base.css:50`), and `auto` margins of an inline box are 0. So on a window wider than 1360px plus the gutters the link stands at the left edge of the window while the title stands in the column. On the owner's screen it is 200px to the left.
  Direct children of `.content` today: `Components/PersonPage.razor:35`, `Components/MemberAccountView.razor:15`, `Components/RoleSheet.razor:16`, `Pages/UnitMembers.razor:6`, `Pages/ChannelRouting.razor:9`, `Pages/Rooms.razor:13`. `Pages/CustomerRecord.razor:13` and `Pages/Customers.razor:33` wrap it in a `div` and are right. The class `staff-back` has no rule.
- `.card` has no outer margin (`css/base.css:54`), so two cards that are neighbours without a wrapper that has a gap touch each other. 738 repaired this for `.person-sections` only (merged after the owner's portal was deployed, so the owner still sees the old state there). Neighbouring cards also stand in `Statistics.razor:71-109`, `Storage.razor:33-133`, `Availability.razor:18,36`, `Settings.razor:19-85`, `ChannelRouting.razor:49,114`, `Overview.razor:18-159`, `CustomerRecord.razor:30-216`. Which of them touch was not rendered: measure.
- The tab "Tệp giấy tờ" always draws one card for every kind of file (`StaffFilesTab.razor:56-120`), most of them empty; "Quá trình" has three cards with tables that grow with the years; the strip "Còn thiếu" of a person can name eleven things (`PersonPage.razor:104-113`).
- The portal already folds with native `details`: `details.more` (`css/crm.css:101`) and `details.card.perm-group` (`css/people.css:42`). "Sửa" stands in `.card__head`, and a button inside a `summary` is not allowed to be there.

## Decided

1. **Way back.** The link stands exactly above the title, on the same left edge, on every page and width. Solve it once in CSS for all pages (for example `display: flex; width: fit-content` does not centre either, so check what you choose at 1920px), drop the unused `staff-back`, and drop wrappers that are no longer needed. The clickable area stays as wide as the text, not the row.
2. **Room between blocks.** Every page uses one vertical rhythm: `--space-4` between blocks that belong together (card and card, notice and card, toolbar and table), `--space-5` below the page header. One rule for all pages, not one per page. No doubled gaps where a wrapper has a gap already. Inside a card nothing touches either: a button and the text above it, a table and its title, a hint and the field below it.
3. **A part that folds:** one component over the same look for all. The title is a button-like toggle with a small arrow, `aria-expanded` and the whole title as its target (44px high on a phone); beside it stay the number of things inside, where the part is a list, and the actions ("Sửa", "Thêm …"), outside the toggle and still usable while the part is folded: pressing one opens the part first. Native `details`/`summary` is fine if the actions stand outside the `summary`.
4. **Where:** only on pages with two or more parts of real length: every tab of a person's page, a customer's page, settings, storage, statistics. Not on the overview, a list, a dialog or a page with one part. With three or more parts one quiet button "Thu gọn tất cả" / "Mở tất cả" stands at their upper right.
5. **State.** Open by default. What was folded stays folded while the portal is open, also for the next person or customer, by the kind of part and never by who it is; it is kept in memory only, nothing in the browser's storage, and is empty again after sign-out.
   A part opens by itself, without changing what is remembered, when something inside needs the reader: a form being edited, an error, or a link that leads to it ("Còn thiếu: …").
6. **Files of a person:** the kinds with files come first as now; all kinds without a file join in one part "Chưa có tệp" with one row per kind and its "Thêm" action, folded when at least one kind has a file. A running upload, its progress and its error are always visible.
7. **Long lists inside a part** (contracts, pay rows, events, years of leave, a customer's history when it is loaded): the newest five, then "Xem thêm N mục". It only shows what is loaded already; it asks for nothing.
8. **"Còn thiếu"** of a person shows the first four and then "và N mục khác", which opens the rest in place.
9. A part of a person that shows nothing is still the one line of 738, and it has no toggle.

## Tasks

1. Before changing anything, take pictures of every page at 1920x1080, 1366x768 and 390x844 and **measure** with the smoke's browser: the left edge of `.back-link` against the title, and the gap between every two visible neighbours that are a card, a notice, a table or a toolbar. List what touches (under 12px) in the PR.
2. Make decisions 1 and 2, then 3 to 9. Both languages.
3. Smoke: a step that runs the two measurements on every page it visits, at 1920 and 390px, and fails when a link is off its column by more than 1px or a gap is under 12px; one step that folds a part, goes to another person and finds it folded, opens it by a link of "Còn thiếu", and folds all with the keyboard.
4. Tests in `Nx.Web.Tests`: folding asks the server for nothing and hides nothing that is being edited; an error opens its part; the memory is by kind and empty after sign-out; the actions are not inside the toggle; a reader without `staff.record.manage` sees no action.
5. README's table of components and the skill, where they describe these pages.

## Constraints

- D12 and the CSP: no `style` attribute, no inline script, no new request, right, address or stored value. Identifiers that smoke and tests use stay.
- Folding only hides what the page already has. The parts whose reading is written to the audit log are asked for exactly as often as before: opening a fold asks for nothing, and a secret that was shown is not shown again by opening one.
- No name, phone number or number of a paper in the state of a fold.
- Movement respects `prefers-reduced-motion`; forced colours keep the arrow visible.
- Stay strictly inside `Declared paths`; any required edit outside them is a blocker issue, not an ad-hoc change.

## Definition of done

- [ ] At 1920, 1366 and 390px every way back stands on the left edge of its title, and no two blocks are nearer than 12px; the smoke step proves it and fails on the old CSS.
- [ ] The tests of task 4 fail when their rule is reverted; smoke ends with `SMOKE PASSED`.
- [ ] At 390px nothing scrolls sideways that did not before.
- [ ] Pictures before and after of a person (every tab, full and nearly empty, all folded), a customer, settings, storage, statistics, at the three sizes, light and dark, invented data only. The executor looked at each and lists what it corrected.

## Verification

```bash
dotnet build wasm/Nx.Web/Nx.Web.csproj -c Release
dotnet build tests/wasm/Nx.Web.Tests/Nx.Web.Tests.csproj -c Release
dotnet test tests/wasm/Nx.Web.Tests/Nx.Web.Tests.csproj -c Release --no-build --verbosity minimal
dotnet build tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --no-build --verbosity minimal
```

Then the smoke run as README describes it.

## Out of scope

- What the pages say or ask for, new facts, the app, any server change.
