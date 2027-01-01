exec(open('patch.py').read().split('# ---------------- tokens')[0])
cut('layout.css','.nav { z-index','.brand { display','.nav { z-index: 10; position: sticky; top: 0; display: flex; align-items: center; gap: var(--space-3) var(--space-5); min-height: var(--bar-height); padding: env(safe-area-inset-top) var(--page-gutter) 0; background: var(--surface-1); border-bottom: 1px solid var(--border-subtle); }\n\n')
edit('layout.css',[
 (".brand__name { max-width: 24ch;",".brand__name { max-width: 30ch;"),
 (".area--overview {","/* The pages of the area one is in, under its name; only the wide frame has room for them. */\n.area-group { display: contents; }\n.area-pages { display: none; }\n.area--overview {"),
 (".content { flex: 1; min-width: 0; padding: var(--space-5) var(--page-gutter) var(--space-7); }\n.content > * { max-width: var(--content-max); margin-left: auto; margin-right: auto; }",".content { flex: 1; min-width: 0; padding: 20px var(--page-gutter) var(--space-7); }\n/* Everything stands on one left edge, at every width: a page never jumps sideways from the one before. */\n.content > * { max-width: var(--content-max); }\n.content--detail > * { max-width: var(--detail-max); }"),
 (".content > .form-column { width: 100%; max-width: 720px; margin-left: max(0px, (100% - var(--content-max)) / 2); }",".content > .form-column { width: 100%; max-width: 720px; }"),
 (".content > .back-link { display: flex; width: fit-content; margin-inline: max(0px, (100% - var(--content-max)) / 2) auto; }",".content > .back-link { display: flex; width: fit-content; }"),
 (".content > .backdrop { max-width: none; margin: 0; }",".content > .backdrop { max-width: none; }"),
])
s=open('css/layout.css').read()
# what needs looking at, in the bar
s=s.replace("/* The areas. A member with one area","""/* What needs somebody, for the whole portal: one button in the bar instead of strips over every page. */
.alerts { flex: none; margin-left: auto; }
.alerts__button { border-color: transparent; background: var(--warning-soft); color: var(--warning); }
.alerts__button:hover { border-color: var(--warning); background: var(--warning-soft); }
.alerts + .account { margin-left: 0; }

/* The areas. A member with one area""",1)
a=s.index("@media (min-width: 900px) {"); b=s.index("/* The areas are a bar at the bottom")
s=s[:a]+"""@media (min-width: 900px) {
    .shell--tabbed { padding-left: var(--rail-width); }
    .areas { position: fixed; z-index: 11; top: 0; bottom: 0; left: 0; flex-direction: column; width: var(--rail-width); padding: calc(env(safe-area-inset-top) + var(--bar-height) + var(--space-2)) 6px var(--space-2); overflow-y: auto; background: var(--hero-bg); }
    .area { flex: none; min-height: 58px; padding: var(--space-1) 0; border-radius: var(--radius); color: var(--hero-muted); }
    .area:hover { color: var(--hero-text); }
    .area:hover .area__glyph { background: var(--hero-active); }
    .area[aria-current] { color: var(--hero-text); font-weight: 600; }
    .area[aria-current] .area__glyph { background: var(--hero-active); }
    /* The ring of the pages would be the brand's colour on the brand's colour. */
    .area:focus-visible, .area-pages a:focus-visible { box-shadow: 0 0 0 2px var(--hero-bg), 0 0 0 4px var(--hero-text); }
    /* The mark stands on top of the rail; its link is the organization's name in the bar. */
    .shell--tabbed .brand-mark--sm { position: fixed; z-index: 12; top: calc(env(safe-area-inset-top) + var(--space-2)); left: calc((var(--rail-width) - 40px) / 2); }
}

/* Room enough: the areas are lines of a menu and the one that is open shows its pages, so the strip is not needed. */
@media (min-width: 1280px) {
    .shell--tabbed { padding-left: var(--side-width); }
    .shell--tabbed .strip { display: none; }
    .shell--tabbed .brand-mark--sm { left: var(--space-3); }
    .shell--tabbed .brand__name { max-width: 48ch; }
    .areas { width: var(--side-width); gap: 2px; padding-inline: var(--space-3); }
    .area { flex-direction: row; justify-content: flex-start; gap: var(--space-3); min-height: 40px; padding: 0 var(--space-3); font-size: var(--text-sm); text-align: left; }
    .area__glyph, .area:hover .area__glyph, .area[aria-current] .area__glyph { width: 20px; height: 20px; background: transparent; }
    .area:hover, .area-pages a:hover { background: var(--hero-active); color: var(--hero-text); }
    .area .nav__badge { position: static; margin-left: auto; }
    /* An area of one page is that page. */
    .area[aria-current="page"] { background: var(--hero-active); }
    .area-pages { display: flex; flex-direction: column; gap: 2px; margin-bottom: var(--space-2); }
    .area-pages a { position: relative; display: flex; align-items: center; justify-content: space-between; gap: var(--space-2); min-height: 36px; padding: 0 var(--space-3) 0 44px; border-radius: var(--radius); color: var(--hero-muted); text-decoration: none; }
    .area-pages a[aria-current] { background: var(--hero-active); color: var(--hero-text); font-weight: 600; }
    .area-pages a[aria-current]::before { content: ""; position: absolute; left: 22px; width: 3px; height: 16px; border-radius: 2px; background: var(--hero-text); }
}

"""+s[b:]
s=s.replace("""    .strip { order: 3; reading-order: 3; flex-basis: 100%; column-gap: var(--space-4); row-gap: 0; padding-block: 0; }
    .strip a, .tabs button { min-height: 44px; padding: 0; border-bottom: 2px solid transparent; border-radius: 0; }
    .strip a[aria-current], .tabs button[aria-pressed="true"] { border-bottom: 2px solid var(--accent); background: transparent; }
    .strip a:hover, .tabs button:hover { background: transparent; }
    .tabs { column-gap: var(--space-4); row-gap: 0; border-bottom: 1px solid var(--border-subtle); }
""","""    .alerts { order: 2; reading-order: 2; }
    .alerts__words, .account__name { display: none; }
    .account__trigger { padding: 4px; }
    /* One line that scrolls by itself, with the page one is on in view: a second line cost every page 44 px. */
    .strip { order: 3; reading-order: 3; flex: 1 0 100%; flex-wrap: nowrap; column-gap: 20px; margin-inline: calc(var(--page-gutter) * -1); padding: 0 var(--page-gutter); overflow-x: auto; overscroll-behavior-x: contain; scrollbar-width: none; }
    .strip a { flex: none; min-height: 44px; padding: 0; border-bottom: 2px solid transparent; border-radius: 0; }
    .strip a[aria-current] { border-bottom: 2px solid var(--accent); background: transparent; }
    .strip a:hover { background: transparent; }
    .tabs { gap: 20px; }
    .tabs button { min-height: 44px; }
""")
s=s.replace("    .content { padding-top: var(--space-4); }","    .content { padding-top: var(--space-3); }\n    .page-header { min-height: 0; margin-bottom: var(--space-3); }")
s=s.replace("""    .content--named > .page-header:has(> h1:only-child) { margin: 0; }
""","""    .content--named > .page-header:has(> h1:only-child) { margin: 0; }
    /* What is left of the row: how many, and what may be done. */
    .content--named > .page-header > .page-header__count { font-weight: 500; }
""")
s=s.replace("    .toolbar .field--search { max-width: none; }\n","")
s=s.replace("    .area .nav__badge { left: calc(50% + 6px); }","    .area .nav__badge { top: -2px; left: calc(50% + 4px); }")
s=s.replace("padding: 4px var(--space-3) 4px 4px;","padding: 4px var(--space-2) 4px 4px;")
s=s.replace(".shell--tabbed .toast-region","/* */ .shell--tabbed .toast-region",0)
open('css/layout.css','w').write(s)
edit('layout.css',[("    .area[aria-current=\"page\"] { background","    /* The open area shows the number beside the page it is about. */\n    .area .nav__badge--phone { display: none; }\n    .area[aria-current=\"page\"] { background")])
# ---------------- small parts the pages asked for
edit('base.css',[("/* One thing and what belongs","/* Under the title of its card. */\n.card h2 + .facts { margin-top: var(--space-3); }\n\n/* One thing and what belongs")])
edit('controls.css',[("/* Two columns of fields where","/* A word button inside the edge of its field, such as \"Hiện\" in a password. */\n.field__with { position: relative; }\n.field__with input { padding-right: 72px; }\n.field__with .btn { position: absolute; top: 50%; right: 4px; min-height: 28px; transform: translateY(-50%); }\n/* Two columns of fields where"),
 (".btn--block {","/* A word among words: no room of its own. */\n.btn--flush { min-height: 0; padding: 0; }\n.btn--block {")])
