# 509 — The admin portal shows who is on duty for customers

> **Type:** feat
> **Scope:** admin portal
> **Depends on:** nothing open
> **Declared paths:**
> - `wasm/**`
> - `tests/wasm/**`
> - `.agents/skills/admin-portal/SKILL.md` (only if a rule there becomes wrong)

Read the `admin-portal`, `omnichannel`, `csharp-conventions` and `testing` skills first.

## Findings

1. On 2026-12-23 the owner decided that the portal also manages customer tags, shared quick replies and the availability of agents. Prompt 508 writes that amendment of D12 into `AGENTS.md`; do not edit that file here.
2. `IRoutingSocketClient` already has `ListAgentAvailabilityAsync` and `SetAgentAvailabilityAsync`, and the portal's session exposes that client. An entry has the member, the state (available, away, locked), online or not, and the number of unanswered conversations. Listing needs `omnichannel.conversation.read`; changing somebody else's state needs `omnichannel.channel_account.manage`. The server has a current state only, no schedule by hour or day.
3. The routing page of a channel account lists the agents of its pool without saying whether any of them can receive work.

## Tasks

1. A page `availability` in the channels area. At the top how many can receive customers right now, in large type, and a warning when nobody can. Below it the agents: name, state in words, online, unanswered conversations, those who need attention first.
2. Who may, changes the state of an agent; "locked" explains that the person cannot lift it alone, if the server works that way (read `AgentAvailabilityService`). A confirmation when the change leaves nobody available.
3. Filter by state and channel account pool as far as the existing packets allow without one request per row; search ignoring accents.
4. The page follows the availability events while it is open and says when it lost the connection instead of showing old states as current.
5. The routing page marks agents who cannot receive work now, and warns when the whole pool cannot, with a link to this page.
6. The page says in one sentence that this is the state now and not a schedule.
## Constraints (all portal prompts of this round)

- Owner decision D12 holds with the amendment described in Findings: still no chat or inbox screen, no conversation, message or contact data, no HTTP endpoint, nothing new stored in the browser. Only packets and socket clients that exist today; no server, contract or socket change. If a feature needs one, leave it out and name it in the PR.
- The server decides every right. A control the member may not use is not shown, and a refusal is explained in words.
- Respect the packet rate limits of the handlers you call: no request per row on load, no burst after a reconnect. A partly loaded page shows what it has and offers a retry for the rest.
- The look is the existing design system of `wasm/Nx.Web/README.md` (n12d): flat panels, ink accent, pill buttons, big plain figures. New component classes only when none fits; document them there. No inline style or script. Light and dark, 1280 / 900 / 400 px, keyboard, contrast.
- Every text in both resx files, next to the keys of the same prefix. Plain Vietnamese for a school administrator, not a translation of field names.
- Prompts 502 to 506, 508 and 509 run at the same time and share `Strings*.resx`, `components.css`, `layout.css`, `README.md` and `e2e/smoke.mjs`. Keep your edits there small and grouped in one place, touch nothing that belongs to another prompt, and merge `master` into your branch when asked.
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

- A duty schedule by hour or day (needs the server), changing the pool or weights, tags and quick replies (508).
