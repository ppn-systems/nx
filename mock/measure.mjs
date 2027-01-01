// Runs inside the page. Returns the faults of what is on screen.
export function measurePage({ phone }) {
    const vw = document.documentElement.clientWidth;
    const top = document.querySelector('[aria-modal="true"]');
    const root = top ?? document.body;
    const scope = top ? 'dialog' : 'page';
    const style = e => getComputedStyle(e);
    const hiddenText = e => e.closest('.visually-hidden, .sr-only, [hidden], [aria-hidden="true"]') !== null;
    const seen = e => { const r = e.getBoundingClientRect(); return r.width > 2 && r.height > 2 && e.checkVisibility({ opacityProperty: true, visibilityProperty: true }) && r.right > 0 && r.left < vw; };
    const name = e => {
        const own = n => n.tagName.toLowerCase() + (n.id && !/[0-9a-f]{8}-/.test(n.id) ? `#${n.id}` : '') + [...n.classList].slice(0, 3).map(c => `.${c}`).join('');
        const text = (e.getAttribute('aria-label') ?? e.innerText ?? e.getAttribute('placeholder') ?? '').trim().replace(/\s+/g, ' ').slice(0, 40);
        const p = e.parentElement; return `${p && p !== document.body && !e.id ? own(p) + ' > ' : ''}${own(e)}${text ? ` "${text}"` : ''}`;
    };
    const box = e => { const r = e.getBoundingClientRect(); return { left: r.left, right: r.right, top: r.top + scrollY, bottom: r.bottom + scrollY, width: r.width, height: r.height }; };
    const round = n => Math.round(n * 10) / 10;
    const paint = document.createElement('canvas').getContext('2d', { willReadFrequently: true });
    const colours = new Map();
    const rgba = c => { if (!colours.has(c)) { paint.clearRect(0, 0, 1, 1); paint.fillStyle = '#000'; paint.fillStyle = c; paint.fillRect(0, 0, 1, 1); const d = paint.getImageData(0, 0, 1, 1).data; colours.set(c, [d[0], d[1], d[2], d[3] / 255]); } return colours.get(c); };
    const unique = (list, key) => { const m = new Map(); for (const x of list) { const k = key(x); if (m.has(k)) { m.get(k).times++; } else { m.set(k, { ...x, times: 1 }); } } return [...m.values()]; };

    // ---- Controls in one row
    const controls = [...root.querySelectorAll('button, a.btn, select, textarea, input:not([type=checkbox], [type=radio], [type=hidden], [type=file]), summary.btn, .segmented')].filter(e => seen(e) && !e.parentElement.closest('.segmented, .menu, .search__found'));
    const rows = [];
    controls.forEach((a, i) => {
        const ra = box(a); let best = null;
        for (const b of controls) {
            if (a === b) { continue; }
            const rb = box(b); const gap = rb.left - ra.right;
            if (gap < -1 || gap > 320 || (best && gap >= best.gap)) { continue; }
            let common = a.parentElement; while (!common.contains(b)) { common = common.parentElement; }
            const branch = (c, e) => { let n = e; while (n.parentElement !== common) { n = n.parentElement; } return n; };
            if (['BODY', 'MAIN', 'TR', 'TBODY', 'TABLE', 'THEAD'].includes(common.tagName) || common.matches('.areas, .strip, .nav, .shell, .board, .menu, .record')) { continue; }
            const wa = box(branch(common, a)), wb = box(branch(common, b));
            const overlap = Math.min(wa.bottom, wb.bottom) - Math.max(wa.top, wb.top);
            if (overlap < Math.min(wa.height, wb.height) * 0.5 || Math.min(wa.height, wb.height) > 160 || wb.left < wa.right - 1) { continue; }
            best = { b, rb, gap, common };
        }
        if (!best) { return; }
        const { b, rb, gap, common } = best;
        const d = { top: round(rb.top - ra.top), bottom: round(rb.bottom - ra.bottom), height: round(rb.height - ra.height) };
        if (Math.abs(d.top) > 1 || Math.abs(d.bottom) > 1 || Math.abs(d.height) > 1) {
            // Centres that agree and differing heights are a smaller fault than a button at the height of a label.
            const centre = round((rb.top + rb.bottom - ra.top - ra.bottom) / 2);
            rows.push({ first: name(a), second: name(b), inside: name(common).split(' "')[0], firstBox: [round(ra.top), round(ra.bottom), round(ra.height)], secondBox: [round(rb.top), round(rb.bottom), round(rb.height)], top: d.top, bottom: d.bottom, height: d.height, centre, gap: round(gap), kind: Math.abs(centre) > 1 ? 'not in line' : 'different height' });
        }
    });

    // ---- Gaps between blocks, by what is painted
    const scale = ['1', '2', '3', '4', '5', '6', '7'].map(n => parseFloat(style(document.documentElement).getPropertyValue(`--space-${n}`)) * (style(document.documentElement).getPropertyValue(`--space-${n}`).includes('rem') ? 16 : 1)).filter(n => n > 0);
    const isBox = e => { const c = style(e); return rgba(c.backgroundColor)[3] > 0.02 || c.boxShadow !== 'none' || ['Top', 'Left', 'Bottom', 'Right'].filter(s => parseFloat(c[`border${s}Width`]) > 0 && rgba(c[`border${s}Color`])[3] > 0.02).length >= 3; };
    const painted = new Map();
    const paintedBox = e => {
        if (painted.has(e)) { return painted.get(e); }
        let r = null; const add = x => { if (x && x.width > 0 && x.height > 0) { r = r ? { left: Math.min(r.left, x.left), right: Math.max(r.right, x.right), top: Math.min(r.top, x.top), bottom: Math.max(r.bottom, x.bottom) } : { left: x.left, right: x.right, top: x.top, bottom: x.bottom }; r.width = r.right - r.left; r.height = r.bottom - r.top; } };
        if (e.nodeType === 3) { if (e.data.trim()) { const g = document.createRange(); g.selectNodeContents(e); const q = g.getBoundingClientRect(); add({ left: q.left, right: q.right, top: q.top + scrollY, bottom: q.bottom + scrollY, width: q.width, height: q.height }); } }
        else if (e.nodeType === 1 && seen(e) && style(e).position !== 'fixed' && !e.matches('.visually-hidden, .sr-only')) {
            if (isBox(e) || ['INPUT', 'SELECT', 'TEXTAREA', 'BUTTON', 'IMG', 'CANVAS', 'SVG', 'PROGRESS'].includes(e.tagName)) { add(box(e)); } else { for (const c of e.childNodes) { add(paintedBox(c)); } }
        }
        painted.set(e, r); return r;
    };
    const gaps = []; const values = new Map();
    const weighty = e => isBox(e) || e.matches('button, input, select, textarea, table, fieldset, details, section, form, ul, ol, dl, h1, h2, h3, header, nav, .field, .toolbar, .notice, .card, .tabs, .chips') || e.querySelector('button, input, select, table, h2, h3') !== null;
    for (const parent of [...(top ?? document.querySelector('main') ?? root).querySelectorAll('*'), top ?? document.querySelector('main') ?? root]) {
        if (parent.matches('table, table *, ul.nav *, .segmented, .tabs, .strip, select, .menu, .menu *, svg *, button, button *, .board, .activity *, dl, dl *') || !seen(parent)) { continue; }
        const kids = [...parent.children].filter(c => paintedBox(c) && !['absolute', 'fixed'].includes(style(c).position));
        for (let i = 1; i < kids.length; i++) {
            const a = kids[i - 1], b = kids[i]; const ra = paintedBox(a), rb = paintedBox(b);
            const side = Math.min(ra.bottom, rb.bottom) - Math.max(ra.top, rb.top) > Math.min(ra.height, rb.height) * 0.5;
            const gap = round(side ? rb.left - ra.right : rb.top - ra.bottom);
            if (gap < -0.5 || gap > 64 || !weighty(a) || !weighty(b)) { continue; }
            if (!side && Math.min(ra.right, rb.right) - Math.max(ra.left, rb.left) < 8) { continue; }
            values.set(Math.round(gap), (values.get(Math.round(gap)) ?? 0) + 1);
            const on = scale.some(s => Math.abs(s - gap) < 0.6);
            if (gap < 7.5 || !on) { gaps.push({ first: name(a), second: name(b), inside: name(parent).split(' "')[0], gap, direction: side ? 'across' : 'down', kind: gap < 7.5 ? 'too close' : 'not on the scale' }); }
        }
    }

    // ---- Text cut off
    const cut = [...root.querySelectorAll('*')].filter(e => seen(e) && !e.matches('input, select, textarea, canvas, .visually-hidden, .sr-only') && !hiddenText(e) && e.innerText?.trim()).filter(e => { const c = style(e); return (c.overflowX !== 'visible' && c.overflowX !== 'auto' && c.overflowX !== 'scroll' && e.scrollWidth > e.clientWidth + 1) || (['hidden', 'clip'].includes(c.overflowY) && e.scrollHeight > e.clientHeight + 2 && c.webkitLineClamp !== 'none'); }).map(e => ({ what: name(e), text: e.innerText.trim().slice(0, 90), shown: e.clientWidth, needed: e.scrollWidth, hasTitle: e.title !== '' || e.closest('[title]') !== null }));
    // ---- Sideways
    const scrollers = [...root.querySelectorAll('*')].filter(e => seen(e) && ['auto', 'scroll'].includes(style(e).overflowX) && e.scrollWidth > e.clientWidth + 1).map(e => ({ what: name(e).split(' "')[0], shown: e.clientWidth, needed: e.scrollWidth }));
    const pageSideways = document.documentElement.scrollWidth - vw;
    // ---- Targets
    const min = phone ? 44 : 32;
    const small = [...root.querySelectorAll('button, a[href], select, summary, input:not([type=hidden], [type=file]), [role=button]')].filter(seen).map(e => {
        const label = e.matches('[type=checkbox], [type=radio]') ? e.closest('label') ?? document.querySelector(`label[for="${CSS.escape(e.id)}"]`) : null;
        const r = box(label && seen(label) ? label : e);
        const inText = e.tagName === 'A' && style(e).display === 'inline' && (e.closest('p, li, td')?.innerText.trim().length ?? 0) > e.innerText.trim().length + 3;
        return { what: name(e), width: round(r.width), height: round(r.height), inText };
    }).filter(t => t.height < min - 0.5 || t.width < min - 0.5);
    // ---- Contrast, fonts
    const lum = c => { const f = c.slice(0, 3).map(v => { v /= 255; return v <= 0.03928 ? v / 12.92 : ((v + 0.055) / 1.055) ** 2.4; }); return 0.2126 * f[0] + 0.7152 * f[1] + 0.0722 * f[2]; };
    const over = (a, b) => [0, 1, 2].map(i => a[i] * a[3] + b[i] * (1 - a[3])).concat(1);
    const ground = e => { const chain = []; for (let n = e; n; n = n.parentElement) { const c = rgba(style(n).backgroundColor); if (style(n).backgroundImage !== 'none') { return null; } if (c[3] > 0) { chain.push(c); if (c[3] > 0.99) { break; } } } return chain.reverse().reduce((b, c) => over(c, b), rgba(style(document.documentElement).backgroundColor)[3] ? rgba(style(document.documentElement).backgroundColor) : [255, 255, 255, 1]); };
    const faint = []; const fonts = new Map();
    const walk = document.createTreeWalker(root, NodeFilter.SHOW_TEXT);
    while (walk.nextNode()) {
        const t = walk.currentNode, e = t.parentElement;
        if (!t.data.trim() || !e || !seen(e) || e.matches('option, .visually-hidden, .sr-only, canvas')) { continue; }
        const c = style(e); const size = round(parseFloat(c.fontSize)); fonts.set(size, (fonts.get(size) ?? 0) + 1);
        if (e.closest(':disabled, [aria-disabled="true"], [aria-hidden="true"]')) { continue; }
        const b = ground(e); if (!b) { continue; }
        let opacity = 1; for (let n = e; n; n = n.parentElement) { opacity *= parseFloat(style(n).opacity); }
        const f = rgba(c.color); const front = over([f[0], f[1], f[2], f[3] * opacity], b); const [x, y] = [lum(front), lum(b)].sort((p, q) => q - p); const ratio = (x + 0.05) / (y + 0.05);
        if (ratio < 4.495) { faint.push({ what: name(e), ratio: Math.round(ratio * 100) / 100, size, colour: front.slice(0, 3).map(Math.round).join(','), ground: b.slice(0, 3).map(Math.round).join(',') }); }
    }
    for (const e of root.querySelectorAll('input, select, textarea')) { if (seen(e)) { const z = round(parseFloat(style(e).fontSize)); fonts.set(z, (fonts.get(z) ?? 0) + 1); } }
    // ---- Buttons
    const heights = new Map(), pads = new Map(), radii = new Map();
    for (const e of root.querySelectorAll('button, a.btn')) { if (seen(e)) { const c = style(e); const h = round(box(e).height); heights.set(h, (heights.get(h) ?? 0) + 1); const p = `${c.paddingTop} ${c.paddingRight} ${c.paddingBottom} ${c.paddingLeft}`; pads.set(p, (pads.get(p) ?? 0) + 1); radii.set(c.borderTopLeftRadius, (radii.get(c.borderTopLeftRadius) ?? 0) + 1); } }
    const first = [...document.querySelectorAll('main tbody tr, main .crm-card, main [data-card], main .task-row, main .activity li, main .stat, main .announcement, main article')].filter(seen).map(e => box(e).top).sort((a, b) => a - b)[0];
    const table = m => Object.fromEntries([...m].sort((a, b) => Number(a[0]) - Number(b[0]) || 0));
    return {
        scope, pageHeight: document.documentElement.scrollHeight, firstDataRowTop: top || first === undefined ? null : Math.round(first),
        rowMisaligned: unique(rows, r => `${r.first.replace(/".*/, '')}|${r.second.replace(/".*/, '')}|${r.top}|${r.bottom}`),
        gaps: unique(gaps, g => `${g.inside}|${g.first.replace(/".*/, '')}|${g.second.replace(/".*/, '')}|${g.gap}`), gapValues: table(values), spaceScale: scale,
        textCut: unique(cut, c => c.what.replace(/".*/, '')), sidewaysScroll: pageSideways > 0 ? pageSideways : 0, innerSidewaysScroll: scrollers,
        smallTargets: unique(small, t => `${t.what.replace(/ ".*/, '')}|${t.height}`), lowContrast: unique(faint, f => `${f.what.replace(/ ".*/, '')}|${f.ratio}`),
        fontSizes: table(fonts), buttonHeights: table(heights), buttonPaddings: table(pads), buttonRadii: table(radii),
    };
}