edit('overview.css',[(".stat { position","/* In a side card: two and two. */\n.figures--two { grid-template-columns: repeat(2, minmax(0, 1fr)); }\n.stat { position")])
edit('lists.css',[("/* Banner (offline). */","/* Under cards instead of a table: no line above. */\n.pager--bare { padding: var(--space-4) 0 0; border-top: 0; }\n\n/* Banner (offline). */")])
edit('layout.css',[(".account__name { max-width: 16ch;",".account__name { max-width: 24ch;")])
edit('controls.css',[("/* A word among words: no room of its own. */","/* A word button that begins a line stands on the edge of the words above it. */\n.btn--edge { margin-inline-start: calc(var(--space-3) * -1); }\n/* A word among words: no room of its own. */")])
edit('dialogs.css',[(".dialog__error { margin",".dialog > .dialog__error { margin")])
edit('people.css',[("/* One line for the headings: none of them spans the second row a body row has. */\ntable.grid.people-grid thead th { grid-row: 1; align-self: center; }","/* One line for the headings: none of them spans the second row a body row has. */\ntable.grid.people-grid thead th { grid-row: 1; align-self: center; height: auto; }"),
 ("minmax(0, 2.3fr) minmax(0, 1.7fr)","minmax(0, 2.1fr) minmax(0, 1.75fr)"),("--track-roles: minmax(0, 1.5fr)","--track-roles: minmax(0, 1.5fr)"),("--track-marks: minmax(0, 1.2fr)","--track-marks: minmax(0, 1.4fr)"),("minmax(0, 1.2fr) var(--track-marks)","minmax(0, 1.05fr) var(--track-marks)")])
