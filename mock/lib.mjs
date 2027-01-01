export const esc = s => String(s).replace(/&/g,'&amp;').replace(/</g,'&lt;');
export const ini = n => { const w = n.replace(/[()]/g,'').split(' '); return (w.length>1?w[0][0]:'') + w.at(-1)[0]; };
export const face = (n, lg) => `<span class="avatar portrait${lg?' portrait--lg':''}" aria-hidden="true">${ini(n)}</span>`;
export const badge = (t, k='neutral') => `<span class="badge badge--${k}">${t}</span>`;
export const more = (l='Thao tác khác') => `<button type="button" class="btn btn--secondary btn--icon menu__trigger" aria-label="${l}"><span class="menu__trigger-icon" aria-hidden="true"></span></button>`;
export const btn = (t, k='secondary', x='') => `<button type="button" class="btn btn--${k}" ${x}>${t}</button>`;
export const sw = c => `<span class="swatch swatch--${c}" aria-hidden="true"></span>`;
export const tag = (t,c) => `<span class="badge badge--neutral tag-chip">${sw(c)}${t}</span>`;
export const filterBtn = (n=0, id='filter') => `<button type="button" id="${id}" class="btn btn--secondary" aria-expanded="false" aria-haspopup="dialog"><span class="btn__glyph btn__glyph--filter" aria-hidden="true"></span>Lọc${n?`<span class="filter-count">${n}</span>`:''}</button>`;
export const search = (label, ph, val='', x='') => `<div class="field field--search"><label class="field__label" for="q">${label}</label><div class="search"><input id="q" type="search" placeholder="${ph}" value="${val}" autocomplete="off"></div>${x}</div>`;
export const sel = (label, opts, set=false) => `<select aria-label="${label}"${set?' class="is-set"':''}>${opts.map(o=>`<option>${o}</option>`).join('')}</select>`;
export const quick = (...s) => `<div class="toolbar__quick">${s.join('')}</div>`;
export const toolbar = (...x) => `<div class="toolbar" role="search">${x.join('')}</div>`;
export const chips = l => `<div class="chips">${l.map(c=>`<button type="button" class="chip" aria-label="Bỏ lọc ${c}"><span>${c}</span><span class="chip__cross" aria-hidden="true">×</span></button>`).join('')}<button type="button" class="btn btn--link btn--sm">Xóa lọc</button></div>`;
export const head = (t, {count='', actions='', note=''}={}) => `<div class="page-header"><h1>${t}</h1>${count?`<span class="page-header__count" role="status">${count}</span>`:''}${actions?`<div class="page-header__actions">${actions}</div>`:''}${note?`<p class="page-header__note">${note}</p>`:''}</div>`;
export const fact = (k,v) => `<div><dt>${k}</dt><dd${v==='Chưa nhập'?' class="is-empty"':''}>${v}</dd></div>`;
export const fold = (t, body, {count='', actions='', open=true, summary=''}={}) => `<section class="card fold stack"><div class="card__head"><h2><button type="button" class="fold__toggle" aria-expanded="${open}"><span class="fold__arrow" aria-hidden="true"></span><span>${t}</span></button></h2>${count?`<span class="fold__count">${count}</span>`:''}${!open&&summary?`<span class="fold__summary">${summary}</span>`:''}${actions?`<div class="cluster fold__actions">${actions}</div>`:''}</div>${open?`<div class="fold__body">${body}</div>`:''}</section>`;

