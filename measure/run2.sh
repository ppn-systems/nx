set -e; B=/usr/lib/postgresql/16/bin; cd /mnt
trap '$B/pg_ctl -D /mnt/data -m fast -w stop >/dev/null' EXIT
$B/initdb -D /mnt/data -A trust --locale=C.UTF-8 -E UTF8 >/dev/null
$B/pg_ctl -D /mnt/data -l /mnt/log -w -o "-p 55992 -c listen_addresses='' -k /mnt -c shared_buffers=384MB -c max_parallel_workers_per_gather=0 -c max_parallel_maintenance_workers=0 -c fsync=off -c autovacuum=off" start >/dev/null
P="psql -h /mnt -p 55992 -qX postgres"
for f in $(ls sql | sort); do $P -v ON_ERROR_STOP=1 -1 -f sql/$f >/dev/null 2>&1; done
time $P -f seed.sql
for n in 1 2 3; do { echo "SET ROLE rt; SELECT set_config('nx.organization_id', u('A')::text, false);"; cat bench.sql; } | $P -At > out$n.txt; done; $P -c "CREATE INDEX ix_device_session_member ON device_session (organization_id, member_id)"; for n in 1 2 3; do { echo "SET ROLE rt; SELECT set_config('nx.organization_id', u('A')::text, false);"; cat bench2.sql; } | $P -At >> out$n.txt; done
