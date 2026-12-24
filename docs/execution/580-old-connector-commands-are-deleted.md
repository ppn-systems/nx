# 580: connector commands are deleted a day after they expire

**Type:** fix (privacy, storage growth)
**Scope:** the retention purge deletes old rows of `omni_connector_command`. No migration, no wire change, no new setting.
**Depends on:** nothing open.
**Declared paths:**
- `server/Nx.Application/Retention/` (`RetentionStep.cs`, `RetentionPurgeService.cs`)
- `server/Nx.Application/Internal/Logging.cs` (only if the pass log needs the count)
- `server/Nx.Abstractions/Persistence/Retention/IRetentionStore.cs`
- `server/Nx.Infrastructure/Persistence/Retention/` (`RetentionSql.cs`, `PostgresRetentionStore.cs`)
- `tests/server/Nx.Application.Tests/` (retention tests, and tests that construct `RetentionPassResult` or an `IRetentionStore` double), `tests/server/Nx.Server.TestDoubles/`, `tests/server/Nx.Host.Tests/` if a double there implements the interface
- `docs/pdp-compliance.md`
- `docs/execution/580-old-connector-commands-are-deleted.md`

## Findings

1. Nothing deletes from `omni_connector_command`. `git grep "DELETE FROM"` over `server/Nx.Infrastructure/Persistence` has no such statement, and every other operational table with short-lived rows has a purge step (`RetentionStep`: device sessions, audit, announcements, push outbox, care figures).
2. The rows hold personal data. The `result` column first carries the request and is then replaced by the outcome (`ConnectorCommandKind` comments):
   - `FindUserByPhone` ends with `displayName`, the name of a person who may never have written to the organization (`ChannelFriendRequestService.ReadDisplayName` reads it back).
   - `SendFriendRequest` carries the greeting, `FindUserByPhone` the phone digits, until the connector finishes. The Host expires unanswered ones after `CommandLifetime` + `ExpiryGrace` (`ChannelFriendRequestSql.ExpireStale`), so the digits do not normally stay, but a name does, forever.
   - `Seen`, `Recall` and `LoadOlderHistory` carry provider thread and message ids.
   D17 wants export and erasure to cover this data. A table nobody reads after minutes should not hold it at all.
3. The table grows without limit: opening a customer conversation inserts a `Seen` row (at most one per `SeenThrottle`, 5 s).
4. No reader needs an old row. `OmnichannelEventRelay` reads a row when it changes; `ChannelAccountService` reads a login while it runs; `ChannelFriendRequestService.GetAsync` reads the name of a lookup, which is usable for `ChannelFriendRequestPolicy.LookupValidity` (30 minutes); `EgressProxySql.IsProxyCheckLive` looks only at `expires_at > now()`. The caps and the cooldown count `omni_channel_friend_request`, not this table.
5. `expires_at` is `NOT NULL`, and all lifetimes are minutes at most. The two notify triggers fire on INSERT and on UPDATE, not on DELETE. `nx_app` already has DELETE on the table, and the row-level policy is `FOR ALL`.

## Decided

- A row goes 24 hours after `expires_at`, whatever its state. A constant beside `NotificationOutboxRetention` in `RetentionPurgeService`, with a comment that says why nobody needs an older row; not a setting.
- Its own step `ConnectorCommands` in `RetentionStep`, run through `RunStepAsync` and `RunBatchesAsync` with `RecordBatchSize`, directly after `NotificationOutbox`.
- The SQL follows `PurgeNotificationOutbox`: `MATERIALIZED` victims, `ORDER BY expires_at`, `LIMIT`, `FOR UPDATE ... SKIP LOCKED`, the organization predicate in both parts, and the legal-hold predicate. A legal hold keeps the rows, as it does everywhere in this purge.
- No index. After the first passes the table holds about a day of rows per organization.
- `RetentionPassResult` gets the count, and it takes part in the "did this pass do anything" sum, so that a pass that only deleted commands is still logged. Add it to the log line too if `LoggerMessage` allows one more value; if it does not, say so in the PR and leave the line.

## Tasks

1. The store operation, its SQL, the step and the count, as decided.
2. `docs/pdp-compliance.md`: one short entry in the style of the present retention lines: what a connector command can hold (phone digits and greeting until it is carried out, afterwards the name found), who reads it, that it is deleted a day after it expires, and that a legal hold keeps it.
3. Check your finding 4 again in the code (`git grep omni_connector_command`, `GetConnectorCommandAsync`). If you find a reader that needs a row older than a day, stop that part and open a `blocked` issue.

## Definition of done

- [ ] Integration test (PostgreSQL): of rows in every state of `ConnectorCommandState`, those with `expires_at` more than 24 hours ago are gone and the younger ones are still there, one second on each side of the limit.
- [ ] The same statement leaves the rows of a second organization, and deletes nothing in an organization under legal hold.
- [ ] A row locked by another transaction is skipped without waiting, and a batch never deletes more than its limit.
- [ ] A finished phone lookup: before the purge the requester reads the name; after it, `GetAsync` still answers without an error, with an empty name.
- [ ] The unit tests that list the steps of a pass (failure of one step does not stop the others, legal hold, batching) cover the new step.
- [ ] Each test above fails when its predicate or step is removed. List the breaks you tried in the PR.
- [ ] `Nx.Architecture.Tests` pass (among them the tenant-isolation guard over SQL).

## Constraints

- `AGENTS.md` D6, D7, D9, D17. Read the skills `postgres-and-tenancy`, `identity-and-privacy`, `omnichannel` and `testing`.
- No phone number, name, greeting or provider id in a log line or in a test name; use obviously invented values in tests.

## Verification

Build and test one project at a time with `-c Release` and the flags in `AGENTS.md`: `tests/server/Nx.Application.Tests`, `tests/server/Nx.Host.Tests`, `tests/architecture/Nx.Architecture.Tests`. Say which tests need Docker and did not run.

## Out of scope

- `omni_channel_friend_request` (keeps provider ids; the caps read it), `omni_outbound_job` and `omni_inbound_event`.
- The export and the erasure of members or contacts.
- Any change to the connectors.
