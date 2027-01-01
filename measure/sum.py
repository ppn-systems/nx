import re,statistics
d={}
for n in (1,2,3):
    k=None
    for l in open(f'out{n}.txt'):
        l=l.rstrip()
        if re.match(r'^(people|book|rooms|audit)/',l): k=l
        m=re.search(r'Execution Time: ([\d.]+)',l)
        if m and k: d.setdefault(k,[]).append(float(m[1]))
        if 'ERROR' in l: print(k,l)
for k,v in d.items(): print(f'{k:36s}{statistics.median(v):9.1f} ms')
