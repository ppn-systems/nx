# 687 — The portal's theme can be chosen: system, light, dark

- **Type:** feature, admin portal (asked for by the owner 2026-12-29: "portal hỗ trợ thêm light mode nữa")
- **Scope:** a choice of theme that is remembered in this browser, and a check that every screen reads well in light. No new palette, no change of the chat app.
- **Depends on:** nothing
- **Declared paths:** `wasm/Nx.Web/` (`wwwroot/css`, `wwwroot/js`, `wwwroot/index.html`, `Layout`, `Pages`, `Components`, `Resources`, `e2e`), `wasm/Nx.Web.ViewModels/`, `tests/wasm/`, `tests/architecture/` (portal guards, only if one names the stored keys or the scripts), `.agents/skills/admin-portal/SKILL.md` (the list of what the browser stores), `docs/deploy/` (only the page that lists what the portal stores, if there is one)

## Findings

- `wwwroot/css/tokens.css` holds a full light palette in `:root` and the dark one in `@media (prefers-color-scheme: dark)`; its comment says "no JS toggle". The portal therefore follows the operating system, and somebody whose system is dark never sees light.
- `index.html` has two `theme-color` metas by media; `js/brand.js` rewrites the light one for a brand.
- `css/legal.css` has its own media rule; those pages are static and stand outside the app.
- The skill `admin-portal` lists everything the browser may store. A theme is not on the list; the owner's request adds it.

## Decided

1. Three choices: **Theo hệ thống** (default), **Sáng**, **Tối**. They sit where the member's language and account are now chosen, on wide and on narrow screens, as one group of radio buttons, and also on the sign-in page if the language can be chosen there. The change is seen at once, without a reload.
2. `<html data-theme="light|dark">` decides; without the attribute the media rule does. Write each palette once: the dark values must not stand twice in the source in a way that can drift, or a test compares the two blocks name by name and value by value.
3. **Stored** in `localStorage` under one key, only for `light` and `dark`; "system" removes the key. Any other stored value counts as "system". It holds no personal data, stays after signing out, and is never sent anywhere. A browser that refuses storage still changes the theme for this visit.
4. **No flash:** the attribute is set before the first paint by an external script that the CSP allows today; the CSP does not change. `color-scheme`, scroll bars, form controls and the browser's `theme-color` follow the choice, the brand's colour included.
5. Two open tabs follow each other (`storage` event). With "system" a change of the operating system is followed live.
6. The legal pages keep following the system.
7. **Light is checked, not assumed:** every screen of the portal in light and dark at 1440 and 390 px. Text and controls reach the contrast that the tokens promise (4.5:1 for text, 3:1 for control borders and icons); fix what does not through tokens, not single colours. SVG icons and the logo tile must be visible in both.

## Definition of done

- Tests for each choice, an invalid stored value, refused storage, the second tab, and the attribute being set before the app starts; each fails when its line is taken out.
- `smoke.mjs` chooses each theme, reloads, and checks the page's real background colour, with the operating system emulated as the opposite.
- A test over `tokens.css` that computes the contrast of the pairs named in Decided 7 for both palettes.
- vi and en texts, short, no parentheses.
- Pictures in one PR comment: overview, members, roles, a dialog and the chooser itself, light and dark, 1440 and 390 px.

## Verification

`Nx.Web.Tests`, `Nx.Architecture.Tests`, a published portal with `smoke.mjs`.
