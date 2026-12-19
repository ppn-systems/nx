# 153 — Make backup.sh report an age failure deterministically when pg_dump dies of EPIPE

> **Coordinator decisions (binding):** apply the production fix in `finish_part` (age failure wins), plus the deterministic SIGPIPE-ignored case. Never weaken or skip the existing case. Merge origin/master; never rebase.


> **Type:** fix
> **Scope:** `deploy/backup` (backup.sh `finish_part`) + `tests/deploy` (shell tests)
> **Depends on:** none (143 / PR #200 is merged on `origin/master`)
> **Declared paths:**
> - `deploy/backup/backup.sh`
> - `tests/deploy/backup.test.sh`
> - `tests/deploy/lib.sh`

## Context

`Test (light)` (`.github/workflows/ci.yml:107`, `bash tests/deploy/run.sh`) failed once on `tests/deploy/backup.test.sh`, case `cycle_age_failure_uploads_nothing_and_leaves_no_plaintext` (added by prompt 143), and passed on rerun. The cause is a real defect in the production script, not only in the test: when `age` (the second stage of `pg_dump -Fc | age ... > part`) fails and exits early, `pg_dump` is killed or fails by a broken pipe, and `finish_part` can blame `pg_dump` instead of `age`. The fix goes in `backup.sh`; the test harness gets a deterministic regression case. The "no plaintext left, nothing uploaded" assertions must stay exactly as strict as they are.

## Findings

- Verified: the pipeline is `pg_dump -Fc 2>/dev/null | age "${args[@]}" > "$part"` with `PIPESTATUS` captured on the next line — `deploy/backup/backup.sh:89-92`.
- Verified: `finish_part` accepts a first-stage rc of 0 or 141 (SIGPIPE) as "not the first stage's fault" and only then looks at `rc_age`; any other first-stage rc is logged first as `FAILURE pg_dump rc=<n>` and wins — `deploy/backup/backup.sh:57-65`.
- Verified: the stub `age` with `STUB_AGE_RC=1` exits immediately without reading stdin — `tests/deploy/lib.sh:42`; the stub `pg_dump` then writes `FAKEDUMP` with the builtin `printf` — `tests/deploy/lib.sh:33`. Whether `age` has already exited when `printf` runs depends on scheduling.
- Verified: the test requires the log line `backup: FAILURE age rc=1` — `tests/deploy/backup.test.sh:162`.
- Verified (reproduced against `origin/master` in a scratch export, 300 runs of just this case per mode): with default signal dispositions 0/300 failures (`pg_dump` dies with 141, accepted). With SIGPIPE inherited as ignored (`(trap '' PIPE; ...)`, which is what happens when the parent, e.g. a CI runner, starts the job with SIGPIPE ignored) 39/300 runs logged `FAILURE pg_dump rc=1` instead of `FAILURE age rc=1`: `printf` gets EPIPE, returns 1, `finish_part` takes the first branch (rc 1 is not 0/141). Exit code stays 1, spool stays empty and nothing is uploaded, so only the log-line assertion at `tests/deploy/backup.test.sh:162` flips. A real `pg_dump` behaves the same under ignored SIGPIPE (EPIPE, exit 1).
- Verified (ruled out): leftover plaintext before cleanup (`finish_part` removes `$part` before returning, `backup.sh:66-69`; the stub never writes plaintext to disk); wall-clock time (`stamp_now` is only used in file names); shared directories (`new_sandbox` uses a fresh `mktemp -d` per case, `lib.sh:19`).
- Suspected: none.

## Tasks

1. `deploy/backup/backup.sh`, `finish_part`: make the consumer's failure win. Reorder the checks to: (a) if `rc_age -ne 0`: log `FAILURE age rc=$rc_age`; do not also log the first stage (one failure line per cycle); (b) else if `rc_first -ne 0` (any value, 141 included, because `age` read to EOF successfully yet the first stage still died): log `FAILURE $first rc=$rc_first`; (c) else if `[ ! -s "$part" ]`: log `FAILURE $first produced no output`. Keep the `rm -f -- "$part"` and `return 1` on any failure and the final `mv`. Update the comment above the function to say why age is checked first.
2. `tests/deploy/lib.sh`, stub `pg_dump`: add an optional delay so the ordering is forced, not left to the scheduler: after the `calls.log` line, `if [ -n "${STUB_PG_DUMP_DELAY:-}" ]; then sleep "$STUB_PG_DUMP_DELAY"; fi` before the output. Add `STUB_PG_DUMP_DELAY` to the `unset` list in `backup_env`.
3. `tests/deploy/backup.test.sh`: add `t_cycle_age_failure_with_ignored_sigpipe_still_reports_age()`: `new_sandbox; backup_env`, then run with `STUB_AGE_RC=1 STUB_PG_DUMP_DELAY=0.3` inside a subshell that first runs `trap '' PIPE` (so `pg_dump` always writes after `age` exited and gets EPIPE with rc 1). Assert `RC` is 1, `OUT` contains `backup: FAILURE age rc=1`, `OUT` does not contain `FAILURE pg_dump`, `calls.log` has no `aws s3 cp`, the spool is empty, and the same plaintext scan over `find "$SANDBOX" -type f -not -path "$SANDBOX/bin/*"` as the existing case. Do not touch or loosen the existing `t_cycle_age_failure_uploads_nothing_and_leaves_no_plaintext`.
4. Confirm `t_cycle_pg_dump_failure_uploads_nothing_and_exits_1` (`STUB_PG_DUMP_RC=3`, age fine) still logs `FAILURE pg_dump rc=3` through branch (b).

## Constraints

- Follow the existing shell style of these files (`set -u`, `set -o pipefail` stays; bash + coreutils only; no new tools). Skills: `testing`, `review-gates`, `do-not-do`.
- Never weaken the "no plaintext on disk, nothing uploaded, spool empty" assertions and never skip, delete, or loosen the existing case.
- The plausible wrong fixes: (1) retrying the test or adding `sleep` to the existing case (hides the race; production keeps blaming the wrong stage); (2) accepting rc 1 from `pg_dump` as SIGPIPE-like (would swallow real `pg_dump` failures); (3) loosening the assertion to `FAILURE` only.
- No plaintext may ever be written to disk to fix this; the dump stays inside the pipe.
- Stay strictly inside `Declared paths`; any required edit outside them is a blocker issue, not an ad-hoc change.

## Definition of done

- [ ] With `STUB_AGE_RC=1`, `age` exiting before `pg_dump` writes, and SIGPIPE ignored, `run_backup once scheduled` exits with `RC=1` and `OUT` contains `backup: FAILURE age rc=1` and does not contain `FAILURE pg_dump`.
- [ ] `t_cycle_age_failure_with_ignored_sigpipe_still_reports_age` passes, and fails when `finish_part` is reverted to the old order (check once locally, then restore).
- [ ] `t_cycle_age_failure_uploads_nothing_and_leaves_no_plaintext` and `t_cycle_pg_dump_failure_uploads_nothing_and_exits_1` are unchanged in assertions and pass.
- [ ] `bash tests/deploy/run.sh` exits `0` and prints `deploy shell tests: <N> passed` with `<N>` one higher than before, in each of 30 consecutive runs, and in 30 consecutive runs under `(trap '' PIPE; bash tests/deploy/run.sh)`.

## Verification

```bash
# Run sequentially.
bash tests/deploy/run.sh
for i in $(seq 30); do bash tests/deploy/run.sh >/dev/null || { echo "FAILED run $i"; exit 1; }; done
for i in $(seq 30); do (trap '' PIPE; bash tests/deploy/run.sh >/dev/null) || { echo "FAILED sigpipe-ignored run $i"; exit 1; }; done
echo all-green
```

## Out of scope

- Any change to `check-config.sh`, `.github/workflows/ci.yml`, the retention logic, or the `identity_encrypt` function (it shares `finish_part` and benefits from the fix without edits).
- Any .NET project, contract, or wire change.
