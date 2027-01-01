# 827 — The portal deletes files of customer conversations and opens them by customer

**Skills:** `admin-portal`, `testing`, `identity-and-privacy`.
**Depends on:** 803 merged.

## Why

Since 803 the server deletes files of customer conversations and filters the library by conversation and by contact. The portal still offers neither: such files have no tick box, and in the figures the rows of customers cannot be pressed (issue 1078).

## Findings (at `d19ce4bc`, before 803; look again)

- `LibraryRules.CanDeleteHere` in `wasm/Nx.Web.ViewModels/Screens/FileLibrary` decides what gets a tick box. A contact's picture and a quick reply's file also count as files of customers there, but no message holds them, and the server refuses them.
- `LibraryFileWire` already carries `MessageId` (order 1); the socket snapshot does not read it.
- The figures' row of a customer group's members carries a conversation id, not a contact id.
- Text in `Strings.resx`: `Files_NoDelete_Customer` says that such files cannot be deleted here; `Files_Result_Refused` blames the role, which is wrong for a file a quick reply uses.

## Decided

1. A file of a customer conversation can be selected and deleted exactly like one of a room, when it has a message id. Without one it stays without a tick box and the detail says why.
2. The question before deleting says, only when the selection holds such files: "Zalo hoặc Facebook vẫn giữ bản của họ." with the English text beside it.
3. A file waiting to be sent comes back as not reached and is asked once more at the end, as today. A refusal reads: the role does not allow it, or a quick reply still uses the file.
4. In the figures, a customer conversation as place and a contact as sender can be pressed and set the filter; the members of a customer group set the conversation filter. The filter stands in the address by id only, has a chip, and excludes the other three place and sender filters.
5. Closed files of private channels and 1-1 messages: nothing changes.

## Declared paths

`wasm/Nx.Web.ViewModels/Screens/FileLibrary/**`, `wasm/Nx.Web/Components/FileLibrary/**`, the files page under `wasm/Nx.Web/Pages/**`, `wasm/Nx.Web/Resources/Strings*.resx`, CSS of these, `wasm/Nx.Web/e2e/smoke.mjs`, `socket/Nx.Socket/Storage/**`, `tests/wasm/**`, `tests/socket/**`, `tests/architecture/**/DeadMemberAllowList.cs`, `docs/pdp-compliance.md`, and the sentences about the library in the skills `admin-portal` and `identity-and-privacy`.

## Definition of done

- [ ] Tests: a customer file with a message is deletable, one without is not; the platform sentence appears only when needed; each kind of row sets its filter; no two of the four filters together; no name in address or title
- [ ] The entries that 803 left in `DeadMemberAllowList` for this prompt are gone
- [ ] `Nx.Web.Tests`, the socket tests and the architecture tests pass; `smoke.mjs` is green on the final code; pictures of the page at 1366 and 390 px with invented data are in the pull request
- [ ] The pull request closes issue 1078
