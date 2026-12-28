# 664 — Migrate before the old Host stops

- **Type:** fix (deployment, migrations)
- **Scope:** the order of a deploy, and the open notes of the review of #867
- **Depends on:** 661 (#867, merged before this starts)
- **Declared paths:** `deploy/remote-deploy.sh`, `deploy/remote-deploy.test.sh`, `deploy/deploy-lib.sh`, `tests/deploy/`, `docs/deploy/`, `server/Nx.Infrastructure/Migrations/`, `server/Nx.Host/Program.cs` and the file that starts the migration there, `tests/server/Nx.Application.Tests/`, `tests/architecture/`, `.agents/skills/postgres-and-tenancy/`, `.agents/skills/deploy-and-ci/`

## Findings

- `remote-deploy.sh` starts everything with one `compose up -d`. Every deploy changes the image tag, so Compose recreates the containers: it stops the old `host` and the satellites in its create step, and only then starts `migrate-init`. While a migration runs or waits for a lock, nobody can use the server: up to 10 minutes behind a long reader, then the rollback. Read from the source of Compose 2.40.3 by the reviewer of #867; confirm it with a running Compose (CI has Docker).
- `SqlMigrationRunner`: the 10 minutes count for each script from its first refusal. Two blocked scripts can pass `NX_DEPLOY_UP_TIMEOUT` (900 s), and the operator then sees the wrong message.
- A script with a `COMMIT` of its own loses the lock timeout and its atomicity. None has one today; nothing forbids it.
- A give-up when the Host migrates by itself (Development) is an unhandled exception without log line 3701.
- Three lines have no test: `+ waits.Pause` in the give-up condition, "a failure to look never ends the migration" in `WatchAsync`, and `is_called` in `SqlMigrationRunnerLockWaitIntegrationTests` is true before the script holds `first_table`, so that test can pass by luck.

## Decided

1. After the images are pulled, the deploy brings up the database and its `-init` services and runs `migrate-init` of the new version to its end, while the old Host and satellites keep serving. Only then does the full `up` follow; its `migrate-init` finds nothing to do.
2. When the migration fails, gives up or runs out of time, the deploy ends with an error and the old containers were never touched: no recreate, no rollback of containers. `.env` names the version that is running again. The message says that the server is still up on the old version, and shows the last log lines of the migration.
3. The first deploy on an empty machine, and a deploy without a previous version, still work.
4. The old Host now runs for a moment on the new schema. Read the migrations from 0040 on and say in the PR which of them the previous Host could not have worked with, and what happened then. The rule for later migrations goes into the `postgres-and-tenancy` skill in one or two sentences. Nothing is made compatible after the fact.
5. The time limit counts for the whole run of the runner, from the first refusal, and stays below the limit of the deploy script.
6. A guard refuses `BEGIN`, `COMMIT` and `ROLLBACK` as statements of a migration script (not inside a function body).
7. The comment about 2 s says what holds: for each lock, not for each try.

## Definition of done

- A test with a real Compose shows that the old `host` container answers while `migrate-init` of the new version waits, and that it is the same container after a migration that failed.
- `deploy/remote-deploy.test.sh` covers the order of the calls, the failure, the time limit and the first deploy.
- Each of the three lines above makes a test fail when it is taken out.
- `docs/deploy` describes the order in a few sentences.

## Constraints

- The backup before a deploy stays the first step, and its rules do not change.
- No compose file at the root, no new service, no change of what a rollback means after the full `up` has started.

## Verification

`deploy/remote-deploy.test.sh`, `tests/deploy/run.sh`, `Nx.Application.Tests` (migration tests with PostgreSQL where available), `Nx.Host.Tests`, `Nx.Architecture.Tests`. Say what only CI could run.

## Out of scope

Running two Hosts side by side, zero downtime of the swap itself.
