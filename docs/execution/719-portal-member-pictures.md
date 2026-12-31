# 719 — The picture an employee set in the app is shown in the portal

> **Type:** feat
> **Scope:** `wasm` (page "Thành viên"), one identity read, one field of the row of `ListPeople`, the download list of 713
> **Depends on:** 713 (transfer script, finished links), 714 (its D12 sentence, its table of link purposes), 715 (page of a person), 724 and 725 (one list of people), 718 (same list and head) and 717 (same script, README, deploy document), all merged; 717's caller-chosen limits stay. 716 lands before you too; if it is still open, it shares golden files, smoke script, README and skill: add your lines beside, merge `master` when told. 720, if still open, shares `docs/deploy/`: the same.
> **Declared paths:**
> - `contracts/Nx.Contracts.Identity/`, `socket/Nx.Socket/`
> - `server/` (the member directory read; the picture id in the list of people; in storage only the download list of 713)
> - `wasm/`
> - `tests/`
> - `AGENTS.md` (D12 only), `.agents/skills/admin-portal/SKILL.md`, `docs/deploy/admin-portal.md`, `docs/deploy/secrets-and-variables.md`, `docs/deploy/README.md`
> **After the new look (733, 734):** It also waits for 733. The picture is `.avatar`, 32 or 48 px, outside the link and outside the text of `td.person-name`.
> **As merged since this was written:** 725 (8f011aa1), 733 (58ca79b6), 734 (a00450d4), 735 (fac4d75f), 736 (920642bf), 737 (746a51e0), 718 (e6b4d374) and 717 (20c14f31). Look every line up again; where a finding differs from the code, follow the code and say so. 717 changed `transfer.js`: transfers now belong to groups and `stop(group)` ends one group, a shared `read` fetches bytes with the caller's limit; use both, and add a group of your own for pictures. Styles live in the people sheet. 716 (PR 984) is about to land: it raises the list of golden files, adds migration 0065 and a page in the same area; you need no migration. The look of the list and of the person's page is 738's concern: put the circle in, change nothing else there. `check_instructions.py` reports 13 findings on `master` now.

## Context

The owner on 2026-12-30: the picture an employee set in the app must be shown on the portal's staff page too, read only. D7, D9 and D17 apply. This amends the last sentence of D12, as 714 left it, and the skill's copy: "The portal moves the organization's logo and the files of staff records directly to and from the one storage address configured at its deployment, loads from it, but never uploads, the pictures members set of themselves, and moves no other file, never one of a conversation or a customer (amended 2026-12-30)."

## Findings

Verified on `master` at f1bf9364 (715 and 724 merged) and `feat/725-one-list-of-people-portal` at 21adf8ed. Read again what was merged since, above all by 717 and 718.

- `AdminMemberWire` and `OrganizationMemberWire` carry no picture id. `GetMemberProfile` does (`AvatarObjectId`), one member per request, with phone and birth date. It asks for `SessionManageOwn` only, and every active member may download a `UserAvatar`.
- `StorageService.IsLinkPurpose` is one list for upload and download links and holds the logo alone. Two tests of `StorageLinkTests` pin `Invalid` for the download link of an avatar.
- No event tells of a changed picture. It is a new object with a new id; erasure empties `avatar_object_id`.
- The app uploads only the original, up to 10 MB. The server accepts any `image/*` of any dimensions: expect HEIC, SVG and small files that declare a huge frame.
- The download link request allows 60 a second, burst 20, **per connection**, with a soft limit per address far above it (`ThrottlingOptions`). Repeated refusals lock it for 30 s (`HardLockoutSeconds`; library not opened), and the logo of the settings page uses the same request. `GetMemberProfile` allows 30 a second, burst 10. A refusal reaches the client as an exception, which `RequestRejectionMapper` turns into `RateLimited`.
- **The list of people knows the account:** its row (`PersonRowWire`, in the socket client `PersonRow`) has `AccountMemberId`, empty for somebody who does not sign in, for every reader; it has no picture id. `StaffRecordSql.ListPeople` already joins the account and leaves an erased one out. Viewers without `staff.record.read` have the table of accounts, whose rows are accounts anyway. Erasing an account empties `member_id`.
- No row or head has a circle yet; `.avatar` in `components.css` (32 px) and `ChannelManagerPicker.Initials` exist.
- `smoke.mjs` compares the `textContent` of `td.person-name` with the name: initials inside that cell break it. `logoFlow` expects its logo to be the only object of the store: seed pictures after it. A reader sees one head for a person, that of `PersonPage`, on `members/{id}` and on `members/records/{id}` alike; the head of `MemberAccountView` is for everybody else, and for an account `ListPeople` does not answer for (erased, not visible to this reader, or the lookup failed).
- The list of people is `#people-table` in `PeopleList.razor`, 50 more at a time; a reload keeps its rows until the answer is there. The table of accounts, `#members-table` in `Members.razor`, renders all accounts (up to 5 000) at once, with new row elements after a filter. `StaffRecord.razor` keeps one `PersonPage` from one record to the next; its head has no `@key`, and its `h1` holds a name only while the screen has a `Record`. `MemberAccountView` is keyed by the member and shown without a head in the sign-in tab (`Embedded`); its `h1` holds a name only in `MemberPageState.Ready`, otherwise a general title, also for an erased account.
- `PersonPickDialog` (`#pp-results`) is the search for people of the direct manager and of merging. The form "Thêm nhân viên" (`PersonAddDialog`) shows its matches in a list of its own, `#pa-matches`. Both have `PersonRow`s.
- `nxTransfer.image` trusts the content type and returns a `data:` text to .NET; refused, stalled and unreachable are all `failed`; `stop()` ends **all** transfers. `TransferScriptTests` runs it in Node through `Js/transfer-harness.js`, which knows one pending `fetch` and no bitmap or canvas. `CrmAccessTests` wants every file of `wwwroot/js` in `index.html`.

