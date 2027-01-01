import re,sys
def edit(f,pairs):
    p='css/'+f; s=open(p).read()
    for a,b in pairs:
        if s.count(a)<1: sys.exit(f'{f}: not found: {a[:90]}')
        s=s.replace(a,b,1)
    open(p,'w').write(s)
def line(f,start,new,count=1):
    """replace the whole line that begins with start"""
    p='css/'+f; L=open(p).read().split('\n'); n=0
    for i,l in enumerate(L):
        if l.startswith(start):
            L[i]=new; n+=1
            if n==count: break
    if n==0: sys.exit(f'{f}: no line {start}')
    open(p,'w').write('\n'.join(L))
def cut(f,a,b,new=''):
    p='css/'+f; s=open(p).read(); i=s.find(a); j=s.find(b,i)
    if i<0 or j<0: sys.exit(f'{f}: cut {a[:60]} .. {b[:60]}')
    open(p,'w').write(s[:i]+new+s[j:])

# ---------------- tokens
edit('tokens.css',[
 ("    --control-border: #76818d;   /* 3:1 against both the page and a panel */\n","    --control-border: #76818d;   /* 3:1 against both the page and a panel: what is filled in or ticked */\n    --button-border: #c3ccd6;    /* a button is known by its words, so its edge may be quiet (WCAG 1.4.11) */\n"),
 ("    --radius-sm: 8px;            /* menu items, small blocks */\n    --radius: 10px;              /* buttons, inputs, menus */\n    --radius-lg: 16px;           /* cards, tables, dialogs */","    --radius-sm: 6px;            /* menu items, small blocks */\n    --radius: 8px;               /* buttons, inputs, menus */\n    --radius-lg: 12px;           /* cards, tables, dialogs */"),
 ("    --content-max: 1360px;\n    --rail-width: 88px;\n    --bar-height: 60px;","    --content-max: 1600px;       /* lists and boards */\n    --detail-max: 1200px;        /* one thing, settings, the overview */\n    --form-max: 640px;           /* a column of fields */\n    --rail-width: 88px;          /* 900 to 1279 px */\n    --side-width: 232px;         /* from 1280 px: areas with their pages */\n    --bar-height: 56px;"),
])
s=open('css/tokens.css').read()
s=s.replace("        --control-border: #7b8896;\n","        --control-border: #7b8896;\n        --button-border: #46525f;\n").replace("\n    --control-border: #7b8896;\n","\n    --control-border: #7b8896;\n    --button-border: #46525f;\n")
open('css/tokens.css','w').write(s)

# ---------------- base
line('base.css','.page-header {','''/* One row: title, how many, actions. A sentence under it only if it says what the title does not. */
.page-header { display: flex; flex-wrap: wrap; align-items: center; gap: var(--space-1) var(--space-3); min-height: var(--control-height); margin-bottom: var(--space-4); }''')
line('base.css','.page-header__actions {','''.page-header__count { color: var(--text-secondary); font-variant-numeric: tabular-nums; }
.page-header__note { flex: 1 0 100%; margin: 0; max-width: 90ch; color: var(--text-secondary); }
.page-header__actions { display: flex; flex-wrap: wrap; align-items: center; gap: var(--space-2); margin-left: auto; }''')
line('base.css','.card h2 { ' if False else '.card { background','''.card { background: var(--surface-1); border: 1px solid var(--border-subtle); border-radius: var(--radius-lg); padding: 20px; margin-bottom: var(--space-4); }
.card h2 { font-size: var(--text-md); }''')
edit('base.css',[
 (".facts { display: grid; grid-template-columns: repeat(auto-fit, minmax(min(220px, 100%), 1fr)); gap: var(--space-4); margin: 0; }",".facts { display: grid; grid-template-columns: repeat(auto-fill, minmax(min(200px, 100%), 1fr)); gap: var(--space-4) var(--space-5); margin: 0; }\n/* In a narrow side card the words stand left and the value right, one line each. */\n.facts--rows { grid-template-columns: minmax(0, 1fr); gap: var(--space-3); }\n.facts--rows > div { display: flex; align-items: baseline; justify-content: space-between; gap: var(--space-4); }\n.facts--rows dt { flex: none; }\n.facts--rows > div > dd { margin: 0; text-align: right; }"),
 (".facts dt { color: var(--text-secondary); font-size: var(--text-label); font-weight: 600; }",".facts dt { color: var(--text-secondary); font-size: var(--text-label); font-weight: 400; }"),
 (".facts dd { margin: var(--space-1) 0 0; font-size: var(--text-md); overflow-wrap: anywhere; }",".facts dd { margin: 2px 0 0; font-weight: 500; overflow-wrap: anywhere; }\n.facts dd.is-empty { color: var(--text-secondary); font-weight: 400; }"),
])
line('base.css','.fold__arrow {','''.fold__arrow { flex: none; width: 8px; height: 8px; margin-inline: 2px; border: solid var(--text-secondary); border-width: 0 2px 2px 0; transform: translateY(-2px) rotate(45deg); transition: transform var(--duration-dialog) ease-out; }''')
edit('base.css',[('.fold__actions { margin-left: auto; }','''/* What a closed part holds, in one line, so that nobody opens it only to look. */
.fold__summary { min-width: 0; overflow: hidden; color: var(--text-secondary); text-overflow: ellipsis; white-space: nowrap; }
.fold__actions { margin-left: auto; }'''),
 ('''/* Brand mark:''','''/* One thing and what belongs to it: the main column and a side column of facts. */
.detail { display: grid; grid-template-columns: minmax(0, 1fr); align-items: start; gap: var(--space-4); }
.detail > * { min-width: 0; }
@media (min-width: 1100px) {
    .detail { grid-template-columns: minmax(0, 1fr) 320px; }
    .detail--even { grid-template-columns: minmax(0, 3fr) minmax(0, 2fr); }
}

/* Brand mark:''')])

