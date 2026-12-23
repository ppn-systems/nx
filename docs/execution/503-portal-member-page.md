# 503 — One page per member in the admin portal

> **Type:** feat
> **Scope:** admin portal
> **Depends on:** nothing open
> **Declared paths:**
> - `wasm/**`
> - `tests/wasm/**`
> - `.agents/skills/admin-portal/SKILL.md` (only if a rule there becomes wrong)

Read the `admin-portal`, `identity-and-privacy`, `csharp-conventions` and `testing` skills first.

## Findings

1. What concerns one member is spread over the list (`Members.razor`: a row, a menu with up to seven actions), `members/{id}/sessions`, and the audit page with a filter set by hand. An administrator who deals with one person jumps between them.
2. Sessions can only be ended one at a time (`SessionsScreen.RevokeAsync`), although "lost phone, end everything" is the usual case for an administrator.

## Tasks

1. A page `members/{id}`: name, e-mail, status in words, roles with their display names and validity, created, last seen, number of devices, and whether the first password still has to be changed. The name in the member list links to it.
2. The actions of the row menu are on this page too, through the same dialogs and view models; no second implementation. After an action the page shows the new state.
3. The member's devices on the page, with "end this session" and "end all sessions" with a confirmation that says what happens. For the own account "end all" uses the existing sign-out of all devices. For somebody else it ends the listed sessions one after another within the rate limit, shows progress, and reports which failed.
4. The latest audit entries by and about this member, for those who may read the audit log, with a link to the audit page.
5. The old address `members/{id}/sessions` keeps working and leads to the devices part. Remove what nothing uses any more.
6. An unknown, foreign or erased member gets a clear page, not an empty one.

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

- Selecting several members and import (504); a list of the groups of a member, because it would need one request per group.
