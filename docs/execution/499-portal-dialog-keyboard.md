# 499 — Every dialog of the admin portal works with the keyboard

> **Type:** fix
> **Scope:** admin portal
> **Depends on:** none
> **Declared paths:**
> - `wasm/Nx.Web/Components/**`, `wasm/Nx.Web/Pages/**`, `wasm/Nx.Web/Layout/**`
> - `wasm/Nx.Web/wwwroot/js/**`, `wasm/Nx.Web/wwwroot/index.html`, `wasm/Nx.Web/wwwroot/css/**`
> - `wasm/Nx.Web/README.md`, `wasm/Nx.Web/e2e/smoke.mjs`
> - `tests/wasm/**`, `.agents/skills/admin-portal/SKILL.md`

Read the `admin-portal`, `csharp-conventions` and `testing` skills first.

## Findings

Read in the code of `origin/master`, not tried in a browser. Confirm in the browser first.

1. The dialogs carry `role="dialog"` or `alertdialog` and `aria-modal="true"`: `ConfirmDialog`, `EditMemberDialog`, `EraseMemberDialog`, `ExportMemberDialog`, `GroupSenderRequestDialog`, `MemberRolesDialog`, `ProvisionMemberDialog`, `ResetPasswordDialog`, `QrLoginDialog`, `AccessTokenDialog`, `ChannelManagerDialog`, and the ones written inside `Pages/Roles.razor` and `Pages/Units.razor`.
2. Only `ChannelManagerDialog` moves focus into itself and closes on Escape, and only `Pages/Channels.razor` gives focus back to the opener afterwards. For the others the focus stays on the button behind the backdrop: a keyboard or screen-reader user keeps acting on the page underneath, and after Cancel has to start from the top.
3. No dialog, that one included, keeps Tab inside itself, although `aria-modal` says so.

## Tasks

1. One place gives every dialog the same behaviour, and the two hand-written copies in `ChannelManagerDialog` and `Channels.razor` go:
   - on opening, focus goes to the first field, or in a dialog that confirms something destructive to Cancel;
   - Tab and Shift+Tab stay inside;
   - Escape does what the dialog's Cancel does, and nothing while the dialog is busy or has no way to cancel;
   - on closing, focus returns to the opener; if it is gone (the row was removed, the list reloaded), to a sensible element of the page, never to nothing.
2. A dialog opened from an entry of a row's `ActionMenu` returns focus to that row's menu button, since the entry is no longer visible.
3. A dialog that opens after another (a confirmation over an editor) returns to the first, then to the opener.
4. An Escape that ends a Vietnamese composition or closes a native picker inside a field does not close the dialog and lose what was typed.
5. A new dialog without this behaviour fails a test.

## Constraints

- No package. A script file only if markup and Blazor cannot do it; it follows the portal's CSP (no inline script or handler) and the existing `js/menu.js` style, and the service worker's asset list stays right.
- No change to what a dialog asks, sends or stores. Closing by Escape clears typed secrets exactly as Cancel does today.
- The look stays the same, on a phone width too.

## Definition of done

- [ ] The browser smoke test covers, by keyboard only: open, Tab around, Escape, Cancel and submit for a form dialog, a destructive confirmation, a dialog opened from a row menu, and nested dialogs; busy blocks Escape
- [ ] A test fails for a dialog that does not use the shared behaviour
- [ ] The PR lists every dialog with its first focus and what Escape does, and which new checks fail on `master`
- [ ] Every command below exits `0`

## Verification

Build `wasm/Nx.Web`, build and test `tests/wasm/Nx.Web.Tests` and `tests/architecture/Nx.Architecture.Tests`, as `AGENTS.md` describes, and run the browser smoke test as the `admin-portal` skill describes. If a part of it cannot run in this session, say which.

## Out of scope

- The chat client; restyling; a test with a real screen reader.
