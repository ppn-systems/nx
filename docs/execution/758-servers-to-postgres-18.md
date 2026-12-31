# 758 — Move the servers from PostgreSQL 17 to 18 without losing data

> **Type:** feat
> **Scope:** `deploy`
> **Depends on:** none to start; 757 moves the tests and runs beside this one. Merge order: 757 first
> **Declared paths:**
> - `deploy/`
> - `tests/deploy/`
> - `.github/workflows/deploy.yml`, `.github/workflows/ci.yml` (host-smoke: path filter and time limit), `.github/dependabot.yml`
> - `tests/architecture/Nx.Architecture.Tests/`: the deployment guards that name the image, mounts or files
> - `docs/deploy/`, `ARCHITECTURE.md` if it names the version
> - `.agents/skills/deploy-and-ci/`, `.agents/skills/postgres-and-tenancy/` (only a statement this change makes wrong)

## Context

The owner decided on 2026-12-31: "PostgreSQL sử dụng verion 18 nha". Real servers hold customers' data on 17 in the compose volume `nx_postgres_data`. A deploy must move them by itself, never lose data, never start an empty database beside an old one, and fall back to the running 17 when anything fails. A few minutes without service during that one deploy are accepted. The owner deploys himself.

This is one pull request: half of it would take servers down.

A design was made and tried here with PostgreSQL 17.12 and 18.7 on Linux without Docker, and then attacked. "Design" below is the design. **"Corrections" win over it wherever they differ.** The drafts at the end are a start, with the known faults the corrections name. What is marked not confirmed must be proven by `host-smoke` in CI, which has real Docker.

## Corrections (binding)

1. **Never delete a served 18 (critical).** The draft wipes live 18 data when somebody starts the old compose file on an empty old volume: 17 initialises there, the state reads "17", and the next copy deletes 18.
   - `start` writes a synced mark `.nx-served` into the 18 volume before it runs the server. Old `pg_control` present and `.nx-served` present is a new state `conflict`, refused everywhere. `copy` refuses to delete a cluster with that mark.
   - `drop-old` and a new installation leave a tombstone in the old volume (`PG_VERSION` and the moved control file, with a content that says which of the two it is), so that 17 cannot initialise there. `state` reads the tombstone of a new installation as `empty`, not `lost`.
   - `back` after 18 has served renames the 18 directory aside with a date; it never leaves it for the next copy to delete. Only the automatic way back inside one deploy, before any service wrote to 18, may drop the mark.
2. **A lost SSH connection must not leave Nx down (critical).** From the moment services stop until the way back or the switch is complete, everything writes to `postgres-upgrade.log`, not to the terminal; print the result afterwards. `upgrade_open` becomes 0 only after the way back has fully succeeded, and the exit trap tries it when it has not.
3. **State 18 with no running 18 (critical).** After a reboot between the switch and the start, the next deploy must start 18 (replacing a left-over 17 container) before the backup step asks for a running database, with backup on or off. The writers file goes only when 18 is healthy.
4. **The writers file.** Service name and id per line, written to a temporary name and renamed. Going back starts what still exists and warns about the rest; success means 17 is healthy and the services that exist run. If 17 is healthy and the Host runs, S0 only removes the file.
5. **Backups keep working.** Before the rehearsal, when backup is configured: `pg_dump --version` inside the db-backup image of this deploy must be at least 18. If not, finish this deploy on 17 and say so loudly. The scripts come from the checked-out ref and the images from the typed version, so this case is normal.
6. **A refused rehearsal does not hold back a release.** Duplicate names, little disk, too slow: nothing was stopped, the deploy finishes on 17, and the end of the output and the workflow summary say that the server is still on 17, why, and what to do. A failure after the services were stopped goes back to 17 and fails the deploy.
7. **The rehearsal does everything the final copy does**, the comparison too. It fails on different objects and ignores different rows, because Nx is writing. Stop before the downtime when its time x 1.5 exceeds the limit. The limit comes from `.env` through `.env.example` and a GitHub variable (see the skill `deploy-and-ci` for the files a variable must appear in).
8. **Stopping the fresh 18:** `PGCTLTIMEOUT=900` for `docker-enforce-initdb.sh` and a `CHECKPOINT` at the end of the restore. The default of 60 s can fail a finished copy on a slow disk.
9. **Missing script on the host.** Bind mounts of the script use the long syntax with `create_host_path: false`. `docs/deploy/restore.md` lists the new files among those a new machine needs, also in the drill.
10. **Settings of the database itself.** Compare `pg_db_role_setting` for `nx`, the access list of the database and settings made with `ALTER SYSTEM`. Either carry them over or refuse in the rehearsal with a clear message; never print "equal" over a difference.
11. **Nothing personal stays behind (D17).** Remove the upgrade container and its files after success, failure and in S0. Error output never quotes a row.
12. **The old volume** is never deleted automatically. After 14 days each deploy reminds of it with the one command; the documentation says to remove it before day 35, because it holds data of people erased since.
13. Pin the major only (`postgres:18-alpine`); dependabot must not propose a new major.

