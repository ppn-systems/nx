# 805 — The push plan test no longer runs out of time

> **Type:** test
> **Scope:** server tests
> **Depends on:** none
> **Declared paths:**
> - `tests/server/Nx.Application.Tests/`, `tests/server/Nx.Server.TestDoubles/` or the shared PostgreSQL fixture, only if a helper belongs there

Read the `testing` and `postgres-and-tenancy` skills first. This is urgent: the test failed `Test (server)` on two pull requests of 2026-12-31 that do not touch it (#1055, #1060).

## Findings (master 8d75a571)

`PostgresPushDeliveryStoreIntegrationTests.ClaimPushJobs_WithALongBacklog_ReadsRoomsAndMembershipsByKey` (line 205) seeds 2,000 members, 5,000 rooms, 100,000 memberships and 20,000 outbox rows in one command. On a busy runner the command passes the 30 seconds that Npgsql waits. What it proves is the plan of `PushSql.ClaimPushJobs`: rooms and memberships are read by key for each outbox row.

## Tasks

1. Find out what the time is spent on (foreign keys, triggers, indexes), with the container of the fixture or a local PostgreSQL, and write the shares in the PR.
2. Make the seed cheap without changing what is proved. Preferred, in this order: fewer rows, if the planner still prefers a hash for the statement of before the fix that this test guards; triggers and foreign key checks switched off for the seeding session only, which the admin connection of the test may do; statistics set without the rows.
3. The test must still fail for the old form of the statement. Find that form in the history of `PushSql.ClaimPushJobs` and show the failure in the PR.
4. Look for other seeds in this project with more than 10,000 rows in one command and name them with their time. Change one only if it takes more than 5 seconds.

A longer command timeout is not the fix. No test is skipped, deleted or loosened, and no production file changes.

## Definition of done

- The seed takes less than a tenth of the time of before on the same machine; both times are in the PR.
- The test passes ten times in a row, also while other test projects run beside it.
- `Test (server)` and `CI gate` are green.
