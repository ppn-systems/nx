# 505 — Permissions in plain words, and roles that can be compared

> **Type:** feat
> **Scope:** admin portal
> **Depends on:** nothing open
> **Declared paths:**
> - `wasm/**`
> - `tests/wasm/**`
> - `.agents/skills/admin-portal/SKILL.md` (only if a rule there becomes wrong)

Read the `admin-portal`, `identity-and-privacy`, `csharp-conventions` and `testing` skills first.

## Findings

1. The role editor lists raw permission nodes in a monospaced font (`Roles.razor`, for example `omnichannel.channel_account.manage`) under their prefix. An administrator cannot know what they grant.
2. The list shows name, slug and priority, but not what a role allows, who has it, or how two roles differ. A new role always starts empty.

## Tasks

1. Every permission the server's catalog can return has a name and one sentence on what it allows, in both languages, grouped under readable headings; the node stays visible in small type. A test fails when `PermissionNodes` on the server gains a node without text. A node the portal does not know is shown by its raw name and not hidden.
2. Permissions that expose other people's private data or cannot be undone (oversee, export, erasure, role management) are marked as such with the reason. `compliance.oversee.read` keeps its rule: granted only explicitly.
3. The list shows for each role how many members have it (only for those who may read the member list) and how many permissions, and opens a read view for system roles too.
4. A comparison: roles as columns, permissions as rows, inherited ones told apart from own ones, with "only differences". It stays usable with many roles and on a phone.
5. "Copy as a new role" opens the editor with the permissions of an existing role the caller is allowed to grant, says which ones were left out and why, and asks for a name.
6. In the editor: search, tick a whole group, and before saving a summary of what is added and removed, with the number of members it affects.
7. The anti-escalation rule by priority stays the server's; the portal explains it where a choice is not possible.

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

- New permissions, changes to system roles, giving a role to many members (504).
