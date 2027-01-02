# 842 — The portal redesigned: settings, storage, files, rooms, announcements, requests, devices

> **Type:** feat
> **Scope:** `wasm`
> **Depends on:** 831, 832 and 833, 834 merged. May run beside 837, 838, 839, 840, 841, 843.
> **Declared paths:**
> - `wasm/Nx.Web/Pages/Organization/{Settings,Storage,Files,Rooms,Announcements,DataRequests}.razor`
> - `wasm/Nx.Web/Pages/People/Sessions.razor`
> - `wasm/Nx.Web/Components/FileLibrary/*`
> - `wasm/Nx.Web/Components/{StorageHolderTable,GroupSenderRequestDialogView}.razor`
> - `wasm/Nx.Web/Components/People/RevokeSessionDialog.razor`
> - `wasm/Nx.Web.ViewModels/Screens/FileLibrary/*`
> - `wasm/Nx.Web.ViewModels/Screens/Organization/{Announcement*,DataRequests*,GroupSender*,OrganizationLogo*,OrganizationSettings*,Room*,SignInRules*,Storage*}.cs`
> - `wasm/Nx.Web.ViewModels/Screens/People/{DeviceSessionRevokeFailure,DeviceSessionsScreen}.cs`
> - `wasm/Nx.Web/wwwroot/css/`: setup.css, files.css; `wasm/Nx.Web/wwwroot/js/**` only for what these pages need
> - `wasm/Nx.Web/Resources/Strings*.resx`: these pages; `wasm/Nx.Web/e2e/smoke.mjs`: the flows and table lines of these pages
> - `wasm/Nx.Web/README.md` and `.agents/skills/admin-portal/**`: only the paragraphs about these pages
> - Tests: tests/wasm/**/Organization/** without the units, and FileLibrary/**; guards under `tests/wasm` where these pages are named
> - `tests/architecture/Nx.Architecture.Tests/DeadCode/DeadMemberAllowList.cs`

**Skills:** `admin-portal`, `testing`, `csharp-conventions`, `identity-and-privacy`.

## Context

The owner asked for a portal that is beautiful, easy to use and good enough for a large company. 831 made the shared parts, 832 the frame, 834 the foot of the lists. This prompt redoes one group of pages with them.

## Reference (read first, never merge)

- Branch `pictures/831-portal-redesign` (an unrelated history): `design.md` is the standard: §1 to §4 in full, of §5 the parts "Chat rooms", "Settings", "Storage and files", "Announcements, data requests, own devices", and in §8 the findings (A…, B…) those parts name. `mock/css` holds the finished style sheets, `mock/*.html` the markup. Pictures: `settings-*`, `files-*`, `files-figures-*`; the other pages are described in words only.
- Branch `pictures/834-portal-paging`: its `design.md` rules wherever the first one says that there are no totals, no order or no page numbers.
- Take files out with `git show FETCH_HEAD:<path>`; commit none of them but style rules. All names in them are invented. Words in the pictures are proposals: where the skill `admin-portal` or the README fixes a word, that word stands.

## Decided

1. Every finding that §5 settles for these pages is settled, each named in the pull request with what was done. One that turns out to be wrong is said there and left.
2. no name of a file of a private channel or a 1-1 message, in the card, the panel, a title or an alt text (D12), and no name or search word in the address. The figures of the library stay there, in the side panel, and their names narrow the list as today; the right to settings is not asked for them. Detail in the side panel keeps what is audited as it is: opening asks the server as today, and turning to the next file counts as one more look.
3. Lists: Rooms and members of a room are numbered with `Page` (833); rooms order by name, members and last activity; filters, order and page stand in the address, the search text does not. Files, announcements and data requests keep 'Tải thêm'. Remove the entries of 833 in `DeadMemberAllowList` that name page R8 (this prompt).
4. Forms use `FieldError`: the error stands under its field, the focus goes to the first one. Questions, empty lists, folds and bars are `ConfirmDialog`, `ListState`, `Fold` and `ListToolbar`, never written again.
5. Where the design needs something the server does not send, it is left out and named in the pull request. No packet, migration or server change.

## Tasks

1. Before changing a page, take its picture at 1366 and 390 px. A page described only in words gets a first picture of the new form; compare it with a picture of the reference that is closest and repair what does not match before going on.
2. Redo the pages.
3. Tests for each rule under "Decided", with the cases of "Definition of done".
4. Remove the `tall` and `pending` entries of these pages from the table in `smoke.mjs`, or say there why one stays.

## Constraints

- D12: no message text, no name of a file of a private channel or a 1-1 message, no name, phone number or search text in an address, a title, a log or the browser's store.
- What a member may not see or do today stays so. Rights are asked with the same rules as now; a part without the right is not drawn.
- Ids, `act-*` classes and keywords in addresses stay. No inline style, no package, no font. Both languages.
- Other groups work at the same time. Nobody edits tokens, base, controls, lists, dialogs, layout or a shared part. Something missing there: put the rule in the own sheet and say so. Resource keys go directly after the last key with the same prefix, never at the end of the file.
- Wrong: making a page look right at 1366 px only. A phone, a dark theme, English and very long names are part of it.
- Stay strictly inside `Declared paths`; any required edit outside them is a blocker issue, not an ad-hoc change.

## Definition of done

- [ ] a test that a closed file shows kind and size only; the save bar names the fault and the link puts focus on it.
- [ ] `Nx.Web.Tests`, the architecture tests and `smoke.mjs` with its layout check pass on the final code
- [ ] Everything on these pages can be reached and used by keyboard; focus is never lost after an act
- [ ] Pictures of every page of this group, before and after, at 1366 and 390 px, light and dark, with invented data, beside those of the reference

## Verification

```bash
dotnet build wasm/Nx.Web/Nx.Web.csproj -c Release
dotnet test tests/wasm/Nx.Web.Tests/Nx.Web.Tests.csproj -c Release --verbosity minimal
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
node wasm/Nx.Web/e2e/smoke.mjs
```

## Out of scope

- Pages of the other groups, and what §6 of the design leaves out.
