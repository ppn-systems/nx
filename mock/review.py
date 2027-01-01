# What the review changed, over patch.py and layout.py.
def edit(f,pairs):
    s=open('css/'+f).read()
    for a,b in pairs:
        assert s.count(a)==1,(f,s.count(a),a[:90]); s=s.replace(a,b)
    open('css/'+f,'w').write(s)
edit('people.css',[
 # a role has a second line before it is cut: a row is 56 px and two lines are 40
 (".people-grid .person-roles { grid-column: 5; grid-row: 1 / span 2; }",
  ".people-grid .person-roles { grid-column: 5; grid-row: 1 / span 2; }\n/* The number of further roles stands outside what may be cut. */\n.person-role { display: inline-block; vertical-align: middle; max-width: calc(100% - 36px); max-height: 2.8em; overflow: hidden; line-height: 1.4; white-space: normal; }\n.person-role:last-child { max-width: 100%; }"),
 ("    .people-grid td.cell-name { grid-column: 3 / span 2; }","    /* There is no pointer to ask for a title here: a long name takes a second line. */\n    table.grid.people-grid td.cell-name { grid-column: 3 / span 2; overflow: visible; overflow-wrap: anywhere; white-space: normal; }\n    /* A name alone stands in the middle of its row. */\n    table.grid.people-grid tbody tr { align-content: center; }"),
 ("    .bulk-bar { gap: var(--space-1); padding-inline: var(--space-3); }","    .bulk-bar { flex-wrap: nowrap; gap: var(--space-1); padding-inline: var(--space-3); }\n    .bulk-bar:has(.bulk-bar__left-out) { flex-wrap: wrap; }\n    .wide-words { display: none; }"),
 ("    table.grid.people-grid tr > td.cell-name { display: block; min-height: 0; padding: 0; }","    table.grid.people-grid tr:has(> td.actions > .menu__trigger) > td.cell-name { display: block; min-height: 0; padding: 0; }"),
])
edit('lists.css',[
 (".state .btn { margin-top: var(--space-2); }",".state > .btn { margin-top: var(--space-2); }\n.state__acts { display: flex; flex-wrap: wrap; justify-content: center; gap: var(--space-2); margin-top: var(--space-2); }"),
 ("    /* What cannot wait has a line of its own. */",
  "    /* Short facts of a row share lines: \"Loại Có sẵn  Số người 2\" instead of a line for each. */\n    table.grid--brief tbody tr { display: flex; flex-wrap: wrap; column-gap: var(--space-4); }\n    table.grid--brief td:not([data-label]) { flex: 1 1 100%; }\n    table.grid--brief td[data-label] { display: inline-flex; gap: 6px; }\n    table.grid--brief td.actions:has(> .menu__trigger:only-of-type):not(:has(> .btn:not(.menu__trigger))) { flex: 0 0 0; }\n    /* What cannot wait has a line of its own. */"),
 ("    table.grid td:empty { display: none; }","    table.grid .cell-fix { width: auto; }\n    table.grid td:empty { display: none; }"),
])
edit('crm.css',[
 # step and person share the third line, number and day the second: nothing ends in a hole
 ("    table.grid.book td.book__name, table.grid.book td.book__phone { flex: 1 1 100%; }","    table.grid.book td.book__name { flex: 1 1 100%; }\n    table.grid.book td.book__last { order: 1; }\n    table.grid.book tbody tr::after { content: ''; order: 1; flex: 0 0 100%; height: 0; margin-top: -4px; }\n    table.grid.book td.book__step { order: 2; flex: none; }\n    table.grid.book td.book__person { order: 3; flex: 1 1 0; }"),
 ("    table.grid.book td.book__step, table.grid.book td.book__person { max-width: 36%; overflow: hidden; white-space: nowrap; text-overflow: ellipsis; }","    table.grid.book td:is(.book__step, .book__person) { overflow: hidden; white-space: nowrap; text-overflow: ellipsis; }\n    table.grid.book td.book__step { max-width: 60%; }"),
 ("    table.book td.book__step:not(.cell-empty) ~ td.book__last::before,\n    table.book td.book__person:not(.cell-empty) ~ td.book__last::before {","    table.book td.book__phone:not(.cell-empty) ~ td.book__last::before {"),
 ("    table.grid.book td.book__tags { order: 1;","    table.grid.book td.book__tags { order: 4;"),
 # a board that is calm: the columns are the ground, the cards stand on it, the names are no links to the eye
 ("border: 1px solid var(--control-border); border-radius: var(--radius-lg); background: var(--surface-1); }\n.board__title","border-radius: var(--radius-lg); background: var(--surface-2); }\n.board__title"),
 (".crm-card__name { display: flex; align-items: center; min-width: 0; font-weight: 600; overflow-wrap: anywhere; }",".crm-card__name { min-width: 0; padding-block: 6px; color: var(--text-primary); font-weight: 600; text-decoration: none; overflow-wrap: anywhere; }\n.crm-card__name:hover { color: var(--link); text-decoration: underline; }\n.crm-card .menu__trigger { margin: -4px -6px -4px 0; border-color: transparent; background: transparent; }"),
 (".board__col--closed { border: 1px dashed var(--control-border); }",".board__col--closed { background: transparent; outline: 1px dashed var(--control-border); outline-offset: -1px; }"),
])
edit('crm.css',[
 # six columns beside the wide menu from 1366 px
 (".board { display: grid; grid-auto-flow: column; grid-auto-columns: minmax(200px, 1fr);",".board { display: grid; grid-auto-flow: column; grid-auto-columns: minmax(168px, 1fr);"),
 ("min-height: 240px; padding: var(--space-3);","min-height: 240px; padding: var(--space-2);"),
 (".board__title { display: flex; align-items: center; gap: var(--space-2); font-size: var(--text-md); }",".board__title { display: flex; align-items: baseline; gap: var(--space-2); min-height: 28px; padding: 2px var(--space-1); font-size: var(--text-sm); }\n.board__title .swatch { align-self: center; margin: 0; }"),
 (".crm-card__line { margin: 0; overflow-wrap: anywhere; }",".board__col--closed .board__title { gap: var(--space-1); }\n.crm-card__line { margin: 0; font-size: var(--text-label); overflow-wrap: anywhere; }\n/* Late is said in words; the colour only helps the eye. */\n.crm-card__line--late { color: var(--danger); font-weight: 500; }\n/* Who stands on no step: beside the count, and under the board on a phone. */\n.board-other { display: none; }"),
 ("    .board-steps { display: inline-flex; }","    .board-steps { display: flex; overflow-x: auto; scrollbar-width: none; }\n    .board-steps button { flex: 1 0 auto; white-space: nowrap; }\n    .board-other { display: block; margin: var(--space-4) 0 0; }\n    .page-header:has(+ .toolbar + .board-steps) > .page-header__count { display: none; }"),
])
edit('setup.css',[
 ("    .audit-row > td:last-child { display: none; }","    /* The way into the detail stays: a row with more keeps its arrow. */\n    .audit-row > td:nth-child(4) { grid-area: 3 / 1; align-self: center; }\n    .audit-row > td:last-child { grid-area: 3 / 2; justify-self: end; margin: -12px -18px -12px 0; }\n    .audit-row > .cell-date { text-align: right; }\n    .grid .channel-proxy:has(.muted) { display: none; }"),
 ("    .audit-row > .cell-fix:has(.audit-mark) { grid-column: 1 / -1; }\n",""),
 ("    .setting { row-gap: var(--space-2); }","    .setting { row-gap: var(--space-2); }\n    .setting__closed { min-height: 0; padding-left: 24px; }"),
])
edit('tokens.css',[
 # IBM Plex Sans misplaces the marks of "Tổ", "Đỗ", "tiếp": in an English portal every name is Vietnamese still
 (""":root:lang(vi) {
    --font-sans: "Be Vietnam Pro", "IBM Plex Sans", system-ui, -apple-system, "Segoe UI", Roboto, Arial, sans-serif;
}

""",""),
 ('--font-sans: "IBM Plex Sans", "Be Vietnam Pro",','--font-sans: "Be Vietnam Pro", "IBM Plex Sans",'),
])
edit('overview.css',[("/* Short ways to what is done most. */\n.shortcuts { margin-top: var(--space-2); }\n","")])
edit('files.css',[(".files-top__list li {",".files-top__list button { text-align: left; }\n.files-top__list li {")])
