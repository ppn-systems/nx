# 801 — The portal page "Thư viện tệp": see what is stored, open what may be opened

**Skills:** `admin-portal`, `identity-and-privacy`, `omnichannel` (names of customers and group members), `csharp-conventions`, `testing`, `agent-instructions` (task 6).
**Depends on:** 794 and 797, both on master. Prompt 798 (deletion on the server) may run at the same time; in `wasm/` it edits only the audit text and its lines in the two resx files, so keep your lines apart from those. Deleting from this page is 802, not this prompt.

## Why

The owner decided on 2026-12-31 that administrators get a library in the portal of every file kept in the object storage: like a photo gallery, each file with who sent it, when and where. Files of private channels and of 1-1 messages are never opened there by anybody; the page shows their sender, time, kind and size only. The server part is on master (797). Nobody can see it yet: the socket client has no reader, and the rights appear in the role page only.

## Findings

Read at `cab6fdd9`; check against master.

- Client: `IFileLibrarySocketClient` (`ListAsync`, `GetFiguresAsync`, `GetLinksAsync`). `LibraryFileWire` says everything a tile needs; `MayOpen` is the server's word on opening. A closed file has no name, type, pixels or place id. Staff files and exports have kind, size and time only.
- Limits: list and links at most 2 packets a second with a burst of 5; 12 ids for one links packet, exactly one for open and download; 1,500 different files an hour per member, then `RateLimited` for the ids over it; a link not ready in time is `Unavailable`. The figures may take 3 s on a very large store, the filter "used by nothing" and a smallest size nothing reaches as long.
- There are no small copies: every link gives the original, up to 50 MB. Type, width and height are what the sending app declared.
- `wwwroot/js/transfer.js` is the only door to the storage address. `picture` belongs to the group of the profile portraits and `stop(group)` ends the whole group, so the library needs a group of its own. `show`, `save` and `release` exist and take a size limit.
- `portraits.js` and `PortraitLoader` are the pattern for loading what is on screen: first bytes decide the type, one decode at a time, at most 25 million pixels, drawn to a canvas that is not read back, three transfers at once, an amount for the session.
- The CSP allows no media from elsewhere and no `blob:`; it is an owner decision and does not change.
- `StaffFilesTab.razor` and `StaffFilePreview.razor` show how one file is opened and saved with its audited request; `Pages/Storage.razor` how figures are shown; 794 brought `Fold.razor` and the spacing rules.
- 797 left entries "801 removes this entry" in `DeadMemberAllowList.cs`.
- `AGENTS.md` is right as it stands. "being built, not yet in a release" stands in the `admin-portal`, `chat-rules` and `identity-and-privacy` skills, `docs/pdp-compliance.md` and `docs/deploy/admin-portal.md`; `wasm/Nx.Web/README.md` near line 87 still says the portal moves no other file.

## Decided

1. **Page** `files`, "Thư viện tệp" / "File library", in the area of the organization right after "Dung lượng". Only with `compliance.file.read`; without it no menu entry, no request, no word.
2. **Head:** files and bytes in all and by kind of file, the time of the figures, and folded below it (closed at first) the largest senders and places; pressing one sets the filter. The page does not wait for the figures, and a failure there leaves the list usable. A place or sender without a name is said in words ("Kênh riêng", "Tin nhắn 1-1", "Khách trong nhóm"), and cannot be pressed when it has no id.
3. **Filters:** kind of file (all, pictures, videos, sound, documents), where (all, public and private channels, 1-1 messages, customers, profile pictures and logo, staff records, exports of data, not in use), newest or biggest, from and to date in the organization's days, at least so many MB, and the sender or place picked from the head. They stand in the address as ids and fixed keywords, never a name. One button clears them. At 390 wide they fold into one button.
4. **Gallery:** cards in a grid, about 6 in a row at 1366 and 2 at 390. A card has the picture or a mark for its kind, the size in bold, who, where, when. Pages follow as one scrolls, and by a button for whoever uses the keyboard. "Dùng ở nơi khác nữa" marks a file held elsewhere too.
   - **Closed file:** a mark with a lock, sender, time, kind, size, "Kênh riêng" or "Tin nhắn 1-1". No open, no download, no link asked, and in the detail one sentence why.
   - **Staff record, export:** kind, size, time and one sentence saying where it is opened.
   - **Group member of a customer:** "Thành viên nhóm" in the list; the name only in the detail, from the reply that opened the file.