## Design 1: THE DESIGN IN SHORT

- Method: dump and restore, piped from the running 17 into a new 18 cluster in a NEW volume. One stock `postgres:18-alpine` container does it; no dump file touches the disk.
- Why not pg_upgrade:
  - It needs both majors' binaries. No official image has them, and a home-made one is [NC] on musl.
  - It trips over the checksum default.
  - It keeps folded columns built with the old unaccent rules (FACTS).
  - `--link` has no way back once 18 has started.
  Dump/restore uses only official images and leaves 17 intact. Its cost is time and one more copy on disk.
- The switch is ONE atomic rename in the old volume: `global/pg_control` -> `global/pg_control.moved-to-18`.
  - While pg_control is there, 18 refuses to start.
  - Once it is renamed, 17 cannot start: "could not find the database system ... could not open file global/pg_control" [RUN].
  - So the two can never both serve, and nobody silently gets a stale 17 by running an old compose file. Renaming back is the way back.
  - It is the only change ever made to the old volume.
- Rehearsal first: the same copy runs once while Nx is still serving. Duplicate keys, lack of disk and slowness show up BEFORE anything stops, and the log then holds the real duration for that server.
- Order: migrate on 17 (as today, old version serving), then upgrade, then full `up`. Migration time is not downtime, and a failed migration behaves exactly as today.
  Consequence: migrations must stay valid on 17 until the upgrade path is removed. host-smoke enforces this, because it migrates on 17.

Volumes and mounts
- New volume key `nx_postgres_18` (real name nx_nx_postgres_18) at /var/lib/postgresql.
- `nx_postgres_data` stays declared and is mounted read-only at /nx-postgres-17 in `postgres`, read-write only in the upgrade service. A new server gets it empty.
- Do NOT mount the old volume at /var/lib/postgresql/data in 18. The image then refuses even a clean install (docker-entrypoint.sh, docker_setup_env, mountinfo check).

State, computed only from files (`upgrade.sh state`)
  17       old has global/pg_control
  18       old has pg_control.moved-to-18 AND new has 18/docker/PG_VERSION; or old is empty and new has it
  empty    neither: new installation, 18 may initialise
  lost     old moved, 18 missing -> refuse
  damaged  old has PG_VERSION but no pg_control -> refuse
A half-made 18 can only exist in state 17, where it is never started and is wiped by the next copy. No other marker is trusted.

## Design 2: COMPOSE

deploy/docker-compose.yml:
  postgres:
    image: postgres:18-alpine
    entrypoint: ["bash", "/nx/upgrade.sh"]
    command: ["start"]            # guard, then exec docker-entrypoint.sh postgres
    stop_grace_period: 2m
    volumes:
      - nx_postgres_18:/var/lib/postgresql
      - nx_postgres_data:/nx-postgres-17:ro
      - ./postgres/upgrade.sh:/nx/upgrade.sh:ro
  postgres-upgrade-init:
    profiles: ["postgres-upgrade"]   # never part of a normal `up`; "-init" keeps it out of the health gate
    image: postgres:18-alpine
    restart: "no"
    environment: POSTGRES_USER nx, POSTGRES_PASSWORD, POSTGRES_DB nx
    volumes: the same three, with nx_postgres_data read-write
    entrypoint: ["bash", "/nx/upgrade.sh"]
    command: ["copy", "${NX_POSTGRES_COPY:-final}"]
  postgres-roles-init: image postgres:18-alpine
  volumes: add nx_postgres_18
The guard sits inside the postgres container, so `--no-deps`, `start` or a hand-run `up` cannot bypass it. If upgrade.sh is missing on the host, the container fails to start (fail-closed).

New deploy/docker-compose.postgres17.yml (whole stack on 17; used by the script and by hand):
  services:
    postgres:
      image: postgres:17-alpine
      entrypoint: ["docker-entrypoint.sh"]
      command: ["postgres"]
      volumes: !override
        - nx_postgres_data:/var/lib/postgresql/data
- [REN] Compose 2.40.3 replaces the volumes.
- [REN] Compose 2.20.3 ignores the tag and mounts both. 17 still gets its data at .../data, so this should work [INF].
- [REN] The upgrade service does not appear in `config --services`.

deploy/docker-compose.dev.yml:
- Image 18, same volume key, mounted at /var/lib/postgresql.
- An old developer volume is refused by the image itself (PG_VERSION at the mount root, exit 1, FACTS case c), so no guard is needed.
- Add a comment with the remedy: dump first if needed, then `docker compose -f deploy/docker-compose.dev.yml down -v`.

