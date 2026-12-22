# 391 — Shared components for the portal pages

> **Type:** refactor
> **Scope:** wasm
> **Depends on:** none (390 runs in parallel on the view models and the channel pages; merge `master` before the final push)
> **Declared paths:**
> - `wasm/Nx.Web/Pages/{Members,Roles,Units,UnitMembers,Settings,Sessions}.razor`
> - `wasm/Nx.Web/Components/**`: only new components and `{EraseMember,ExportMember}Dialog.razor`
> - `wasm/Nx.Web/wwwroot/css/components.css`, `wasm/Nx.Web/README.md`
> - `tests/wasm/Nx.Web.Tests/{PortalLimitGuardTests,Organization*Tests,Role*Tests}.cs`, new test files

## Context

Every list page of the portal copies the same reconnect, loading, error, empty and confirm code.

## Findings

- Verified: the `_wasOffline` reconnect logic is copied in the members, roles, units, unit members and settings pages. The sessions page does not reload after a reconnect.
- Verified: loading, error and empty blocks and confirm dialogs repeat in these pages. `Members.razor` holds its dialogs inline and is 415 lines long.
- Verified: the CSS classes `card--flush`, `cluster--end` and `skeleton--title` have no user.

## Tasks

1. Create a base component that reloads after a reconnect and unsubscribes on dispose, and use it in all six pages. A page with unsaved input must not lose it.
2. Create one component for the loading, error and empty state of a list and one for a confirm dialog; use them in all six pages.
3. Move the member dialogs into components.
4. Remove `StateHasChanged()` calls that follow an event handler and have no effect, and the three CSS classes.
5. Delete tests that only assert markup or CSS text of these pages, unless they are the only guard of a limit, a permission or a secret.

## Constraints

- No visible change except the reload of the sessions page. Keep ids, `act-*` classes, focus order and ARIA attributes.
- Do not edit `wasm/Nx.Web.ViewModels`; prompt 390 owns it.

## Definition of done

- [ ] `_wasOffline` exists in one file.
- [ ] A test proves one reload per reconnect, none after dispose, and that unsaved unit members survive a reconnect.
- [ ] The browser smoke test of the portal was run if the environment allows it; otherwise the PR says so.
- [ ] Every `Verification` command exits `0` with `0 Warning(s), 0 Error(s)`.

## Verification

```pwsh
dotnet build wasm/Nx.Web/Nx.Web.csproj -c Release
dotnet test tests/wasm/Nx.Web.Tests/Nx.Web.Tests.csproj -c Release --verbosity minimal
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
```

## Out of scope

- The data request, audit, channel and routing pages, and new features.
