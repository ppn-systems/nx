---
name: admin-portal
description: >-
  Rules for the Nx admin portal, the Blazor WebAssembly static site under
  wasm/: what it may contain, server-key trust in the browser, what may be
  stored in the browser, the session vault and token rotation, CSP, service
  worker and update, portal localization, build, local run and browser smoke
  test. Use for any change under wasm/ or tests/wasm, for portal deployment,
  and when a server change needs a portal counterpart (a new audited action,
  permission or channel platform).
---

# Admin portal

## Owner decisions for the portal (D12, complete)

- It is a Blazor WebAssembly static site for organization administration only: accounts, roles and permissions, device sessions, audit log, channel-account setup, customer tags, shared quick replies, agent availability (who can receive customers), customer-care and sales figures, the steps of a deal, administration of chat rooms, storage use, the organization's profile with announcements, and the CRM: customers in care with their deals and tasks (amended 2026-12-29). It also keeps staff records, seen only by whom the owner grants it (amended 2026-12-30). It never shows the text of a message or a conversation, with one exception to showing its content: the file library, where whoever the owner grants it opens the files of public channels and of conversations with customers, profile pictures and logos, and sees of a file of a private channel or of a 1-1 message only its sender, time, kind and size, never its name and never the file; with a second right deletes files of messages, those included; never the text beside a file; every list, every link given out and every deletion is audited (amended 2026-12-31). It shows a contact only in the CRM and as the place or sender of a file in the file library.
- It talks to `Nx.Host` only through `socket/Nx.Socket` over `wss://`.
- Server key trust: when `Server:PublicKeyHex` is configured it is used and takes precedence. When it is absent, the user confirms the key through the same TOFU flow as the Avalonia app: warning, probe with `AllowTofu = true` and `PersistTofuKey = false` through `ServerProbeClient`, the same fingerprint format, user confirmation, then pinned with `AllowTofu = false`.
- A confirmed key is kept in browser storage keyed by server. A later change of that key is a hard mismatch error, never a new prompt, unless the user explicitly forgets the server.
- It never hosts chat or inbox screens, adds no HTTP endpoint to any server process, and stores no password or message text in browser storage.
- The user may type any `wss://` server domain. The address goes through the shared `ServerEndpointNormalizer`. The CSP allows `connect-src 'self' wss:` in production, with `ws://localhost:*` only in development. The session vault and the trusted key are keyed per server.
- The portal moves the organization's logo and the files of staff records directly to and from the one storage address configured at its deployment, loads from it, but never uploads, the pictures members set of themselves and the files of the file library, and moves no other file (amended 2026-12-31).

## Rules that follow from them

