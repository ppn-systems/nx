set -e; B=/usr/lib/postgresql/16/bin; cd /mnt
trap '$B/pg_ctl -D /mnt/data -m fast -w stop >/dev/null' EXIT
$B/initdb -D /mnt/data -A trust --locale=C.UTF-8 -E UTF8 >/dev/null
$B/pg_ctl -D /mnt/data -l /mnt/log -w -o "-p 55993 -c listen_addresses='' -k /mnt -c shared_buffers=256MB -c max_parallel_workers_per_gather=0 -c max_parallel_maintenance_workers=0 -c fsync=off -c autovacuum=off" start >/dev/null
P="psql -h /mnt -p 55993 -qX postgres"
for f in $(ls sql | sort); do $P -v ON_ERROR_STOP=1 -1 -f sql/$f >/dev/null 2>>mig.err; done
$P -f seed.sql
R="SET ROLE rt; SELECT set_config('nx.organization_id', u('A')::text, false);"
for n in 1 2; do { echo "$R"; cat bench.sql; } | $P -At > out$n.txt; done
for n in 1 2 3; do { echo "$R"; cat bench3.sql; } | $P -At > new$n.txt; done
{ echo "$R SELECT 'all', count(*) FROM staff_record; SELECT 'acc', count(*) FROM member m WHERE NOT EXISTS (SELECT 1 FROM staff_record r WHERE r.member_id=m.id AND r.organization_id=m.organization_id);"; cat union.sql; } | $P -At > union.txt
$P -c "CREATE INDEX IF NOT EXISTS ix_device_session_member ON device_session (organization_id, member_id)"
for n in 1 2; do { echo "$R"; cat bench2.sql; } | $P -At > idx$n.txt; done
