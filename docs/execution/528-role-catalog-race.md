# 528 — Decide role rights on the catalog the write sees

> **Type:** fix
> **Scope:** identity
> **Depends on:** none (no migration, no audit action, no wire change)
> **Declared paths:**
> - `server/Nx.Abstractions/Identity/**`, `server/Nx.Abstractions/Persistence/Identity/**`
> - `server/Nx.Domain/Identity/**`
> - `server/Nx.Application/Identity/**`
> - `server/Nx.Infrastructure/Persistence/Identity/**`
> - `tests/server/**`
> - `.agents/skills/identity-and-privacy/SKILL.md` (one line, if the rule needs saying)

Read the `identity-and-privacy`, `postgres-and-tenancy`, `csharp-conventions` and `testing` skills first.

## Findings (read at `2c652269`)

1. `OrganizationRbacService.UpsertOrganizationRoleAsync`, `DeleteOrganizationRoleAsync` and `SetMemberRolesAsync`, and `MemberAccountService` when it provisions a member, read the role catalog and decide on it: strict priority, "the caller holds every permission of this role", cycles, direct dependents.
2. The store takes the organization's permission-write lock (`LockPermissionWritesFirstAsync`) only afterwards. The revision check from #682 covers the role that is written, not the other roles the decision used.
3. What can happen between the read and the lock:
   - B inherits from A. Somebody with more rights adds a permission to A while a lesser admin saves B or gives B to a member. The lesser admin hands out a permission they do not hold (D10).
   - Role A is saved with parent B while B is saved with parent A: each check passes, and a cycle is stored.
   - A role is deleted while another one is saved that inherits from it: a parent is named that does not exist.
4. Roles carry a revision from one sequence that every write raises (migration `0035`), so the number of roles together with the highest revision identifies the state of an organization's catalog.

## Tasks

1. Confirm finding 4 for every statement that writes `organization_role`, the seeding of system roles included. If one does not raise the revision, choose another stamp and say why.
2. The four writes hand the stamp of the catalog they decided on to the store. The store compares it after it has the lock, in the statement that needs a round trip anyway where possible. On a difference nothing is written, and the store says so with its own result, not with one that already means something else.
3. The service then reads the catalog again and decides again from the start, at most three times; after that it answers `Stale`. A refusal on the second look is the ordinary refusal (`Forbidden`, `Invalid`, `Conflict`). One helper for the four places, not four loops.
4. The bulk paths (many members, import) keep one catalog read per packet or per member as they have today; say in the PR how many statements a single role change costs before and after.
5. What `RoleHierarchyCompiler.CompileCatalog` does with a cycle or a missing parent that is already stored: it must end, and grant no more than the roles really list. Add a test; change it only if it fails.

## Constraints

- The decision stays in the Domain and the service; the store compares a stamp and knows no rule.
- No lock is held while the service decides, and the lock order stays as it is.
- An ordinary write without a rival costs no extra round trip.

## Definition of done

- [ ] For each of the three cases of finding 3, and for provisioning: an integration test in which the rival commits between the read and the write; the first write ends with the right refusal or a correct result, and never with the wrong state
- [ ] Those tests fail when the stamp comparison is removed
- [ ] A rival that changes the catalog each time ends after three tries with `Stale`
- [ ] A change of roles in another organization causes no retry
- [ ] No audit row for a write that did not happen
- [ ] Every command of the verification section exits `0`

## Verification

Build every project you changed; build and test `Nx.Application.Tests`, `Nx.Host.Tests` and `Nx.Architecture.Tests`. Say in the PR which integration tests ran only in CI.

## Out of scope

- The caller's own rights changing during a request, the portal, new permissions, the bootstrap of an organization.