- No `HttpClient` (the one exception is `wwwroot/js/transfer.js`, which moves the logo and the files of staff records to and from the configured storage origin and reads from it the pictures members set and the files of the file library), no chat or message data beyond what D12 gives the file library, not even "just a preview". Contact data only in the CRM (`Customers`, `CustomerRecord`, `Tasks`) and as the place or sender of a file in the file library.
- A picture a member set is asked for only for a circle that is on screen (`PortraitLoader`): at most three transfers at once, 200 MB since sign-in before only the head of a page still loads, at most 1000 copies of 96 pixels, in memory only. `portraits.js` decides by the first bytes what it decodes, one at a time, never above 25 million pixels, and reads no canvas back. A refusal rests or stops every picture request, so a server or store that does not serve them is not asked once per row; a circle shows initials and never a message, and never somebody else's picture: its element is keyed by account.
- A file of a staff record is fetched only on a press of "Xem" or "Tải xuống", one request each: no thumbnail, no automatic fetch or reopen. A PDF or Word file has no preview, only a download.
- The CRM keeps nothing of a customer in a browser store, a page title, an address or the console; its filters are in the address as ids and keywords only. Leaving the page, locking, signing out and losing `omnichannel.conversation.read` drop it from memory. A phone number is on the record only, masked until asked for. An amount shows on a press only. Words typed in a search of customers stay out of the address, and so does the page number while they are there; on the board they show the hits as the list. Without `omnichannel.conversation.handle` the CRM shows no control the server would refuse.
- The file library (decided 2026-12-31; page `files`, only with `compliance.file.read`; with `compliance.file.delete` too it deletes files of messages in chat rooms and in customer conversations, and without it shows no word of deleting) loads by itself only the small pictures of cards on screen (a picture it may open, at most 3 MB, 200 MB per sign-in); every other file takes a press. A link is used once and kept nowhere, because each one is audited. It follows the CRM's rules above for browser storage, page title and address. A member and a room narrow the list together; a customer conversation or a contact stands alone; each is in the address by id. Its list never names a member of a customer group chat (`omnichannel`). A deletion is confirmed first, goes in packets of 20 no faster than one a second, is never sent again after a lost answer, and no name of a file, person or room stands in its question or result.
- There is one list of people, numbered, read with `ListPeople` by page, for whoever reads staff records and whoever reads accounts alike; whoever does not read records gets no column, filter or word of records, and the portal sends their question with no record filter. Adding a person asks for an email and a password only after "Cho đăng nhập vào Nx" is on. The count of active owners, one's own roles, the rows ticked on other pages and the addresses a file is compared with are read with their own `ListPeople` questions, never taken from the page shown. A list shows no phone number, identity number or salary.
- Staff records are in memory only. Leaving the page, signing out, another account and losing `staff.record.read` drop them, and a late answer brings nothing back. No employee name, code or search text goes into a page title, an address, a toast, the console or a browser store; the filters are fixed keywords in the address. No export or print view. Without `staff.record.read` the portal asks for no record and says no word of them, beyond the size and kind the file library gives their files; without `staff.record.manage` it shows no control the server would refuse.
- The shell's one instance for staff reminders (`StaffReminderWatch`) holds counts only, never a name; names are in the state of the page `staff-reminders` and go when it is left.
- A protected value of a staff record (paper number, tax code, account number, salary) is shown only on a press by somebody holding `staff.record.reveal`: one press is one request, never repeated by itself, and the value goes after 30 seconds by the time of the answer, or at once when the tab changes, the browser hides the page, a form opens, the connection or the right is lost, or the page is left; a late answer is dropped. It stands as page text only, never in an attribute, address, toast, console, browser store or clipboard. Its input starts empty and has no `name`, and a write that sets or clears such a value, or deletes anything, is never sent again on its own.
- Recording that somebody left may lock their account with it, for whoever may lock: the date is saved first, then the account is locked, each result is said and a failed lock can be tried again. Without the right there is no box.
- A malformed configured key shows a configuration error and opens no connection. It never falls back to TOFU. A configured key applies to the configured server only; a typed server always takes the confirmation path.
- Only these are stored in the browser: the per-server vault entry, the typed server address, the device id, the confirmed server key, the chosen language and the chosen theme (`nx.admin.theme`, only `light` or `dark`; owner request 2026-12-29). The vault entry is in `localStorage` when the user chose to be remembered, otherwise `sessionStorage`; the rest is in `localStorage`. Never a password, a permission list, a cookie, IndexedDB or a service-worker cache of data.
- **Token rotation happens only inside the browser lock, after re-reading the vault**, never from a token held in memory. Two tabs would otherwise invalidate each other. The logic is in `AdminSession` and its restorer.
- Restoring a session has three outcomes: restored; rejected (clear the vault, go to sign-in); unreachable (keep the vault, show offline, retry with the back-off in `ReconnectLoop`). A network failure never clears the vault.
- The CSP compensates for the token in browser storage. No inline script or style, not even a `style` attribute in Razor; dynamic values go through CSS custom properties set from a file in `wwwroot/js`. Do not relax the CSP; the one addition is made by the deploy workflow when `ADMIN_STORAGE_ORIGIN` is set, and production then sends exactly `connect-src 'self' wss: <that origin>`, with no other directive changed. `CspGuardTests` pins the tracked header file, and the deploy workflow removes the development source and checks again.
- A Page access token and a QR image are in memory only: the token lives in the dialog field and is cleared before the request is awaited; the QR is rendered as a data image while login is pending.
- Audit detail is untrusted text: parse it as JSON, never render it as markup.
- An accepted channel-account command means "queued". State always comes from the server; reason codes are mapped to localized strings, never printed. The periodic refresh on the channels screen is deliberate (a manager without conversation access gets no status events); do not remove it.
- The portal names a platform only in its `ChannelPresentationTable`.
- The duty page draws no number of who can receive now while its reading has not arrived yet or may be old, and a row then says nothing about who is online.
- Nothing is decided by the key of a text. A screen decides by the status, taken inside the function it gives `ScreenCommand` to send, and says what it means in a property of its own, such as `FieldInError` for the field a refusal stands under; a page asks of an `*ErrorKey` only whether there is one (`PortalErrorKeyGuardTests`). Pushes that ask for one more read are gathered by `BurstTimer`.

## Dialogs

`wwwroot/js/dialog.js` gives every `aria-modal="true"` element its focus, Tab and Escape behaviour; see the portal README. A dialog marks its Cancel or Close button `data-dialog-cancel` and sets `aria-busy="true"` while a request is in flight, or Escape closes it mid-request. `DialogBehaviorTests` checks the attributes; only the smoke script proves the behaviour.

## Server changes that need a portal change

