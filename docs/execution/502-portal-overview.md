# 502 — The admin portal opens on an overview

> **Type:** feat
> **Scope:** admin portal
> **Depends on:** nothing open
> **Declared paths:**
> - `wasm/**`
> - `tests/wasm/**`
> - `.agents/skills/admin-portal/SKILL.md` (only if a rule there becomes wrong)

Read the `admin-portal`, `identity-and-privacy`, `csharp-conventions` and `testing` skills first.

## Findings

1. `Index.razor` is empty and `MainLayout.Redirect` sends a signed-in member to the first page they may open, normally the member list. Nothing tells an administrator at a glance whether something needs them.
2. Everything needed exists: `ListMembersForAdmin` (status, last seen, active sessions, must change password), the channel account list the shell already keeps (`ChannelAccountsScreen`), `ListDataSubjectRequests` and `ListAuditLog` (filter by action and time, at most 100 entries a page, 30 requests a minute).

## Tasks

1. A page `overview`, first in the navigation as its own area, and the page a member lands on. It is shown to everyone who may open at least one other administration page.
2. At the top one verdict in large type, as on the overview of n12d: "everything is in order" or what needs attention, most urgent first, each item a link to the page (filtered where that page supports it). At least: channel accounts that need a new sign-in, data requests that failed or are blocked, sign-in lockouts in the last 24 hours.
3. Below it figures with large numbers and short labels: members by status, members who never signed in or still have to change their first password, active device sessions, channel accounts by state, open data requests.
4. A panel with the ten latest administrative actions, in the words of the audit page, linking to it; and the number of failed sign-ins and lockouts in the last 7 days. A count that reaches the page limit reads "100+", never a wrong exact number.
5. Each block appears only for a member who has the right to its data, and loads and fails on its own. No block shows zero for something it could not load.
6. Refresh on return to the page and after a reconnect, not on a timer.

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

- Charts over time that need new server data; the member page (503), bulk work (504), roles (505), audit filters (506).