edit('base.css',[(".card h2 { font-size: var(--text-md); }",".card h2 { font-size: var(--text-md); }\n/* Every card begins with a line as high as a control, so the titles of two cards side by side are level whether or not one\n   has a button. The line may reach into the padding above it. */\n.card > :is(h2, .card__head):first-child { display: flex; align-items: center; min-height: var(--control-height); margin-top: calc(var(--space-2) * -1); }\n.card.stack { gap: var(--space-3); }")])
edit('overview.css',[(".figures--two { grid-template-columns: repeat(2, minmax(0, 1fr)); }",".figures--two { grid-template-columns: repeat(2, minmax(0, 1fr)); }\n.figures--two .stat dd { font-size: var(--text-xl); }"),
 ("/* Short ways to what is done most. */\n.shortcuts { display: grid; gap: var(--space-2); margin-top: var(--space-3); }\n.shortcuts .btn { justify-content: flex-start; }\n","/* Short ways to what is done most. */\n.shortcuts { margin-top: var(--space-2); }\n"),
 ("margin: var(--space-3) 0 0; }","margin: var(--space-2) 0 0; }")])
edit('base.css',[("minmax(0, 3fr) minmax(0, 2fr)","minmax(0, 1fr) 440px"),(".card h2 + .facts { margin-top: var(--space-3); }",".card h2 + .facts { margin-top: var(--space-2); }")])
edit('crm.css',[(".record { display",".card .task-row:last-child { border-bottom: 0; }\n.record { display"),
 ("padding: 0 var(--space-2); overflow: hidden; border: 0; border-top: 3px","padding: 0 var(--space-2) 0 0; overflow: hidden; border: 0; border-top: 3px"),
 ("    table.book td.cell-name { min-width: 160px; }","    /* The name takes what is left; the other columns keep to one line. */\n    table.book td.cell-name { min-width: 160px; }\n    table.book td:is(.book__step, .book__person) > span { display: block; max-width: 180px; overflow: hidden; text-overflow: ellipsis; white-space: nowrap; }\n    .book__chips { flex-wrap: nowrap; }")])
