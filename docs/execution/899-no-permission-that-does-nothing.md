# 899 — No permission that does nothing

> **Type:** refactor
> **Scope:** `identity`
> **Depends on:** 845 to 897 merged, except 893 and 894, which run at the same time and edit screens of `wasm/`. 898 runs at the same time and renames types of the contracts.
> **Declared paths:**
> - `server/Nx.Domain/Identity/Roles/**`
> - `server/Nx.Infrastructure/Persistence/Identity/Roles/**`: the reader of a role
> - `wasm/Nx.Web.ViewModels/Screens/Access/PermissionCatalog.cs`, `wasm/Nx.Web/Resources/Strings*.resx`: the lines of the two permissions
> - `wasm/Nx.Web/e2e/**`: only if a check counts or names the two permissions
> - `tests/server/**`, `tests/wasm/**`, `tests/architecture/Nx.Architecture.Tests/**`: roles and permissions
> - `.agents/skills/{identity-and-privacy,admin-portal}/**`, `docs/**` outside `docs/execution/`: the lines that name one of the two

**Skills:** `identity-and-privacy`, `postgres-and-tenancy`, `admin-portal`, `testing`, `csharp-conventions`.

## Context

The owner asked on 2027-01-02 for a second round of refactoring: clear names, one place for one thing, a project that is easy to extend. Seven readers went through the repository at `27fb6de8a`, and a second reader checked every proposal in the code. An administrator sees two boxes that change nothing.

## Work

Lines and numbers are those of `27fb6de8a`; find a member by its name. Where "What is wrong" and "Do" differ, "Do" holds. One commit for each part.

### 1. Two permissions do nothing, yet an administrator can tick them (EX08)

**What is wrong.** server/Nx.Domain/Identity/Roles/Permissions.cs:30,168 (organization.member.invite; D10 has no invitation flow) and :93,189 (chat.room.manage_settings) have no use in production code. The portal shows them in PermissionCatalog.cs:37,56 with the text 'Not used yet: ticking it changes nothing.' in both languages (Strings.resx lines 137-138 and 168-169).

**Checked by a second reader.** Confirmed: neither node is used outside Permissions.cs, and the portal says ticking it changes nothing. IsValidGrantEntry refuses an unknown entry, so the migration is needed.

**Do.** Delete both nodes from `Permissions`, `PermissionCatalog`, both resource files and `SystemRoleGrantMatrixTests`. No migration: `organization_role` is under row-level security and a migration changes no data there. A role stored earlier may still hold one of the two strings, and the portal would send it back and be refused. So the one place that turns a row of `organization_role` into a role leaves out every entry that `Permissions.IsValidGrantEntry` refuses, without naming the two; it can only take an entry away, never add one. Nothing is logged for it. The row loses the entry when the role is saved the next time.

**Mind.** Low. Without the migration, a custom role that stored the node could not be saved again.

## Constraints

- Behaviour stays as it is, except where a part says that a fault is repaired. A repaired fault gets a test that fails without the repair.
- No packet, opcode, stored value, text a person reads, environment variable or applied migration changes unless a part says so.
- Wrong: a wrapper, alias or second name that keeps the old form alive beside the new one.
- Wrong: widening a part because more could be improved. Write further ideas in the pull request.
- A part whose evidence no longer holds is left out, and the pull request says why.
- No test is deleted or weakened unless a part says so. Instructions in `.agents/skills` that become wrong are corrected in the same pull request.
- Every reader of `organization_role.permissions` goes through that one place, the export and the audit included; name any that does not.
- What a role grants today stays the same for every other node, for `*` and for the prefixes; `chat.room.*` and `organization.member.*` stay valid.
- The five explicit-only groups of `IsSensitiveExplicitOnly` are not touched.
- Stay strictly inside `Declared paths`; any required edit outside them is a blocker issue, not an ad-hoc change.

## Definition of done

- [ ] Each part is done as written, or the pull request names what was left out and why
- [ ] A test that stores a role with one of the two strings, reads it, saves it with a changed name and succeeds; it fails without the change of the reader (database test: say that CI ran it, and add one of the mapper that needs no Docker if the mapper can be called without a database)
- [ ] A guard: every node in `Permissions.AllNodes` is named by production code of `server/` outside `Permissions.cs`, so that a permission without a use cannot come back; shown to fail once
- [ ] A guard or test that the catalog of the portal and `Permissions.AllNodes` hold the same nodes: name the existing one, or add it
- [ ] The test projects of every changed project and the architecture tests pass on the final code; the pull request names what only CI can run
- [ ] No new member, type or file is unused, and no old name is left: `git grep` for each name that went finds nothing outside `docs/execution/`

## Verification

Build each changed project and run its test project with `-c Release`, one command at a time, then `tests/architecture/Nx.Architecture.Tests`. Without Docker add `--filter "Category!=Integration"` and say so.

## Out of scope

- The other parts of this round; they have prompts of their own. In `wasm/` and `tests/wasm/` nothing beyond the lines the declared paths allow.