| Server change | Portal counterpart |
|:--|:--|
| New `AuditAction` | `Audit_Name_<N>` and `Audit_Sentence_<N>` in both resx files, and a row in the table of `AuditText` (its place in the filter, its mark, whether it has a sentence without a name, which then needs `Audit_SentenceUnnamed_<N>`) |
| New changed field (`AuditFieldName`) | its row in the field table of `AuditText`, with the label the form of the person uses for that field (a new `Audit_Field_<name>` only where no one label fits) |
| New permission node | a row in `PermissionCatalog`, `Perm_Name_*` and `Perm_Text_*` (and `Perm_Risk_*` when it needs care) in both resx files; a test compares the catalog with the server's |
| New permission node the portal gates on | `AdminPermissions` as well |
| New platform | a row in `ChannelPresentationTable` with its text keys |
| Portal served from a new origin | the Host's `NX_WS_ALLOWED_ORIGINS` (exact origins, no wildcard), and the CORS policy of an R2 bucket |

## Strings and design

- Roles: hiding the code and the rank must never change them. The rank of a present role changes only when the answer to "manages other accounts" or the number under "Nâng cao" changed, never on the portal's own initiative, and `compliance.oversee.read` is never ticked by a copy, a group or a start role.
- Keys go into both `wasm/Nx.Web/Resources/Strings.resx` and `Strings.en.resx`; Razor holds no visible literal. `LocalizationParityTests` checks both files and every key used in Razor.
- The portal loads all globalization data; do not switch that off.
- A settings page shows only what the current choice uses, and a save sends every hidden value as it was loaded.
- No page text names a server variable or shows a raw placeholder; the words are a shop's words ("mã truy cập Trang", not "token").
- The frame has three widths: from 1280 px a side menu with the open area's pages, 900 to 1279 px a rail with the pages on their own line, below 900 px a bar at the bottom with that line on top (README, "Navigation"). Check a change of the frame at 1440, 1000 and 390.
- A red number counts only what is late or broken and what this member can act on; what only comes due gets none. The one button in the bar (`.alerts`) names the same things, and its number is their sum: a new kind of red number goes into `NavAlerts` and into that list, never a strip over the pages. A change of the number is said once, by the hidden `#alerts-live` region. The red number of an open area stands on its page link only.
- A page's head is title, count, at most one secondary and one main action, and "…". A count is written only when the page holds the whole list.
- A page of the menu has its menu word as title. The words are a shop's words, not the product's: the areas are Overview, Customers, People, Channels, Company and Log.
- The overview shows no contact, message or phone number, its green line claims only what was checked, and its customer figures are no part of that verdict.
- The foot of a list is `Pager`, nothing else: page numbers where the browser holds the list or the server gives a total and any page, "load more" where it gives the next part only, two directions for a list that grows at its top. A column head that orders is `SortHead`. Names and search words never enter the address (README, "Lists").
- A line of controls over a list is `ListToolbar`, nothing else: no page lays out its own. A question before an act is `ConfirmDialog`, red (`Danger`) only where the act cannot be taken back.
- Blocks that belong together stand `--space-4` apart, one rule in `css/layout.css`; a new wrapper with a gap is added to that rule. The way back stands on the title's left edge, above it. The smoke run measures both.
- A part folds (`Fold`) only where a page has two or more long parts. Folding hides what is already there: it asks the server nothing, shows no secret again, keeps a part with a form or an error open, and remembers by kind of part in memory only.
- Components, tokens, breakpoints and the steps for a new page are in `wasm/Nx.Web/README.md`. Keep the element ids and `act-*` classes the smoke script uses.

## Build, run, test

```bash
dotnet build wasm/Nx.Web/Nx.Web.csproj -c Release
dotnet build tests/wasm/Nx.Web.Tests/Nx.Web.Tests.csproj -c Release
dotnet test tests/wasm/Nx.Web.Tests/Nx.Web.Tests.csproj -c Release --no-build --verbosity minimal
```

- No workload is needed. CI runs only `Nx.Web.Tests` and the compile; it does not publish the portal or drive a browser.
- Browser proof is `node wasm/Nx.Web/e2e/smoke.mjs`. It needs Node, Playwright with Chromium, and PostgreSQL server binaries or a running server; it starts the Host, publishes the portal and must print `SMOKE PASSED` before a portal change is reported done. If your session cannot run it, the change is not reported done: say in the PR that the smoke run is outstanding, and do not claim browser proof from unit tests.
- Publishing with a build id rewrites the tracked `wwwroot/index.html` and `wwwroot/version.json`. Restore both with `git checkout --` before committing.
- When fetch routing in the service worker changes, raise `REVISION` in `service-worker.published.js`. The framework files keep stable names, so their cache header stays `no-cache`.
- Deployment is manual only (`.github/workflows/deploy-admin.yml`); the portal is never built or deployed on push. Operator documentation is `docs/deploy/admin-portal.md`.
- The legal pages need counsel sign-off before they are given to Meta, and there is no data-deletion callback endpoint (D3).
