# 802 — The portal page "Thư viện tệp": choose files and delete them

**Skills:** `admin-portal`, `identity-and-privacy`, `csharp-conventions`, `testing`, `agent-instructions` (task 5).
**Depends on:** 798 (the server deletes) and 801 (the page), both on master. No other prompt edits `wasm/` while this one runs.

## Why

The owner wants administrators to free storage from the page: choose files, see how much they take, delete them. The server does it since 798; the page of 801 has no button yet.

## Findings

Read at `7d5d3f06`; check against master.

- Client: `IFileLibrarySocketClient.DeleteAsync(ids, withCopies)`, 1 to 20 ids in one packet, 1 packet a second with a burst of 3, at most 2,000 files an hour for one member. One status for each id: `Ok`, `NotFound` (also one deleted before), `Forbidden` (rank, or a kind that is never deleted here), `Conflict` (legal hold), `Unavailable` (not reached, may be asked again). The reply's own status is `RateLimited` when the hour's limit ended it; its items still hold what was done. `CopiesDeleted`, `FreedBytes`, `KeptElsewhere` are for the whole request.
- Both rights are needed: `compliance.file.read` and `compliance.file.delete`. `AdminPermissions` has no constant for the second.
- Only files of messages in chat rooms can be deleted (public, private, 1-1, archived rooms). Files of customers follow in 803; profile pictures, logos, staff records, exports and files nothing uses are refused.
- The list does not say whether the caller's rank is enough; the server answers it for each file.
- A chat keeps its text and says that the file was removed. The stored bytes leave at a purge pass an hour later or more, and never while the purge is switched off or a hold is on. A link given before works for a few minutes; a device that is offline drops its copy when it connects.
- `LibraryCard.razor` is one `<button>`, so a tick box cannot stand inside it. `ConfirmDialog.razor`, `MemberBulkBar.razor`, `BulkProgress.razor`, `CheckboxSelection.cs` are the patterns for choosing many and running in parts.
- `Pages/Storage.razor` shows what takes room and has no link to the library.
- `DeadMemberAllowList.cs` holds seven entries "802 removes this entry". "does not offer deletion yet" stands in `identity-and-privacy` and twice in `docs/pdp-compliance.md`.

## Decided

1. Without `compliance.file.delete` the page is exactly as today: no tick box, no word on deleting.
2. **Choosing:** a tick box at the corner of each card that can be deleted by its place, beside the button of the card and not inside it, at least 44 px to press on a phone, with a name for a screen reader made of kind, size and time. A card of another place has none; its detail says in one sentence where such a file goes away. Shift and a press choose a row of cards. "Chọn tất cả tệp đang hiện" chooses what is loaded, never more. At most 200 at once; the bar says so when it is reached.
3. **Bar** at the foot while something is chosen: how many, how many bytes, "Bỏ chọn", "Xóa". It covers no card at the end of the list. Another filter, leaving, locking or losing a right empties the choice.
4. **Confirming**, one dialog for one or many: how many files and bytes, how many of them come from private channels and 1-1 messages, and "Không thể hoàn tác". Below it a tick box, off at first: "Xóa cả bản đã chuyển tiếp trong các nhóm". One sentence of truth: the text of the message stays; devices that are offline drop the file when they connect; copies people saved stay. From 20 files on the number must be typed. The first button in focus is "Hủy".
5. **Running:** packets of 20 one after the other, no faster than the server's rate, with progress and "Dừng", which ends after the present packet. The dialog cannot be closed by mistake while it runs. A lost connection stops it and says how many are done; nothing is sent again by itself. `Unavailable` is asked once more at the end. `RateLimited` ends the run and says that the hour's limit is reached.
6. **Result:** what was deleted, "khoảng … sẽ được giải phóng" from `FreedBytes` (never "đã giải phóng"), with the sentence that it takes an hour or more; copies deleted; whether some files are still kept elsewhere; and for what stayed the number for each reason: not allowed with your role, under legal hold, already gone, not reached. The files that stayed for a reason one can act on remain chosen.
7. Deleted and already gone cards leave the grid at once, without the list jumping to the top; the figures are read again once after the run. A page that loads during the run does not bring a deleted card back.
8. The detail gets "Xóa tệp" for the same files, with the same dialog; after it the next file is shown, or the dialog closes at the end.
9. `Pages/Storage.razor` gets one link "Xem và dọn tệp" to the library, sorted by size, only for who may read it.
10. Wording in both languages, "tệp" and not "ảnh" for all files. No name of a file, person or room in the confirmation, result, address, console or a browser store.

## Tasks

1. `AdminPermissions.FileLibraryDelete`, the choice and the run as parts of their own in `wasm/Nx.Web.ViewModels` (the run without any UI, so that it can be tested), the components in `wasm/Nx.Web`, CSS next to the CSS of 801, both resx files.
2. Remove the seven entries from `DeadMemberAllowList.cs`.
3. Tests in `tests/wasm`: without the right nothing is offered and nothing is sent; no tick box for each place that is not deleted here; exact numbers in the dialog; packets of 20 and the rate with a fake clock; every status alone and mixed; the limit in the middle; stop, lost connection, lost right, leaving and signing out in the middle; no second request for the same file by a double press; a page that arrives late; the choice after a filter change; "forwarded copies" off unless ticked; keyboard and focus.
4. `e2e/smoke.mjs`: choose two cards, delete, see the result and the cards gone; one refused for its rank. Pictures of the bar, the dialog and the result at 1920, 1366 and 390, light and dark, with invented data, looked at and linked in the PR.
5. `docs/pdp-compliance.md`, the `identity-and-privacy` skill and any other sentence that says the portal does not offer deletion: say what holds now. Leave what is said about the server.

## Declared paths

`wasm/**`, `tests/wasm/**`, `tests/architecture/Nx.Architecture.Tests/DeadMemberAllowList.cs`, `docs/pdp-compliance.md`, `docs/deploy/admin-portal.md`, the skills `admin-portal` and `identity-and-privacy`. No server file, no packet, no socket client, no package, no CSP change.

## Definition of done

- [ ] Each point of "Decided" has a test or a picture that shows it, and each test fails when its rule is reverted
- [ ] Nothing is deleted without the confirming press, and never a file that was not on the page
- [ ] Whoever has only the reading right sees the page of 801 unchanged
- [ ] Portal tests, architecture tests (with `NamingTests`) and the smoke test pass; commands and results in the PR
