import sys,re
sys.path.insert(0,'paging/measure')
M='paging/measure/'
exec(open(M+'gen.py').read().split("ex('people/now-first'")[0])
g=open(M+'gen.py').read(); exec(g[g.index("L=sql('AuditLogSql'"):g.index("SIX=")])
out=[]
# AfterId: entries directly newer, nearest first
newer=L.replace('a.id < $7','a.id > $7').replace('ORDER BY a.id DESC','ORDER BY a.id ASC')
MID="(SELECT id FROM audit_log WHERE organization_id=u('A') ORDER BY id DESC OFFSET 60000 LIMIT 1)"
for l,k in [('7d',{}),('all',{'_5':'NULL'}),('one-rare',{'_5':'NULL','_3':"'{5}'"}),('six',{'_5':'NULL','_3':"'{5,17,33,40,52,61}'"}),('no-staff-right',{'_5':'NULL','_13':'false','_16':'false'})]:
    ex('audit/newer/'+l,call(newer,au(**k,_7=MID)))
    ex('audit/count/'+l,call(cnt.replace(' LIMIT 10001',' ORDER BY a.created_at DESC LIMIT 10001'),au(**k)))
    ex('audit/count-target/'+l,call(cnt.replace(' LIMIT 10001',' ORDER BY a.created_at DESC LIMIT 10001'),au(**{**k,'_4':"u('Am7')"})))
RM=sql('RoomAdministrationSql','ListMembers')
rp=RM[:RM.index('AND ($4::uuid')]
ex('roommembers/page',call(rp+' ORDER BY rm.role DESC, m.name_search, rm.member_id LIMIT 51 OFFSET 4950',{1:"u('A')",2:"u('big')",3:"''"}))
ex('roommembers/count','SELECT count(*) FROM (SELECT 1 '+call(rp[rp.index('FROM room_member'):],{1:"u('A')",2:"u('big')",3:"''"})+' LIMIT 10001) x')
LM=sql('MemberSql','ListMembersForAdmin')
ex('accounts/100-ids',call(LM,{1:"u('A')",2:'now()',3:'100',4:"(SELECT array_agg(u('Am'||i)) FROM generate_series(1,100) i)"}))
# cursor form, 100 rows, department as a condition
dept=S.replace("AND {","").replace("AND (COALESCE($7::uuid, $8::uuid) IS NULL OR (r.name_folded","AND lower(nx_unaccent(r.department))='kho van' AND (COALESCE($7::uuid, $8::uuid) IS NULL OR (r.name_folded",1).replace("WHERE m.organization_id = $1 AND m.erased_at IS NULL AND $15::boolean","WHERE false AND m.organization_id = $1 AND m.erased_at IS NULL AND $15::boolean",1)
ex('people/cursor-100-department',call(dept,p(_12='101')))
