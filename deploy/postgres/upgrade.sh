#!/usr/bin/env bash
# Copyright (c) 2026 PPN Systems. All rights reserved.
# Licensed under the Business Source License 1.1. See LICENSE in the repository root.
# Runs inside the postgres 18 image. It moves a server from PostgreSQL 17 to 18 (docs/deploy/postgres-18.md).
#   state | start | copy [rehearsal] | clean | commit | back [unserved] | drop-old | drop-aside
# $old is the volume PostgreSQL 17 used, $new the volume of 18. Messages never quote a row (personal data).
set -Eeuo pipefail

old="${NX_UPGRADE_OLD:-/nx-postgres-17}"
new="${NX_UPGRADE_NEW:-/var/lib/postgresql}"
data="${PGDATA:-$new/18/docker}"
# 17 cannot start without this file, and 18 is not started while it is there. Renaming it is the switch.
control="$old/global/pg_control"
moved="$control.moved-to-18"
# Written before 18 first serves: from then on $new holds data that must never be deleted by a copy.
served="$new/.nx-served"
verified="$new/.nx-verified"
compose_hint='docker compose -f docker-compose.yml --env-file .env run --rm --no-deps postgres-upgrade-init'

say() { echo "postgres upgrade: $*" >&2; }
die() { say "$*"; exit 1; }

# A tombstone stands where the control file of 17 would be, so that 17 cannot initialise a new database there.
# Its content says why: new-installation, dropped, or (anything else) the real control file of 17.
tombstone_kind() {
  case "$(head -c 32 -- "$moved" 2>/dev/null | tr -d '\0')" in
    nx:new-installation*) echo new-installation ;;
    nx:dropped*) echo dropped ;;
    *) echo data ;;
  esac
}

write_tombstone() {
  mkdir -p -- "$old/global"
  printf 'nx:%s\n' "$1" > "$moved.tmp"
  mv -- "$moved.tmp" "$moved"
  printf '17\n' > "$old/PG_VERSION"
  sync
}

# Computed from files only:
#   17        the old volume has the control file of 17
#   conflict  the same, but 18 has served: somebody started 17 on an emptied volume
#   18        18 holds the database
#   empty     neither: a new installation, 18 may initialise
#   lost      the old volume was switched or emptied, and 18 has no database
#   damaged   the old volume holds a cluster without a control file
state() {
  if [ -e "$control" ]; then
    if [ -e "$served" ]; then echo conflict; else echo 17; fi
  elif [ -e "$moved" ]; then
    if [ -s "$data/PG_VERSION" ]; then echo 18
    elif [ "$(tombstone_kind)" = new-installation ]; then echo empty
    else echo lost
    fi
  elif [ -e "$old/PG_VERSION" ]; then echo damaged
  elif [ -s "$data/PG_VERSION" ]; then echo 18
  else echo empty
  fi
}

# What a person is told on every deploy while old data is kept.
remind() {
  local now aside
  now="${NX_TEST_NOW:-$(date +%s)}"
  if [ -e "$moved" ] && [ "$(tombstone_kind)" = data ] && [ $((now - $(stat -c %Z -- "$moved"))) -gt 1209600 ]; then
    say "the PostgreSQL 17 data is kept for more than 14 days. It holds personal data: remove it with '$compose_hint drop-old' (docs/deploy/postgres-18.md)."
  fi
  for aside in "$new"/18.aside-*; do
    [ -d "$aside" ] || continue
    [ $((now - $(stat -c %Z -- "$aside"))) -gt 1209600 ] || continue
    say "a PostgreSQL 18 copy set aside by 'back' is kept for more than 14 days. It holds personal data: remove it with '$compose_hint drop-aside'."
    break
  done
}