# ---------------- after looking at the pictures
edit('people.css',[
 (".bulk-bar { flex-wrap: nowrap;",".bulk-bar { flex-wrap: nowrap; background: var(--surface-1);"),
 ("table.grid.people-grid thead tr { ","table.grid.people-grid thead tr { border-radius: calc(var(--radius-lg) - 1px) calc(var(--radius-lg) - 1px) 0 0; "),
 ("table.grid.people-grid td.actions { margin: 0; }","/* The whole row opens the person; the link of the name lies over it, under the box and the menu. */\n.people-grid td.cell-name a::after { content: \"\"; position: absolute; inset: 0; }\n.people-grid td:is(.cell-select, .actions) { position: relative; z-index: 1; }\ntable.grid.people-grid td.actions { margin: 0; }"),
 (".people-grid td:is(.cell-select, .actions) { overflow: visible; }",".people-grid td:is(.cell-select, .actions) { overflow: visible; }") if False else (".people-grid .more-roles",".people-grid .more-roles") if False else (".more-roles { margin",".more-roles { margin"),
 ("    /* One line of trouble at most, at the right of the name. */\n    table.grid.people-grid td { overflow: hidden; }\n","") if False else ("/* One line of trouble at most, at the right of the name. */","/* What is wrong stands on a line of its own under the job, and only where something is. */"),
 ("    .people-grid td.person-work { grid-column: 3; }\n    .people-grid .person-sign-in, .people-grid .person-marks { grid-column: 4; grid-row: 2; font-size: var(--text-xs); }\n    .people-grid .person-sign-in:has(.badge) ~ .person-marks { display: none; }","    .people-grid td.person-work { grid-column: 3 / span 2; }\n    .people-grid .person-sign-in { grid-column: 3 / span 2; grid-row: 3; margin-top: var(--space-1); }\n    .people-grid .person-marks { grid-column: 3 / span 2; grid-row: 4; margin-top: var(--space-1); }\n    table.grid.people-grid td.cell-name > a { padding-block: 0; }"),
 (".head-facts dd { display: flex; align-items: center; gap: var(--space-2);",".head-facts > div { min-width: 0; }\n.head-facts dd { display: flex; flex-wrap: wrap; align-items: center; gap: 0 var(--space-2); overflow-wrap: anywhere;"),
])
edit('controls.css',[("minmax(min(240px, 100%), 1fr)); column-gap","minmax(min(180px, 100%), 1fr)); column-gap")])
edit('base.css',[(".fold__summary { min-width: 0;",".fold__summary { flex: 1 1 0; min-width: 0;"),
 ("@media (max-width: 899.98px) {\n    .card { padding: var(--space-4); }","@media (max-width: 899.98px) {\n    .card { padding: var(--space-4); }\n    /* Nice to have beside the rest where there is room; on a phone it is in the menu. */\n    .wide-only.wide-only { display: none; }\n    .fold__summary { order: 1; flex-basis: 100%; }"),
 ("    main h2 > a, main p > a {","    main h2 > a, main p:not(.save-bar__text) > a {")])
edit('layout.css',[("{ flex-wrap: nowrap; align-items: flex-start; }","{ flex-wrap: nowrap; }"),
 ("    .page-header__actions > .btn--add:only-child { white-space: nowrap; }","    /* Beside the choice of view there is room for the plus alone; its words stay for the screen reader. */\n    .page-header__actions:has(> .segmented) > .btn--add { width: var(--control-height); padding: 0; font-size: 0; gap: 0; }\n    .page-header__actions:has(> .segmented) > .btn--add::before { margin: 0; }")])
