import sys,re
sys.path.insert(0,'paging/measure')
M='paging/measure/'
exec(open(M+'gen.py').read().split("ex('people/now-first'")[0])
def rowsq(order,off,broken=False):
    s=call(page,p(_21=str(order),_22=off,_12='50'))
    s=s.replace('sort_name, sort_id, leg LIMIT','leg LIMIT' if broken else 'sort_name, sort_id, leg LIMIT')
    return s
for o in (1,2,3,4):
  for broken in (False,True):
    if o==4: continue
    q=rowsq(o,'g.n*50',broken)
    q=q[:q.index('SELECT (SELECT count')] + 'SELECT record_id, member_id FROM page'
    print(f"SELECT 'order {o} broken={broken}', count(*), count(DISTINCT (x.record_id,x.member_id)) FROM generate_series(0,124) g(n) CROSS JOIN LATERAL ({q}) x;")
