# Resolves the const SQL strings of the repository into plain text, and adds the page forms proposed in design.md.
import re,pathlib,sys
root=pathlib.Path('/home/user/nx/server/Nx.Infrastructure/Persistence'); C={}
rx=re.compile(r'(?:class (\w+))|const string (\w+)\s*=\s*(?:(\$?)"""(.*?)"""|(\$?)"((?:[^"\\]|\\.)*)");',re.S)
for f in root.rglob('*.cs'):
    cls=None
    for m in rx.finditer(f.read_text()):
        if m[1]: cls=m[1]; continue
        C.setdefault((f.stem,m[2]),(m[4] if m[4] is not None else m[6]))
def get(name,cls):
    if '.' in name: c,n=name.rsplit('.',1); c=c.split('.')[-1]; c=cls if c=='Conditions' else c; return c,C[(c,n)]
    if (cls,name) in C: return cls,C[(cls,name)]
    hits=[(c,v) for (c,n),v in C.items() if n==name]
    hits=[h for h in hits if h[0] in ('SqlEnumValues','ChatSqlColumns')] or hits
    if len({v for _,v in hits})!=1: raise KeyError((name,cls,[h[0] for h in hits]))
    return hits[0]
    raise KeyError(name)
def res(name,cls):
    c,t=get(name,cls)
    return re.sub(r'\{([A-Za-z_][\w.]*)\}',lambda m:res(m[1],c),t)
def sql(cls,name): return res(name,cls).strip().rstrip(';')
