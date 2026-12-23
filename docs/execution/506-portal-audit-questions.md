# 506 — The audit log answers questions quickly

> **Type:** feat
> **Scope:** admin portal
> **Depends on:** nothing open
> **Declared paths:**
> - `wasm/**`
> - `tests/wasm/**`
> - `.agents/skills/admin-portal/SKILL.md` (only if a rule there becomes wrong)

Read the `admin-portal`, `identity-and-privacy`, `csharp-conventions` and `testing` skills first.

## Findings

1. The audit page filters by person, action, target and two dates, all set by hand in selects that list every member (`AuditLogScreen`, `Audit.razor`). There is no shortcut for the usual questions and no way to send a colleague what one sees.
2. A row shows time, name and sentence in one flat list; days are not told apart, and a security event looks like any other. Detail is behind a text link.

## Tasks

1. Quick ranges (today, 7 days, 30 days, own range) and a small set of ready questions: failed sign-ins and lockouts, changes to roles and permissions, locked and erased accounts, oversee reads, channel accounts. The server filters by one action at a time: for a question that covers several, load each and merge by time without a gap or a wrong order across pages, within the rate limit, or leave that question out and say so.
2. The filters are part of the address, so that a reload, the back button and a link shared with a colleague show the same view. No name or e-mail in the address, ids only. A malformed address falls back to the default.
3. People are chosen with a search that ignores Vietnamese accents (`VietnameseText`), not a select with hundreds of lines. Clicking a person in a row filters by them.
4. Entries are grouped by day with a heading, and carry a mark for security, access and data actions in the state colours with a text equivalent. Detail opens in place and is readable: labelled values, "before → after" where the entry has both. It stays untrusted text: parsed as JSON, never markup.
5. An entry of an action this portal does not know still shows, with its number.
6. The empty state says which filter hides entries and offers to clear it.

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

- Export of the log to a file, new audited actions, retention.
