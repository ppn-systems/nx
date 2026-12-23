# 482 — Customer messages are sent and stored in order, and none stays "sending" for ever

> **Type:** fix
> **Scope:** omnichannel
> **Depends on:** none
> **Declared paths:**
> - `server/Nx.Infrastructure/Persistence/Omnichannel/**`, `server/Nx.Infrastructure/Persistence/Push/**`
> - `server/Nx.Abstractions/Persistence/Omnichannel/**`
> - `server/Nx.Domain/Omnichannel/**`
> - `server/Nx.Host/Omnichannel/**`
> - `satellites/Nx.Satellites.Runtime/**`
> - `satellites/Nx.Connector.Messenger/**` and `satellites/Nx.Connector.Zalo/**` (supervisor and sender only)
> - `tests/server/**`, `tests/satellites/**`

Read the `omnichannel`, `postgres-and-tenancy` and `testing` skills first.

## Findings

1. **Claimed batches come back shuffled. Proven.** `ClaimOutboundJobs`, `ClaimInboundEvents` and `ClaimMediaEvents` order only the subquery that picks the rows; the `UPDATE … RETURNING` around it gives them in the order of its join, and nothing sorts them afterwards. On PostgreSQL 16 a statement of this shape over 20 due rows returned them out of order with and without statistics: the plan puts a `HashAggregate` between the ordered subquery and the update. `OutboundDeliveryLoop` sends in that order and `OmnichannelInboundWorker` applies in that order. So whenever more than one row waits (typing fast, a restart, a slow provider) a customer gets the replies jumbled, and the inbox stores the customer's messages jumbled. The tests that promise claim order use fake stores.
2. **A retried message is overtaken.** Read, not run. A retryable failure moves message 1 to 30 seconds, 2 or 10 minutes later while message 2 of the same conversation goes out at once. A retry and a requeue also overwrite `due_at`, so `due_at` no longer tells which message was written first.
3. **A message can stay "sending" for ever.** Read, not run. Stale claims are taken back only in `OutboundDeliveryLoop.ProcessAccountAsync`, which runs for active accounts. If the connector is killed during a send and the account needs a new login or is disabled before the lease ends, `FailPendingAsync` looks at pending jobs only. The message shows as sending with no end, and when the account comes back days later an unstarted job is requeued and sent then.

## Tasks

1. Every claim returns its rows in the order it promises, decided in SQL and proven against PostgreSQL. Go through all other statements of the declared persistence folders that pick rows with `ORDER BY` in a subquery and return them from an `UPDATE` (connector commands, markers, push among them): fix those whose caller depends on the order, and name the others in the PR with the reason.
2. The messages of one conversation leave in the order they were written. While an earlier message of the conversation waits for a retry or is being sent, later ones wait; once it is sent or has failed for good they go. Other conversations of the account are not held up. Order comes from the message, not from `due_at`. The two parts of one message keep their rule. Reactions neither wait nor hold up others.
3. In one batch, a retryable failure of a message releases the later claimed messages of that conversation without using up one of their attempts.
4. For an account that is not active, stale claimed jobs end as failed with the reason used for its pending ones; they are never requeued. A job whose send had started keeps the "outcome unknown" reason it gets today. Rewrite the supervisor assertion that says no reclaim happens.

## Constraints

- No migration and no wire change. If the claim needs an index, show the plan with 5,000 pending jobs and open a `blocked` issue.
- At-most-once stays: nothing whose provider call may have started is sent again.
- Every statement and subquery names `organization_id`. `FOR UPDATE SKIP LOCKED` and the batch limits stay.
- No branch on the platform outside its connector. No message text in logs.

## Definition of done

- [ ] PostgreSQL integration tests: 20 due rows inserted in shuffled order are returned in order, for each fixed statement; they fail on `master`
- [ ] Integration tests for task 2: a waiting first message holds the second, another conversation goes on, sent and failed both release, two parts, reactions, a second organization
- [ ] Loop tests for task 3 and supervisor or loop tests for task 4, for both connectors
- [ ] The doubles return and hold rows by the same rules
- [ ] The PR lists which new tests fail on `master`, and says what could not run without Docker
- [ ] Every command below exits `0`

## Verification

Build and test `tests/server/Nx.Application.Tests`, `tests/server/Nx.Host.Tests`, the test projects under `tests/satellites/` that cover a changed file, and `tests/architecture/Nx.Architecture.Tests`; build the changed satellites; as `AGENTS.md` describes. Integration tests run in CI: read their result there before you report.

## Out of scope

- Which provider errors are retried and for how long (483), the wait for inbound media, and a retry of a failed inbound event.