3. deploy/postgres/upgrade.sh (tested)

Commands: state | start | copy [rehearsal] | commit | back | drop-old. The full text is in the scratch file; what each does:

copy
 1. Requires state 17, the service `postgres` answering as major 17, and no database besides nx/postgres/templates.
 2. Final copy only: waits up to 30 s until pg_stat_activity shows no other client backend, else stops with "something is still connected".
 3. Wipes only `<new>/18` and the verified mark.
 4. Disk: needs pg_database_size*1.5 + 2 GiB free, measured with df on the volume itself, else refuses. The rehearsal does this check, so it comes before anything stops.
 5. Runs `docker-enforce-initdb.sh postgres -c max_parallel_maintenance_workers=0 -c maintenance_work_mem=256MB`.
    - This official script initialises, starts a socket-only server, runs the init hook, stops cleanly and exits. It is in the 18 image (18/alpine3.25/Dockerfile:211-212, https://github.com/docker-library/postgres).
    - Parallel workers are off because /dev/shm is 64 MB in a container.
 6. The hook, as user postgres:
      pg_dumpall --roles-only | sed '/^CREATE ROLE nx;$/d' | psql ON_ERROR_STOP
      pg_dump --format=custom --compress=none | pg_restore --dbname nx --exit-on-error
      ANALYZE
    pg_dumpall copies nx_app, nx_runtime, attributes, membership and password hashes through a pipe. No -1 is needed, because a partial target is never used.
 7. Final only, compare 17 with 18; any difference fails the copy. Compared:
    - per table: row count plus sum(hashtextextended(row::text)). schema_migrations is included.
    - roles with attributes and password hash, memberships, role settings
    - extensions, schema rights, default rights
    - relations with owner, RLS and FORCE flags, grants, index validity
    - constraints (except contype 'n'), policies, triggers, functions, sequences
    Generated columns are excluded, because 18 recomputes them with newer unaccent rules.
 8. Writes `.nx-verified` (final only).
Privacy (D17): PostgreSQL's DETAIL/CONTEXT lines quote rows. All server output goes to a file inside the container; only first lines of errors are printed.

commit: state 17, `.nx-verified` younger than 15 min, no postmaster.pid in the old volume (cleanly stopped), then rename and sync.
back: drops the mark and renames back; safe to repeat.
drop-old: only in state 18 with the renamed file; empties the old volume. The volume itself cannot be deleted while it is mounted.
state also prints a reminder on stderr when the switch is older than 14 days.

[RUN] results, 234 MB, 300,000 messages, all 61 scripts:
- Final copy with compare: 14-15 s, "equal: 73 tables, 300168 rows, 649 other objects". Same result with BusyBox applets.
- A row written into 17 during the copy: "17 and 18 differ: rows schema_migrations|66 / |65", rc 1.
- A session open: refused. An extra database: refused.
- Tags "VIP" and "𝐕𝐈𝐏": the rehearsal fails, naming ux_omni_tag_name_active and no row content; the failed copy is removed.
- Killed with -9 midway: state is still 17, start and commit refuse, and the next copy succeeds.
- commit while 17 runs: refused. After a clean stop: state 18; 18.7 serves all rows, and nx_runtime's old password still logs in.
- back: 17.12 starts with 300,000 rows.
- Old moved and new empty: refused. After drop-old: 18. Two empty volumes: 18 initialises.
- Not run: the disk refusal and the 14-day reminder.

## Design 4: DEPLOY PATH in deploy/remote-deploy.sh

`compose_base` becomes compose_17 or compose_18 according to the state. Every existing step (migrate_first, start_stack, rollback, gate) then works unchanged on either major.

S0  find_database: in pre_deploy_checks, after check_free_space (:357), before the backup (:358). Runs `upgrade.sh state` with `compose run --rm --no-deps -T postgres-upgrade-init state`.
    - lost, damaged or unreadable -> exit 1, nothing changed.
    - 17 -> compose_17. If the postgres container is not a 17 image (somebody ran `up` by hand), remove it. Then `up -d --no-deps --no-recreate --wait postgres`. This holds with backup off too.
    - The file .postgres-upgrade-writers exists -> an earlier upgrade was cut off: first back_to_17, so service returns at once.
S1  Backup as today when configured; pg_dump 18 of a 17 server works (FACTS). Replace the volume-name regex (:331-338) with the state: "empty" means no database yet, anything else without a running postgres refuses.
S2  `compose pull`, then migrate_first, on 17. Failure -> as today.
S3  Only in state 17: rehearsal, limit 1800 s (NX_POSTGRES_COPY_TIMEOUT). It uses the existing run_init, whose --force-recreate also replaces a leftover copy container. Failure -> abort_before_replace; nothing was stopped.
S4  DOWNTIME STARTS. Write the ids of the running host, sidecar, connector-zalo, connector-messenger, fcm and db-backup to .postgres-upgrade-writers, set upgrade_open=1, `docker stop` them (their own grace periods apply). cloudflared and object-storage stay up.
S5  Final copy with compare, limit 1800 s.
S6  `compose stop -t 120 postgres`, then `upgrade.sh commit`.
S7  compose_18, then `up -d --no-deps --wait postgres`, limit 180 s.
S8  Point of no return, right before start_stack: upgrade_open=0, delete .postgres-upgrade-writers. Give start_stack a fresh time budget; today it shares 900 s with the migration (:369), so subtract the upgrade's time.
S9  start_stack and gate as today.

Failure in S4-S7 -> back_to_17:
  remove the copy container; stop postgres; `upgrade.sh back`; `up -d --no-deps --wait postgres` with compose_17; `docker start` the SAME containers; exit 1.
  Nothing is lost, because no service has written to 18 yet.
Failure in S9 -> today's rollback to the old image tag, now on 18.
  Going back to 17 there would drop writes. The integration tests at c2b8bae1 pass on 18 except two test-side checks and ten that need Docker (FACTS). Whether the release live on each server is that recent is [NC].
  Print a warning: the old db-backup image has pg_dump 17 and cannot dump 18, so there is no daily backup until the next successful deploy.

Interrupted at each step
  S0-S3: Nx never stopped. Rerun starts over.
  S4-S7, SSH lost: the script ends at its next output line and the EXIT trap runs. [RUN] The trap also runs when bash dies of SIGPIPE. cleanup must call back_to_17 FIRST, before .env is restored, with output to a file (postgres-upgrade.log), because stdout is dead. A long copy finishes before the loss is noticed.
  S4-S6, reboot or kill -9: the services stay stopped (a person or script stopped them, so Docker does not restart them) and 17 comes back. Down until the deploy is run again; S0 then restores service immediately.
  After the commit, before S8, reboot: state 18, nothing written yet. Rerun goes forward.
  A leftover copy container can never switch by itself: only the script runs commit.
  After S8: an ordinary deploy on 18.
Reword the abort_before_replace message (:299): postgres may have been recreated, so say "the old version is serving again" instead of "none of its containers was replaced".

Time limits
  deploy.yml timeout-minutes 50 -> 120. The test formula (remote-deploy.test.sh:711-720) gains 2 x 1800 s: 600+1800+300+300+3600 = 6600 s = 110 min, plus stops.
Downtime [INF]
  Measured rate here is about 1 min per GB, on a fast 16-core machine; a small VPS may be 2-4 times slower. Add roughly 30-90 s for stopping and starting. Under 1 GB: about 1-3 minutes. The rehearsal line gives the real figure per server.

## Design 5: OLD VOLUME, WAY BACK, SELF-HOSTERS, RESTORE

Old volume: kept, never removed automatically. After 14 days every deploy prints a reminder; remove it before day 35. It holds data of people erased since, and restore.md:51 promises at most 35 days.
  docker compose -f docker-compose.yml --env-file .env run --rm --no-deps postgres-upgrade-init drop-old

Way back by hand after 18 has served:
 a) Losing writes made since: stop all; `run --rm --no-deps postgres-upgrade-init back`; then run the stack with `-f docker-compose.yml -f docker-compose.postgres17.yml`.
 b) Keeping them: pg_dump 18, then restore into 17. It worked on today's schema (FACTS) but PostgreSQL does not guarantee it.
 Take a dump first in both cases: the next upgrade wipes the 18 copy.

