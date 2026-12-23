# 504 — Work on many members at once, and create accounts from a file

> **Type:** feat
> **Scope:** admin portal
> **Depends on:** nothing open
> **Declared paths:**
> - `wasm/**`
> - `tests/wasm/**`
> - `.agents/skills/admin-portal/SKILL.md` (only if a rule there becomes wrong)

Read the `admin-portal`, `identity-and-privacy`, `csharp-conventions` and `testing` skills first.

## Findings

1. Every action in `Members.razor` works on one member. An organization that starts with 200 accounts types 200 dialogs, and at the end of a school year locks them one by one.
2. `ProvisionMember` creates one account with an initial password, "must change password" and roles. The handler limits requests; read the exact limits of every handler you call.

## Tasks

1. Select members in the list (also "all that match the filter") and lock, unlock, or add or remove one role for all of them. The bar with the actions appears only with a selection. The own account and members the caller may not act on are not selectable for that action, with the reason shown.
2. A confirmation states the action and the number, and for a lock what it means for those people. The work runs one request after another within the rate limit, shows progress, can be stopped, survives a short reconnect, and ends with a result: done, refused with the reason in words, not tried. A failure of one never stops the rest unless the right itself is gone.
3. Create accounts from a CSV file: name, e-mail, optional roles. The file is read in the browser and never leaves it as a file. Accept UTF-8 with or without BOM, comma or semicolon, quoted fields, a header in either language; offer a sample. Show a preview with every problem at its line (missing or malformed e-mail, twice in the file, already an account, unknown role, a role the caller may not give, too long) before anything is created, and create only what is valid after a confirmation.
4. Each new account gets its own random initial password from the cryptographic random source the portal already uses or .NET provides in the browser, and must change it at the first sign-in. The result list with the passwords is shown once, can be copied or saved as a file by the administrator, says that it cannot be shown again, and is gone from memory when it is closed. A password never reaches a log, the address bar or browser storage. Leaving the page with an unsaved list warns.
5. A saved file is safe to open in a spreadsheet: no cell can start a formula.
6. A limit on the lines of one file, with a clear message, chosen so that the run stays reasonable under the rate limit.

## Constraints (all portal prompts of this round)

- Owner decision D12 holds: organization administration only, no chat, inbox, message or contact data, no HTTP endpoint, nothing new stored in the browser. Only packets and socket clients that exist today; no server, contract or socket change. If a feature needs one, leave it out and name it in the PR.
- The server decides every right. A control the member may not use is not shown, and a refusal is explained in words.
- Respect the packet rate limits of the handlers you call: no request per row on load, no burst after a reconnect. A partly loaded page shows what it has and offers a retry for the rest.
- The look is the existing design system of `wasm/Nx.Web/README.md` (n12d): flat panels, ink accent, pill buttons, big plain figures. New component classes only when none fits; document them there. No inline style or script. Light and dark, 1280 / 900 / 400 px, keyboard, contrast.
- Every text in both resx files, next to the keys of the same prefix. Plain Vietnamese for a school administrator, not a translation of field names.
- Prompts 502 to 506 run at the same time and share `Strings*.resx`, `components.css`, `layout.css`, `README.md` and `e2e/smoke.mjs`. Keep your edits there small and grouped in one place, touch nothing that belongs to another prompt, and merge `master` into your branch when asked.
- Put logic in `wasm/Nx.Web.ViewModels` with tests; a Razor page only binds.

## Definition of done

- [ ] Tests for every branch above, for a member without each right involved, for a failed and a refused request, and for a reconnect
- [ ] The smoke script covers the new flow and prints `SMOKE PASSED`; if it cannot run here, the PR says so
- [ ] Links to screenshots of the new screens, light and dark, 1280 and 400 px, looked at by you
- [ ] The PR names what you left out and why
- [ ] Every command below exits `0`

## Verification

Build and test `tests/wasm/Nx.Web.Tests` and `tests/architecture/Nx.Architecture.Tests`, build `wasm/Nx.Web`, and run `node wasm/Nx.Web/e2e/smoke.mjs`, as the `admin-portal` skill describes.

## Out of scope

- Password reset or erasure for many members; export of the member list; the page of one member (503).
