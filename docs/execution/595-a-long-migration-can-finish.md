# 595: a long migration can finish and a failed one says which

**Type:** fix (server, deploy)
**Scope:** the time limits around the database migrations, and the log line of a failure.
**Depends on:** nothing open. Prompt 594 changes the gate of the same deploy script; keep to the time limits.
**Declared paths:**
- `server/Nx.Infrastructure/Migrations/SqlMigrationRunner.cs` and an exception type next to it
- `server/Nx.Host/Program.cs`, `server/Nx.Host/Internal/Logging.cs`
- `deploy/remote-deploy.sh` (the limit of `compose up` only), `deploy/remote-deploy.test.sh`, `.github/workflows/deploy.yml` (the time limit of the job only)
- `docs/deploy/README.md`
- `tests/server/Nx.Application.Tests/`, `tests/server/Nx.Host.Tests/`
- `docs/execution/595-a-long-migration-can-finish.md`

## Findings

1. `SqlMigrationRunner` sets no command timeout, and the connection string of `migrate-init` in `deploy/docker-compose.yml` has none, so Npgsql's 30 seconds hold for each script and for the wait on the advisory lock. A script that needs longer is rolled back, on every try. Scripts do work that grows with the data: 0033 writes a row per customer message, several build indexes, and prompt 581 (0051) writes the message table anew.
2. When the command times out, the `finally` block sends the unlock on a connection that may be broken; its exception hides the first one.
3. The log says `Migration failed (NpgsqlException)`: neither the script nor the reason.
4. `remote-deploy.sh` ends `compose up` after 300 seconds. `NX_DEPLOY_UP_TIMEOUT` is read from the shell on the server, which the workflow does not set, although the README names it. The job itself ends after 25 minutes, with up to 10 for the backup.

## Decided

- No time limit on the scripts and on the wait for the lock; the caller's cancellation still ends them.
- The failure names the script, the type of the first exception and of its inner one, and the `SqlState` when there is one. Never the message text or the SQL: they can hold data.
- The unlock never hides the first failure. Closing the connection frees the lock anyway.
- The limit of `compose up` becomes 900 seconds and that of the job 50 minutes. `NX_DEPLOY_UP_TIMEOUT` stays for a run by hand; the README says exactly where it can be set.
- Look at what happens to a migration that still runs when the limit of `compose up` is reached: `timeout` ends the client, not the container. The rollback must not start an old server while the container still migrates. Stop the init container first (its transaction is rolled back), and say in the PR what you found.

## Definition of done

- [ ] On PostgreSQL, with `Command Timeout=1` in the connection string: a lock held for 3 seconds by another connection, and separately a table lock that a pending script needs, both end in a migrated database.
- [ ] A script that fails is named in the exception and in the log line of the host, with its `SqlState`; the text of the error is not in the log.
- [ ] A connection that is lost in the middle of a script reports the script and not the unlock.
- [ ] Cancelling ends a waiting migration.
- [ ] In `remote-deploy.test.sh`: a `compose up` that reaches the limit stops the init container before the rollback.
- [ ] Each rule fails a test when it is taken out; list the breaks you tried.

## Constraints

- `AGENTS.md` D6, D7, D17. Skills `postgres-and-tenancy`, `deploy-and-ci`, `testing`. No migration script is changed.

## Verification

`tests/server/Nx.Application.Tests` and `tests/server/Nx.Host.Tests` (a local PostgreSQL for the migration classes if you have one), `bash deploy/remote-deploy.test.sh`, `tests/architecture/Nx.Architecture.Tests`, build of `server/Nx.Host`.

## Out of scope

- Migrations that run while the server answers; the health gate.
