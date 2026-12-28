# 661 — A migration never makes everybody wait

- **Type:** fix (server)
- **Scope:** the migration runner
- **Depends on:** nothing. Prompt 659 (PR #858) adds migration 0054 at the same time; do not touch its script. This prompt adds no migration.
- **Declared paths:** `server/Nx.Infrastructure/Migrations/`, `server/Nx.Host/Program.cs`, `server/Nx.Host/Composition/`, `tests/server/Nx.Application.Tests/`, `tests/server/Nx.Host.Tests/`, `docs/deploy/`

## Findings

- `SqlMigrationRunner.ApplyAsync` runs a script in one transaction without a lock timeout. The old Host still serves while `migrate-init` runs.
- Shown in the review of PR #858: with a reader on `omni_quick_reply` only (a `pg_dump` does the same), the migration waited for it, and new reads of `member_role`, `omni_conversation` and `message` then waited behind the migration. Permission checks and chat stand still for as long as the reader lasts.
- A deadlock with a writer was shown too. The script rolls back as a whole and the deploy fails, although a second try would pass.

## Decided

1. Each script waits for a lock for a short time only. On a lock timeout or a deadlock it is rolled back, the runner pauses without holding any table lock, and tries again.
2. The tries end after a total time that outlasts an ordinary backup of a small installation. Then the migration fails as it does today, with a message that says what it was waiting for and that running it again is safe.
3. Any other error fails at once, as today. The limit is on waiting for a lock, never on how long a script works.
4. Constants in the runner, no new environment variable.

## Definition of done

- Tests against PostgreSQL: a reader holding a table the script changes, then letting go: the migration ends well, and during the wait another session can read the other tables the script had already locked. A reader that never lets go: it fails within the total time (shortened for the test) and nothing of the script stays. A deadlock victim is tried again. An error in a script is not tried again. Cancelling during a pause ends at once.
- The advisory lock still lets only one runner work, also during a pause.
- `SqlMigrationRunnerLimitsIntegrationTests` still passes: a long script finishes.
- `docs/deploy/` says in one or two sentences what a person sees and does when a migration gives up.

## Constraints

- No script that was released is changed: its checksum is recorded.
- No log line carries data of a row.

## Verification

`Nx.Application.Tests` (migration and schema tests with a PostgreSQL of your own), `Nx.Host.Tests`, `Nx.Architecture.Tests`.

## Out of scope

Online index builds, splitting old scripts, the backup.
