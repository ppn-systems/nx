# 547 — An organization holds at most 100 custom roles, each permission stored once

> **Type:** fix (server, portal text)
> **Scope:** creating a custom role
> **Depends on:** nothing
> **Declared paths:**
> - `server/Nx.Domain/Identity/RoleAuthorizationPolicy.cs`
> - `server/Nx.Application/Identity/OrganizationRbacService.cs`
> - `wasm/Nx.Web.ViewModels/Screens/RolesScreen.cs`
> - `wasm/Nx.Web/Resources/Strings.resx`, `wasm/Nx.Web/Resources/Strings.en.resx`
> - `tests/server/Nx.Application.Tests/IdentityGuardsServiceTests.cs`
> - `tests/server/Nx.Application.Tests/RoleCatalogRaceIntegrationTests.cs`
> - `tests/wasm/Nx.Web.Tests/RolesScreenTests.cs`
> - `docs/execution/547-custom-role-limit.md`

## Findings (master f085e7d5)

1. `OrganizationRbacService.UpsertOrganizationRoleAsync` limits the permissions (256) and parents (16) of one custom role, but not how many custom roles an organization has. The whole catalog is read and compiled for permission decisions and is sent in one reply (`ListOrganizationRolesReply`), so its size is paid on ordinary sign-ins, not only in the role editor.
2. The same method adds every permission entry to `validatedPermissions` after normalizing it, repeats included. `IdentityGuardsServiceTests.UpsertOrganizationRole_Exactly256Permissions_PassesTheCapCheck` sends one node 256 times and all 256 are stored, sent and written to the audit detail.
3. The decision in `UpsertOnCatalogAsync` rests on `existingRoles` with a `RoleCatalogStamp`; the store compares the stamp under the permission-write lock and the decision runs again when the catalog changed. A count taken from `existingRoles` is therefore safe against two creations at the same moment. No SQL is needed.
4. `RolesScreen` maps the refusals of a save; `Conflict` has no text of its own there. The server does not answer `Conflict` to this command today.

## Tasks

1. `RoleAuthorizationPolicy`: `MaxCustomRoles = 100`. In `UpsertOnCatalogAsync`, a creation when the catalog already holds that many roles with `IsSystem == false` answers `OpStatus.Conflict` and writes nothing, no audit row either. Changing a role that exists always works, also when an organization holds more than the limit. Put the check after the existing `NotFound` and `Stale` answers.
2. Store each normalized permission once, in the order of its first appearance. A repeat is not an error. The 256 limit stays on what was sent.
3. Portal: `Conflict` on a save shows a text of its own in both languages and keeps the form with what was typed. Vietnamese: "Tổ chức đã có đủ {0} vai trò tự tạo. Hãy xóa bớt trước khi thêm mới." The number must not be a second hand-written 100 that can drift: if the portal cannot see the server's constant, tie the two with a test, or word the text without a number ("đã có đủ số vai trò tự tạo cho phép"). Choose the simpler one and say which.

## Definition of done

- [ ] Role 101 is refused with `Conflict`, nothing is stored or audited; the 100th is accepted; system roles do not count.
- [ ] At the limit, a change of an existing role succeeds and a deletion makes room for one.
- [ ] Two creations at the same moment at 99 roles leave exactly 100 (PostgreSQL test beside the existing catalog race tests).
- [ ] 256 repeats of one permission are stored as one entry, and the audit detail names it once. The comment in the existing test is still true or is corrected.
- [ ] The portal shows the new text in both languages and keeps the form.
- [ ] Each new test fails when its change is reverted.

## Constraints

- No new port method, no migration, no wire change.
- The order of the existing answers stays as it is.

## Verification

Build and run `Nx.Application.Tests`, `Nx.Host.Tests`, `Nx.Web.Tests` and `Nx.Architecture.Tests` as `AGENTS.md` says. Name what needs Docker and was not run. The race test runs in CI.

## Out of scope

Paging the role list, the number of roles per member, parents per role, and a stored role cycle.