# ---------------- controls
edit('controls.css',[
 ("    border: 1px solid var(--control-border);\n    border-radius: var(--radius);\n    background: var(--surface-1);\n    color: var(--text-primary);\n    font: inherit;\n    font-size: var(--text-sm);\n    font-weight: 500;","    border: 1px solid var(--button-border);\n    border-radius: var(--radius);\n    background: var(--surface-1);\n    color: var(--text-primary);\n    font: inherit;\n    font-size: var(--text-sm);\n    font-weight: 500;\n    white-space: nowrap;"),
 (".btn--danger { border-color: var(--danger); color: var(--danger); }",".btn--danger { color: var(--danger); }"),
 (".btn--danger:hover { background: var(--danger-soft); }",".btn--danger:hover { border-color: var(--danger); background: var(--danger-soft); }"),
 (".btn--danger.btn--solid { background: var(--danger);",".btn--danger.btn--solid { border-color: var(--danger); background: var(--danger);"),
 (".btn--add::before {","/* A glyph before the words, or alone in a .btn--icon. */\n.btn__glyph { flex: none; width: 16px; height: 16px; background: currentColor; -webkit-mask: var(--glyph) center / contain no-repeat; mask: var(--glyph) center / contain no-repeat; }\n.btn__glyph--filter { --glyph: url(../img/icon-filter.svg); }\n.btn__glyph--bell { --glyph: url(../img/icon-bell.svg); }\n.btn__glyph--close { --glyph: url(../img/icon-close.svg); }\n.btn__glyph--reload { --glyph: url(../img/icon-reload.svg); }\n.btn--quiet { border-color: transparent; background: transparent; color: var(--text-secondary); }\n.btn--add::before {"),
 (".segmented { display: inline-flex; flex-wrap: wrap; gap: 2px; padding: 3px;",".segmented { display: inline-flex; gap: 2px; min-height: var(--control-height); padding: 2px;"),
 (".segmented button { min-height: calc(var(--control-height) - 6px);",".segmented button { min-height: calc(var(--control-height) - 4px);"),
 (".segmented button[aria-pressed=\"true\"] { border-color: var(--accent); background: var(--accent-soft); color: var(--link); font-weight: 600; }",".segmented button[aria-pressed=\"true\"] { border-color: var(--button-border); background: var(--surface-1); color: var(--link); font-weight: 600; }"),
 (".segmented label span { display: flex; align-items: center; min-height: calc(var(--control-height) - 6px);",".segmented label span { display: flex; align-items: center; min-height: calc(var(--control-height) - 4px);"),
 (".segmented input:checked + span { border-color: var(--accent); background: var(--accent-soft); color: var(--link); font-weight: 600; }",".segmented input:checked + span { border-color: var(--button-border); background: var(--surface-1); color: var(--link); font-weight: 600; }"),
])
cut('controls.css','/* Tabs inside a page','/* Action menu:','''/* Tabs inside a page: one line of words on a hairline, the chosen one underlined and heavier. One row at every width; where
   it does not fit it scrolls by itself and its edge fades, with the chosen tab in view. */
.tabs { display: flex; gap: var(--space-5); margin-bottom: var(--space-4); overflow-x: auto; overscroll-behavior-x: contain; scrollbar-width: none; border-bottom: 1px solid var(--border-subtle); }
.tabs button { flex: none; min-height: 40px; padding: 0; border: 0; border-bottom: 2px solid transparent; background: transparent; color: var(--text-secondary); font: inherit; font-weight: 500; white-space: nowrap; cursor: pointer; }
.tabs button:hover { color: var(--text-primary); }
.tabs button[aria-pressed="true"] { border-bottom-color: var(--accent); color: var(--link); font-weight: 600; }
.tabs button:focus-visible { border-radius: var(--radius-sm); box-shadow: inset 0 0 0 2px var(--accent); }

''')
edit('controls.css',[
 (".field { display: flex; flex-direction: column; gap: 6px; margin: 0 0 var(--space-4); }",".field { display: flex; flex-direction: column; gap: 6px; margin: 0 0 20px; }\n.field__optional { color: var(--text-secondary); font-weight: 400; }"),
 (".field__unit-row input[type=\"number\"] { width: 120px; }",".field__unit-row input[type=\"number\"] { width: 96px; }\n/* Two columns of fields where they fit; an address or a note takes both. */\n.form-grid { display: grid; grid-template-columns: repeat(auto-fit, minmax(min(240px, 100%), 1fr)); column-gap: var(--space-4); max-width: var(--form-max); }\n.form-grid > .field--wide { grid-column: 1 / -1; }\n.field--short input, .field--short select { max-width: 200px; }"),
 (".field p.error { margin: 0;",".field p.error { display: flex; align-items: center; gap: 6px; margin: 0;"),
 ("/* The error stands under its field. */","/* The error stands under its field, with a mark that is not only a colour. */\n.field p.error::before { content: \"!\"; display: inline-flex; flex: none; align-items: center; justify-content: center; width: 16px; height: 16px; border-radius: 50%; background: var(--danger); color: var(--surface-1); font-size: 11px; font-weight: 600; line-height: 1; }"),
 (".menu__item--danger { color","/* What a menu holds in groups: a line before the next group. Delete stands alone, last. */\n.menu__line { margin: 6px 0; border: 0; border-top: 1px solid var(--border-subtle); }\n.menu__title { margin: 0; padding: var(--space-2) var(--space-3) var(--space-1); color: var(--text-secondary); font-size: var(--text-label); }\n.menu__item--danger { color"),
 ("select {\n    appearance: none;","select {\n    min-width: 0;\n    appearance: none;"),
 (".field--invalid input, .field--invalid select, .field--invalid textarea { border-color: var(--danger); }",".field--invalid input, .field--invalid select, .field--invalid textarea { border-color: var(--danger); box-shadow: 0 0 0 1px var(--danger); }\n.field--invalid :is(input, select, textarea):focus-visible { box-shadow: var(--focus-ring); }"),
])