Self-hosters by hand. Take the new files, do NOT run `up` yet, 17 still running. C="docker compose -f docker-compose.yml --env-file .env"
  1. $C pull; own backup
  2. $C run --rm --no-deps postgres-upgrade-init copy rehearsal
  3. stop every service except postgres (list the profiles they use)
  4. $C run --rm --no-deps postgres-upgrade-init copy
  5. $C stop -t 120 postgres && $C run --rm --no-deps postgres-upgrade-init commit
  6. $C <profiles> up -d
  Failure before 5: start the stopped services again.
  Somebody who runs `up` too early gets a refusal in `logs postgres` and no empty database. To get 17 back, add `-f docker-compose.postgres17.yml`. The same applies on a deployed server after a refused deploy, because the new compose file is already there.

Restoring older 17 dumps: restore.md steps stay valid (pg_restore 18 reads them, roles first; FACTS). Add:
- run ANALYZE afterwards.
- If the restore stops at a ux_*_name_active index: restore with --section=pre-data, then data, rename one of the two entries, then --section=post-data [NC, not run].
- The same duplicate on a live server makes the rehearsal refuse. Rename one tag, pipeline or stage in the app and deploy again. This rare case needs a human; do not merge customers' tags automatically.

Deploying an Nx version older than this change after the upgrade fails at the backup gate when backup is on. Document it.

