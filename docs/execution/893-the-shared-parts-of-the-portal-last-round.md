# 893 — The shared parts of the portal, last round

> **Type:** fix
> **Scope:** `wasm`
> **Depends on:** 831 to 843 and 890 merged. 889 is about to merge and edits the page of the activity log. 894 runs at the same time and repairs single pages: it edits `Pages/**` and the sheets of the areas.
> **Declared paths:**
> - `wasm/Nx.Web/Components/*.razor*`; in its subfolders only the lines that use a shared part whose use changes, and what a point names
> - `wasm/Nx.Web/Layout/**`, `wasm/Nx.Web/Program.cs`
> - `wasm/Nx.Web/Pages/**`: the sign-in, else only the lines that use a shared part whose use changes, and the focus of point 9
> - `wasm/Nx.Web.ViewModels/**`: only what a point needs
> - `wasm/Nx.Web/wwwroot/js/**`, `wasm/Nx.Web/wwwroot/index.html`
> - `wasm/Nx.Web/wwwroot/css/`: tokens, base, controls, lists, dialogs, layout
> - `wasm/Nx.Web/Resources/Strings*.resx`, `wasm/Nx.Web/e2e/smoke.mjs`, `wasm/Nx.Web/README.md`, `.agents/skills/admin-portal/**`
> - `socket/Nx.Socket/Chat/{Abstractions,Administration}/**`: point 11 only
> - `tests/wasm/**`, `tests/architecture/Nx.Architecture.Tests/**`

**Skills:** `admin-portal`, `testing`, `csharp-conventions`, `identity-and-privacy`.

## Context

The pages of the portal were redesigned in prompts 831 to 843, each group by another session. The coordinator then looked at pictures of every page of the finished portal. This prompt repairs what belongs to the parts that all pages share.

## Work

One commit for each point or small group of points.

1. **The start that hangs.** When one of our own scripts does not load (seen: `js/brand.js` refused, then "Could not find 'nxBrand.domain'" from `Program.cs`), or the start throws after Blazor has started, the page says "Đang khởi động…" for good. `boot.js` already shows a message with a button to try again when `blazor.webassembly.js` fails: show the same for these. Test it in `smoke.mjs` by aborting the request, as it does for the other file.
2. **The help of a field with an error.** `FieldError` replaces the id of the help text in `aria-describedby`, so a screen reader loses the help. `FieldDescription.With` holds both: move it into `FieldError`, so that every user has it, and remove the calls beside it.
3. **A page number pressed twice reads twice.** Guard it in the shared `Pager`, for every list, with one test.
4. **Toasts.** On a phone three of them cover the page: show only the newest there. The × of a toast and of the side panel is drawn far too small in its box; draw it as the other icon buttons.
5. **The number beside a title.** "28 khách" beside "Khách hàng" floats above the base line of the title. Put it on the base line, for every page that has one. On a phone, where the title is not drawn, the number does not take a line of its own above the buttons.
6. **The number under a list.** It stands inside the card on some pages (chat rooms) and below it on others (people, customers). One place for all: below the card.
7. **A count in a tab.** In the reminders of staff "Tạm ẩn1" sticks to its label: the gap belongs to the tab.
8. **The last row of a list inside a card** has no line below it.
9. **The way back.** Going back from the page of a person, a customer or a room to its list puts the focus on the row that was opened and scrolls it into view. An earlier try broke because the row was not drawn yet when the focus was asked for.
10. **Names for a screen reader.** The button that shows the password at sign-in has a fixed name while its text changes; the name must follow. `DialogBehaviorTests` exempts a whole file: narrow it to the dialog it means. In the dialog that adds a person, Cancel stays enabled while the request runs; decide by how the other dialogs do it.
11. **Reads that nobody needs.** The lists of chat rooms and of their members are read by page now. `ListRoomsAsync` and `ListMembersAsync` of `IRoomAdministrationSocketClient` with `HasMore` remain for one caller in `RoomsScreen`. If the page read answers that question too, move it, and remove the two methods with their outcomes and entries in the allow lists; the packets stay, because older clients may send them. If it does not, leave them and say why.
12. **Small things in the code of 890.** Take the status inside the function that sends, not from `LastStatus` after the `await`, in the screens that do that; `var` in two patterns of `RolesScreen`; `_` arms that can never be reached in `StaffRecordScreen.Fields.cs` and `RolesScreen.cs`.

## Constraints

- D12: no message text, no name of a file of a private channel or a 1-1 message, no name, phone number or search text in an address, a title, a log or the browser's store.
- What a member may not see or do today stays so. No packet, server, migration or contract change.
- Ids, `act-*` classes and keywords in addresses stay. No inline style, no new package, no font. Both languages; Vietnamese is the default and the words are short and plain.
- A spacing, size or colour is one of the tokens, never a number of its own. A shared part is repaired in the shared part, never beside it in one page.
- Wrong: redesigning a page. These are repairs of a design that stands.
- Wrong: repairing a thing at one width only. 360, 400, 768, 1280 and 1440 px, light and dark, English and a very long name are part of it.
- A point whose fault cannot be found any more is left out, and the pull request says so.
- No test is deleted or weakened. Instructions in `.agents/skills` or the README that become wrong are corrected in the same pull request.
- Stay strictly inside `Declared paths`; any required edit outside them is a blocker issue, not an ad-hoc change.

## Definition of done

- [ ] The pull request goes through the numbered points one by one: what was wrong, what was done, or why it was left
- [ ] Every point about behaviour has a test that fails without the repair; every point about looks is held by the layout check of `smoke.mjs` where it can measure it, and by a picture before and after that the pull request describes
- [ ] `Nx.Web.Tests`, the architecture tests and `smoke.mjs` with its layout check pass on the final code
- [ ] No new member, class or text key is unused, and none that went is left

## Verification

One command at a time, `-c Release`: build and test `tests/wasm/Nx.Web.Tests`, `tests/architecture/Nx.Architecture.Tests`, then `node wasm/Nx.Web/e2e/smoke.mjs` with `dotnet` in `PATH`; take pictures with `NX_SMOKE_SHOTS=<folder>` and look at each page that changed.

## Out of scope

- Repairs of a single page: 894.
