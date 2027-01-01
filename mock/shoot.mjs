// node shoot.mjs name:width:theme ...   pictures, alignment and contrast. Served with the portal's own CSP.
import http from 'http'; import fs from 'fs'; import path from 'path'; import {createRequire} from 'module'; import {measurePage} from '../measure.mjs';
const pw=createRequire(import.meta.url)('playwright');
const T={html:'text/html; charset=utf-8',css:'text/css',svg:'image/svg+xml',png:'image/png',woff2:'font/woff2'};
const srv=http.createServer((q,r)=>{const f=path.join(import.meta.dirname,decodeURI(q.url.split('?')[0]));if(!fs.existsSync(f)){r.writeHead(404);return r.end()}r.writeHead(200,{'content-type':T[f.split('.').pop()]??'text/plain','content-security-policy':"default-src 'self'; script-src 'self'; style-src 'self'; img-src 'self' data:; object-src 'none'"});r.end(fs.readFileSync(f))});
await new Promise(r=>srv.listen(0,r)); const b=await pw.chromium.launch(); const out={};
for (const a of process.argv.slice(2)) { const [n,w,t,full='full']=a.split(':'); const phone=+w<900;
 const c=await b.newContext({viewport:{width:+w,height:phone?844:900},hasTouch:phone,isMobile:phone,bypassCSP:false}); const pg=await c.newPage(); const bad=[];
 pg.on('console',m=>{if(m.type()==='error')bad.push(m.text())}); pg.on('response',r=>{if(r.status()>=400)bad.push(r.status()+' '+r.url())});
 await pg.goto(`http://localhost:${srv.address().port}/${n}${t==='dark'?'-dark':''}.html`); await pg.evaluate(()=>document.fonts.ready); await pg.evaluate(()=>{for(const s of document.querySelectorAll('.strip')){const c=s.querySelector('[aria-current]');if(c)s.scrollLeft=c.offsetLeft-s.clientWidth/2+c.offsetWidth/2;}}); await pg.waitForTimeout(120);
 if(full==='full'&&!phone){const h=await pg.evaluate(()=>document.documentElement.scrollHeight);await pg.setViewportSize({width:+w,height:Math.max(h,900)});}
 await pg.screenshot({path:`${n}-${w}-${t}.png`,fullPage:full==='full'&&!phone});
 if(full==='full'&&phone){const h=await pg.evaluate(()=>document.documentElement.scrollHeight);await pg.setViewportSize({width:+w,height:Math.max(h,844)});await pg.screenshot({path:`${n}-${w}-${t}.png`});await pg.setViewportSize({width:+w,height:844});}
 let m; try { m=await pg.evaluate(`(${measurePage.toString()})({phone:${phone}})`);} catch(e){bad.push(String(e));m={}}
 out[`${n}-${w}-${t}`]={bad,...m}; const s=x=>(x??[]).length;
 console.log(`${n}-${w}-${t}: h ${m.pageHeight} first ${m.firstDataRowTop} misaligned ${s(m.rowMisaligned)} cut ${s(m.textCut?.filter(x=>!x.hasTitle))} sideways ${m.sidewaysScroll} contrast ${s(m.lowContrast)} small ${s(m.smallTargets?.filter(x=>!x.inText))}`,bad.join(' | '));
 for (const r of m.rowMisaligned??[]) console.log('   ROW',r.first,'|',r.second,r.top,r.bottom,r.height,r.kind);
 for (const r of (m.textCut??[]).filter(x=>!x.hasTitle)) console.log('   CUT',r.what,r.shown,r.needed);
 for (const r of m.lowContrast??[]) console.log('   FAINT',r.what,r.ratio);
 if (process.env.V) { for (const r of m.gaps??[]) console.log('   GAP',r.gap,r.direction,r.first,'|',r.second); for (const r of (m.smallTargets??[]).filter(x=>!x.inText)) console.log('   SMALL',r.what,r.width,r.height); }
 await c.close(); }
await b.close(); srv.close(); fs.writeFileSync('measure-mock.json',JSON.stringify(out));
