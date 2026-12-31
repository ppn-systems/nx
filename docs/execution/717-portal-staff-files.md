# 717 — The files of a staff record in the portal

> **Type:** feat
> **Scope:** `wasm`, the files tab of the staff record page
> **Depends on:** 713 (transfer script), 714 (operations on staff files), 715, 725 and 718 (page of a person, its tabs and rows), all merged. In parallel: 716 (reminders); you need nothing of it. You share with it the portal's resx files, `wasm/Nx.Web/README.md`, `components.css`, `PageBusyTests`, `PeoplePageWordsTests`, `DeadMemberAllowList`, the smoke script, `docs/pdp-compliance.md` and the skill: add your lines beside, and merge `master` when told. 719 waits for you (same script and documents).
> **Declared paths:**
> - `wasm/`
> - `tests/wasm/`, `tests/architecture/Nx.Architecture.Tests/` (only to remove allow-list entries your callers make needless)
> - `.agents/skills/admin-portal/SKILL.md`
> - `docs/deploy/admin-portal.md`, `docs/deploy/secrets-and-variables.md`, `docs/deploy/README.md`, `docs/pdp-compliance.md`
> **After the new look (733, 734):** It also waits for 733. Use the shared pieces README describes and the question on leaving that `PersonPage` already has.
> **As merged since this was written:** 725 (8f011aa1), 733 (58ca79b6), 734 (a00450d4), 735 (fac4d75f), 737 (746a51e0) and 718 (e6b4d374). Look every line up again; where a finding differs from the code, follow the code and say so. The style sheets are split since 733: your rules go into the people sheet, not into `components.css`. `wwwroot/js/visibility.js` (718) tells the page that the browser tab is hidden: an open preview need not close then, because a phone hides the page while its camera is open. The look of the other tabs is 738's concern. `check_instructions.py` reports 13 findings on `master` now.

## Context

The owner approved files on staff records on 2026-12-30: contract, both sides of the ID card, degrees, CV, decisions, health certificate. Every opening and every download is audited. D12 (which 714 opened for these files) and D17 apply.

A store that writes in clear takes no staff file: the server refuses each upload unless the operator stated that the store encrypts (`NX_STORAGE_ENCRYPTED_AT_REST`, empty by default). So a portal whose server takes no files is an ordinary state, not an error.

## Findings

Verified on `master` at f1bf9364 (712 to 715 and 724 merged) and `feat/725-one-list-of-people-portal` at 21adf8ed. 718 had no code yet. Read the merged code of 725 and 718 first.

Browser and script:

- `img-src` is `'self' data:`, `object-src` is `'none'`, and `default-src 'self'` covers frames. So `blob:` pictures, `<object>`, `<embed>` and a `blob:` frame are all blocked.
- A signed link to a png, jpeg, gif or webp has no `Content-Disposition`; a PDF or Word file has `attachment` without a name. A link can never give the original name.
- `transfer.js` (`IFileTransfer`) sends the **first** file of an input and refuses a link of another origin. It has time limits, but reports **no progress**, and `stop` ends every transfer. `image` reads pictures of at most 10 MB and gives .NET a `data:` address. It saves nothing. `nxFile.save` writes text as CSV only and releases its blob after one second. `transfer-harness.js` knows one input with one file.
- `onEscape` in `dialog.js` does nothing while anything in the dialog has `aria-busy="true"`. `DialogBehaviorTests` asks for a busy button in each dialog, or an entry in `s_neverBusy`.

Contract of 714 (`IStaffRecordSocketClient`, `StaffFileKind`, `StaffFileLimits`):

- **Rights:** the list needs `staff.record.read`; upload, change and delete need read and `staff.record.manage`; opening and downloading **any kind** need read and `staff.record.reveal`.
- **List** (`ListFilesAsync`), newest first: `StoreEncrypts`, and for each file kind, name, type, size, time, uploader (empty after an erasure, **and for a caller with neither `manage` nor `reveal`**, by the name rule), links and a version of its own. The name is empty for the two ID card kinds, and **for every kind when the caller holds neither `manage` nor `reveal`**. File operations leave the record's version alone.
- **Upload:** `RequestFileUploadAsync` takes no name; name, kind and link go with `CompleteFileUploadAsync`. The request answers `Unavailable` when the store is not said to encrypt **and** when storage is absent or silent: only `StoreEncrypts` tells the first apart, nothing tells the other two apart. A missing or foreign type, an empty file, too many bytes and the 101st file are `Invalid`; `Conflict` is "storage full".
- **Completion:** sent again it answers `Ok` with the same file. A name (not of an ID card) that is empty after trimming, longer than `StaffFileLimits.MaxName` (200) or holds a control character is `Invalid`, here as in a change, so after all bytes have gone up. `Unavailable` keeps the object, so the same completion can be sent again for an hour after the request; `NotFound` and `Invalid` mean a new upload.
- **Change** answers `Stale`, `NotFound`, or `Invalid`, also when the linked row was deleted meanwhile. **Delete** answers `Conflict` under a legal hold.
- Without the statement everything but the upload request works, also completing an earlier upload.
- A contract or decision that is added, or a file changed into one, ends `RemovableAsMistake` of the record for good.
- 714 wrote the audit texts, the `Perm_Text_*`, the purpose on the storage page and the section on files in `docs/pdp-compliance.md`.

