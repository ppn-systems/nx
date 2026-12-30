# 706 — Import and export of the customer list on the portal

- **Type:** feature (owner, 2026-12-29: "Làm bảng khách hàng"; D14 as amended in 703 allows import and export)
- **Scope:** on `Tất cả khách` of the portal: read customers from a CSV file, and save the customers found as one. Server, wire, socket client and portal; not the app.
- **Depends on:** 703 and 707, merged; 704 (PR 939) for the portal part: do contracts, server and socket first, and merge `origin/master` once 704 is in.
- **Declared paths:** `contracts/`, `server/`, `socket/`, `wasm/`, `tests/`, `docs/pdp-compliance.md`

## Findings

- `AccountImport` and `AccountFile` read a CSV file of accounts in the browser: separator, encoding, preview, problems by line, a runner. `CsvText` reads and writes, and guards against formulas. The care report saves a file.
- `CreateCustomer` makes one customer and refuses a number in use. The table shows masked numbers only.
- `compliance.export` is held by Owner, Admin and Auditor.
- Free on master: opcodes from `0x40FA`, audit actions from 78. The next migration would be 0061, if one is needed at all.

## Decided

1. **Import** needs `omnichannel.conversation.assign`. The file is read in the browser and never sent as a file (D3). Columns: name, phone, birthday, email, gender; only the name is required; heads in Vietnamese or English, in any order; `Tải tệp mẫu` saves an example. At most 2,000 lines and 1 MB.
2. **A preview first:** how many will be added, and each line with a problem and why, among them a number twice in the file. Nothing is written before `Thêm N khách`.
3. **One packet for up to 50 lines,** each line with its own answer: added, number in use, invalid. The rules are those of `CreateCustomer`, in one place. A line is written once even when a packet is sent again after a lost connection: each line carries an id made by the browser, which becomes the id of the contact. Existing customers are never changed.
4. The result says how many were added and skipped and saves the skipped lines as a file.
5. **Export** needs `compliance.export` and `omnichannel.conversation.assign`. It saves the customers of the search and filters set, in the order shown: name, full phone, channels, step, tags, person in charge, times bought, last purchase, last message, added. No amount. At most 10,000; more says so and asks to filter. The confirmation says the file holds personal data.
6. Export reads pages through a packet of its own, because the packet of the table never carries a full number. The first page writes the audit entry: who, when, how many, which filters by kind; never a name, a number or the search text. The entry is written before the first number leaves the server.
7. Import writes one audit entry per packet with the number added. New audit actions get texts on the audit page.
8. No bulk message and no list for one (D16). Nothing of either file stays in a browser store; leaving, locking, sign-out or a lost right drops it and stops the work.
9. Cells that a spreadsheet would run are made harmless, as `CsvText` does. A phone keeps its first `0`.

## Definition of done

- Integration tests: each permission, two organizations, a line sent twice, a number in use, erased and merged customers, the limit, the audit entries without personal data.
- Portal tests for each rule; each fails when its rule is taken out. The smoke script imports a file with good and bad lines and exports a filtered list.
- `docs/pdp-compliance.md` names both.
- Pictures, light and dark, 1440 and 360: preview, result, export confirmation.

## Verification

Server tests (say which need Docker), `Nx.Contracts.Tests`, `Nx.Socket.Tests`, `Nx.Web.Tests`, `Nx.Architecture.Tests`, the smoke script.
