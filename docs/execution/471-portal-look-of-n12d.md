# 471 — The admin portal takes the look of n12d

> **Type:** feat
> **Scope:** wasm
> **Depends on:** nothing; PR #600 also edits `wasm/Nx.Web/Resources/*.resx` (merge `master` when it lands)
> **Declared paths:**
> - `wasm/Nx.Web/**`
> - `wasm/Nx.Web.ViewModels/Screens/**` only for navigation
> - `tests/wasm/**`
> - `docs/assets/screenshots/06*-admin-portal-*.png`, and `README*.md` where it shows them
> - `.agents/skills/admin-portal/SKILL.md` only if a line there becomes wrong

The owner wants the web portal to look as good as `ppn-systems/n12d`, the public dashboard of the same organization. Clone it read-only (`add_repo` with `access: "read"`) at `89e22256648f47d8d5a6ee002d51e81a7f63085f` and look at `docs/images/*.png` before you write any CSS.

## Findings

Read on `master` and on n12d at the commit above.

| | Portal now | n12d |
|:--|:--|:--|
| Colour | navy sidebar, blue accent (`css/tokens.css`) | ink `#101415` on neutral grey `#eef0f1`; saturated colour only for state (`src/Nalix.Dashboard.Controls/wwwroot/tokens.css`) |
| Surfaces | border plus shadow on each card and table | white panel, radius 20 px, no border, no shadow |
| Controls | 6 px corners | pill buttons and segmented choices, 36 px high, 44 px for a coarse pointer; inputs with 12 px corners |
| Type | system font | Be Vietnam Pro for Vietnamese, IBM Plex Sans otherwise, self-hosted woff2 (OFL) |
| Navigation | sidebar with up to 8 links; below 900 px a scrolling row | areas as a pill bar in the top bar, pages of the area as an underlined strip; on a phone a tab bar at the bottom |
| Sign-in | small centred card | split screen: dark brand half, form half |

- `Pages/Members.razor` puts up to seven buttons in every row. This is the busiest screen and the ugliest part.
- `units` and `data-requests` have no navigation icon (`README.md` says so).
- The CSP has no `font-src`, so `default-src 'self'` applies: a font from our own origin works and the CSP stays as it is.
- The portal's assets go through the service worker's manifest, so new files need no routing change.

## Tasks

1. **Tokens.** Rebuild `css/tokens.css` on n12d's palette, radii and lightness-only surfaces, light and dark. Rename or delete tokens freely; leave none unused. `boot.css` and `legal.css` follow, and so do the `theme-color` values and the manifest colours.
2. **Fonts.** Add the Be Vietnam Pro and IBM Plex Sans files from n12d with their licence files under `wwwroot/fonts/`, only the weights the CSS uses, `font-display: swap`.
3. **Components.** Restyle buttons, inputs, tables, badges, dialogs, notices, toasts, empty and loading states, pickers in `css/components.css`. A dialog is a bottom sheet on a phone. Table headers are sentence case, not upper case.
4. **Shell.** Top bar with brand mark, areas and an account menu (name, own devices, language, sign out). Group the pages into areas in `Nx.Web.ViewModels`, for example people (members, roles, groups), channels, organization settings, oversight (audit, data requests). An area shows only if the member may see one of its pages, and opens the first one allowed. No strip when an area has one page. The re-login count stays visible from every page. Phone: bottom tab bar clear of the home indicator.
5. **Members row.** At most one or two direct buttons; the rest in a menu that no scrolling container clips, works by keyboard, and closes on Escape and on a click outside. Use the same menu on other pages with more than two actions in a row.
6. **Sign-in family.** Split screen for sign-in, choose server, trust server, change password, privacy notice and configuration error; one column on a phone. The brand half uses Nx's own logo and a quiet decoration in CSS or SVG. Do not copy n12d's logo or its measurement lines.
7. **README** of `wasm/Nx.Web` describes the new system. Replace the two portal screenshots with new ones from the smoke script (demo data only).

## Constraints

- Everything in the `admin-portal` skill stays: no change to the CSP, no `style` attribute, no inline script, no remote asset, no new HTTP endpoint, nothing new in browser storage. So the theme follows the system; there is no theme switch.
- No component library and no copy of n12d's Razor components: the portal keeps its own. CSS values may be taken over.
- No behaviour change: permissions, confirmations, warnings and texts stay. Element ids and `act-*` classes that `e2e/smoke.mjs` uses stay; the script may be changed only to open an area or a menu first.
- Contrast at least 4.5:1 for text and 3:1 for control borders and focus, both themes. Keyboard focus is always visible. Reduced motion and forced colours keep working.
- Vietnamese is the default language: check that no label is cut in it. New strings go into both resx files.
- Delete the CSS that no markup uses any more.

## Definition of done

- [ ] `SMOKE PASSED` with `NX_SMOKE_SHOTS`, which also reports no horizontal overflow at 1280, 900, 899, 400 and 360 px
- [ ] You looked at every screenshot, light and dark, next to n12d's, and fixed what looked worse. Say in the PR what you fixed
- [ ] Tests: an area with no permitted page is absent; an area opens its first permitted page; a member with only their own devices still gets a usable shell
- [ ] A test fails when a `url(...)` in the portal's CSS points to a missing file
- [ ] No class in the CSS without a use in markup, and no unused token
- [ ] Contrast of the text and border pairs computed for both themes, in the PR
- [ ] Every command below exits `0`

## Verification

```bash
dotnet build wasm/Nx.Web/Nx.Web.csproj -c Release -p:EnableSourceLink=false -p:EnableSourceControlManagerQueries=false
dotnet build tests/wasm/Nx.Web.Tests/Nx.Web.Tests.csproj -c Release -p:EnableSourceLink=false -p:EnableSourceControlManagerQueries=false
dotnet test tests/wasm/Nx.Web.Tests/Nx.Web.Tests.csproj -c Release --no-build --verbosity minimal
NX_SMOKE_SHOTS=<dir> node wasm/Nx.Web/e2e/smoke.mjs
```

Then `tests/architecture/Nx.Architecture.Tests` (build and test).

## Out of scope

- The Avalonia client's look.
- New screens, charts or an overview page.
- A theme switch.