Page of a person (715, rebuilt by 725):

- `StaffRecordTabs.All` lists the tabs, `StaffAddresses` their keys; each component gets one parameter, `Screen`, the `StaffRecordScreen`. A reload after a reconnect leaves the open tab rendered.
- `PersonPage.razor` serves both `members/records/{id}` and `members/{id}`. For an account without a record `Screen.Record` is there with an empty id, all sections empty and `RemovableAsMistake` false, although the record that `EnsureStaffRecord` (client: `EnsureRecordAsync`) makes is removable.
- **Trap:** `FollowAccount` replaces the address of an account as soon as its record is there and the screen is neither `IsBusy` nor `IsEditing`. That disposes this page, with the file input, the run and what could be tried again.
- `PersonPage` asks before leaving (another tab too) only while signed in **and** holding read, but only for an open form (`LeavingLosesForm`, `IsEditing`): a running upload is unknown to its question and to `HasUnfinishedWork`. `StaffRecordScreen.Forget` drops the data. When read is lost, `MainLayout` leads away from a record's address, and `Member.razor` puts the account's page in the place of the person's.
- "Gộp với người khác…" in the page's menu can delete a record that is empty; a file still going up does not count as content, a stored one does. The portal does not see files there: two people of whom one has only files and the other details end in `Conflict`, and `Merge_Error_Conflict` names a legal hold and a direct manager alone.
- `PeoplePageWordsTests` forbids "hồ sơ", "gắn" (also inside "ngắn"), "liên kết", "thành viên", "record", "link" and "member" in every text of the components it lists; `s_named` holds its exceptions.
- `PageBusyTests` wants a row for every `ReconnectingPage` with a `BusyKey`.
- `AdminPermissions` has no constant for `staff.record.reveal`; use that of 718.
- `CrmAccessTests.EveryScript_IsLoadedByThePage` wants each script in `index.html`. Its scan for browser stores reads only files that begin with `Crm`, `Customer` or `Tasks`.

