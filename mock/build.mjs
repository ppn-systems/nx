import fs from 'fs'; import {doc} from './lib.mjs'; import * as P from './pages.mjs';
const names={overview:P.overview,members:P.members,person:P.person,roles:P.roles,customers:P.customers,'customers-board':P.board,customer:P.customer,audit:P.audit,channels:P.channels,files:P.files,'files-figures':P.filesFigures,settings:P.settings,signin:P.signin,components:P.components,'members-filter':P.membersFilter,'members-selection':P.membersSelect,'audit-search':P.auditSearch,'audit-detail':P.auditDetail};
for (const [n,f] of Object.entries(names)) for (const t of ['light','dark']) fs.writeFileSync(`${n}${t==='dark'?'-dark':''}.html`, doc(n,t,f()).replace('layout.css">','layout.css">\n<link rel="stylesheet" href="css/mock-only.css">'));
await import('./trials.mjs');
