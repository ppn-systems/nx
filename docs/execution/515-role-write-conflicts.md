# 515 — Two administrators who change the same role or member do not overwrite each other

> **Type:** feat
> **Scope:** contracts, server and portal: writes of roles and of a member's roles
> **Depends on:** the PRs of prompts 505, 506, 510 and 514 merged (they change the same portal screens, member packets and mapper)
> **Declared paths:**
> - `contracts/Nx.Contracts.Identity/Roles/**`, `contracts/Nx.Contracts.Identity/Members/**`
> - `server/Nx.Domain/Identity/**`, `server/Nx.Abstractions/Identity/**`, `server/Nx.Abstractions/Persistence/Identity/**`, `server/Nx.Application/Identity/**`
> - `server/Nx.Infrastructure/Persistence/Identity/**`, `server/Nx.Infrastructure/Migrations/Scripts/**` (one new script)
> - `server/Nx.Handlers/Identity/**`, `server/Nx.Handlers/Internal/IdentityWireMapper.cs`
> - `socket/Nx.Socket/Identity/**`, `socket/Nx.Socket/Abstractions/IRoleSocketClient.cs`
> - `wasm/Nx.Web.ViewModels/Screens/**`, `wasm/Nx.Web/Pages/**`, `wasm/Nx.Web/Components/**`, `wasm/Nx.Web/Resources/Strings*.resx`, `wasm/Nx.Web/e2e/smoke.mjs` (roles, member roles and bulk change only)
> - `tests/contracts/**`, `tests/server/**`, `tests/socket/**`, `tests/wasm/**`

Read the `identity-and-privacy`, `wire-and-handlers`, `postgres-and-tenancy`, `admin-portal` and `testing` skills first.

## Findings

Read on `master` at `07668f89`.

1. `UpsertOrganizationRole` carries the whole role and no version. Two administrators who edit one role at the same time both get "saved", and the second removes what the first did. Creating a role with a slug that exists overwrites that role.
2. `SetMemberRoles` replaces all roles of a member with the list sent. An editor that shows an old list takes away a role somebody else just gave.
3. `member_role.expires_at` exists and `RoleGrantWire` carries an expiry, but `AdminMemberWire.RoleSlugs` returns names only. The portal sends every role back as permanent, so opening and saving a member, or a bulk change, turns a time-limited role into a permanent one. This is a silent extension of rights.
4. `OpStatus.Conflict` is already used for "last owner" and "role is inherited by another role".

## Tasks

1. A role has a revision: a number stored with it, raised by every write, returned by the role list. An update names the revision it was based on; a creation says that it is one. When the stored role differs, is gone, or already exists, nothing is written and no audit row appears. The check runs inside the transaction, after the existing lock on permission writes.
2. A deletion names the revision too.
3. The member reply returns the grants with their expiry in place of the plain names. A change of a member's roles names the grants it was based on; the server compares them, inside the lock, with the stored grants that have not expired. A role that expired in between is no conflict.
4. The caller can tell "changed by somebody else" from "last owner" and "still in use". Choose the smallest wire change that does this and explain it in the PR.
5. Portal: on such a refusal the editor stays open with what the member typed, says in plain words that somebody else changed it, and offers to load the present state. Nothing is retried or overwritten on its own. The bulk change reports that member as "changed meanwhile", continues with the rest, and its retry reads the present roles first.
6. Portal: a time-limited role shows until when it is valid, and saving other roles keeps that date. Setting a new date is out of scope.
7. Remove the portal code that existed only because the server had no check (the re-read before a write), where it no longer adds anything.

## Constraints

- No compatibility with the old packet shape; `WireProtocol.Version` stays 1, there is no release yet. Golden files as the skill describes.
- One migration, additive, safe on a filled table. System roles and their synchronization at start keep working.
- The guards that exist stay: strict priority, "only what you hold yourself", last permanent owner, organization isolation.
- No extra round trip to the database per write.

## Definition of done

- [ ] Integration tests with two real concurrent writers for a role and for a member: exactly one is saved, the other is refused, one audit row
- [ ] A test that a time-limited role is still time-limited after another role was added, from the portal's view model down to the packet, and in the store
- [ ] A test for each refusal text, and that typed input stays
- [ ] Two organizations: a revision or role of the other one is not found
- [ ] Every command below exits `0`; integration tests that need Docker are named as not run here

## Verification

Build and test `tests/contracts/Nx.Contracts.Tests`, `tests/server/Nx.Application.Tests`, `tests/server/Nx.Host.Tests`, `tests/wasm/Nx.Web.Tests` and `tests/architecture/Nx.Architecture.Tests`, one after the other, with the cloud switches of `AGENTS.md`, and run `node wasm/Nx.Web/e2e/smoke.mjs`.

## Out of scope

Versions for tags, quick replies, units and routing settings; choosing an expiry date in the portal.
