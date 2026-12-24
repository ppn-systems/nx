# 548 — The members page of a unit says which unit it is

> **Type:** fix (portal)
> **Scope:** `/units/{id}`
> **Depends on:** nothing
> **Declared paths:**
> - `wasm/Nx.Web.ViewModels/Screens/OrganizationUnitMembersScreen.cs`
> - `wasm/Nx.Web/Pages/UnitMembers.razor`
> - `wasm/Nx.Web/Resources/Strings.resx`, `wasm/Nx.Web/Resources/Strings.en.resx`
> - `tests/wasm/Nx.Web.Tests/OrganizationUnitMembersScreenTests.cs`
> - `docs/execution/548-unit-members-heading.md`

## Findings (master f085e7d5)

1. `UnitMembers.razor` shows the fixed heading `UnitMembers_Title` ("Thành viên nhóm"). Nothing on the page names the unit, so an administrator who has several open, or who comes back to one, cannot tell whose members are about to be changed.
2. `OrganizationUnitMembersScreen` knows only the unit's id. `IOrganizationUnitSocketClient.ListOrganizationUnitsAsync` returns the units with their names; the page `/units` uses it and the service puts it behind the same gate as the members of a unit.
3. The page is also reached directly by its address, so the name cannot come only from the page before it.

## Tasks

1. The screen reads the unit's name in `LoadAsync` and exposes it. The unit list is an addition: when it fails, or does not hold the unit, the page works as today with the general heading, and no error is shown for it. Send it without making the page wait longer than today (together with the other requests, if the socket client allows calls at the same time; look at how other screens do it).
2. The heading shows "Thành viên nhóm: {tên}" and in English "Unit members: {name}" once the name is known, and the general heading until then. The name is shown as text, long names wrap and do not push the buttons out on a narrow screen (use the existing styles).
3. An answer of an older load must not replace the name of a newer one (`LoadSequence`).

## Definition of done

- [ ] The heading names the unit after a load, also after a rename and a reload.
- [ ] A refused or failed unit list, and a unit that is not in it, leave the general heading and a working page.
- [ ] Unsaved choices are kept exactly as today on a silent update.
- [ ] Each new test fails when its change is reverted.

## Constraints

- No server, wire or HTTP change. Nothing is stored in the browser.
- Component behaviour is tested on the framework's own renderers; the repository has no component test library and gets none.

## Verification

Build and run `Nx.Web.Tests` and `Nx.Architecture.Tests` as `AGENTS.md` says, and the portal smoke script if it runs in your session (`admin-portal` skill). Name what was not run.

## Out of scope

The audit log's text for a deleted unit: a row carries ids only.