Smoke script: `startHost` sets no `NX_STORAGE_ENCRYPTED_AT_REST`; `host.restart(extra)` starts the Host again with further variables and forgets those of an earlier restart, so pass on what a later step still needs (718's key). `startStorage` answers at once and has nothing that slows or holds a transfer. `logoFlow` expects one object in the store: run after it, where `staffRecords` stands. `customerFound` looks for the CRM's words only, `checkNothingKept` for those of `staffRecords`, but not in caches. `phoneFlow` visits only pages it reaches by links, so not this tab.

Known of browsers, not run here: a file input with `capture` offers only the camera; without it some Android versions offer only the gallery. `Permissions-Policy: camera=()` does not affect a file input. `file.type` comes from the operating system and is often empty for `.docx` where Word is not installed.

## Decided

1. **Slots in a fixed order:** contracts, ID card front (or passport), ID card back, degrees, CV, decisions, health certificate, "Giấy tờ khác". Contracts, degrees, decisions and other papers take several files. The rest are meant for one, a rule of this page and not of the server: such a slot shows **every** file it holds, newest first, each with its own controls, and one sentence when there is more than one. Each file shows name, type, size, date added and who added it. An ID picture has no name, and with `read` alone no file has: show the rest, never an empty line or an invented name. Kinds, types, size and number come from 714's constants. For somebody whose details were never saved (725: an account without a record) the tab shows every slot empty and asks the server for nothing. The first upload calls `EnsureStaffRecord` just before the upload link is requested; when the upload then fails, the next try uses the same record.
2. **What is missing** stands above the slots in one sentence, and each empty slot says "Chưa có". Decisions and other papers are never missing. The back side is not missing when the record's paper is a passport. This is separate from "thiếu thông tin" of 712, the labour book: do not mix the two or change that filter.
3. **Rights.** `read` sees all slots and files. `manage` adds upload, replace, correct and delete, ID pictures included. **Without `reveal` no file of any kind has "Xem" or "Tải xuống"**, and one line on the tab says why.
4. **Store not said to encrypt** (`StoreEncrypts` is false): no upload and no "Thay", for any kind; everything else stays. To `manage` the tab says once: "Máy chủ này chưa nhận tệp của nhân viên, vì nơi lưu tệp chưa được xác nhận là có mã hóa. Hãy báo người vận hành." Not "try again later", and no name of a variable. `Unavailable` to an upload request reads the list again: when the answer is now false, that sentence; otherwise that the file store cannot be reached, try later, and tell the operator if it lasts.
5. **Upload.** On a touch screen two controls, "Chụp ảnh" (with `capture`) and "Chọn tệp"; elsewhere only the second. A slot for several files accepts several at once, sent one after the other, each with its own link requested just before it is sent. One run per page at a time. Show file name, percentage and "Hủy". A failed file does not stop the next; cancelling stops the rest. At the end each failed file is named with its reason and can be tried again without choosing it anew.
   - **Type:** when `file.type` is empty or not on the list, take it from the extension, through one table over 714's types. An unknown extension (`.heic`) is refused with a sentence that names the accepted types.
   - Empty, too large, wrong type and more than 100 files, those already there included, are said before a request leaves. If `Invalid` still comes, read the list again: at 100 say that; otherwise a neutral sentence with types, size and number.
   - An ID picture is sent without a name. Any other name loses its control characters and is cut to 714's length with its extension kept before the upload link is asked for, never in the middle of a surrogate pair; one that is then empty gets the name of its kind.
   - Once the completion is sent, cancel is gone. When its answer is lost, send the same completion once more after the reconnect; only its answer says whether the file is stored. After `Unavailable`, "Thử lại" sends the completion again, not the bytes. Never decide by the name: scanners call everything `scan.pdf`.
   - While the record is `RemovableAsMistake`, or not made yet, the slots for contracts and decisions say that once one is added, the record can only be deleted when its retention term after leaving is over. After such a file read the record again: its version does not tell.
6. **Replace**, for the slots meant for one file, sends the new file first and deletes the old one only when the new one is complete. The page says so before choosing. When that deletion is refused or its answer is lost, reload the list; if the old file is still there, both stay visible, the page says "the new file is stored, the old one could not be deleted" with the reason (legal hold, connection) and offers only to delete again, never to upload again.
7. **Correct ("Sửa")**: name, kind, and an optional link, for a contract to one contract row and for a decision to one event of the record. The file then shows the row it belongs to. A kind that does not fit the link clears it; changing into an ID kind says that the name goes, changing out of one asks for a name; changing into a contract or decision says the last sentence of 5. `Stale` reads the list again: when the file already is what was typed, it is saved; otherwise keep what was typed and show the present value beside it. `Invalid` with a link reads the record again and says that the row is gone.
8. **Opening and downloading are deliberate.** Nothing is fetched by showing the tab: no thumbnail, no reading ahead, no automatic repeat, no reopening after a reconnect. A line on the tab says that every view and download is recorded. "Tải xuống" in an open preview is a download request of its own, not a copy of the bytes already there.
9. **Preview for raster pictures only**, in a dialog large enough to read a number on an ID card at 360 px, with a way to enlarge. The script puts the picture on the page, as `data:` image or on a canvas; the bytes never pass through .NET or Razor, so `ReadImageAsync` is not the way. Closing stops the load and empties the picture. So nothing in this dialog has `aria-busy="true"`, and it stands in `s_neverBusy` with that reason.
10. **No preview for PDF or Word**: "Tải xuống", and one sentence that such a file opens on the user's own device. The reasons, for the README: a frame or object needs a wider CSP; a `blob:` address in a new tab puts the document on the portal's own origin and outlives sign-out; a bundled PDF library would parse foreign files in the page that holds the session token.
11. **Download** fetches the bytes with the script and saves them, never by navigating to the link. The name keeps its Vietnamese letters, loses control and bidirectional characters, and must end in an extension of the file's type; otherwise the right one is added (`hop-dong.exe` stored as PDF is saved as `hop-dong.exe.pdf`), because nobody checked the content. An ID picture gets a neutral name from its kind, never the employee's name or number. Release the blob on leaving, or after enough time for a phone's save prompt; not after one second.
12. **Delete** asks first, names the file and kind (an ID picture: the kind and date), and says it cannot be undone. `Conflict` says that the organization is under a legal hold, not "changed elsewhere". A file already gone counts as deleted.
13. **No way to storage.** No origin configured: list, correct and delete remain; instead of upload, view and download stands "Cổng quản trị này chưa được cài đặt nơi chuyển tệp. Hãy báo người vận hành." The logo's text is wrong here: the app cannot handle these files. When 4 applies as well, both sentences stand. A link of another origin and an offline start each have their own sentence, as in 713.
14. **Leaving.** While a run is on, leaving the record or the tab asks once; leaving stops it. Extend the question of `PersonPage` and its condition. Until a run ends the page reports unfinished work, so that no update reloads it.
    - Losing `staff.record.read`, being locked and signing out stop everything without a question and drop names, pictures and blobs at once.
    - Losing `reveal` closes an open preview, empties it and stops a running download; the list stays. Losing `manage` stops an upload and closes "Sửa". **Losing the last of the two drops the names at once**; gaining one reads the list again.
15. **Texts that 714 left to you**, because they are true only now that files can arrive:
    - Both questions before deleting (718 has one for somebody with an account and one for somebody without) say that all files go too; the one before deleting a contract or an event, that its files stay and only lose the link.
    - The erase dialog, beside the sentence `Dsr_Erase_Effect_Staff`: CVs on an employment record, if there are any, go when a leaving date was entered; its other files stay. It stands there for everybody and never says whether a record exists.
    - `Merge_Error_Conflict` (725) also names files as a possible reason.
    - Privacy page (section "Employment records") and deletion page: the kinds of papers, health certificates and papers on accidents or occupational disease named as sensitive; where files lie; what an erasure removes and keeps. No claim that `docs/pdp-compliance.md` does not make, above all none that every file is encrypted at rest: the privacy page still lists "encryption of stored data", which must say what is and what is not encrypted by Nx.

## Constraints

- The CSP does not change by one byte. No second transfer script: extend that of 713, with the logo's limits as its caller's choice.
- The plausible wrong result: tidy thumbnails in every slot. They fill the audit log with openings of ID cards.
- The other: `reveal` asked for the ID card only. Contracts then show buttons that always fail.
- The third: `<a href="link" download="name">`. Another origin makes the browser ignore the name; a picture then replaces the portal, and the link is in the page.
- **Reconnect.** A phone often drops the connection while its camera is open. The reload that follows must not remove the input element or the chosen file, and the upload waits for the connection.
- **First upload for an account.** The address changes to the record's only when nothing runs and nothing waits to be tried again, and that change asks nothing. Neither merging (725) nor deleting the record (718) is offered while a run is on.
- The words of 725 hold for this tab, its dialogs and the deletion questions: add your components to `PeoplePageWordsTests`.
- Choosing the same file again after a failure must work, though the browser reports no change for an unchanged value.
- File names are personal data: not in page title, address, console, toast, browser storage or logs. No link in the DOM. An address holds the record's or the account's id, the tab and the filter keywords of 725 only.
- Stay strictly inside `Declared paths`; any required edit outside them is a blocker issue, not an ad-hoc change.

## Definition of done

- [ ] Screen tests for each combination of the three rights against **every** kind: read and manage without `reveal` has upload, correct and delete, and neither view nor download anywhere; read alone shows every file without a name.
- [ ] `StoreEncrypts` false, for every kind: no upload or replace, the sentence once and only for `manage`; view, download, correct and delete there and working. An upload answered `Unavailable` ends in each of the two sentences of decision 4, by the list read after it.
- [ ] Every kind constant of 714 except 0 has a slot. Two ID card fronts and one "other" file are all shown, each deletable.
- [ ] Missing: an account without a record (no request for files; the first upload makes one record, also after a failed first try), empty record, ID card against passport, no decisions, everything present.
- [ ] Rendering the tab, reloading after a reconnect and changing tabs send no open or download request; one press sends exactly one; downloading from an open preview sends its own.
- [ ] A run of three files whose second fails sends the third and names the second; cancel in the second sends neither the rest nor a completion; a lost completion answer sends the same completion once more and no second upload, also when the list already holds a file of the same name; `Unavailable` to a completion, tried again, sends no bytes.
- [ ] Three files at once for an account without a record, the second failing: one record, the third stored, the second tried again without choosing it anew; no question, then the record's address.
- [ ] `.docx` and `.pdf` with an empty type are sent with the right type; `.heic`, an empty file, one byte too many and the 101st file send nothing; a name of 201 characters and one with a control character are stored on the first try; an `Invalid` with 100 files in the new list does not blame the type.
- [ ] Replace: a failed upload sends no delete; a delete refused with `Conflict`, and one whose answer is lost, end as decision 6 says.
- [ ] Correct: each field, `Stale`, a link cleared by a new kind, a linked row that is gone, into and out of an ID kind.
- [ ] A reconnect between choosing and sending keeps the chosen file and sends it once.
- [ ] Every failure of decisions 4, 5, 6, 12 and 13 shows its own text key, in both languages.
- [ ] Losing each of the three rights, sign-out and leaving, during an upload, a download and an open preview: what must stop is told to the script, and an answer that comes late brings nothing back. With `read` alone left, no name is in the screen's state. **Neither sign-out nor losing `staff.record.read` is held by the question**, one test each. An update waits for a running upload, by the page's own report or by a row of `PageBusyTests`.
- [ ] A scan like that of `CrmAccessTests` covers the sources of this tab, with a control case that it finds a violation; the one permitted script service is named.
- [ ] The script through Node: progress; the second of two chosen files; a name with Vietnamese letters, an `.exe` name stored as PDF, a name with U+202E, an ID picture without a name; a file over the logo's limit within the caller's; stop during a download; picture emptied and blob released.
- [ ] `CspGuardTests` and the policy that `LegalPagesTests` pins are unchanged.
- [ ] The dialogs (both languages) and both legal pages say what decision 15 lists.
- [ ] `smoke.mjs`, with 713's stand-in store, both ways:
  - Host without `NX_STORAGE_ENCRYPTED_AT_REST`: the tab shows the sentence of decision 4 and no file input, and nothing reaches the store.
  - Host started again with it `true`: upload of a picture and a PDF with visible progress; two contracts at once; cancel, after which the slot is empty; preview of the picture without a CSP message; Escape during a slow load closes it; download of the PDF with the same bytes and name; correct; replace; delete; the "missing" sentence before and after; the new audit rows 91 equal the presses on "Xem" and the rows 92 those on "Tải xuống"; a holder without `reveal`; no origin configured; the tab at 360 px in `phoneFlow`'s checks.
  - Started again without it: the files are listed, one is still viewed and one deleted, and no upload is offered.
  - After sign-out no file name is in storage, caches, title or address (`customerFound` shows how). Ends with `SMOKE PASSED`.
- [ ] No entry of 714 is left in `DeadMemberAllowList`, neither for the client's records nor for `StaffFileKind`.
- [ ] The README describes the tab's components and the reasons of decision 10. These sentences name staff files beside the logo: "The one storage address" in the README, the opening of the section on file transfer in `docs/deploy/admin-portal.md`, and **the rule "No `HttpClient`" in the skill**, which still says that `transfer.js` moves the logo alone (714 corrected only the copy of D12 above it); also the rows `ADMIN_STORAGE_ORIGIN` and `NX_WS_ALLOWED_ORIGINS`, each of which stands twice in `docs/deploy/secrets-and-variables.md`, and the sentence on CORS for R2 in `docs/deploy/README.md`, all of which name the logo alone. The skill also gets one bullet: nothing is fetched without a press, no PDF preview. `docs/deploy/admin-portal.md` says that staff files need both `ADMIN_STORAGE_ORIGIN` and the server's `NX_STORAGE_ENCRYPTED_AT_REST`, with a link to its description in `docs/deploy/secrets-and-variables.md`; `docs/pdp-compliance.md` that a downloaded file is outside Nx's access control, retention and deletion.
- [ ] The builds end with 0 warnings and 0 errors, and no test of the two projects fails.

## Verification

Build `wasm/Nx.Web`; build and test `Nx.Web.Tests` and `Nx.Architecture.Tests`; one whole `node wasm/Nx.Web/e2e/smoke.mjs`; `python3 .agents/check_instructions.py` reports nothing new.

`NX_SMOKE_SHOTS` pictures of the tab, light and dark, 1280 and 360 px, in the PR, with and without uploads offered, with made-up papers only. Say what no test here shows: a real phone's camera and save prompt, and a real store.

## Out of scope

- Any change of server, contracts or socket client; the other tabs and the list (715, 718, 725), but for the sentences of decision 15; reminders (716); the picture an employee set in the app (719); encrypting the self-host store (720).
- Linking while uploading, and linking other kinds; changing or merging pictures, making a PDF from photos, reading text from a picture, converting HEIC, downloading all files as one archive, signing, versions of a file, dragging files onto a slot.
