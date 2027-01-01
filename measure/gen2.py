# Two ways to make "last sign-in" cheap: one read of all sessions, or an index by member.
exec(open('gen.py').read().split("ex('people/now-first'")[0])
agg=page.replace("WITH matching AS","WITH seen AS MATERIALIZED (SELECT member_id, max(last_seen_at) AS at FROM device_session WHERE organization_id=$1 GROUP BY member_id), matching AS",1)
agg=agg.replace("(SELECT max(z.last_seen_at) FROM device_session z WHERE z.organization_id=$1 AND z.member_id=m.id)","(SELECT x.at FROM seen x WHERE x.member_id=m.id)")
joined=agg.replace("(SELECT x.at FROM seen x WHERE x.member_id=m.id)","sx.at").replace("AND m.id = r.member_id AND m.erased_at IS NULL","AND m.id = r.member_id AND m.erased_at IS NULL LEFT JOIN seen sx ON sx.member_id = m.id").replace("FROM member m\n             WHERE","FROM member m LEFT JOIN seen sx ON sx.member_id = m.id\n             WHERE")
import re
full=re.sub(r"\(SELECT max\(s\.last_seen_at\) FROM device_session s\s+WHERE s\.organization_id = \$1 AND s\.member_id = m\.id\)","sx.at",joined)
import sys
tag=sys.argv[1]
ex(f'people/{tag}/old-unseen30',call(S,p(_13='4')))
ex(f'people/{tag}/old-notyetin',call(S,p(_13='2')))
ex(f'people/{tag}/old-elevated',call(S,p(_13='7')))
ex(f'people/{tag}/sub-seen',call(page,p(_22='4950',_21='4')))
ex(f'people/{tag}/join-seen',call(full,p(_22='4950',_21='4')))
ex(f'people/{tag}/join-unseen30-seen',call(full,p(_13='4',_21='4')))
ex(f'people/{tag}/join-name',call(full,p(_22='4950')))
