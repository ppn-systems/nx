import re
from resolve import sql,C
S=sql('StaffRecordSql','ListPeople')
legs=S[S.index('('):S.index('SELECT p.record_id')]          # both legs
rows=S[S.index('SELECT p.record_id'):]
first=legs[legs.index('(SELECT 0'):legs.index('UNION ALL')].strip(); second=legs[legs.index('(SELECT 1',legs.index('UNION ALL')):legs.index('ORDER BY sort_name')].strip()
SEEN="GREATEST(m.last_seen_at,(SELECT max(z.last_seen_at) FROM device_session z WHERE z.organization_id=$1 AND z.member_id=m.id))"
def leg(t,dep,start):
    t=re.sub(r'AND \(COALESCE\(\$7.*?(?=ORDER BY)','AND ($23::text IS NULL OR %s = lower(nx_unaccent($23))) AND ($24::uuid IS NULL OR EXISTS (SELECT 1 FROM member_role q WHERE q.organization_id=$1 AND q.member_id=m.id AND q.role_id=$24 AND (q.expires_at IS NULL OR q.expires_at>$14)))\n'%('lower(nx_unaccent(r.department))' if 'NULL::' not in dep else "''"),t,flags=re.S)
    t=re.sub(r'ORDER BY [^)]*?LIMIT \$12\)$',')',t,flags=re.S)
    return t.replace('\n             FROM',f",\n CASE WHEN $21::int=2 THEN {dep} END AS dep, CASE WHEN $21::int=3 THEN {start} END AS started, CASE WHEN $21::int=4 THEN {SEEN} END AS seen\n             FROM",1)
a=leg(first,"NULLIF(lower(nx_unaccent(r.department)),'')",'r.start_date'); b=leg(second,'NULL::text','NULL::date')
page=f"""WITH matching AS MATERIALIZED ({a} UNION ALL {b}),
page AS (SELECT * FROM matching ORDER BY dep NULLS LAST, started DESC NULLS LAST, seen DESC NULLS LAST, sort_name, sort_id, leg LIMIT $12 OFFSET $22::int)
{rows.replace('SELECT p.record_id','SELECT (SELECT count(*) FROM matching), p.record_id')}"""
def call(s,args):  # literal form: custom plan, as the first runs of a prepared statement
    return re.sub(r'\$(\d+)',lambda m:'('+args[int(m[1])]+')',s)
def ex(label,s): print(f"\\echo {label}\nEXPLAIN (ANALYZE, TIMING OFF, SUMMARY ON, COSTS OFF, BUFFERS OFF) {s};\n" )
P={1:"u('A')",2:"''",3:'false',4:'current_date',5:'false',6:"''",7:'NULL',8:'NULL',9:'false',10:'0',11:'false',12:'51',13:'0',14:'now()',15:'true',16:'false',17:'true',18:'NULL',19:'NULL',20:'200',21:'1',22:'0',23:'NULL',24:'NULL'}
def p(**k): return {**P,**{int(a[1:]):b for a,b in k.items()}}
ex('people/now-first',call(S,P)); ex('people/now-cursor-end',call(S,p(_6="'vu'",_7="u('p1')")))
ex('people/page1',call(page,P)); ex('people/page100',call(page,p(_22='4950')))
ex('people/page100-dept',call(page,p(_22='4950',_21='2'))); ex('people/page100-start',call(page,p(_22='4950',_21='3'))); ex('people/page100-seen',call(page,p(_22='4950',_21='4')))
ex('people/missing-page1',call(page,p(_9='true'))); ex('people/unseen30-seen',call(page,p(_13='4',_21='4'))); ex('people/expiring',call(page,p(_10='30')))
ex('people/dept-filter',call(page,p(_23="'Kho vận'"))); ex('people/role-filter',call(page,p(_24="u('r3')"))); ex('people/search-none',call(page,p(_2="'zzzz'")))
ex('people/departments',"SELECT department,count(*) FROM staff_record WHERE organization_id=u('A') AND department<>'' AND (leaving_date<=current_date) IS NOT TRUE GROUP BY department ORDER BY 2 DESC LIMIT 200")
# the book: page form adds OFFSET $19 outside and +$19 inside
def book(n):
    s=sql('CustomerBookSql',n); i=s.rindex('LIMIT $15'); head=s[:i].replace('LIMIT $15','LIMIT $15 + $19'); return head+'LIMIT $15 OFFSET $19'+s[i+9:]
B={1:"u('A')",2:"u('Am7')",3:'false',4:'NULL',5:"NULL",6:'NULL',7:'NULL',8:'NULL',9:'false',10:'NULL',11:'NULL',12:'NULL',13:'NULL',14:'NULL',15:'51',16:'NULL',17:'false',18:'NULL',19:'0'}
def q(**k): return {**B,**{int(a[1:]):b for a,b in k.items()}}
for n in ['ByLastMessage','ByNameUp','ByNameDown','ByAddedDown','ByLastPurchaseDown','ByLastPurchaseUp','ByTimesBoughtDown','ByTimesBoughtUp']:
    ex(f'book/{n}/p1',call(book(n),B)); ex(f'book/{n}/p200',call(book(n),q(_19='9950')))
