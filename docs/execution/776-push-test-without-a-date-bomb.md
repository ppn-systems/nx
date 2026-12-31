# 776 — A push test no longer breaks with the calendar

> **Type:** test
> **Scope:** server tests
> **Depends on:** none
> **Declared paths:**
> - `tests/server/**`

Read the `testing` and `postgres-and-tenancy` skills first. This is urgent: it makes `Test (server)` red on `master` and on every pull request that runs it.

## Findings (read at `ab14c4c0`)

- `CareWithoutConversationIntegrationTests.ADueFollowUp_WithoutAConversation_QueuesAPushThatNamesTheContact_OnlyForAMemberWhoSeesIt` fixes `s_now` at 2026-12-29 08:00 UTC and makes the push due two days later. It then claims with a maximum age of one hour (line 201).
- `PushSql.ExpireStalePushJobs` compares `due_at` with the database's own `now()`. Since 2026-12-31 09:00 UTC the row is older than one hour, is expired before the claim, and the two cases that expect a push get none.
- The production code is right: a server's clock and the database's are the same time.

## Tasks

1. Claim without an age limit, as the other tests do through `DeliveryStoreTestExtensions.ClaimPushJobsAsync(organization, limit)`. The assertion on contact and conversation stays as it is.
2. Look for the same fault in the rest of `tests/server`: a row written with a fixed date in 2026 or 2027 that SQL then compares with `now()`, `CURRENT_DATE` or `clock_timestamp()`, so that the test changes its result on some day. List the statements that use the database's clock first, then the tests that reach them. Fix what will break, each with the smallest change; list in the PR what you checked. If more than ten tests need it, fix those that break within 60 days and open an issue for the others.

## Constraints

- No test is skipped, deleted or loosened, and no production file changes.
- Deliver task 1 first: push it, open the pull request, and only then do task 2 if it can be finished within half an hour. Otherwise task 2 becomes an issue.

## Definition of done

- [ ] `Test (server)` is green in CI
- [ ] The PR lists the statements with the database's clock and the tests checked

## Verification

Build and test `tests/server/Nx.Application.Tests` and `tests/architecture/Nx.Architecture.Tests`, without the integration tests when there is no Docker; CI runs those.

## Out of scope

- Client and portal tests, which use a clock of their own.
