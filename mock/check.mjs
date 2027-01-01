// The rules of PortalStyleTests, run over the changed sheets: second rules, properties, dark blocks, contrast.
import fs from 'node:fs';
const names=fs.readdirSync('css').filter(f=>!['mock-only.css','legal.css'].includes(f));
const order=['fonts','boot','tokens','brands','base','controls','lists','dialogs','overview','crm','setup','people','files','layout'].map(n=>n+'.css');
const strip=s=>s.replace(/\/\*[\s\S]*?\*\//g,''); const css=order.map(f=>strip(fs.readFileSync('css/'+f,'utf8'))).join('\n');
const split=s=>{let d=0,o=[],b=0;for(let i=0;i<s.length;i++){if('([' .includes(s[i]))d++;if(')]'.includes(s[i]))d--;if(s[i]===','&&!d){o.push(s.slice(b,i).trim());b=i+1}}o.push(s.slice(b).trim());return o};
let rules=[],depth=0,start=0;for(let i=0;i<css.length;i++){if(css[i]==='{'){const sel=css.slice(start,i).split(/\s+/).filter(Boolean).join(' ');if(!depth&&sel[0]!=='@')rules.push([sel,css.slice(i+1,css.indexOf('}',i))]);depth++;start=i+1}else if(css[i]==='}'||css[i]===';'){if(css[i]==='}')depth--;start=i+1}}
const seen=new Map,sel=new Map;rules.forEach(([s,b],at)=>{sel.set(s,(sel.get(s)||0)+1);for(const x of split(s))for(const p of new Set(b.split(';').filter(d=>d.includes(':')).map(d=>d.slice(0,d.indexOf(':')).trim()))){const k=`${x} { ${p} }`;if(!seen.has(k))seen.set(k,new Set);seen.get(k).add(at)}});
console.log('braces',depth,'rules',rules.length);
console.log('second rules:',[...sel].filter(x=>x[1]>1).map(x=>x[0]),[...seen].filter(x=>x[1].size>1).map(x=>x[0]));
const def=new Set([...css.matchAll(/(--[\w-]+)\s*:/g)].map(m=>m[1])),use=new Set([...css.matchAll(/var\((--[\w-]+)/g)].map(m=>m[1]));
console.log('defined, not used:',[...def].filter(x=>!use.has(x)),'used, not defined:',[...use].filter(x=>!def.has(x)));
const words=new Set();const walk=d=>{for(const e of fs.readdirSync(d,{withFileTypes:true})){const p=d+'/'+e.name;if(e.isDirectory()){if(!['bin','obj','css'].includes(e.name))walk(p)}else if(/\.(razor|cs|js|html)$/.test(p))for(const w of fs.readFileSync(p,'utf8').match(/[\w-]+/g)||[])words.add(w)}};
walk('../repo/wasm/Nx.Web');const repoWords=new Set(words);for(const f of ['lib.mjs','pages.mjs','trials.mjs'])for(const w of fs.readFileSync(f,'utf8').match(/[\w-]+/g))words.add(w);
const cls=new Set([...css.matchAll(/([^{};]+)\{/g)].flatMap(m=>[...m[1].replace(/"[^"]*"/g,'').matchAll(/\.([a-zA-Z][\w-]*)/g)].map(x=>x[1])));
const comp=n=>n.includes('--')&&words.has(n.split('--')[0]+'--');
console.log('class nowhere:',[...cls].filter(n=>!words.has(n)&&!comp(n)));console.log('class new (only in the mock):',[...cls].filter(n=>!repoWords.has(n)&&!comp(n)).join(' '));
const t=strip(fs.readFileSync('css/tokens.css','utf8')),blk=o=>{const i=t.indexOf(o)+o.length;return Object.fromEntries([...t.slice(i,t.indexOf('}',i)).matchAll(/--([\w-]+):\s*([^;]+);/g)].map(m=>[m[1],m[2]]))};
const L=blk('\n:root {'),S=blk(':root:not([data-theme="light"]) {'),D=blk('\n:root[data-theme="dark"] {');console.log('dark blocks equal:',JSON.stringify(S)===JSON.stringify(D));
const lum=h=>{const c=[1,3,5].map(i=>parseInt(h.slice(i,i+2),16)/255).map(v=>v<=.03928?v/12.92:((v+.055)/1.055)**2.4);return .2126*c[0]+.7152*c[1]+.0722*c[2]},cr=(a,b)=>{const[x,y]=[lum(a),lum(b)].sort((p,q)=>q-p);return(x+.05)/(y+.05)};
const pairs=[['text-primary','surface-page',4.5],['text-primary','surface-1',4.5],['text-primary','state-hover',4.5],['text-secondary','surface-page',4.5],['text-secondary','surface-1',4.5],['text-secondary','surface-2',4.5],['text-secondary','state-hover',4.5],['link','surface-1',4.5],['link','surface-page',4.5],['link','accent-soft',4.5],['accent-contrast','accent',4.5],['accent-contrast','accent-hover',4.5],['surface-1','danger',4.5],['success','success-soft',4.5],['warning','warning-soft',4.5],['danger','danger-soft',4.5],['danger','surface-1',4.5],['info','info-soft',4.5],['hero-text','hero-bg',4.5],['hero-muted','hero-bg',4.5],['hero-text','hero-active',4.5],['control-border','surface-1',3],['control-border','surface-page',3],['control-border','accent-soft',3],['accent','surface-1',3],['accent','surface-page',3],['button-border','surface-1',0]];
const dk={...L,...D};for(const[a,b,m]of pairs){const x=cr(L[a],L[b]),y=cr(dk[a],dk[b]);console.log(`| ${a} | ${b} | ${x.toFixed(2)} | ${y.toFixed(2)} | ${m||'-'} |${m&&(x<m||y<m)?' FAIL':''}`)}