edit('lists.css',[("    .toolbar__quick, .toolbar__words, .toolbar__wide { display: none; }","    .toolbar__quick, .toolbar__words { display: none; }")])
edit('setup.css',[("    .audit-person { padding-block: 13px; }","    .audit-person { padding-block: 10px; margin-block: -10px; }"),
 (".save-bar__text { flex: 1 1 200px;",".save-bar__text { flex: 1 1 240px;"),
 ("@media (max-width: 899.98px) {\n    .shell--tabbed .save-bar {","@media (max-width: 899.98px) {\n    .setting { row-gap: var(--space-2); }\n    .save-bar { padding-left: var(--space-3); }\n    .save-bar__text { flex-basis: 100%; }\n    .save-bar .btn { flex: 1 1 0; }\n    .shell--tabbed .save-bar {")])
edit('crm.css',[("    table.grid.book td.cell-empty, table.grid.book td.book__bought, table.book td.cell-name .cell-sub { display: none; }","    table.grid.book td.cell-empty, table.grid.book td.book__bought, table.grid.book td .cell-sub { display: none; }"),
 ("    table.grid.book tbody tr { display: flex;","    table.grid.book tbody tr { row-gap: 2px; display: flex;")])
edit('files.css',[("    .file-grid { grid","    .toolbar__end select { width: 168px; }\n    .file-grid { grid")])
edit('crm.css',[("@media (max-width: 899.98px) {","@media (max-width: 899.98px) {\n    /* A long name of a step takes a second line instead of being cut. */\n    .stepper li { display: flex; }\n    .stepper button { padding-block: var(--space-2); white-space: normal; }")])
edit('people.css',[(".bulk-bar { flex-wrap: nowrap; ",".bulk-bar { flex-wrap: wrap; "),("    .shell--tabbed .bulk-bar {","    .bulk-bar { gap: var(--space-1); padding-inline: var(--space-3); }\n    .bulk-bar .btn--link { padding-inline: var(--space-2); }\n    .shell--tabbed .bulk-bar {")])

# ---------------- 900 to 1279 px, and what check.mjs found
import re as _re
p='css/layout.css'; s=open(p).read()
a=s.index("@media (max-width: 899.98px) {\n    .nav { position: static;"); b=s.index("    .tabs { gap: 20px; }",a)
phone=s[a:b]; L=phone.split('\n')[1:]
only=[l for l in L if l.startswith(('    .alerts__words','    .account__trigger { padding','    .brand__name'))]
both=[l for l in L if l and l not in only]
cm="/* The areas are a bar at the bottom"
s=s[:a]+"@media (max-width: 899.98px) {\n"+'\n'.join(only)+'\n'+s[b:]
i=s.index(cm)
s=s[:i]+"/* No room for the pages beside the areas: they have a line of their own under the organization's name. */\n@media (max-width: 1279.98px) {\n"+'\n'.join(both)+"\n}\n\n"+s[i:]
s=s.replace("nav__badge--phone","nav__badge--folded").replace("/* An area of one page is that page. */\n    ","")
open(p,'w').write(s)
def sub(f,a,b):
    p='css/'+f; s=open(p).read(); assert a in s,(f,a); open(p,'w').write(s.replace(a,b,1))
p='css/files.css'; s=open(p).read(); s=s.replace(".file-grid li { display: flex; min-width: 0; }",".file-grid li { position: relative; display: flex; min-width: 0; }").replace("\n.file-grid li { position: relative; }",""); open(p,'w').write(s)
p='css/crm.css'; s=open(p).read(); s=s.replace(".more > summary { list-style: none; }\n","").replace(".more > summary { min-height: var(--control-height);",".more > summary { list-style: none; min-height: var(--control-height);"); open(p,'w').write(s)
for f,start in (('controls.css','.menu__title {'),('controls.css','.form-grid > .field--wide {'),('lists.css','.toolbar__words {'),('overview.css','.verdict-list a.is-step::before')): line(f,start,None) if False else None
def drop(f,start):
    p='css/'+f; s=open(p).read().split('\n'); n=[l for l in s if not l.startswith(start)]; assert len(n)==len(s)-1,(f,start,len(s)-len(n)); open(p,'w').write('\n'.join(n))