Known, not run here: `createImageBitmap` on a `Blob` needs no `img-src` (today `'self' data:`) and holds 4 bytes a pixel.

## Decided

1. **Where:** the rows of the one list and of the table of accounts, the head of a person's page and of `members/{id}`, and the rows of the search for people, the matches of "Thêm nhân viên" included. The circle stands beside the name, outside its link, its `h1`, `td.member-name` and `td.person-name`. A head has one only while its `h1` names a person. No new right.
2. **Picture ids: one new request, `0x101E`/`0x101F`** (free in `IdentityOpCode`), at most 100 member ids, answered by pairs of member id and picture id for those who have one. Rights and encryption as for `GetMemberProfile`. Unknown, foreign and erased ids are absent, no error; locked accounts count. Over 100 is a malformed packet, an empty list `Invalid`.
3. **Links:** `IsLinkPurpose` becomes two lists: `UserAvatar` joins the **download** list, never the upload list.
4. **Picture ids of the list of people** come in its row (`PersonRowWire`, `PersonRow`), empty for none, so the list and the search for people send no `0x101E`. The table of accounts, and a head, ask through `0x101E`. The account id comes from the row or the record. Without an account: initials, and no request.
5. **Only what is on screen.** One script gets each container (`#people-table`, `#members-table`, `#pp-results`, `#pa-matches`) in one call and itself notices rows added or removed later. A head is one item of the same queue, always in view.
   - After about 200 ms in view: first, where the row does not bring the picture id, the ids of all such rows, one request open at a time, then, for those with a picture, a link just before its transfer. A row scrolled away leaves the queue; a running transfer finishes.
   - At most three transfers, each keeping its place until drawn or dropped. Pictures get their own stop, apart from logo and files.
   - **Budget:** after 200 MB since sign-in, only a head still loads; other new rows keep initials.
6. **A small copy, made in the browser.** `transfer.js` fetches; the bytes never pass through .NET.
   - By first bytes, not type: PNG, JPEG, GIF, WebP and BMP. Stop above 10 MB. Do not decode above 25 million pixels by the header (about 100 MB decoded), nor when it cannot be read.
   - **One decode at a time**; the next starts when bytes and bitmap of the last are released, also after a failure.
   - Apply the file's orientation, cut the middle square, keep 96 by 96 px. No read-back: some privacy settings falsify it.
   - Razor renders the canvas empty and hidden over the initials; from then on it is the script's. Out of view a canvas is hidden and set to size zero, and redrawn from the copy when it returns.
7. **Kept in memory only,** under the **picture id**: at most 1 000 copies (about 37 MB), the longest unused goes first. They outlive a change of page. Picture ids are read again at every load, retry and reconnect: so a replaced or removed picture arrives.
   - Every `AdminState` but `SignedIn`, and another account or server, empties everything and stops what runs. Leaving the page stops the queue.
   - Nothing in browser storage, Cache API, title, address or console.
8. **Never the wrong face.** The circle has the account id as its `@key`, so another person gets a new, empty canvas in the same render: Razor compares with its own last render and cannot hide what the script has shown. For the same person the script replaces or hides the picture. Before drawing it checks that element, member and picture still match.
9. **Initials** whenever there is no picture, never a toast. Without an origin, or offline, not even ids are requested. The row of an erased account (`MemberRow.IsErased`) shows "?" and asks nothing.
   - `RateLimited`, for ids or link, stops all picture requests for 30 s.
   - **Ids:** any other failure, a timeout included, stops them until the next load or reconnect: an older Host does not know the request.
   - **Link:** `NotFound` asks for the id once more; a row that brought its id keeps initials until the next load. Another origin stops all until the next load.
   - **Store:** three in a row without a usable answer (network, refused, stalled, link `Unavailable` or timed out) stop all until the next load: a store without CORS must not log an error per row. An unreadable or too large picture is no such failure; remember its id until sign-out and do not load it again.