start() {
  case "$(state)" in
    18)
      # An emptied or removed old volume: 17 must not initialise there.
      [ -e "$control" ] || [ -e "$moved" ] || [ -e "$old/PG_VERSION" ] || write_tombstone dropped ;;
    empty)
      [ -e "$moved" ] || write_tombstone new-installation
      [ -s "$old/PG_VERSION" ] || { printf '17\n' > "$old/PG_VERSION"; sync; } ;;
    17) die "this server's data is still in the PostgreSQL 17 volume. PostgreSQL 18 is not started; nothing was changed. See docs/deploy/postgres-18.md." ;;
    conflict) die "PostgreSQL 18 has served this installation, and the old volume holds a PostgreSQL 17 database again. Neither is changed. See docs/deploy/postgres-18.md." ;;
    *) die "the PostgreSQL 17 volume was used before, and there is no complete database in either volume. Not starting an empty one. See docs/deploy/postgres-18.md." ;;
  esac
  touch -- "$served"
  sync
  exec docker-entrypoint.sh postgres
}

# Messages of the servers and tools can quote rows (DETAIL, CONTEXT), so only their first lines are shown.
errors() {
  grep -hE '^Error: |^(pg_dump|pg_dumpall|pg_restore|psql|initdb|pg_ctl)[^ ]* (error|fatal): |ERROR:  |FATAL:  ' "$1" | cut -c1-300 | head -n 20 >&2 || true
  if grep -qE 'could not create unique index "ux_[a-z_]*name[a-z_]*"' "$1"; then
    say "two names are equal under the rules of PostgreSQL 18. Rename one of the two tags, pipelines or stages in the app, then deploy again."
  fi
}

src() { PGHOST="${NX_UPGRADE_SOURCE:-postgres}" PGUSER=nx PGDATABASE=nx PGPASSWORD="$POSTGRES_PASSWORD" PGOPTIONS='-c max_parallel_workers_per_gather=0 -c jit=off' "$@"; }
dst() { PGHOST=/var/run/postgresql PGUSER=nx PGDATABASE=nx PGOPTIONS='-c max_parallel_workers_per_gather=0 -c jit=off' "$@"; }