5. **Small pictures** load by themselves only for cards on screen, for files with `MayOpen`, of kind picture and at most 3 MB; larger ones show their size and "Nhấn để xem". Links are asked in packets of up to 12, three transfers at once, one decode at a time, at most 25 million pixels, a canvas of at most 240 px, at most 200 kept, 200 MB for the session; then a line with a button to go on. What cannot be decoded keeps its mark. `RateLimited` stops asking and says that the hour's limit is reached; `Unavailable` tries once more, later, for cards still on screen. A link is used once and kept nowhere. The page says that opening and small pictures are recorded.
6. **Detail:** a dialog with the picture (up to 50 MB) or the mark, all facts, "Tải xuống", previous and next in the current filter with the keyboard too, loading the next page at the end. A step asks only after 300 ms of rest. Videos, sound, PDF and other documents have no preview in the page, only the download, and it says so. The picture of an earlier file never stands under the facts of the next.
7. **Nothing stays:** leaving the page, locking, signing out, another account, losing the right or the connection for good drop rows, names, canvases and transfers; a late answer brings nothing back. No name of a file, person or place in a title, address, toast, console or browser store. The names of files are put into the page as text only, and into the download through `saveName`.
8. Without a configured storage address the page lists and says why nothing can be opened. A refused right during use closes the page as the other pages do.
9. Wording in both languages; "Thư viện tệp", never "ảnh" for all files. Nothing promises deleting yet.

## Tasks

1. `transfer.js`: the library's own group, and the size limit where it is fixed today, with the old defaults for every present caller. A script for the small pictures next to `portraits.js`; share the decoding code when that is possible without changing what the portraits do.
2. Screens and loader in `wasm/Nx.Web.ViewModels`, page and components in `wasm/Nx.Web`, navigation, CSS in files of their own, both resx files. Components as small as the neighbours; use the components of 794.
3. Remove the entries of 797 from `DeadMemberAllowList.cs`. A member that the page has no use for leaves the snapshot instead of staying unread.
4. Tests in `tests/wasm`: without the right no request; every kind of card, a closed one never asks for a link, also with a changed answer that says `MayOpen` for one that is closed by its place; the group member's name only after opening; no name in address, title, store or console; a late page, link or picture after leaving, after another filter and after signing out; the limit of the hour; a slow and a failing storage; previous and next across a page border; stopping the library leaves the portraits running and the other way round; the budgets of task 5's list; two files whose names hold markup and direction characters.
5. `e2e/smoke.mjs`: open the page, filter, open and close one picture, see a closed card. Pictures of the page and the dialog at 1920, 1366 and 390, light and dark, with invented data, looked at and linked in the PR.
6. Take "being built, not yet in a release" out of the three skills and the two documents and say what holds; correct the README. State what the portal loads automatically (decided 5). Describe in `docs/deploy/admin-portal.md` that the existing storage address and its CORS rule are enough.

## Declared paths

`wasm/**`, `tests/wasm/**`, `tests/architecture/Nx.Architecture.Tests/DeadMemberAllowList.cs`, `socket/Nx.Socket/Storage/FileLibrary*.cs` (only to remove an unused member), `docs/pdp-compliance.md`, `docs/deploy/admin-portal.md`, the skills `admin-portal`, `chat-rules`, `identity-and-privacy`. No server file, no packet, no package, no CSP change.

## Definition of done

- [ ] Each point of "Decided" has a test or a picture that shows it
- [ ] A closed file cannot be opened from the page by any path, and no link is asked for one
- [ ] Leaving, locking, signing out and losing the right leave no name, canvas or transfer
- [ ] Portraits of people load as before
- [ ] CSP byte for byte unchanged; nothing of the library in a browser store
- [ ] No sentence "being built" about the library is left except in earlier prompts
- [ ] Portal tests, architecture tests (with `NamingTests`) and the smoke test pass; commands and results in the PR
- [ ] Sizes in the PR: what the page adds to the first download, and how many bytes a first screen of 24 small pictures takes with the invented data
