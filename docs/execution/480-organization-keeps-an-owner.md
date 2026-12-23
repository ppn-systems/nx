# 480 — An organization always keeps an owner, and an erasure is guarded like a disable

> **Type:** fix
> **Scope:** identity
> **Depends on:** none (481 runs in parallel and also edits `OrganizationRoleSql.cs`, `PostgresOrganizationRoleStore.cs` and `InMemoryIdentityStore.cs`, in other members; keep your hunks small)
> **Declared paths:**
> - `server/Nx.Application/Identity/DataSubject*.cs`, `server/Nx.Application/Identity/OrganizationRbacService.cs`, `server/Nx.Domain/Identity/RoleAuthorizationPolicy.cs`
> - `server/Nx.Abstractions/Persistence/**` (data-subject, member-administration and role store contracts only)
> - `server/Nx.Infrastructure/Persistence/DataSubjects/**`
> - `server/Nx.Infrastructure/Persistence/Identity/OwnerGuard.cs`, `OrganizationRoleSql.cs`, `PostgresOrganizationRoleStore.cs`, `PostgresMemberAdministrationStore.cs` in the same folder
> - `wasm/Nx.Web/Resources/Strings*.resx`
> - `tests/server/**`, `tests/wasm/**`

Read the `identity-and-privacy`, `postgres-and-tenancy` and `testing` skills first.

## Findings

Read on `master`, not run; reproduce each with a failing test first.

1. **An erasure can remove the last owner.** The last-owner check runs when the request is created (`DataSubjectService.GuardMemberErasureAsync`), in a transaction that ends at once. The worker later rechecks only the legal hold, and `PostgresDataSubjectErasureStore.ScrubMemberAsync` takes no `OwnerGuard`. Owner A requests the erasure of owner B; before the worker runs, B disables, demotes or requests the erasure of A, which is allowed because B still counts; then B is scrubbed. Nobody can sign in as an owner any more, and an erasure cannot be undone.
2. **Erasure has a weaker guard than disable.** Disable, password reset and role changes go through `MemberTargetAuthorityGuard` (higher priority and every permission of the target). Erasure checks the priority only, so an admin who may not disable a member holding, for example, `compliance.oversee.read` may erase that member for good.
3. **An owner role with an expiry counts as an owner.** `RoleAuthorizationPolicy.KeepsLiveOwnerRole` asks only whether the role is live now, so the guard is skipped when the only owner's role is set again with an expiry. When it lapses the organization has no owner. The same follows when the last owner without an expiry is disabled while another one has an expiry.
4. **Personal quick replies survive an erasure.** `omni_quick_reply` rows with scope 2 (`owner_member_id`) hold text and attachments the member wrote for themself. No erasure statement names the table, and after the erasure nobody can sign in to delete them. They are not in the member's export either.

## Tasks

1. The scrub decides, in its own transaction and under `OwnerGuard`, whether the member may go. Take the locks in the order disable takes them. A refusal writes nothing of the member and ends the request as `Blocked` with its audit row, like a legal hold found at run time. The other queued erasure of finding 1 goes through.
2. Erasure uses `MemberTargetAuthorityGuard`. Every other check of the creation stays.
3. The rule everywhere: after a disable, a role change or an erasure of an owner, at least one active owner whose owner role has no expiry remains; otherwise `Conflict`. An organization whose owners all carry an expiry already must not become worse, and must be able to repair itself by giving an owner the role without one. Setting an expiry on an owner role stays possible while another permanent owner exists.
4. Erasure deletes the member's personal quick replies in bounded batches. Their attachments are queued for deletion only where nothing else refers to the object: a message sent from a quick reply may share it. Organization-wide quick replies stay. The export gets the personal ones in the form the export builder uses for its other sections.
5. The portal's texts for a blocked request and its audit sentence name only a legal hold. Make them true for both reasons, in both languages.

## Constraints

- No migration, no wire change, no new enum value. If one seems needed, open a `blocked` issue.
- Erasure still keeps messages, notes and board items (owner decision 2026-12-19). What else belongs in the export is an open legal question: do not add other sections.
- Every statement names `organization_id`. No name, e-mail or text in logs or audit details.
- The doubles in `tests/server/Nx.Server.TestDoubles` follow the same rules as PostgreSQL.

## Definition of done

- [ ] PostgreSQL integration tests: the sequence of finding 1 with disable, with demotion and with a second erasure each leaves one active permanent owner; two scrubs of the two last owners at the same time leave one
- [ ] Unit tests: the blocked request and its audit row; `Forbidden` for a target with a permission the caller lacks; the expiry cases of task 3, the repair included
- [ ] Integration tests: personal quick replies gone after an erasure, another member's and the organization's kept, a second organization untouched, a shared attachment kept, the export contains them
- [ ] The PR lists which new tests fail on `master`, and says what could not run without Docker
- [ ] Every command below exits `0`

## Verification

Build and test `tests/server/Nx.Application.Tests`, `tests/server/Nx.Host.Tests`, the portal's test projects under `tests/wasm/` that cover the texts, and `tests/architecture/Nx.Architecture.Tests`, as `AGENTS.md` describes. Integration tests run in CI: read their result there before you report.

## Out of scope

- Permission pushes and disconnects (481), who may export whom, other export sections.