## Design 6: TESTS

Real 17 -> 18 in CI: extend tests/deploy/host-smoke.sh, no new job.
- Start its FIRST stack with docker-compose.postgres17.yml added and seed some rows. The existing "failing migration" deploy then proves 17 is untouched, and the existing "deploy replaces the host" deploy performs the real upgrade.
- Assert afterwards: server is 18, rows equal, nx_runtime logs in, the Host key is unchanged, the old volume has pg_control.moved-to-18.
- Add cases:
  a) `compose up -d postgres` on a 17 volume is refused with our message.
  b) Duplicate folded tags: refused, host is the same running container.
  c) An open psql session during the final copy: back on 17, same host container accepts connections.
  d) kill -9 of remote-deploy.sh during the final copy, then rerun: succeeds, rows equal.
  e) postgres:17-alpine on the moved volume does not start.
- The existing "empty machine" part covers a clean 18 install.
- Raise the step limit 10 -> 20 min (ci.yml host-smoke).
Stub cases in deploy/remote-deploy.test.sh (docker stub answers `run ... postgres-upgrade-init state|commit|back`):
- state 18 and empty: no upgrade calls
- state 17: call order
- rehearsal fails: nothing stopped
- final copy, commit or start of 18 fails: back, and the same ids started
- lost: refused
- leftover writers file: service restored first
- backup off: still guarded
- gate fails after the upgrade: rollback stays on 18
New tests/deploy/postgres-upgrade.test.sh in run.sh: state, commit and back on plain directories, no server.
Guard tests to adapt: DbBackupDeploymentWiringTests, DeploymentConfigParityTests (also read mounts from the override file), DeploymentLayoutTests.
ci.yml:90 smoke_re: add deploy/remote-deploy.sh, deploy/deploy-lib.sh, deploy/docker-compose.postgres17.yml. deploy/postgres/ is already there.


## Also

- `docs/deploy/postgres-18.md` (new, Vietnamese like its neighbours, plain words): what the owner sees during that deploy, how long it takes, each refusal with its remedy, the way back by hand, self-hosters step by step, removing the old data. Correct the stale lines of `README.md` that the design names.
- The PR description says plainly that it takes a server down for some minutes once, what was proven in CI and what was not, and the order: a staging or least important server first, then the others at a quiet hour.

## Definition of done

- `host-smoke` runs a real 17 to 18 upgrade with the Alpine images through `remote-deploy.sh`: rows, roles, rights and logins equal, the Host's key unchanged, the old data still there.
- Real or stubbed tests for each correction 1 to 8 and 10, and for each step that can be cut off: kill -9 during the final copy, the output pipe closed during the final copy (Nx serves again **without** a second deploy), a reboot after the switch. The test for correction 1 fails on the draft.
- A new installation, a server on 18 and a second deploy after the upgrade take the short way and stop nothing.
- `tests/deploy/run.sh`, `deploy/remote-deploy.test.sh` and shellcheck pass; `tests/architecture/Nx.Architecture.Tests` passes.
- A draft pull request with green `CI gate`.

## Appendix: drafts

`deploy/postgres/upgrade.sh`

