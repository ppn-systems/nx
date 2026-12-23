# 508 — Tags and shared quick replies are managed in the admin portal

> **Type:** feat
> **Scope:** admin portal
> **Depends on:** nothing open
> **Declared paths:**
> - `wasm/**`
> - `tests/wasm/**`
> - `AGENTS.md` (the sentence of D12 named below, nothing else)
> - `.agents/skills/admin-portal/SKILL.md`

Read the `admin-portal`, `omnichannel`, `csharp-conventions` and `testing` skills first.

## Findings

1. On 2026-12-23 the owner decided that the portal also manages customer tags, shared quick replies and the availability of agents. Today D12 in `AGENTS.md` and the `admin-portal` skill list only accounts, roles and permissions, device sessions, audit log and channel-account setup. This prompt records the decision; prompt 509 builds the availability page.
2. The packets and clients exist (`ITagSocketClient`, `IQuickReplySocketClient`); the portal's session exposes neither. In the server, listing needs `omnichannel.conversation.read`, changing tags `omnichannel.conversation.assign`, changing shared quick replies the quick-reply manage permission. Limits: 200 active tags, 500 shared quick replies, title 80 characters, and the body and attachment limits of `QuickReplyRules`.
3. `ListQuickReplies` returns the caller's personal ones as well. A quick reply can carry attachments; the portal cannot upload files (no HTTP client, D12).

## Tasks

1. Amend D12: add "customer tags, shared quick replies and agent availability" to the list of what the portal administers, with "(amended 2026-12-23)". Change nothing else in the sentence. Bring the same list in the skill in line, and say there that this covers the catalogs and the availability state, never a conversation, a message or a contact.
2. A page `tags` in the channels area: name with its colour, archived ones apart. Create, rename, change the colour from the palette the app offers, archive with a sentence on what happens to conversations that carry the tag, and restore. Colour is never the only sign.
3. A page `quick-replies` in the same area, for shared ones only: shortcut, title, text, "send at once", order. Search ignoring Vietnamese accents, create, edit, delete with confirmation, a preview with line breaks kept, and the placeholders the app supports explained if there are any. A personal quick reply is never shown or counted.
4. An existing quick reply with attachments shows how many it has and keeps them when it is edited here; adding files stays in the app, and the page says so.
5. The limits and a duplicate name or shortcut are explained in words before or after the server's answer, and the text stays in the form.
6. Both pages follow the change events while open. A change by somebody else to what is being edited is announced and not overwritten in silence.
7. Each page appears only for a member who may read it, and its buttons only for who may change it. A member whose only right is one of these can open the portal, if that is consistent with how `AdminPermissions.AccessNodes` is used; otherwise say in the PR why not.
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

- Tagging conversations, personal quick replies, uploading files, agent availability (509), audited actions for these changes (needs the server; name it as a follow-up).