ex('book/restricted/p1',call(book('ByLastMessage'),q(_3='true'))); ex('book/restricted/p200',call(book('ByLastMessage'),q(_3='true',_19='9950')))
c=sql('CustomerBookSql','Count')
for l,k in [('all',{}),('restricted',{'_3':'true'}),('search',{'_4':"'lan'"}),('search-none',{'_4':"'zzzz'"}),('search-none-restricted',{'_3':'true','_4':"'zzzz'"}),('assignee',{'_8':"u('Am7')"}),('unassigned',{'_9':'true'}),('bought',{'_12':'true'}),('never',{'_12':'false'})]:
    ex(f'book/count1000/{l}',call(c,q(**k,_15='1001'))); ex(f'book/count10000/{l}',call(c,q(**k,_15='10001')))
ex('book/search-none/p1',call(book('ByNameUp'),q(_4="'zzzz'")))
# rooms
R=sql('RoomAdministrationSql','ListRooms'); A={1:"u('A')",2:'NULL',3:"''",4:'false',5:'false',6:"now()-interval '30 days'",7:'false',8:'NULL',9:'51'}
ex('rooms/now',call(R,A))
def rooms(order,off,**k):
    s=R; i=s.index("AND ($8::uuid"); j=s.rindex('ORDER BY'); return call(s[:i]+f'ORDER BY {order} LIMIT 51 OFFSET {off}',{**A,**{int(a[1:]):b for a,b in k.items()}})
N="lower(nx_unaccent(coalesce(r.name, ''))), r.id"
def rcount(**k):
    s=R; i=s.index("AND ($8::uuid"); return 'SELECT count(*) FROM ('+call('SELECT 1 '+s[s.index('FROM room r'):i],{**A,**{int(a[1:]):b for a,b in k.items()}})+'LIMIT 10001) x'
ex('rooms/p40',rooms(N,1950)); ex('rooms/activity-p1',rooms('activity.at DESC, r.id',0)); ex('rooms/members-p1',rooms('r.member_count DESC, '+N,0)); ex('rooms/count',rcount()); ex('rooms/count-noowner-quiet',rcount(_4='true',_5='true'))
# audit
L=sql('AuditLogSql','ListAuditLog').replace('($3::smallint = 0 OR a.action = $3)','($3::smallint[] IS NULL OR a.action = ANY($3))')
U={1:"u('A')",2:'NULL',3:'NULL',4:'NULL',5:"now()-interval '7 days'",6:'NULL',7:'NULL',8:'51',9:'1',10:'2',11:'3',12:'4',13:'true',14:'14',15:'60',16:'true'}
def au(**k): return {**U,**{int(a[1:]):b for a,b in k.items()}}
cnt='SELECT count(*) FROM (SELECT 1 '+L[L.index('FROM audit_log a'):L.index('ORDER BY a.id')]+' LIMIT 10001) x'
cnt=re.sub(r'LEFT JOIN member actor.*?(?=WHERE)','',cnt,flags=re.S)
SIX="'{5,17,33,40,52,61}'"
for l,k in [('7d',{}),('all',{'_5':'NULL'}),('six-all',{'_5':'NULL','_3':SIX}),('six-7d',{'_3':SIX}),('six-none-all',{'_5':'NULL','_3':"'{200,201,202}'"}),('actor-all',{'_5':'NULL','_2':"u('Am7')"}),('actor-six',{'_5':'NULL','_2':"u('Am7')",'_3':SIX})]:
    ex(f'audit/count-by-time/{l}',call(cnt.replace(' LIMIT 10001',' ORDER BY a.created_at DESC LIMIT 10001'),au(**k)))
    ex(f'audit/page/{l}',call(L,au(**k))); ex(f'audit/count/{l}',call(cnt,au(**k)))

fast="""WITH p AS MATERIALIZED (SELECT r.id FROM room r WHERE r.organization_id=u('A') AND r.kind<>1 AND r.archived_at IS NULL ORDER BY lower(nx_unaccent(coalesce(r.name, ''))), r.id LIMIT 51 OFFSET 1950) """
i=R.index("AND ($8::uuid")
ex('rooms/p40-ids-first',fast+call(R[:i]+' AND r.id IN (SELECT id FROM p) ORDER BY '+N,A))
ex('rooms/count-plain',"SELECT count(*) FROM (SELECT 1 FROM room r WHERE r.organization_id=u('A') AND r.kind<>1 AND r.archived_at IS NULL LIMIT 10001) x")
W="SELECT m.id FROM member m WHERE m.organization_id=u('A') AND m.status=2 AND m.erased_at IS NULL AND (m.name_search,m.id)>('le',u('Am1')) ORDER BY m.name_search,m.id LIMIT 201"
ex('people/app-member-search-without-index',W)