```bash
#!/usr/bin/env bash
# Runs inside the postgres 18 image. $old is the volume PostgreSQL 17 used, $new the one of 18.
set -Eeuo pipefail

old=/nx-postgres-17
new=/var/lib/postgresql
control="$old/global/pg_control"
moved="$control.moved-to-18"
verified="$new/.nx-verified"

say() { echo "postgres upgrade: $*" >&2; }
die() { say "$*"; exit 1; }

# The one file that decides: 17 cannot start without global/pg_control, 18 is not started while it is there.
state() {
  if [ -e "$moved" ] && [ $(($(date +%s) - $(stat -c %Z "$moved"))) -gt 1209600 ]; then
    say "the PostgreSQL 17 data is kept for more than 14 days. It holds personal data: remove it (docs/deploy/postgres-18.md)."
  fi
  if [ -e "$control" ]; then echo 17
  elif [ -e "$moved" ]; then
    if [ -s "$PGDATA/PG_VERSION" ]; then echo 18; else echo lost; fi
  elif [ -e "$old/PG_VERSION" ]; then echo damaged
  elif [ -s "$PGDATA/PG_VERSION" ]; then echo 18
  else echo empty
  fi
}

start() {
  case "$(state)" in
    18|empty) exec docker-entrypoint.sh postgres ;;
    17) die "this server's data is still in the PostgreSQL 17 volume. PostgreSQL 18 is not started; nothing was changed. See docs/deploy/postgres-18.md." ;;
    *) die "the PostgreSQL 17 volume was used before, and there is no complete database in either volume. Not starting an empty one. See docs/deploy/postgres-18.md." ;;
  esac
}

# Messages of the servers and tools can quote rows (DETAIL, CONTEXT), so only their first lines are shown.
errors() { grep -hE '^(pg_dump|pg_dumpall|pg_restore|psql|initdb|pg_ctl)[^ ]* (error|fatal): |ERROR:  |FATAL:  ' "$1" | cut -c1-300 | head -n 20 >&2 || true; }

src() { PGHOST=postgres PGUSER=nx PGDATABASE=nx PGPASSWORD="$POSTGRES_PASSWORD" PGOPTIONS='-c max_parallel_workers_per_gather=0 -c jit=off' "$@"; }
dst() { PGHOST="${NX_TEST_SOCKET:-/var/run/postgresql}" PGUSER=nx PGDATABASE=nx PGOPTIONS='-c max_parallel_workers_per_gather=0 -c jit=off' "$@"; }

# What must be equal: roles, objects and their rights, and for each table its row count and a hash of its rows.
# Generated columns are left out: 18 has newer unaccent rules and computes them again.
digest() {
  "$1" psql -XqAt -v ON_ERROR_STOP=1 <<'SQL'
SET timezone = 'UTC'; SET datestyle = 'ISO'; SET extra_float_digits = 1; SET bytea_output = 'hex'; SET intervalstyle = 'postgres';
CREATE FUNCTION pg_temp.acl(a aclitem[]) RETURNS text LANGUAGE sql AS $$ SELECT string_agg(x::text, ' ' ORDER BY x::text COLLATE "C") FROM unnest(a) x $$;
CREATE TEMP VIEW ext AS SELECT classid, objid FROM pg_depend WHERE deptype = 'e';
SELECT line COLLATE "C" FROM (
  SELECT concat_ws(' ', 'role', rolname, rolsuper, rolinherit, rolcreaterole, rolcreatedb, rolcanlogin, rolreplication, rolbypassrls, md5(rolpassword)) AS line
    FROM pg_authid WHERE rolname !~ '^pg_' AND rolname <> 'nx'
  UNION ALL SELECT concat_ws(' ', 'setting', setrole::regrole, setconfig) FROM pg_db_role_setting WHERE setdatabase = 0
  UNION ALL SELECT concat_ws(' ', 'member', roleid::regrole, member::regrole, admin_option, inherit_option, set_option) FROM pg_auth_members WHERE roleid::regrole::text !~ '^pg_'
  UNION ALL SELECT concat_ws(' ', 'extension', extname) FROM pg_extension
  UNION ALL SELECT concat_ws(' ', 'schema', nspname, pg_temp.acl(nspacl)) FROM pg_namespace WHERE nspname !~ '^pg_' AND nspname <> 'information_schema'
  UNION ALL SELECT concat_ws(' ', 'default_acl', defaclrole::regrole, defaclobjtype, pg_temp.acl(defaclacl)) FROM pg_default_acl
  UNION ALL SELECT concat_ws(' ', 'relation', c.oid::regclass, c.relkind, c.relowner::regrole, c.relrowsecurity, c.relforcerowsecurity, pg_temp.acl(c.relacl), i.indisvalid, i.indisunique)
    FROM pg_class c JOIN pg_namespace n ON n.oid = c.relnamespace LEFT JOIN pg_index i ON i.indexrelid = c.oid
    WHERE n.nspname = 'public' AND NOT EXISTS (SELECT 1 FROM ext WHERE classid = 'pg_class'::regclass AND objid = c.oid)
  UNION ALL SELECT concat_ws(' ', 'constraint', conrelid::regclass, conname, contype, convalidated) FROM pg_constraint WHERE connamespace = 'public'::regnamespace AND contype <> 'n'
  UNION ALL SELECT concat_ws(' ', 'policy', tablename, policyname, permissive, roles, cmd) FROM pg_policies
  UNION ALL SELECT concat_ws(' ', 'trigger', tgrelid::regclass, tgname, tgenabled) FROM pg_trigger WHERE NOT tgisinternal
  UNION ALL SELECT concat_ws(' ', 'function', p.oid::regprocedure, p.proowner::regrole, p.prosecdef, md5(p.prosrc), pg_temp.acl(p.proacl)) FROM pg_proc p
    WHERE p.pronamespace = 'public'::regnamespace AND NOT EXISTS (SELECT 1 FROM ext WHERE classid = 'pg_proc'::regclass AND objid = p.oid)
  UNION ALL SELECT concat_ws(' ', 'sequence', schemaname, sequencename, last_value) FROM pg_sequences
) q ORDER BY line COLLATE "C";
SELECT format('SELECT %L, count(*), coalesce(sum(hashtextextended(ROW(%s)::text, 0)), 0) FROM ONLY %s',
              'rows ' || c.oid::regclass, string_agg(quote_ident(a.attname), ',' ORDER BY a.attnum), c.oid::regclass)
  FROM pg_class c JOIN pg_attribute a ON a.attrelid = c.oid AND a.attnum > 0 AND NOT a.attisdropped AND a.attgenerated = ''
  WHERE c.relkind = 'r' AND c.relnamespace = 'public'::regnamespace
  GROUP BY c.oid ORDER BY c.oid::regclass::text COLLATE "C" \gexec
SQL
}

# copy [rehearsal]: a new 18 cluster from the running 17. A rehearsal does the same while Nx is serving, and compares nothing.
copy() {
  local kind="${1:-final}" log=/tmp/nx-upgrade.log waited=0 others need free started=$SECONDS
  [ "$(state)" = 17 ] || die "there is no PostgreSQL 17 database to copy (state $(state))."
  [ "$(src psql -XqAtc "SELECT current_setting('server_version_num')::int / 10000")" = 17 ] || die "the service postgres does not answer as PostgreSQL 17."
  others="$(src psql -XqAtc "SELECT string_agg(datname, ', ') FROM pg_database WHERE datname NOT IN ('nx', 'postgres', 'template0', 'template1')")"
  [ -z "$others" ] || die "the server also holds other databases, which are not copied: $others."
  if [ "$kind" = final ]; then
    until [ "$(src psql -XqAtc "SELECT count(*) FROM pg_stat_activity WHERE backend_type = 'client backend' AND pid <> pg_backend_pid()")" = 0 ]; do
      [ "$waited" -lt 30 ] || die "something is still connected to the database: stop every service but postgres first."
      sleep 1; waited=$((waited + 1))
    done
  fi
  rm -rf -- "$verified" "$new/18"
  # One more copy (half as much again for sorting and WAL) and 2 GiB that stay free.
  need="$(src psql -XqAtc "SELECT pg_database_size('nx') / 1024 * 3 / 2 + 2097152")"
  free="$(df -Pk -- "$new" | awk 'NR==2 {print $4}')"
  [ "$free" -ge "$need" ] || die "not enough disk: $((need / 1024)) MiB are needed for the copy, $((free / 1024)) MiB are free."
  printf '#!/bin/bash\nexec bash %q restore %q\n' "$(realpath "$0")" "$kind" > /docker-entrypoint-initdb.d/nx-restore.sh
  chmod 755 /docker-entrypoint-initdb.d/nx-restore.sh
  # Everything the servers say goes to a file of this container; fd 3 is ours.
  if ! docker-enforce-initdb.sh postgres -c max_parallel_maintenance_workers=0 -c maintenance_work_mem=256MB 3>&2 > "$log" 2>&1; then
    errors "$log"
    rm -rf -- "$new/18"
    die "$kind copy failed. PostgreSQL 17 was only read."
  fi
  [ "$kind" != final ] || { sync; touch "$verified"; sync; }
  say "$kind copy finished in $((SECONDS - started)) s."
}

# Inside the temporary 18 server of docker-enforce-initdb.sh, as the user postgres.
restore() {
  unset PGPASSWORD
  src pg_dumpall --roles-only | sed '/^CREATE ROLE nx;$/d' | dst psql -Xq -v ON_ERROR_STOP=1 > /dev/null
  src pg_dump --format=custom --compress=none | dst pg_restore --dbname nx --exit-on-error
  dst psql -Xqc 'ANALYZE'
  [ "$1" = final ] || return 0
  digest src > /tmp/nx-old.txt & local left=$!
  digest dst > /tmp/nx-new.txt
  wait "$left"
  if ! diff /tmp/nx-old.txt /tmp/nx-new.txt > /tmp/nx-diff.txt; then
    echo "postgres upgrade: 17 and 18 differ:" >&3
    head -n 20 /tmp/nx-diff.txt | cut -c1-300 >&3
    exit 1
  fi
  echo "postgres upgrade: equal: $(grep -c '^rows ' /tmp/nx-new.txt) tables, $(awk -F'|' '/^rows /{n+=$2} END{print n+0}' /tmp/nx-new.txt) rows, $(grep -vc '^rows ' /tmp/nx-new.txt) other objects." >&3
}

commit() {
  [ "$(state)" = 17 ] || die "nothing to switch (state $(state))."
  [ -n "$(find "$verified" -mmin -15 2>/dev/null)" ] || die "there is no compared copy of the last 15 minutes."
  [ ! -e "$old/postmaster.pid" ] || die "PostgreSQL 17 is running or was not stopped cleanly."
  mv -- "$control" "$moved"; sync
  say "switched to 18."
}

back() {
  rm -f -- "$verified"
  if [ ! -e "$control" ] && [ -e "$moved" ]; then mv -- "$moved" "$control"; fi
  sync
  [ "$(state)" = 17 ] || die "there is no PostgreSQL 17 database to go back to."
}

drop_old() {
  if [ "$(state)" != 18 ] || [ ! -e "$moved" ]; then die "not removed: state $(state)."; fi
  find "$old" -mindepth 1 -delete
  say "the PostgreSQL 17 data is removed."
}

case "${1:-}" in
  state|start|commit|back) "$1" ;;
  copy|restore) "$@" ;;
  drop-old) drop_old ;;
  *) echo "usage: upgrade.sh state|start|copy [rehearsal]|commit|back|drop-old" >&2; exit 2 ;;
esac
```

