# 349 — Production deploy without a backup target: warn and skip backups instead of failing

> **Type:** chore (deploy)
> **Scope:** the backup configuration guard, its shell tests, and the deploy docs and comments that say production backups are mandatory. No application code, no schema, no wire change.
> **Depends on:** none
> **Declared paths:**
> - `deploy/backup/check-config.sh`
> - `tests/deploy/check-config.test.sh`
> - `deploy/remote-deploy.sh`
> - `deploy/remote-deploy.test.sh`
> - `deploy/docker-compose.yml`
> - `deploy/.env.example`
> - `docs/deploy/restore.md`
> - `docs/deploy/secrets-and-variables.md`
> - `tests/architecture/Nx.Architecture.Tests/DbBackupDeploymentWiringTests.cs`

## Context

Owner decision (2026-12-21): a production deploy whose GitHub Environment has none of the five required backup keys must not fail. It prints a warning and deploys with backups disabled, exactly as staging does today. The owner accepted that production then has no off-site database backup until the keys are set.

Today `deploy/backup/check-config.sh` rule R1 makes this an error: `production requires a backup target; missing: …`. The script runs in `.github/workflows/deploy.yml` (before SSH), in `deploy/remote-deploy.sh:61` (on the host) and in `deploy/backup/backup.sh`. `remote-deploy.sh` `resolve_profiles` already enables the `backup` profile and the pre-deploy backup only when all five keys are present, so with none set it already skips them (see `case_staging_without_backup_target_skips_backup` in `deploy/remote-deploy.test.sh`).

## Tasks

1. `deploy/backup/check-config.sh`:
   - When the target is production and **none** of the five keys is set, print one line `::warning::production has no backup target; off-site backups are disabled (set all five to enable):<missing names>` and do not set `bad`.
   - Partial configuration (1 to 4 keys set) stays an error on every target, with the existing message.
   - Every other rule (R3 to R6) is unchanged.
   - Final OK line when nothing is configured: staging keeps `OK: staging has no backup target configured (staging only).`. Make the message target-neutral if that reads better, e.g. `OK: <target> has no backup target configured; backups are disabled.`. Update tests to match.
   - Update the header comment. Names only, never values.
2. `tests/deploy/check-config.test.sh`: replace `t_production_with_nothing_fails_listing_all_five_names` with `t_production_with_nothing_warns_listing_all_five_names_and_passes`. It asserts exit 0, a `::warning::` line naming all five, and no `::error::`. Add `t_production_with_one_key_fails_all_or_nothing`, which keeps the partial-set error on production.
3. `deploy/remote-deploy.test.sh`: replace `case_production_without_backup_target_is_refused` with `case_production_without_backup_target_skips_backup`. It uses the same assertions as the staging skip case: exit 0, db-backup never pulled, run or started, and the backup profile not enabled. Register it wherever cases are listed.
4. `deploy/remote-deploy.sh`: fix the comment in `resolve_profiles` ("and complete on production"). Behaviour is unchanged.
5. Docs and comments: replace "mandatory on production" / "Production bắt buộc" / "Required now (production)" with the new rule (strongly recommended on production; warning when missing). Do this in:
   - `deploy/docker-compose.yml` (the comment above `db-backup`)
   - `deploy/.env.example` (the comment above the backup keys)
   - `docs/deploy/restore.md` (lines 5-6)
   - `docs/deploy/secrets-and-variables.md` (the backup paragraph and the five table rows' requirement column)

   Keep the Vietnamese docs in Vietnamese.
6. `tests/architecture/Nx.Architecture.Tests/DbBackupDeploymentWiringTests.cs`: only if an existing assertion pins the old mandatory wording or behaviour. Read it first and change only what the new rule requires.

## Constraints

- Never weaken any other backup rule: all-or-nothing, age recipient shape and no private key, https off-site endpoint, isolation from the app's media bucket and keys, retention ranges.
- No value is ever printed; messages name variables only.
- No change to `.github/workflows/deploy.yml` or `scripts/gh-bootstrap-environments.sh` (the catalog already marks the keys optional).
- POSIX `sh` in `check-config.sh` (it runs in the db-backup image); `bash -n`/`sh -n` must pass.
- No line-count pins.

## Definition of done

- [ ] Production with no backup keys: `check-config.sh` exits 0 and prints the `::warning::` line naming all five keys; `remote-deploy.sh` deploys without the backup profile or pre-deploy backup.
- [ ] Production or staging with 1 to 4 keys still fails with `::error::`.
- [ ] Fully valid production still passes, with the backup profile and pre-deploy backup as before.
- [ ] `bash tests/deploy/run.sh` and `bash deploy/remote-deploy.test.sh` pass. Run them the way CI does: read `.github/workflows/ci.yml` for the exact invocation.
- [ ] Nx.Architecture.Tests passes.
- [ ] No doc or comment still says production backups are mandatory: `grep -rni "mandatory on production\|Production bắt buộc\|Required now (production)" deploy docs` finds no backup-related hit.

## Verification

```bash
sh -n deploy/backup/check-config.sh && bash -n deploy/remote-deploy.sh
bash tests/deploy/run.sh
bash deploy/remote-deploy.test.sh
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -p:EnableSourceLink=false -p:EnableSourceControlManagerQueries=false
```

## Out of scope

- Changing what counts as a valid backup configuration.
- Adding a backup provider or any new key.
- Changing the deploy workflow.