10. **Accessibility:** `aria-hidden` as on the circles of today, no `alt`, not focusable or clickable.
11. Loading is not "unfinished work" of 713. `ChannelManagerPicker.Initials` cuts by `char` (half an emoji): move it out and take whole characters; its other callers follow.

## Constraints

- The CSP does not change by one byte; no second transfer script; no picture library on the server (D6, D7).
- The plausible wrong result: the picture id added to `AdminMemberWire`, or a profile request per row. The first enlarges the largest reply, the second fetches phone numbers. A page of `ListPeople` carries `AdminMemberWire` rows too, but only for the administrative right: the picture id belongs in `PersonRowWire`.
- The other: `<img src>` with the original as `data:` address (a phone closes the tab) or with the link (wider CSP, a credential in the page).
- Stay strictly inside `Declared paths`; any required edit outside them is a blocker issue, not an ad-hoc change.

## Definition of done

- [ ] Server: foreign (two organizations) and erased ids are absent, a locked one is there; a default member gets the answer; the read runs as `nx_runtime`; 101 ids are refused. Download link for a `UserAvatar`: given; of another organization `NotFound`; for a readable cover, and an upload link for an avatar, `Invalid`. A row of the list of people carries the picture id of its account, or empty: with a locked account too, never of an erased one.
- [ ] Queue with a fake clock: 5 000 rows of the table of accounts, 12 in view: one request for ids (none for the list of people), at most 12 for links, never over three at once; rows that pass by send none; down 300 rows and back asks for no link twice; after the budget only a head asks.
- [ ] After "Load more", a filter change and a second search page, new visible rows get pictures.
- [ ] Each stop of 9; no origin: no request; foreign link: no transfer. A server that never answers `0x101E` gets one request during scrolling, no error shows. After three unreadable pictures a good one is shown.
- [ ] Replaced, then removed: after a reload the new picture, then initials. Back from a record: no link request.
- [ ] From a head with a picture straight to a person without: initials, no visible canvas. An answer after sign-out or for another member draws nothing.
- [ ] Opening the list, a person and the search for a manager sends no request for ids but the head's; a reader without `organization.member.read` sees pictures there. A person without an account shows initials and sends nothing. A viewer without staff rights gets pictures on the accounts and sends nothing to the staff client. The assertions of `StaffPageTests` stay: no name goes to a script (ids do), and without the right the staff client gets no call.
- [ ] `Initials` keeps an emoji or combining sequence whole. The row of an erased account shows "?" and its id is in no request; its page has no circle.
- [ ] The script through Node: first bytes against a wrong type, each accepted header, SVG and HEIC, over 10 MB, 8 000 by 8 000 px in a small file (no decode call); never two decodes at once, every bitmap closed; a canvas out of view holds no pixels; copy 1 001 drops the longest unused; stopping pictures leaves another transfer running; no link on a recording console.
- [ ] `smoke.mjs`: pictures seeded in the database and in `startStorage`'s store (a PNG, a JPEG turned by its orientation) are seen in the one list, in the table of accounts of an administrator without the staff nodes, on both heads and in the search for people, by a canvas pixel; a row below the fold only after scrolling; after sign-out no browser store or cache holds one. Screenshots at 360 and 1280 px, light and dark, drawn faces. `SMOKE PASSED`, no CSP message.
- [ ] D12 equals its copy; the skill gets one bullet with 5, 7 and 8. The skill's rule on `HttpClient`, "The one storage address" in the README, the section on files in `docs/deploy/admin-portal.md`, both rows `ADMIN_STORAGE_ORIGIN` and both rows `NX_WS_ALLOWED_ORIGINS` in `docs/deploy/secrets-and-variables.md` and the sentence on CORS for R2 in `docs/deploy/README.md` name the pictures too. The README names the component; the deploy document says: pictures need `ADMIN_STORAGE_ORIGIN`; budget and number of copies; initials everywhere: check Host version, origin and CORS.
- [ ] `python3 .agents/check_instructions.py` reports nothing new; every Verification command ends with 0 warnings and 0 errors.

## Verification

Build and test `Nx.Contracts.Tests`, `Nx.Application.Tests`, `Nx.Host.Tests`, `Nx.Socket.Tests`, `Nx.UI.Tests`, `Nx.Web.Tests` and `Nx.Architecture.Tests`; build `app/Nx.Desktop` and `wasm/Nx.Web`; one whole `node wasm/Nx.Web/e2e/smoke.mjs`. Say in the PR what could not run, and that Host and portal are deployed together, the Host first: a portal and a Host of different versions cannot read the list of people.

## Out of scope

- Setting a picture in the portal, employees without an account, the circles of channels and account menu, a change event.
- A small copy made by the app at upload, the real cure for the volume: the owner decides.
