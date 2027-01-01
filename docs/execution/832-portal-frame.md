# 832 — The portal: menu with pages, one button for what waits, lists that start high

**Skills:** `admin-portal`, `testing`, `agent-instructions`, `csharp-conventions`.
**Depends on:** 831 merged. The prompts for the single groups of pages start after this one has merged.

## Why

Two yellow strips stand on nearly every page and push the data down (the first person at 416 px, on a phone the first customer at 859 px), the company name is cut, and the pages of an area are hard to find. The owner asked for a portal at the level of large companies.

## Reference (read first, never merge)

Branch `pictures/831-portal-redesign` (an unrelated history): `design.md` is the standard, `mock/css` the finished style sheets (compare with `wasm/Nx.Web/wwwroot/css`; `mock-only.css` is not for the product), `mock/*.png` the pictures at 390, 1366 and 1440 px, `mock/*.html` their markup, `measure.mjs` the measuring script, `plan.md` the whole plan with the coming prompts (R1 is 831, R2 is 832, R3–R9 follow later). Fetch it and take files out with `git show FETCH_HEAD:<path>`; commit none of it. All names in it are invented.
Words in the pictures are proposals: where the skill `admin-portal` or the README of the portal fixes a word, that word stands.

## Work


Paths: `Layout/MainLayout.razor`, `Layout/BrandMark.razor`, `wwwroot/css/layout.css`, `wwwroot/js/**` only for the page line on a phone, `wasm/Nx.Web.ViewModels/Screens/Nav*.cs`, every page for `.page-header` (title, count, actions, fold all; only the head), resx, `smoke.mjs`, README, skill, `tests/wasm/**`.

Decided: three widths as in §3 of `design.md`. `.area-pages` and `.strip` are both in the markup, one shown; only the shown one is in the tab order (`display: none`). The notices become items of the list behind `.alerts`, with the ids `relogin-notice` and `reminder-notice` kept; on the overview the button is left out, as the strips are today. The red number of "Việc cần nhắc" and "Nhân sự" is `Reminders.Over` instead of `Reminders.Count` (the text `Nav_StaffReminders_Badge` and its comment change with it), "99+" above 99; the button has `role="status"` around the number, not around the list. The title stays the word of the menu and takes focus as today. On a phone the present page is scrolled into view without moving the page.
`smoke.mjs` names `.strip a` at about 20 places, most at 1280 and 1366 where the strip is no longer seen: one helper `pageLink(page, name)` that takes the visible one of `.strip a, .area-pages a`. `NavAreaTests` stay; `StaffReminderPortalTests` and `ChannelHealthPortalTests` name the notices and change with them.
Done when: every page reachable by keyboard at 1440, 1000 and 390; a member with one page or one area sees no menu, as today; with no work waiting there is no yellow button; the number equals the sum of what the list names and the sum of the red numbers in the menu (a test).


Every page gets the page head of `design.md` §4 (title, count, at most one secondary and one main action, "…"); the inside of the pages is not touched here.

## Rules for the work

- No packet, migration, server change, package or new font. Owner decision D12 stands: no message text, no name of a closed file.
- Ids, `act-*` classes and keywords in addresses stay. No inline style. Both languages.
- Where a listed fault turns out to be wrong at the base, say so in the pull request and go on.
- Pages not redone yet must keep working and must not look broken beside the new parts.

## Also done when

- [ ] `Nx.Web.Tests`, the architecture tests and `smoke.mjs` pass on the final code; the layout check of 831 still covers every page
- [ ] Pictures of overview, people, audit and customers at 1440, 1000 and 390 px, light and dark, beside those of the reference branch
- [ ] README and skill `admin-portal` describe the three widths and the rule for the red numbers
