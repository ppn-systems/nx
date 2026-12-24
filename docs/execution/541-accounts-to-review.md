# 541 — Find the accounts that need a look

> **Type:** feat
> **Scope:** wasm
> **Depends on:** —
> **Declared paths:**
> - `docs/execution/541-accounts-to-review.md`
> - `wasm/Nx.Web.ViewModels/**`, `wasm/Nx.Web/**`
> - `tests/wasm/**`

## Findings

1. The members page filters by text and by status only. An administrator who wants the accounts nobody uses any more, a former employee's for example, has to read the "last seen" column of every row; a forgotten open account is the usual way in for a stranger.
2. The administrative list carries the fields needed: `LastSeenAtUnixMs`, `CreatedAtUnixMs`, `MustChangePassword`, `RoleGrants` with their end, `RoleSlugs`, `Status`, `ActiveSessionCount`. But `LastSeenAtUnixMs` was only the last password sign-in (`member.last_seen_at`), not the last use: a remembered session is resumed without one. The list has to answer with the later of that and the newest `device_session.last_seen_at` of the member; no wire change and no migration.
3. The overview counts `NotYetIn` (enabled, never signed in or still on the temporary password). A reader of that figure cannot get to the list behind it.
4. `MemberBulk` acts on what is selected among the visible rows, so a filter plus the existing bulk lock is the whole task for an administrator.

## Tasks

1. **Filter.** A second choice beside the status filter, on the administrative list only:
   - every account (default);
   - not yet in: the same rule as the figure of the overview, one definition in one place;
   - not seen for 30 days, and for 90 days: enabled accounts that did sign in, last seen before then; an account that never signed in belongs to the choice above, not here;
   - a role that ends within 7 days;
   - elevated roles: accounts holding a role of the administrator tier or above (use what the loaded role list says; hide this choice when the roles may not be read).
   It combines with the text and the status filter. An erased account appears in none of them. The empty table says that nobody matches.
2. **Order.** With "not seen" the longest unseen comes first; otherwise the order stays.
3. **Address.** The choice is in the query string of `/members`, so that a reload, the back button and a link keep it. An unknown value is ignored. The figure on the overview links to its list when the reader may open it.
4. **Selection.** What the selection does when the filter changes stays exactly as it is for the status filter.
5. Texts in both languages. The time limits are measured with the page's `TimeProvider`.

## Definition of done

- View-model tests for each choice, with accounts at the limit and one step on each side, a disabled and an erased account, no roles readable, and the combination with text and status.
- A test that the overview's figure and the list behind it name the same accounts.
- bUnit tests for the select, the address and the link from the overview.
- `smoke.mjs` run locally with a screenshot at 1280 and 390 pixels, light and dark, checked by eye: the toolbar does not overflow. No screenshot is committed.

## Constraints

- Skills: `admin-portal`, `csharp-conventions`, `testing`.
- Read-only: this adds no action, no export, no new request, and stores nothing in the browser (D12).

## Verification

Build and test the projects under `tests/wasm` and `tests/architecture/Nx.Architecture.Tests`; publish the portal as its CI job does.

## Out of scope

- Locking accounts automatically.
- Any change under `server/`, `contracts/` or `socket/`.
