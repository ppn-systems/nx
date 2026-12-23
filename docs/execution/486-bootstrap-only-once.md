# 486 — A restart never brings back an owner account

> **Type:** fix
> **Scope:** identity
> **Depends on:** 481, 485 (on `master`)
> **Declared paths:**
> - `server/Nx.Application/Identity/**`, `server/Nx.Host/Composition/IdentityComposition.cs`, `server/Nx.Host/Configuration/HostOptions.cs`
> - `server/Nx.Abstractions/Persistence/Identity/**`, `server/Nx.Infrastructure/Persistence/Identity/**`
> - `deploy/docker-compose.yml`, `deploy/.env.example`, `.github/workflows/deploy.yml`, `scripts/gh-bootstrap-environments.sh`, `deploy/tests/**`
> - `docs/deploy/secrets-and-variables.md`, `docs/deploy/restore.md`
> - `tests/**`

Read the `identity-and-privacy`, `deploy-and-ci`, `postgres-and-tenancy` and `testing` skills first.

## Findings

`ServerBootstrapService.BootstrapAsync` runs at every start of the host, with the `NX_BOOTSTRAP_*` values that `deploy.yml` passes on every deploy. It looks for a member with the configured email. When there is none it creates an active account with the `owner` role and the configured password, although the organization has existed for years. So the next start or deploy creates a new owner, with the password of the first day, after

1. an administrator changes the email of the first owner (`MemberSql`, the statement that sets `email_normalized`), or
2. the first owner's data is erased, which clears the email (`DataSubjectSql.Erasure.cs`).

Anybody who knows the first password then has full access, and an erased person's email is stored again.

`docs/deploy/restore.md` step 12 uses the same behaviour on purpose: after a restore it is the only way to get an owner when nobody can sign in as one.

## Tasks

1. A normal start creates the first owner only while the organization has never had a member. The check and the creation are one step, so two hosts starting together create one owner. A start that was cut off after the organization was created is completed by the next one.
2. Adding an owner to an organization that has members needs an explicit setting of its own, off by default, not passed by `deploy.yml`, for one start by the operator. It works for an existing organization only: a mistyped slug is an error, not a new organization. An email that is taken is an error. The host writes an audit row that names this way, and a warning in the log without the email.
3. Step 12 of the restore guide uses that setting and still works as a whole; its paragraph about clearing `NX_BOOTSTRAP_*` before `deploy.yml` goes when it is no longer needed. The variables guide says what the bootstrap values do after the first start, and that the password can be removed then.
4. Warnings about missing bootstrap values stay correct for a new and for an existing database.

## Constraints

- No email or password in a log, an audit payload or an error text.
- `server/` uses no `System.Security.Cryptography`.
- No new HTTP endpoint and no admin screen.
- A migration should not be needed; if it is, open a `blocked` issue.

## Definition of done

- [ ] PostgreSQL integration tests: email changed, owner erased and owner disabled, then a second start: no account is created; two starts at once on an empty database; an interrupted first start; a second organization is untouched
- [ ] Tests for the setting of task 2: success, unknown slug, taken email, off
- [ ] Deploy script tests where the deploy files changed
- [ ] The PR lists which new tests fail on `master`
- [ ] Every command below exits `0`

## Verification

Build and test `tests/server/Nx.Application.Tests`, `tests/server/Nx.Host.Tests` and `tests/architecture/Nx.Architecture.Tests` as `AGENTS.md` describes, and run the deploy tests that `deploy-and-ci` names. Integration tests run in CI: read their result there before you report.

## Out of scope

- Password reset by an operator, and the system-admin role.
