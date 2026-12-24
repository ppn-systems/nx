# 590: push registrations that ended are deleted

**Type:** fix (server, privacy)
**Scope:** one step more in the retention pass: rows of `push_device` that were invalidated.
**Depends on:** prompt 580 (PR 754), which changes the same files. Start from an `origin/master` that contains `[exec/580]`.
**Declared paths:**
- `server/Nx.Application/Retention/`, `server/Nx.Application/Internal/Logging.cs`
- `server/Nx.Abstractions/Persistence/Retention/IRetentionStore.cs`
- `server/Nx.Infrastructure/Persistence/Retention/`
- `tests/server/Nx.Application.Tests/`, `tests/server/Nx.Server.TestDoubles/`
- `docs/pdp-compliance.md`
- `docs/execution/590-ended-push-registrations-are-deleted.md`

## Findings

1. `push_device` holds a push token per phone or computer: an identifier of a person's device. Sign-out, a lost session, a refused token and the trim to the newest devices only set `invalidated_at` (`PushSql.cs`, eight statements). Only the erasure of a member deletes rows (`DataSubjectSql.Erasure.cs`).
2. Nothing reads an invalidated row. A device that registers again with the same token goes through `UpsertDevice`, which revives the row by its token or inserts a new one.
3. So each reinstall and each new token of a phone leaves a row with a token for as long as the organization exists.
4. From the review of PR 754: `docs/pdp-compliance.md`, section "Connector commands", says "Other commands hold provider thread and message ids". That is wrong for a sign-in (`ZaloLoginCommandHandler`).

## Decided

- The retention pass deletes rows whose `invalidated_at` is older than 7 days, as long as sent notifications are kept. A constant, not a setting. The days only help to look into "my phone gets no notification".
- One step of its own next to the other records, in batches, with the legal hold enforced in the statement as in its neighbours.
- A row that is registered again while the step runs is kept: the row is judged as it is when it is locked.
- An active row is never deleted here, however old it is.
- The sentence of finding 4 becomes: "A sign-in holds the QR image while it waits and then the linked account's display name; seen, recall and history loading hold provider thread and message ids." Read the handlers once more before you write it.

## Definition of done

- [ ] On PostgreSQL as the runtime role: an old invalidated row goes; one 6 days old, an active one and one of another organization stay; nothing goes under a legal hold.
- [ ] On PostgreSQL with two connections: a row that a device registers again before the delete reaches it stays, active.
- [ ] A device registers again with a token whose row was deleted, and gets its notifications.
- [ ] The pass runs the step in batches, and a failure in it does not stop the other steps.
- [ ] The count is in the log line of the pass and in the result, like the other steps.
- [ ] The statement uses an index or reads only the organization's own rows once per pass; say which, with the plan. No migration unless the plan for 50,000 rows of one organization shows a need: then stop and report.
- [ ] `docs/pdp-compliance.md` names the period, and the sentence of finding 4 is corrected.

## Constraints

- `AGENTS.md` D6, D7, D9, D17. Skills `postgres-and-tenancy`, `identity-and-privacy`, `testing`.
- No token in a log line or a test output.

## Verification

`tests/server/Nx.Application.Tests` (a local PostgreSQL for the integration classes you touch, if you have one), `tests/architecture/Nx.Architecture.Tests`, build of `server/Nx.Host`.

## Out of scope

- When a registration is invalidated; the outbox; ids of customers in friend requests.
