# Nx admin portal (`wasm/Nx.Web`)

Blazor WebAssembly static site for organization administration. See `.agents/skills/admin-portal` for scope, session rules, CSP,
service worker and update behaviour. This file documents the presentation layer: brand assets, the CSS design system and how
to add a page.

## Brand assets

Sources (never edited): `docs/assets/logo-transparent.png` (white glyph on transparent), `docs/assets/logo.png`, `docs/assets/logo.ico`.
The glyph is white, so it is always drawn on the dark brand tile `--brand-950` (`#0b1220`, the colour of `logo.png`'s background).

Generated files are committed under `wwwroot/img/` (no runtime image processing). Tool: ImageMagick `convert` 6.9.12-98.

```bash
T='#0b1220'
convert docs/assets/logo-transparent.png -fuzz 8% -trim +repage trimmed.png            # 601x354 glyph
# logo.png: transparent glyph on a 256x256 canvas (glyph width 154 px)
convert trimmed.png -resize 154x -background none -gravity center -extent 256x256 -strip -define png:compression-level=9 logo.png
# tile SIZE GLYPH_PERCENT OUT: glyph centred on the brand tile
tile() { convert -size $1x$1 xc:"$T" \( trimmed.png -resize $(( $1*$2/100 ))x \) -gravity center -composite -strip \
         -define png:compression-level=9 PNG24:$3; }
tile 16 70 favicon-16.png;  tile 32 70 favicon-32.png;  tile 48 70 favicon-48.png
tile 180 60 apple-touch-icon.png;  tile 192 60 icon-192.png;  tile 512 60 icon-512.png
tile 512 52 icon-maskable-512.png                                                       # glyph inside the central 80 % safe zone
convert favicon-16.png favicon-32.png favicon-48.png favicon.ico                        # 16, 32, 48 embedded
```

Every PNG stays under 40 KB (the splash loads before the bundle). `manifest.webmanifest` is Vietnamese only (one manifest, no
per-language variants).

## Design system

Plain CSS in `wwwroot/css/`, loaded in this order by `index.html`: `boot.css` (splash), `tokens.css`, `components.css`, `layout.css`.
System font stack only. No framework, no preprocessor, no web font, no icon font.

**Tokens** (`tokens.css`, custom properties on `:root`): colour (`--brand-*` scale; semantic `--bg --surface --surface-2 --fg --muted
--line --line-strong --accent --accent-hover --accent-fg --danger --warning --success --info` with `-bg` tints; `--nav-*` for the
always-dark sidebar), spacing `--space-1..8` (4 px base), radius `--radius-sm|md|lg`, type `--text-xs..2xl`, `--font-sans`,
`--font-mono`, elevation `--shadow-1..3`, `--focus-ring`, `--sidebar-width`, `--content-max`, motion `--duration-fast|normal`.

**Light/dark:** light theme in `:root`; dark theme in `@media (prefers-color-scheme: dark) { :root { … } }`. There is no JS toggle.
The splash tokens (`--boot-*`) point at the same variables.

**Accessibility:** text >= 4.5:1, UI borders and focus >= 3:1 in both themes; `:focus-visible` ring on every interactive element;
`prefers-reduced-motion` disables animation; `forced-colors` keeps borders on controls.

**CSP rule.** `wwwroot/_headers` sends

```
Content-Security-Policy: default-src 'self'; script-src 'self' 'wasm-unsafe-eval'; style-src 'self'; img-src 'self' data:; connect-src 'self' wss: ws://localhost:*; worker-src 'self'; manifest-src 'self'; frame-ancestors 'none'; object-src 'none'; base-uri 'self'; form-action 'self'
```

The repository policy keeps `ws://localhost:*` for development only; `deploy-admin.yml` deletes that token so production sends `connect-src 'self' wss:`. The user may type any `wss://` server (owner decision 2026-12-20); `ADMIN_WEBSOCKET_URL` is only the default server and is optional (like `ADMIN_SERVER_PUBLIC_KEY`): when unset the portal opens the choose-server screen on first visit and remembers the choice in the browser. Production should still set both.

So: no `<style>`, no `style="…"` attribute (not even from Razor), no inline script or event-handler attribute, no remote
stylesheet, font, image or script. A state is a CSS class from a fixed set; a dynamic value is a CSS custom property set through
the CSSOM by a file in `wwwroot/js/`. `tests/wasm/Nx.Web.Tests/CspGuardTests.cs` enforces this.

### Components

| Class / component | Use | Markup |
|:--|:--|:--|
| `BrandMark` (Razor) | Logo on the dark tile, sizes `sm` 32 / `md` 48 / `lg` 64 px | `<BrandMark Size="lg" />` |
| `.btn` + `--primary` `--secondary` `--danger` `--link` `--sm` `--block` | Buttons. `btn--danger btn--solid` is the filled destructive action | `<button class="btn btn--primary" type="submit">Save</button>` |
| `.btn.is-loading` | Spinner in place of the label, keeps width; add `aria-busy="true"` and `disabled` | `<button class="btn btn--primary is-loading" aria-busy="true" disabled>Save</button>` |
| `.field` | Label, control, help and error. `.field--invalid` outlines the control. Keep `role="alert"` on the error and link it with `aria-describedby` | `<div class="field"><label class="field__label" for="x">Name</label><input id="x" /><p class="field__help">…</p></div>` |
| `label.check`, `fieldset` / `legend` | Checkbox rows and groups | `<label class="check"><input type="checkbox" /><span>Label</span></label>` |
| `.table-wrap` > `table.grid` | Scrolls horizontally inside the wrap; sticky header; `td.actions` right-aligned buttons; `.cell-num`, `.cell-mono` | `<div class="table-wrap"><table class="grid">…</table></div>` |
| `.state` `--empty` `--loading` `--error` | Empty, loading (with `.skeleton--row`) and error (with a retry `.btn`) blocks, placed inside `.table-wrap` or a `.card` | `<div class="state state--empty"><p class="state__title">Nothing here</p></div>` |
| `.skeleton` `--row` | Shimmer placeholder; shown while the screen's `IsLoading` is true | `<span class="skeleton skeleton--row"></span>` |
| `ListState` (Razor) | Loading, error (with retry) and empty state of a list, over the `.state` blocks | `<ListState IsLoading="…" ErrorKey="…" OnRetry="ReloadAsync" IsEmpty="…" EmptyText="@L["Roles_Empty"]" />` |
| `ConfirmDialog` (Razor) | Confirm step: with `Title` a form dialog, without it an `alertdialog` labelled by the message | `<ConfirmDialog MessageId="…" Message="…" ConfirmText="…" OnConfirm="DeleteAsync" OnCancel="_screen.CancelDelete" />` |
| `.badge` `--neutral` `--success` `--warning` `--danger` `--info` | Status text (the text carries the meaning) | `<span class="badge badge--success">Active</span>` |
| `.backdrop` > `.dialog` `--sm` `--md` `--lg` | `role="dialog" aria-modal="true" aria-labelledby`; `.dialog__header` / `__body` / `__footer` | `<div class="backdrop"><form class="dialog dialog--md" role="dialog" aria-modal="true" aria-labelledby="t">…</form></div>` |
| `.dialog--confirm` | Confirm variant: cancel on the left, `btn--danger btn--solid` on the right of `.dialog__footer` | `<div class="dialog dialog--sm dialog--confirm" role="alertdialog">…</div>` |
| `ToastHost` + `ToastService` (Razor / C#) | `ToastHost` sits once in the shell. `Toasts.Show(ToastKind.Success, "Toast_Key")` (key resolved from both resx files, auto-dismiss after 5 s) | `@inject ToastService Toasts` … `Toasts.Show(ToastKind.Success, "Toast_RoleDeleted");` |
| `.toast-region` `.toast--success\|--error\|--info` | CSS behind `ToastHost` (`aria-live="polite"`) | rendered by `ToastHost` |
| `.pager` | "Load more" bar under a table; the button uses `btn--secondary` and `is-loading` | `<div class="pager"><button class="btn btn--secondary">Tải thêm</button></div>` |
| `.notice` `--warning` `--info` | Bordered message strip (the shell's re-login notice, in-page warnings and "changed elsewhere" hints); use `role="alert"` for a problem, `role="status"` for a hint | `<div class="notice notice--warning" role="alert">…</div>` |
| `.nav__badge` | Count pill at the right end of a navigation link (`aria-label` names what is counted) | `<span class="nav__badge" aria-label="…">2</span>` |
| `.qr` | 264 px white square for the login QR (`<img>` only; stays white in dark mode because a QR needs dark on light) | `<img id="qr-login-image" class="qr" src="data:image/png;base64,…" alt="…" width="240" height="240" />` |
| `table.grid.grid--compact` | Narrow table (2–3 columns) whose action cell wraps buttons, so it fits 390 px without horizontal scroll. |
| `.page-header`, `.page-header__actions` | Title row with optional actions | `<div class="page-header"><h1>Title</h1><div class="page-header__actions">…</div></div>` |
| `.card` | Surface panel | `<section class="card">…</section>` |
| `.stack` `.stack--sm\|--lg`, `.cluster` `--between`, `.toolbar` | Spacing helpers | `<div class="stack"><p>…</p><p>…</p></div>` |

Navigation icons are `mask-image` files `wwwroot/img/nav-*.svg`, selected by link `href` in `layout.css` (`members`, `roles`, `settings`, `audit`, `channels`, `sessions`; `units` and `data-requests` currently render without icons). Below 900 px the sidebar becomes a top bar with a horizontally scrollable link row (below 480 px the links wrap instead, so none is cut).

## Adding a page

1. Add the route page under `Pages/` and a `NavItem` in `Nx.Web.ViewModels/Screens/NavItem.cs`; add an `img/nav-<route>.svg` and a `.nav nav a[href="<route>"]` rule in `layout.css`.
2. A page that loads data inherits `ReconnectingPage`: it reloads once after a reconnect; override `CanReload` when a reload would lose unsaved input. Build the page from the components above (`ListState`, `ConfirmDialog`, `.page-header`, `.table-wrap`, `.state`, `.badge`, `.dialog`, `ToastService`); do not write new one-off CSS for something a component covers.
3. Every visible string, `aria-label`, `title` and `alt` is a new `Prefix_Name` key in **both** `Resources/Strings.resx` and `Resources/Strings.en.resx` (Vietnamese is the default).
4. No `style="…"`, `<style>`, inline script or remote asset; do not touch the CSP.
5. No new HTTP endpoint and no `HttpClient`: talk to `Nx.Host` only through the `Nx.Web.ViewModels` screens and `socket/Nx.Socket`.
6. Keep element ids and `act-*` classes that `e2e/smoke.mjs` uses, and run `dotnet test tests/wasm/Nx.Web.Tests` (the file-based guards check CSP, assets, localization parity and tokens).

Screenshots of every screen (light and dark, 1280 / 900 / 899 / 400 / 360 px) come from the smoke script:
`NX_SMOKE_SHOTS=<dir> node wasm/Nx.Web/e2e/smoke.mjs`.