const AREAS = [
 ['overview','Tổng quan',[['overview','Tổng quan']]],
 ['crm','Khách',[['customers','Khách hàng'],['tasks','Việc cần làm'],['statistics','Số liệu'],['deal-stages','Bước bán hàng']]],
 ['people','Nhân sự',[['members','Nhân viên'],['staff-reminders','Việc cần nhắc',4],['roles','Vai trò'],['units','Nhóm nhân viên']],4],
 ['channels','Kênh',[['channels','Tài khoản kênh',3],['availability','Trực nhận khách'],['tags','Thẻ khách hàng'],['quick-replies','Trả lời nhanh'],['proxies','Proxy']],3],
 ['organization','Tổ chức',[['settings','Cài đặt'],['announcements','Thông báo'],['rooms','Nhóm chat'],['storage','Dung lượng'],['files','Thư viện tệp']]],
 ['oversight','Nhật ký',[['audit','Nhật ký hoạt động'],['data-requests','Dữ liệu cá nhân']]],
];
const sheets = ['fonts','boot','tokens','brands','base','controls','lists','dialogs','overview','crm','setup','people','files','layout'];
export const trial = { only: null, company: 'Công ty Cổ phần Thương mại Hòa Minh', user: 'Nguyễn Hoàng Minh', alerts: 7, words: 'mục cần xem', say: x => x, lang: 'vi', brand: '' };
export const doc = (title, theme, body) => `<!DOCTYPE html>
<html lang="${trial.lang}" data-theme="${theme}"${trial.brand?` data-brand="${trial.brand}"`:''}><head><meta charset="utf-8"><meta name="viewport" content="width=device-width, initial-scale=1"><title>${title}</title>
${sheets.map(s=>`<link rel="stylesheet" href="css/${s}.css">`).join('\n')}
</head><body><div id="app">${body}</div></body></html>`;
export function frame(path, main, {detail=false, named=true, over=''}={}) {
  const cur = AREAS.find(a=>a[2].some(p=>p[0]===path));
  const shown = trial.only ? AREAS.filter(a=>trial.only.includes(a[0])) : AREAS;
  const areas = shown.map(a=>{ const on=a===cur; const one=a[2].length===1;
    return `<div class="area-group"><a class="area area--${a[0]}" href="#"${on?` aria-current="${one?'page':'true'}"`:''}><span class="area__glyph" aria-hidden="true"><span class="area__icon"></span></span><span>${a[1]}</span>${a[3]&&!(on)?`<span class="nav__badge">${a[3]}</span>`:a[3]?`<span class="nav__badge nav__badge--folded">${a[3]}</span>`:''}</a>${on&&!one?`<div class="area-pages">${a[2].map(p=>`<a href="#"${p[0]===path?' aria-current="page"':''}>${p[1]}${p[2]?`<span class="nav__badge">${p[2]}</span>`:''}</a>`).join('')}</div>`:''}</div>`; }).join('');
  const strip = cur[2].length>1 ? `<nav class="strip" aria-label="${cur[1]}">${cur[2].map(p=>`<a href="#"${p[0]===path?' aria-current="page"':''}>${p[1]}${p[2]?`<span class="nav__badge">${p[2]}</span>`:''}</a>`).join('')}</nav>`:'';
  return `<div class="shell${shown.length>1?' shell--tabbed':''}"><header class="nav"><a class="brand" href="#"><img class="brand-mark brand-mark--sm" src="img/logo.png" alt="" width="40" height="40"><span class="brand__name" title="${trial.company}">${trial.company}</span></a>
${shown.length>1?`<nav class="areas" aria-label="Mục">${areas}</nav>`:''}${strip}
${trial.alerts&&path!=='overview'?`<div class="alerts"><button type="button" class="btn alerts__button" aria-label="${trial.alerts} ${trial.words}"><span class="btn__glyph btn__glyph--bell" aria-hidden="true"></span><span>${trial.alerts}<span class="alerts__words">&nbsp;${trial.words}</span></span></button></div>`:''}
<div class="account"><button type="button" class="account__trigger"><span class="avatar" aria-hidden="true">${ini(trial.user)}</span><span class="account__name">${trial.user}</span></button></div></header>
<main class="content${named&&cur[2].length>1?' content--named':''}${detail?' content--detail':''}">${main}</main></div>${over}`;
}