# ---------------- lists
edit('lists.css',[
 (" margin-bottom: var(--space-4); box-shadow: var(--shadow-card); }\n.card .table-wrap { border-radius: var(--radius); box-shadow: none; }"," margin-bottom: var(--space-4); }\n.card .table-wrap { border-radius: var(--radius); }"),
 ("table.grid th, table.grid td { padding: 10px var(--space-4);","table.grid th, table.grid td { padding: 6px var(--space-3);"),
 ("table.grid thead th { background","table.grid th:first-child, table.grid td:first-child { padding-left: var(--space-4); }\ntable.grid th:last-child, table.grid td:last-child { padding-right: var(--space-3); }\ntable.grid tbody tr > td { height: 48px; }\ntable.grid thead th { height: 40px; background"),
 ("table.grid td.actions > * { margin-left: 6px; vertical-align: middle; }","table.grid td.actions > * { margin-left: var(--space-2); vertical-align: middle; }"),
 ("table.grid td.cell-name { font-weight: 600; }","table.grid td.cell-name { font-weight: 600; }\n/* A state, a kind, a number or a day stays on one line; the cell that is the name takes what is left. */\ntable.grid .cell-fix { width: 1%; white-space: nowrap; }\n/* A long value in a table with fixed columns is cut with its whole text as title. */\n.cut { display: block; overflow: hidden; text-overflow: ellipsis; white-space: nowrap; }"),
 ("table.grid td .badge + .badge, table.grid td.cell-name .badge { margin-left: var(--space-2); }","table.grid td :is(.badge, a, span) + .badge { margin-left: var(--space-2); }"),
 (".badge { display: inline-flex; align-items: center; gap: 6px; padding: 2px 10px;",".badge { display: inline-flex; align-items: center; gap: 6px; padding: 1px var(--space-2);"),
 ("font-size: var(--text-xs); font-weight: 600; line-height: 1.6; white-space: nowrap; }\n.badge::before { content: \"\"; flex: none; width: 7px; height: 7px;","font-size: var(--text-xs); font-weight: 500; line-height: 1.7; white-space: nowrap; }\n.badge::before { content: \"\"; flex: none; width: 6px; height: 6px;"),
 ("/* A badge that stands alone among words keeps clear of those after it. */\n.badge:first-child:last-child { margin-right: var(--space-2); }\n",""),
 (".state { display: flex; flex-direction: column; align-items: center; gap: var(--space-3); padding: var(--space-7) var(--space-4);",".state { display: flex; flex-direction: column; align-items: center; gap: var(--space-2); padding: 40px var(--space-4);"),
 (".state__hint { max-width: 44ch; }",".state__hint { max-width: 52ch; }\n.state .btn { margin-top: var(--space-2); }"),
 (".state--empty::before { content: \"\"; width: 56px; height: 56px;",".state--empty::before { content: \"\"; width: 48px; height: 48px; margin-bottom: var(--space-1);"),
 ("center / 28px no-repeat","center / 24px no-repeat"),
 (".pager { display: flex; align-items: center; justify-content: center; gap: var(--space-3); padding: var(--space-4); }","/* How many are shown, and more of them. It closes the card of its table. */\n.pager { display: flex; flex-wrap: wrap; align-items: center; justify-content: space-between; gap: var(--space-2) var(--space-3); padding: var(--space-2) var(--space-3) var(--space-2) var(--space-4); border-top: 1px solid var(--border-subtle); color: var(--text-secondary); font-size: var(--text-label); }"),
 (".nav__badge { display: inline-block; min-width: 20px;",".nav__badge { display: inline-block; flex: none; min-width: 20px; white-space: nowrap; overflow-wrap: normal;"),
])
cut('lists.css','/* The bar over a list:','/* State blocks:','''/* The bar over a list: ONE line of controls that all have the one height. What makes a fault impossible:
   1. a label in it is for the screen reader only, whoever writes it: words above one field would move its neighbours;
   2. nothing in it is taller than a control: what opens (the people found, the filters) floats and takes no room;
   3. it centres, and no page overrides that.
   Order: search, the one or two filters used most, "Lọc", and at the far end the order of the list or its look. */
.toolbar { display: flex; align-items: center; gap: var(--space-2); margin-bottom: var(--space-3); }
.toolbar .field { margin: 0; min-width: 0; }
.toolbar .field__label { position: absolute; width: 1px; height: 1px; overflow: hidden; clip: rect(0 0 0 0); white-space: nowrap; }
.toolbar .field__help, .toolbar p.error { position: absolute; z-index: 4; top: calc(100% + 4px); left: 0; }
.toolbar .field--search { position: relative; flex: 0 1 360px; }
.toolbar__quick { display: flex; flex: none; gap: var(--space-2); }
.toolbar select { width: 176px; }
/* A choice other than "all" is a filter in use, and looks like one. */
.toolbar select.is-set, .toolbar .btn.is-set { border-color: var(--accent); background-color: var(--accent-soft); color: var(--link); font-weight: 500; }
.toolbar__end { display: flex; flex: none; align-items: center; gap: var(--space-2); margin-left: auto; }
.toolbar__words { color: var(--text-secondary); white-space: nowrap; }
.search { position: relative; }
.search::before { content: ""; position: absolute; left: 12px; top: 50%; width: 16px; height: 16px; transform: translateY(-50%); background: var(--text-secondary); pointer-events: none; -webkit-mask: url(../img/icon-search.svg) center / contain no-repeat; mask: url(../img/icon-search.svg) center / contain no-repeat; }
.search input { padding-left: 36px; }
/* What a search finds floats under its field. */
.search__found { position: absolute; z-index: 20; top: calc(100% + 4px); left: 0; right: 0; max-height: 320px; margin: 0; padding: 6px; overflow-y: auto; list-style: none; border: 1px solid var(--border-subtle); border-radius: var(--radius); background: var(--surface-1); box-shadow: var(--shadow-float); }
.search__found [aria-selected="true"] { background: var(--accent-soft); }

/* The filters: a .menu (a popover in the top layer) that holds fields, one under the other, labels above. */
.menu.filter-panel { width: 360px; padding: 0; }
.filter-panel__body { padding: var(--space-4); }
.filter-panel__body > :last-child { margin-bottom: 0; }
.filter-panel__foot { position: sticky; bottom: 0; display: flex; align-items: center; justify-content: space-between; gap: var(--space-2); padding: var(--space-3) var(--space-4); border-top: 1px solid var(--border-subtle); background: var(--surface-1); }
.filter-panel__phone { display: none; }
.filter-count { min-width: 18px; padding: 0 5px; border-radius: var(--radius-pill); background: var(--accent); color: var(--accent-contrast); font-size: var(--text-xs); font-weight: 600; line-height: 18px; }
/* The filters in use, only while there is one. */
.chips { display: flex; flex-wrap: wrap; align-items: center; gap: var(--space-2); margin-bottom: var(--space-3); }
.chip { display: inline-flex; align-items: center; gap: 6px; min-height: 28px; max-width: 100%; padding: 0 var(--space-2) 0 var(--space-3); border: 0; border-radius: var(--radius-pill); background: var(--accent-soft); color: var(--link); font: inherit; font-size: var(--text-label); font-weight: 500; cursor: pointer; }
.chip__cross { width: 14px; font-size: var(--text-md); font-weight: 400; line-height: 1; text-align: center; }
.chips .btn--link { min-height: 28px; padding-inline: var(--space-2); }

''')
edit('lists.css',[
 ("    table.grid th, table.grid td { padding-left: var(--space-2); padding-right: var(--space-2); }\n    table.grid th:first-child, table.grid td:first-child { padding-left: var(--space-4); }\n    table.grid thead th { white-space: normal; }\n    /* An address has no spaces to break at. */\n    table.grid td.cell-mail { overflow-wrap: anywhere; }\n    table.grid td.cell-date { white-space: normal; }","    /* An address has no spaces to break at. */\n    table.grid td.cell-mail { overflow-wrap: anywhere; }"),
 ("@media (min-width: 1100px) {\n    .table-wrap--fit","@media (min-width: 900px) {\n    .table-wrap--fit"),
 ("    table.grid tbody tr { position: relative; padding: var(--space-4); }","    table.grid tbody tr { position: relative; padding: var(--space-3) var(--space-4); }\n    table.grid tbody tr > td { height: auto; }"),
 ("    table.grid td { padding: 0; }","    table.grid tbody td:is(td, :first-child, :last-child) { padding: 0; }"),
 ("    table.grid td[data-label] { display: grid; grid-template-columns: minmax(96px, min(42%, 220px)) minmax(0, 1fr); column-gap: var(--space-3); margin-top: var(--space-2);","    table.grid td[data-label] { display: grid; grid-template-columns: minmax(96px, min(36%, 220px)) minmax(0, 1fr); column-gap: var(--space-3); margin-top: var(--space-1);"),
 ("    .toolbar .field:has(> select) { flex: 1 1 100%; }\n    .toolbar .field select { width: 100%; }","    /* On a phone the bar is the search and \"Lọc\"; the quick filters are the first fields of its sheet. */\n    .toolbar .field--search { flex: 1 1 0; }\n    .toolbar__quick, .toolbar__words, .toolbar__wide { display: none; }\n    .filter-panel__phone { display: block; }\n    .menu.filter-panel { width: 100%; max-height: 85vh; padding-bottom: env(safe-area-inset-bottom); }"),
 (".badge, .table-wrap, .chip, .filter-panel {",".badge, .table-wrap, .chip {"),
])
# ---------------- dialogs
edit('dialogs.css',[
 (".dialog__body { min-height: 0;","/* The side sheet: the same dialog at the right edge, full height, to look at one row without losing the list. */\n.backdrop--side { align-items: stretch; justify-content: flex-end; padding: 0; }\n.dialog--side { width: min(480px, 100%); border-width: 0 0 0 1px; border-radius: 0; animation-name: side; }\n.dialog--side .dialog__header { display: flex; align-items: center; gap: var(--space-2); padding-block: var(--space-4) var(--space-3); border-bottom: 1px solid var(--border-subtle); }\n.dialog--side .dialog__header h2 { flex: 1; min-width: 0; }\n.dialog--side .dialog__body { flex: 1; padding-block: 20px; }\n.dialog--side .dialog__footer { padding-block: var(--space-3); border-top: 1px solid var(--border-subtle); }\n.dialog__body { min-height: 0;"),
 (".dialog__footer { display: flex; flex-wrap: wrap;","/* What the server refused stands between the body and the buttons, where it cannot scroll away. */\n.dialog__error { margin: var(--space-2) var(--space-5) 0; }\n.dialog__footer { display: flex; flex-wrap: wrap;"),
 (".toast__text { flex: 1 1 auto; margin: 0; }",".toast__text { flex: 1 1 auto; margin: 0; }\n.toast .btn { min-height: 32px; }"),
])
edit('base.css',[("@keyframes sheet","@keyframes side { from { transform: translateX(32px); opacity: 0; } to { transform: none; opacity: 1; } }\n@keyframes sheet")])
# ---------------- overview
cut('overview.css','.verdict {','.card__head {','''.verdict { display: flex; align-items: center; gap: var(--space-2); font-size: var(--text-md); font-weight: 600; line-height: 1.3; }
.verdict--ok { color: var(--success); }
.verdict--ok::before { content: ""; flex: none; width: 10px; height: 10px; border-radius: 50%; background: currentColor; }
/* Each thing to look at is a row that opens its page: how bad, what, how many. */
.verdict-list { margin: 0; padding: 0; list-style: none; }
.verdict-list li + li { border-top: 1px solid var(--border-subtle); }
.verdict-list a { display: grid; grid-template-columns: 8px minmax(0, 1fr) auto 8px; align-items: center; gap: var(--space-3); min-height: 44px; padding-block: var(--space-2); color: var(--text-primary); text-decoration: none; }
.verdict-list a::before { content: ""; width: 8px; height: 8px; border-radius: 50%; background: var(--warning); }
.verdict-list a.is-broken::before { background: var(--danger); }
.verdict-list a.is-step::before { background: var(--control-border); }
.verdict-list a::after { content: ""; width: 7px; height: 7px; border: solid var(--text-secondary); border-width: 2px 2px 0 0; transform: rotate(45deg); }
.verdict-list a:hover { color: var(--link); }
.verdict-list strong { font-variant-numeric: tabular-nums; }
/* Waiting, not wrong: the line is a link like the troubles above it, without their colour. */
.verdict-quiet { margin: var(--space-2) 0 0; }
.verdict-quiet a { display: flex; align-items: center; min-height: 44px; color: var(--text-secondary); }
''')
edit('overview.css',[
 ("gap: var(--space-3); margin: var(--space-4) 0 0; }","gap: var(--space-3); margin: var(--space-3) 0 0; }"),
 (".activity { list-style: none; margin: var(--space-3) 0 0;",".activity { list-style: none; margin: var(--space-2) 0 0;"),
 (".activity li { display: flex; flex-wrap: wrap; gap: var(--space-1) var(--space-3); padding: var(--space-3) 0;",".activity li { display: grid; grid-template-columns: 108px minmax(0, 1fr); gap: 0 var(--space-3); padding: 10px 0;"),
 (".activity li + li","/* Short ways to what is done most. */\n.shortcuts { display: grid; gap: var(--space-2); margin-top: var(--space-3); }\n.shortcuts .btn { justify-content: flex-start; }\n.activity li + li"),
])
# ---------------- setup: log, settings
cut('setup.css','.audit-filters { margin-bottom','table.grid tr.audit-day th','')
edit('setup.css',[
 ("table.grid tr.audit-day th { background: var(--surface-2); color: var(--text-primary); font-size: var(--text-label); font-weight: 600; }","/* One quiet line per day. */\ntable.grid tr.audit-day th { height: 36px; padding-block: 0; border-top: 1px solid var(--border-subtle); background: var(--state-hover); color: var(--text-secondary); font-size: var(--text-label); font-weight: 600; }\ntable.grid tbody tr.audit-day:first-child th { border-top: 0; }"),
 ("color: inherit; font: inherit; font-weight: 600; text-align: left; text-decoration: underline; text-decoration-color: var(--control-border); text-underline-offset: 3px; overflow-wrap: anywhere; cursor: pointer; }\n.audit-mark { margin-right: var(--space-2); }","color: inherit; font: inherit; font-weight: 500; text-align: left; overflow-wrap: anywhere; cursor: pointer; }\n.audit-person:hover { color: var(--link); text-decoration: underline; text-underline-offset: 3px; }\n/* The group of an act in a column of its own; only security has a colour. */\n.audit-mark { color: var(--text-secondary); font-size: var(--text-label); }\n.audit-open { width: 8px; height: 8px; border: solid var(--text-secondary); border-width: 2px 2px 0 0; transform: rotate(45deg); }"),
 (".save-bar { position: sticky; bottom: var(--space-3); z-index: 5; display: flex; flex-wrap: wrap; align-items: center; justify-content: flex-end; gap: var(--space-2); padding: var(--space-3) var(--space-4);",".save-bar { position: sticky; bottom: var(--space-3); z-index: 5; display: flex; flex-wrap: wrap; align-items: center; justify-content: flex-end; gap: var(--space-2); min-height: 56px; margin-top: var(--space-4); padding: var(--space-2) var(--space-2) var(--space-2) var(--space-4);"),
 ("/* What to do, in order. */","""/* One part of the settings: what it is about at the left, its fields at the right. */
.setting { display: grid; grid-template-columns: minmax(0, 1fr); gap: var(--space-4) var(--space-6); padding-block: var(--space-5); border-top: 1px solid var(--border-subtle); }
.setting:first-child { padding-top: 0; border-top: 0; }
.setting:last-child { padding-bottom: 0; }
.setting > * { min-width: 0; }
.setting__words p { margin-top: var(--space-1); padding-left: 24px; color: var(--text-secondary); }
.setting__fields { max-width: var(--form-max); }
.setting__fields > :last-child { margin-bottom: 0; }
.setting__closed { display: flex; align-items: center; min-height: var(--control-height); }

/* What to do, in order. */"""),
 ("@media (min-width: 900px) {\n    table.compare","@media (min-width: 900px) {\n    .setting { grid-template-columns: 300px minmax(0, 1fr); }\n    table.compare"),
 ("    table.grid tr.audit-detail { padding-top: 0; }\n    table.grid tbody tr.audit-day { padding: 0; }\n    table.grid tbody tr.audit-day th { display: block; }","    table.grid tr.audit-detail { padding-top: 0; }\n    table.grid tbody tr.audit-day { padding: 0; }\n    table.grid tbody tr.audit-day th { display: flex; align-items: center; }\n    /* An entry on a phone: who and when on the first line, then what. */\n    table.grid tbody tr.audit-row { display: grid; grid-template-columns: minmax(0, 1fr) auto; gap: 2px var(--space-3); }\n    .audit-row > .cell-date { grid-area: 1 / 2; }\n    .audit-row > .audit-who { grid-area: 1 / 1; font-weight: 600; }\n    .audit-row > .audit-what { grid-column: 1 / -1; }\n    .audit-row > .cell-fix:has(.audit-mark) { grid-column: 1 / -1; }\n    .audit-row > td:last-child { display: none; }"),
])
# ---------------- people
edit('people.css',[
 ("    .shell--tabbed .bulk-bar { bottom","    .bulk-bar .btn:not(.btn--link, .menu__trigger, .bulk-bar__first) { display: none; }\n    .shell--tabbed .bulk-bar { bottom"),
 (".bulk-bar { position: sticky;",".bulk-bar { flex-wrap: nowrap; position: sticky;"),
 (".bulk-bar__count { margin-right: auto; }",".bulk-bar__count { margin-right: auto; white-space: nowrap; }"),
 (".audit-filters .person-filter { max-width: 420px; }\n",""),
 (".portrait--lg {\n    width: 48px;\n    height: 48px;",".portrait--lg {\n    width: 56px;\n    height: 56px;\n    font-size: var(--text-lg);"),
 ("gap: var(--space-3);\n    min-width: 0;\n}\n\n.portrait-head","gap: var(--space-4);\n    min-width: 0;\n}\n\n.portrait-head"),
])
cut('people.css','.people-grid { --track-check','table.grid.people-grid thead tr {','''.people-grid { --track-check: 0px; --track-roles: 0px; --track-more: 0px; --track-marks: 0px; }
.people-grid--records { --track-marks: minmax(0, 1.2fr); }
.people-grid--selects { --track-check: 20px; }
.people-grid--admin { --track-roles: minmax(0, 1.5fr); --track-more: 36px; }
table.grid.people-grid tr { position: relative; display: grid; grid-template-columns: var(--track-check) 32px minmax(0, 2.3fr) minmax(0, 1.7fr) var(--track-roles) minmax(0, 1.2fr) var(--track-marks) var(--track-more); grid-template-rows: auto auto; column-gap: var(--space-3); align-items: center; padding: 0 var(--space-4); }
''')
cut('people.css','.people-grid td::after','/* One line for the headings','''.people-grid td::after { content: none; }
table.grid.people-grid td { height: auto; }
/* Each column says one thing: who, where to write to, what they may do, when last seen, what is wrong. */
.people-grid .cell-select { grid-column: 1; grid-row: 1 / span 2; }
.people-grid .cell-portrait { grid-column: 2; grid-row: 1 / span 2; }
.people-grid .cell-name { grid-column: 3; grid-row: 1; align-self: end; }
.people-grid td.person-work { grid-column: 3; grid-row: 2; align-self: start; color: var(--text-secondary); font-size: var(--text-label); }
.people-grid .cell-mail { grid-column: 4; grid-row: 1 / span 2; }
.people-grid .person-roles { grid-column: 5; grid-row: 1 / span 2; }
.people-grid .person-sign-in { grid-column: 6; grid-row: 1 / span 2; }
.people-grid .person-marks { grid-column: 7; grid-row: 1 / span 2; }
.people-grid .actions { grid-column: 8; grid-row: 1 / span 2; justify-self: end; }
table.grid.people-grid td.actions { margin: 0; }
table.grid.people-grid td.actions > * { margin: 0; }
''')
edit('people.css',[
 ("table.grid.people-grid tbody tr { min-height: 56px; }","table.grid.people-grid tbody tr { height: 56px; grid-template-rows: 1fr 1fr; }"),
 ("min-width: 0; padding: 0; border: 0; background: transparent; white-space: normal; overflow-wrap: anywhere; }","min-width: 0; padding: 0; border: 0; background: transparent; overflow: hidden; text-overflow: ellipsis; white-space: nowrap; }\n/* A focus ring is not cut by the cell that cuts a long name. */\n.people-grid td:has(:focus-visible), .people-grid td:is(.cell-select, .actions) { overflow: visible; }"),
 ("    table.grid.people-grid tbody tr { grid-template-columns: var(--track-check) 32px minmax(0, 1fr) var(--track-more); grid-template-rows: auto; padding: var(--space-3); }","    table.grid.people-grid tbody tr { grid-template-columns: var(--track-check) 32px minmax(0, 1fr) auto var(--track-more); grid-template-rows: auto; height: auto; min-height: 60px; padding: 10px var(--space-2) 10px var(--space-3); }\n    /* One line of trouble at most, at the right of the name. */\n    table.grid.people-grid td { overflow: hidden; }"),
 ("    .people-grid td.person-mail,\n    .people-grid .person-roles,\n    .people-grid .member-roles,\n    .people-grid .member-devices,\n    .people-grid .last-seen { display: none; }","    .people-grid td.cell-mail,\n    .people-grid .person-roles,\n    .people-grid .person-sign-in:not(:has(.badge)),\n    .people-grid .last-seen { display: none; }"),
 ("    .people-grid .cell-select,\n    .people-grid .cell-portrait { grid-row: 1 / span 2; align-self: start; }\n    .people-grid .person-sign-in,\n    .people-grid .member-status { grid-column: 3; grid-row: 3; }\n    .people-grid .person-marks { grid-column: 3; grid-row: 4; }\n    .people-grid .actions { grid-column: 4; align-self: start; }","    .people-grid td.cell-name { grid-column: 3 / span 2; }\n    .people-grid td.person-work { grid-column: 3; }\n    .people-grid .person-sign-in, .people-grid .person-marks { grid-column: 4; grid-row: 2; font-size: var(--text-xs); }\n    .people-grid .person-sign-in:has(.badge) ~ .person-marks { display: none; }\n    .people-grid .actions { grid-column: 5; }"),
 ("    .people-grid--selects { --track-check: 44px; }\n    .people-grid--admin { --track-more: 44px; }","    .people-grid--selects { --track-check: 24px; }\n    .people-grid--admin { --track-more: 44px; }"),
 ("    table.grid.people-grid tr > td.cell-portrait { float: none; margin: 0; }\n",""),
 ("/* A person's page: the name,","/* A person, a customer: the name, one line of what they are, and the few facts asked for most. */\n.head-facts { display: flex; flex-wrap: wrap; gap: var(--space-3) var(--space-6); margin: 0 0 var(--space-4); }\n.head-facts dt { color: var(--text-secondary); font-size: var(--text-label); }\n.head-facts dd { display: flex; align-items: center; gap: var(--space-2); margin: 2px 0 0; font-weight: 500; }\n/* A person's page: the name,"),
 ("    .tabs.person-tabs { flex-wrap: nowrap; overflow-x: auto; overscroll-behavior-x: contain; }\n    .person-tabs button { flex: none; white-space: nowrap; }","    .head-facts { display: grid; grid-template-columns: repeat(2, minmax(0, 1fr)); }"),
 ("/* On a phone the tabs are one row that scrolls sideways by itself. */\n",""),
 (".page-header:has(.page-header__name) { flex-wrap: nowrap; align-items: flex-start; }",".page-header:has(.page-header__name) { flex-wrap: nowrap; align-items: center; }"),
 (".person-facts { margin: var(--space-1) 0 0;",".person-facts { margin: 0;"),
])
# ---------------- crm
edit('crm.css',[
 (".crm-card__name { display: flex; align-items: center; min-height: var(--control-height);",".crm-card__name { display: flex; align-items: center;"),
 (".more > summary::before { content: \"\\25B8\"; color: var(--text-secondary); }\n.more[open] > summary::before { content: \"\\25BE\"; }","/* The one mark of everything that folds: the arrow of Fold. */\n.more > summary { list-style: none; }\n.more > summary::before { content: \"\"; flex: none; width: 8px; height: 8px; margin-inline: 2px; border: solid var(--text-secondary); border-width: 0 2px 2px 0; transform: rotate(-45deg); }\n.more[open] > summary::before { transform: translateY(-2px) rotate(45deg); }"),
 ("/* The period buttons stand on the line of the fields, which carry a label above them. */\n.stats-bar > .segmented { align-self: flex-end; }\n\n",""),
 (".crm-bar { align-items: center; }\n.crm-bar__count { margin: 0 auto 0 0; }\n",""),
 ("    .crm-bar__count { min-width: 0; }\n",""),
 ("    /* On a phone the search and \"Lọc\" share a line, and the bar stands close, so that the customers show sooner. */\n    .crm-bar { gap: var(--space-2); }\n    /* A phone shows no title here, only the choice of view: it and the bar belong together. */\n    .page-header:has(+ .crm-bar) { margin-bottom: var(--space-4); }\n    .crm-bar .field--search { flex: 1 1 calc(100% - 7rem); }\n",""),
 ("    .crm-bar__due { flex: 1 1 100%; flex-wrap: nowrap; min-width: 0; overflow-x: auto; }\n    .crm-bar__due button { flex: 1 0 auto; padding-inline: var(--space-3); white-space: nowrap; }\n",""),
 ("    table.book th, table.book td { padding-inline: var(--space-2); }\n",""),
 (".task-row__name { font-weight: 600; }",""".task-row__name { font-weight: 600; }

/* The steps of a deal in order: what is behind, where it stands, what is ahead. Pressing one moves the deal. */
.stepper { display: flex; gap: 2px; margin: 0; padding: 0; list-style: none; }
.stepper li { flex: 1 1 0; min-width: 0; }
.stepper button { position: relative; width: 100%; min-height: var(--control-height); padding: 0 var(--space-2); overflow: hidden; border: 0; border-top: 3px solid var(--border-subtle); background: transparent; color: var(--text-secondary); font: inherit; font-size: var(--text-label); text-align: left; text-overflow: ellipsis; white-space: nowrap; cursor: pointer; }
.stepper button:hover { background: var(--state-hover); }
.stepper li:has(~ li > [aria-current]) > button { border-top-color: var(--accent); }
.stepper button[aria-current] { border-top-color: var(--accent); color: var(--link); font-weight: 600; }"""),
])
# ---------------- files
cut('files.css','.files-filters__toggle','.files-totals','')
edit('files.css',[
 (".file-grid { display: grid; grid-template-columns: repeat(auto-fill, minmax(184px, 1fr));",".file-grid { display: grid; grid-template-columns: repeat(auto-fill, minmax(200px, 1fr));"),
 ("aspect-ratio: 1; margin-bottom: var(--space-1);","aspect-ratio: 3 / 2; margin-bottom: var(--space-2);"),
 (".file-card__size { font-weight: 600; }",".file-card__name { max-width: 100%; overflow: hidden; font-weight: 600; text-overflow: ellipsis; white-space: nowrap; }"),
 (".file-card__kind, .file-card__when { color",".file-card__kind { color"),
 (".file-card__who, .file-card__where { max-width: 100%; font-size: var(--text-sm); overflow-wrap: anywhere; }",".file-card__where { max-width: 100%; overflow: hidden; color: var(--text-secondary); font-size: var(--text-label); text-overflow: ellipsis; white-space: nowrap; }"),
 (".files-choose { display: flex; justify-content: flex-end; }\n",""),
 ("    .files-filters__toggle { display: inline-flex; }\n    .files-filters:not(.is-open) { display: none; }\n",""),
])