drop('controls.css','.menu__title {'); drop('controls.css','.form-grid > .field--wide {'); drop('lists.css','.toolbar__words {'); drop('overview.css','.verdict-list a.is-step::before')
sub('lists.css','.toolbar__quick, .toolbar__words { display','.toolbar__quick { display')
sub('base.css','.fold__summary { flex: 1 1 0;','.fold__summary { flex: 1 1 170px;')
sub('overview.css','.verdict-list li + li',".card__head + .verdict-list, h2 + .verdict-list { margin-top: calc(var(--space-1) * -1); }\n.verdict-list li + li")
sub('people.css','.people-grid--records { --track-marks: minmax(0, 1.4fr); }','.people-grid--records { --track-marks: 160px; }')
sub('people.css','minmax(0, 2.1fr) minmax(0, 1.75fr) var(--track-roles) minmax(0, 1.05fr)','minmax(0, 2.1fr) minmax(0, 1.8fr) var(--track-roles) 128px')
s=open('css/people.css').read(); i=s.rindex('@media (min-width: 900px) {',0,s.index('tbody tr:has(> .person-work:empty)'))
s=s[:i]+"""/* Not wide enough for seven columns: the email goes. Searching finds it and the record shows it. */
@media (min-width: 900px) and (max-width: 1399.98px) {
    .people-grid--admin .cell-mail { display: none; }
    table.grid.people-grid--admin tr { grid-template-columns: var(--track-check) 32px minmax(0, 2fr) 0 var(--track-roles) 128px var(--track-marks) var(--track-more); }
}

"""+s[i:]; open('css/people.css','w').write(s)
sub('layout.css',"/* No room for the pages beside the areas","/* The bar does not stay in view here, so a table head sticks to the top of the window. */\n@media (min-width: 900px) and (max-width: 1279.98px) {\n    .table-wrap--fit thead th.cell-stick, .table-wrap--fit thead th { top: 0; }\n}\n\n/* No room for the pages beside the areas")
sub('layout.css',".table-wrap--fit thead th.cell-stick, ","")
s=open('css/crm.css').read(); i=s.index('@media (max-width: 899.98px) {'); s=s[:i]+"""/* Bought how often is on the record; here it is the first to go. */
@media (min-width: 900px) and (max-width: 1279.98px) {
    table.book .book__bought { display: none; }
    table.book td:is(.book__step, .book__person) > span { max-width: 140px; }
}

"""+s[i:]; open('css/crm.css','w').write(s)
sub('controls.css',"    .brand, summary, .segmented button, .segmented label span { min-height: 44px; }","    .brand, summary, .segmented button, .segmented label span { min-height: 44px; }\n    /* As high as the button beside it, and still 44 px to press. */\n    .segmented { padding-block: 0; }")
sub('people.css',"    .people-grid td.person-work { grid-column: 3 / span 2; }","    .people-grid td.person-work { grid-column: 3 / span 2; }\n    .people-grid td.person-work:empty { display: none; }")
sub('people.css',"    .people-grid td.person-work:empty { display: none; }","    .people-grid td.person-work:empty { display: none; }\n    .people-grid tr:has(> .person-work:empty) > .person-marks { grid-row: 2; margin: 0; }")
sub('crm.css',"    table.book td:is(.book__step, .book__person) > span { max-width: 140px; }","    table.book td:is(.book__step, .book__person) > span { max-width: 112px; }\n    table.book :is(th, td) { padding-inline: 10px; }")
sub('crm.css',"    table.book td.cell-name { min-width: 160px; }","    table.book td.cell-name { min-width: 160px; }\n    table.book td.cell-name > a { display: -webkit-box; overflow: hidden; -webkit-box-orient: vertical; -webkit-line-clamp: 2; }")
s=open('css/setup.css').read(); i=s.index('/* Tags and quick replies'); s=s[:i]+"""/* Channels: the proxy is one press away in the row's menu where the name needs the room. */
@media (min-width: 900px) and (max-width: 1279.98px) {
    .grid .channel-proxy { display: none; }
}

"""+s[i:]; open('css/setup.css','w').write(s)
