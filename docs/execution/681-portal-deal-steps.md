# 681 — An administrator names the steps of a deal (portal)

- **Type:** feature, part of sales care (owner decisions D12 and D14, amended 2026-12-29)
- **Scope:** one page in the admin portal for the steps
- **Depends on:** 678 (PR #896, `ISocketSession.Deals`); its contracts and socket client are pushed, its server is not finished. Merge its branch into yours first; when it is on master I tell you to merge master, and there every file you did not write is master's version.
- **Declared paths:** `wasm/`, `tests/wasm/`, `docs/` of the portal if its README lists pages

## Decided

1. A page `Bước bán hàng` next to `Thẻ`, built like `TagsScreen` and `Tags.razor` with the shared parts of the portal, visible with `omnichannel.conversation.assign`.
2. It lists the active steps in order, each with colour and name, with: add, rename, recolour, move up and down (buttons that work with the keyboard; dragging is extra and not needed), archive, and archived steps with restore.
3. Limits before the request: 1 to 40 characters, at most 8 active, no two active ones with the same name. The server's answer still decides; `Conflict` on archive means open deals stand on the step: the dialog then asks for the step to move them to. The last active step offers no archive.
4. One line above the list says that won and lost are not steps: `Có đơn và Không mua luôn có sẵn.`
5. A change made elsewhere appears without a reload and does not throw away text being typed.
6. No deal, amount, customer or count of one customer appears anywhere in the portal.
7. The look of the portal stays; short texts in both resx files without parentheses. CSP, dialogs and accessibility as in the skill `admin-portal`.

## Definition of done

- Screen and page tests for every action, refusal, permission, a lost connection and a change from outside during typing.
- `wasm/Nx.Web/e2e/smoke.mjs` covers the page if it covers its neighbours.
- Pictures in one PR comment: wide and phone, light and dark, the archive dialog with the move.

## Verification

`Nx.Web.Tests`, Architecture tests, the portal build and the smoke script.