Functions for `deploy/remote-deploy.sh` (never run)

```bash
#!/usr/bin/env bash
# shellcheck disable=SC2154 # profile_args and run_init are those of remote-deploy.sh
compose_18=(docker compose -f docker-compose.yml --env-file .env)
compose_17=(docker compose -f docker-compose.yml -f docker-compose.postgres17.yml --env-file .env)
compose_base=("${compose_18[@]}")
writers_file=.postgres-upgrade-writers
copy_limit="${NX_POSTGRES_COPY_TIMEOUT:-1800}"
postgres_state=""

# One short command of postgres/upgrade.sh, which sees both volumes.
upgrade_tool() { timeout 300 "${compose_base[@]}" --profile postgres-upgrade run --rm --no-deps -T postgres-upgrade-init "$1"; }

# Called by pre_deploy_checks after check_free_space and before the backup.
find_database() {
  local cid image=""
  postgres_state="$(upgrade_tool state)" || return 1
  case "$postgres_state" in
    18|empty) return 0 ;;
    17) compose_base=("${compose_17[@]}") ;;
    *) echo "The PostgreSQL volumes hold no usable database (state ${postgres_state:-unknown}); nothing was changed. See docs/deploy/postgres-18.md." >&2; return 1 ;;
  esac
  # An upgrade that was cut off (reboot, killed script) left the services stopped.
  if [ -e "$writers_file" ]; then back_to_17; return; fi
  cid="$("${compose_base[@]}" ps -a -q postgres)" || return 1
  if [ -n "$cid" ]; then image="$(docker inspect -f '{{.Config.Image}}' "$cid")"; fi
  # An 18 container that refused to start (somebody ran compose by hand) is in the way of 17.
  case "$image" in ''|postgres:17*) ;; *) "${compose_base[@]}" rm -sf postgres || return 1 ;; esac
  "${compose_base[@]}" up -d --no-deps --no-recreate --wait postgres
}

# postgres_copy <rehearsal|final>
postgres_copy() (
  export NX_POSTGRES_COPY="$1"
  profile_args+=(--profile postgres-upgrade)
  if run_init postgres-upgrade-init $((SECONDS + copy_limit)); then compose logs --no-log-prefix --tail=5 postgres-upgrade-init; return; fi
  # A limit ends the client only; the copy would go on in its container.
  compose rm -sf postgres-upgrade-init || true
  return 1
)

running_writers() {
  "${compose_base[@]}" --profile backup --profile push --profile connector-zalo --profile connector-messenger \
    ps -q host sidecar connector-zalo connector-messenger fcm db-backup
}

upgrade_postgres() {
  echo "PostgreSQL 17 to 18: rehearsal; the old version keeps serving."
  postgres_copy rehearsal || return 1
  running_writers > "$writers_file" || return 1
  upgrade_open=1
  echo "PostgreSQL 17 to 18: stopping the services. Nx is down until the new version is up."
  if xargs -r docker stop < "$writers_file" >/dev/null && postgres_copy final \
     && "${compose_base[@]}" stop -t 120 postgres && upgrade_tool commit; then
    compose_base=("${compose_18[@]}")
    if timeout 180 "${compose_base[@]}" up -d --no-deps --wait postgres; then
      echo "PostgreSQL 18 is running."
      return 0
    fi
  fi
  back_to_17 || true
  return 1
}

# Only while no service has written to 18. cleanup calls it too when upgrade_open=1, with its output in a file.
back_to_17() {
  upgrade_open=0
  compose_base=("${compose_17[@]}")
  "${compose_base[@]}" --profile postgres-upgrade rm -sf postgres-upgrade-init || true
  if "${compose_base[@]}" stop -t 120 postgres && upgrade_tool back \
     && timeout 180 "${compose_base[@]}" up -d --no-deps --wait postgres \
     && xargs -r docker start < "$writers_file" >/dev/null; then
    rm -f "$writers_file"
    echo "The old version runs on PostgreSQL 17 again."
    return 0
  fi
  echo "Going back to PostgreSQL 17 failed. Its data is complete: run this deploy again (docs/deploy/postgres-18.md)." >&2
  return 1
}
```
