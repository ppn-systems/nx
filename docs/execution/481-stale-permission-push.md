# 481 — An older permission set never replaces a newer one, and a disable always disconnects

> **Type:** fix
> **Scope:** identity
> **Depends on:** none (480 runs in parallel and also edits `OrganizationRoleSql.cs`, `PostgresOrganizationRoleStore.cs` and `InMemoryIdentityStore.cs`, in other members; keep your hunks small)
> **Declared paths:**
> - `server/Nx.Application/Identity/MemberPermissionResolver.cs`, `server/Nx.Application/Identity/MemberAdminService.cs`, `server/Nx.Application/Identity/OrganizationRbacService.cs`
> - `server/Nx.Abstractions/Identity/**`, `server/Nx.Abstractions/Persistence/Identity/**`, `server/Nx.Abstractions/Realtime/**`
> - `server/Nx.Domain/Identity/**`
> - `server/Nx.Infrastructure/Persistence/Identity/**` (not `OwnerGuard.cs`)
> - `server/Nx.Handlers/Session/**`, `server/Nx.Handlers/Realtime/**`
> - `tests/server/**`

Read the `identity-and-privacy`, `postgres-and-tenancy` and `testing` skills first.

## Findings

Read on `master`, not run; reproduce each with a failing test first.

1. **A role edit can give back what another admin just took away, on the live connection.** `MemberPermissionResolver.RefreshMembersPermissionsAsync` computes the sets of all members of a role at once and then notifies them one by one, each with sends to that member's connections. If a second admin takes a role from a member later in the list meanwhile, that member gets the reduced set first and then the older one: `ConnectionRegistry.UpdateMemberPermissions` replaces the principal without comparing `permissionEpoch`. The open connection keeps the removed permissions and omnichannel groups until it reconnects.
2. **The same in the database.** When the second change commits between the read of the assignments and `UpdateMemberRoleSummariesAndBumpEpochAsync`, the older summary is stored with the newer epoch, so comparing epochs alone does not help. The single-member refresh in the same class has the same read-then-write gap.
3. **An interrupted disable or password reset leaves the member connected.** `MemberAdminService` commits, then invalidates push devices and disconnects with the caller's token. A failure or a cancelled packet in between leaves the open connections alive. The admin tries again and gets `Ok`: a member who is already disabled returns early, and a second reset finds no session to revoke. The connection then lives until the periodic session pass.

## Tasks

1. A connection's permissions only move forward: a set with a lower epoch than the one applied is ignored, in the registry, for the omnichannel groups and for the event sent to the client. Two notifications running at the same time for one member end in the newer state everywhere. A sign-in that binds during the change keeps working as `AuthenticationJournal` arranges it.
2. The stored summary and epoch always belong to the assignments and the role catalog that are committed: either the write notices that the member or a role changed since the read and the member is computed again, or read and write are one step in the database. No endless retry; no lock held over a network send.
3. After the commit of a disable or a reset the disconnect does not depend on the caller's token and is not skipped when invalidating push devices fails. Disabling a disabled member disconnects whatever is still connected, without a second audit row. A repeated reset disconnects connections of revoked sessions.

## Constraints

- No migration, no wire change. If one seems needed, open a `blocked` issue.
- The number of database round trips of a role change over many members stays bounded as `RoleChangeRefreshRoundTripIntegrationTests` asserts; do not loosen that test.
- Sending stays outside `_indexGate`.
- Every statement names `organization_id`. No name, e-mail or permission list in logs.
- Delete what becomes unused; do not keep two ways to notify.

## Definition of done

- [ ] Tests that hold the first notification open while the second admin's change runs: principal, `Connection.Level`, groups and the last event of the later member are the reduced ones
- [ ] A test where the change commits between read and write: stored summary, epoch and live permissions are the reduced ones; the PostgreSQL store has its own integration test
- [ ] Tests for finding 3: a push registry that throws, a token cancelled after the commit, a repeated disable, a repeated reset
- [ ] The PR lists which new tests fail on `master`, and says what could not run without Docker
- [ ] Every command below exits `0`

## Verification

Build and test `tests/server/Nx.Application.Tests`, `tests/server/Nx.Host.Tests` and `tests/architecture/Nx.Architecture.Tests`, and build `server/Nx.Host`, as `AGENTS.md` describes. Integration tests run in CI: read their result there before you report.

## Out of scope

- The last-owner rules and erasure (480), the permission epoch read at sign-in, two resumes of one session at the same time.