# What must be equal: the database, roles, objects and their rights, and for each table its row count and a hash of its
# rows. Generated columns are left out: 18 has newer unaccent rules and computes them again.
digest() {
  "$1" psql -XqAt -v ON_ERROR_STOP=1 <<'SQL'
SET timezone = 'UTC'; SET datestyle = 'ISO'; SET extra_float_digits = 1; SET bytea_output = 'hex'; SET intervalstyle = 'postgres';
CREATE FUNCTION pg_temp.acl(a aclitem[]) RETURNS text LANGUAGE sql AS $$ SELECT string_agg(x::text, ' ' ORDER BY x::text COLLATE "C") FROM unnest(a) x $$;
CREATE TEMP VIEW ext AS SELECT classid, objid FROM pg_depend WHERE deptype = 'e';
SELECT line COLLATE "C" FROM (
  SELECT concat_ws(' ', 'role', rolname, rolsuper, rolinherit, rolcreaterole, rolcreatedb, rolcanlogin, rolreplication, rolbypassrls, rolconnlimit, rolvaliduntil, md5(rolpassword)) AS line
    FROM pg_authid WHERE rolname !~ '^pg_'
  UNION ALL SELECT concat_ws(' ', 'database', datname, pg_encoding_to_char(encoding), datcollate, datctype, datconnlimit, pg_temp.acl(datacl)) FROM pg_database WHERE datname = 'nx'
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

# copy [rehearsal]: a new 18 cluster from the running 17. A rehearsal does the same while Nx is serving: it fails on
# different objects, ignores different rows and counters, and removes its copy.
copy() {
  local kind="${1:-final}" log=/tmp/nx-upgrade.log waited=0 others extra need free started=$SECONDS
  [ "$kind" = final ] || [ "$kind" = rehearsal ] || die "unknown kind of copy: $kind."
  [ "$(state)" = 17 ] || die "there is no PostgreSQL 17 database to copy (state $(state))."
  [ ! -e "$served" ] || die "PostgreSQL 18 has served: its data is not deleted."
  [ "$(src psql -XqAtc "SELECT current_setting('server_version_num')::int / 10000")" = 17 ] || die "the service postgres does not answer as PostgreSQL 17."
  others="$(src psql -XqAtc "SELECT string_agg(datname, ', ') FROM pg_database WHERE datname NOT IN ('nx', 'postgres', 'template0', 'template1')")"
  [ -z "$others" ] || die "the server also holds other databases, which are not copied: $others."
  # What neither pg_dumpall --roles-only nor pg_dump of one database carries over. Names only, never a value.
  extra="$(src psql -XqAtc "SELECT string_agg(DISTINCT x, ', ') FROM (
      SELECT 'ALTER DATABASE ... SET ' || split_part(c, '=', 1) AS x FROM pg_db_role_setting s, unnest(s.setconfig) c WHERE s.setdatabase <> 0
      UNION ALL SELECT 'GRANT or REVOKE ON DATABASE nx' FROM pg_database WHERE datname = 'nx' AND datacl IS NOT NULL
      UNION ALL SELECT 'ALTER SYSTEM SET ' || name FROM pg_file_settings WHERE sourcefile LIKE '%/postgresql.auto.conf') t")"
  [ -z "$extra" ] || die "the database has settings that the copy would not carry over: $extra. Undo them on PostgreSQL 17, then deploy again (docs/deploy/postgres-18.md)."
  if [ "$kind" = final ]; then
    until [ "$(src psql -XqAtc "SELECT count(*) FROM pg_stat_activity WHERE backend_type = 'client backend' AND pid <> pg_backend_pid()")" = 0 ]; do
      [ "$waited" -lt 30 ] || die "something is still connected to the database: stop every service but postgres first."
      sleep 1
      waited=$((waited + 1))
    done
  fi
  rm -rf -- "$verified" "$new/18"
  # One more copy (half as much again for sorting and WAL) and 2 GiB that stay free.
  need="$(src psql -XqAtc "SELECT pg_database_size('nx') / 1024 * 3 / 2 + 2097152")"
  free="$(df -Pk -- "$new" | awk 'NR==2 {print $4}')"
  [ "$free" -ge "$need" ] || die "not enough disk: $((need / 1024)) MiB are needed for the copy, $((free / 1024)) MiB are free."
  # The hook runs as the user postgres, which may not be able to read the file on the host.
  install -m 0755 -- "$0" /tmp/nx-upgrade.sh
  printf '#!/bin/bash\nexec bash /tmp/nx-upgrade.sh restore %q\n' "$kind" > /docker-entrypoint-initdb.d/nx-restore.sh
  chmod 755 /docker-entrypoint-initdb.d/nx-restore.sh
  # A slow disk must not fail a finished copy while the new server stops.
  export PGCTLTIMEOUT=900
  # Everything the servers say goes to a file of this container; fd 3 is ours.
  if ! docker-enforce-initdb.sh postgres -c max_parallel_maintenance_workers=0 -c maintenance_work_mem=256MB 3>&2 > "$log" 2>&1; then
    errors "$log"
    rm -f -- "$log"
    gosu postgres pg_ctl -D "$data" -m immediate -w stop > /dev/null 2>&1 || true
    rm -rf -- "$new/18"
    die "$kind copy failed. PostgreSQL 17 was only read."
  fi
  rm -f -- "$log"
  if [ "$kind" = final ]; then
    sync
    touch -- "$verified"
    sync
  else
    rm -rf -- "$new/18"
  fi
  say "$kind copy finished in $((SECONDS - started)) s."
}

# Inside the temporary 18 server of docker-enforce-initdb.sh, as the user postgres.
restore() {
  local kind="$1" differ='/tmp/nx-diff.txt'
  unset PGPASSWORD
  src pg_dumpall --roles-only | sed '/^CREATE ROLE nx;$/d' | dst psql -Xq -v ON_ERROR_STOP=1 > /dev/null
  src pg_dump --format=custom --compress=none | dst pg_restore --dbname nx --exit-on-error
  dst psql -Xqc 'ANALYZE'
  digest src > /tmp/nx-old.txt &
  local left=$!
  digest dst > /tmp/nx-new.txt
  wait "$left"
  if [ "$kind" = rehearsal ]; then
    # Nx is writing: rows and counters differ.
    sed -i -E '/^(rows|sequence) /d' /tmp/nx-old.txt /tmp/nx-new.txt
  fi
  if ! diff /tmp/nx-old.txt /tmp/nx-new.txt > "$differ"; then
    echo "postgres upgrade: 17 and 18 differ:" >&3
    # A line of rows is a table, a count and a hash: no row is quoted. A role line holds a hash of its password.
    grep -E '^[<>]' "$differ" | sed -E 's/^([<>] role [^ ]+).*/\1 (attributes or password)/' | head -n 20 | cut -c1-300 >&3
    rm -f /tmp/nx-old.txt /tmp/nx-new.txt "$differ"
    exit 1
  fi
  if [ "$kind" = final ]; then
    echo "postgres upgrade: equal: $(grep -c '^rows ' /tmp/nx-new.txt) tables, $(awk -F'|' '/^rows /{n+=$2} END{print n+0}' /tmp/nx-new.txt) rows, $(grep -vc '^rows ' /tmp/nx-new.txt) other objects." >&3
  fi
  rm -f /tmp/nx-old.txt /tmp/nx-new.txt "$differ"
  dst psql -Xqc 'CHECKPOINT'
}

# What a copy that was cut off left behind. Only in state 17, where 18 has never served.
clean() {
  [ "$(state)" = 17 ] || return 0
  rm -rf -- "$verified" "$new/18"
}

commit() {
  [ "$(state)" = 17 ] || die "nothing to switch (state $(state))."
  [ -n "$(find "$verified" -mmin -15 2>/dev/null)" ] || die "there is no compared copy of the last 15 minutes."
  [ ! -e "$old/postmaster.pid" ] || die "PostgreSQL 17 is running or was not stopped cleanly."
  mv -- "$control" "$moved"
  sync
  say "switched to 18."
}

# back [unserved]. "unserved" is for the way back inside one deploy, before any service wrote to 18. Without it, a
# database that 18 has served is renamed aside, never left for the next copy to delete.
back() {
  local mode="${1:-}" aside
  case "$(state)" in
    17) ;;
    18 | lost)
      [ -e "$moved" ] && [ "$(tombstone_kind)" = data ] || die "there is no PostgreSQL 17 database to go back to." ;;
    *) die "there is no PostgreSQL 17 database to go back to (state $(state))." ;;
  esac
  rm -f -- "$verified"
  # The order keeps every interruption repairable by running this again: 18 aside, the mark away, then 17 back.
  if [ -e "$served" ] && [ "$mode" != unserved ] && [ -d "$data" ]; then
    aside="$new/18.aside-$(date -u +%Y%m%dT%H%M%SZ)"
    [ ! -e "$aside" ] || aside="$aside-$$"
    # Not under the name "docker": the image refuses initdb while any $new/*/docker holds a database.
    mkdir -- "$aside"
    mv -- "$data" "$aside/data"
    say "the PostgreSQL 18 data is set aside in ${aside##*/}."
  fi
  rm -f -- "$served"
  sync
  if [ ! -e "$control" ] && [ -e "$moved" ]; then mv -- "$moved" "$control"; fi
  sync
  [ "$(state)" = 17 ] || die "there is no PostgreSQL 17 database to go back to."
}

# The volume itself cannot be removed while the postgres service mounts it: its content is removed.
drop_old() {
  if [ "$(state)" != 18 ] || [ ! -e "$moved" ] || [ "$(tombstone_kind)" != data ]; then die "not removed: there is no switched PostgreSQL 17 data (state $(state))."; fi
  [ -e "$served" ] || die "not removed: PostgreSQL 18 has not served yet."
  # The two files that keep 17 from starting stay until they are replaced.
  find "$old" -mindepth 1 ! -path "$old/global" ! -path "$moved" ! -path "$old/PG_VERSION" -delete
  write_tombstone dropped
  say "the PostgreSQL 17 data is removed."
}

drop_aside() {
  rm -rf -- "$new"/18.aside-*
  say "the PostgreSQL 18 copies set aside are removed."
}

case "${1:-}" in
  state) remind; state ;;
  start | commit | clean) "$1" ;;
  back | copy | restore) "$@" ;;
  drop-old) drop_old ;;
  drop-aside) drop_aside ;;
  *) echo "usage: upgrade.sh state|start|copy [rehearsal]|clean|commit|back [unserved]|drop-old|drop-aside" >&2; exit 2 ;;
esac
