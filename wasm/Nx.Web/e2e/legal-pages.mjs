// Browser proof for the static legal pages (prompt 343). Not run in CI.
//
// Copies wwwroot to a temp directory, renders the pages with sample ADMIN_LEGAL_* values, serves them with the
// rules of _headers (directory index first, single-page fallback only for missing non-file paths) and opens
// /privacy/ and /data-deletion/ with JavaScript disabled. Exit code 0 and the final line "LEGAL PAGES PASSED"
// mean every check passed.
// Usage: node wasm/Nx.Web/e2e/legal-pages.mjs   (needs Node 20+, bash and Playwright resolvable by require('playwright'))

import { spawnSync } from 'node:child_process';
import { createRequire } from 'node:module';
import { createServer } from 'node:http';
import { cpSync, existsSync, mkdtempSync, readFileSync, rmSync, statSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { dirname, extname, join, resolve } from 'node:path';
import { fileURLToPath } from 'node:url';

const require = createRequire(import.meta.url);
const { chromium } = require('playwright');

const here = dirname(fileURLToPath(import.meta.url));
const projectDir = resolve(here, '..');
const work = mkdtempSync(join(tmpdir(), 'nx-legal-pages-'));
const root = join(work, 'wwwroot');

const OPERATOR = 'Example Operator Ltd';
const ADDRESS = '1 Example Street, Hanoi';
const EMAIL = 'privacy@example.test';
const EFFECTIVE = '2026-12-21';
const RETENTION = 'about 35 days';

const PAGES = {
    '/privacy/': {
        h1: 'Privacy Policy',
        sections: ['scope', 'roles', 'organization-responsibilities', 'data-we-process', 'purposes', 'platforms',
            'sharing-and-subprocessors', 'international-transfers', 'retention', 'backups', 'security', 'breach-notification',
            'your-rights', 'exercising-rights', 'identity-verification', 'children', 'cookies-and-storage', 'disclaimers',
            'governing-law', 'changes', 'contact'],
    },
    '/data-deletion/': {
        h1: 'Data Deletion Instructions',
        sections: ['overview', 'who-to-ask', 'how-to-request', 'what-to-include', 'identity-verification', 'what-happens',
            'timeframe', 'confirmation', 'backups-and-exceptions', 'facebook-settings', 'zalo-and-staff', 'complaints', 'contact'],
    },
};

const MIME = {
    '.html': 'text/html; charset=utf-8', '.css': 'text/css; charset=utf-8', '.js': 'text/javascript; charset=utf-8',
    '.json': 'application/json; charset=utf-8', '.png': 'image/png', '.ico': 'image/x-icon', '.svg': 'image/svg+xml',
};

let failures = 0;
function check(name, condition, detail = '') {
    if (!condition) { failures += 1; }
    console.log(`${condition ? 'PASS' : 'FAIL'}  ${name}${condition || !detail ? '' : ` -- ${detail}`}`);
}

function parseHeaders(text) {
    const rules = [];
    let current = null;
    for (const raw of text.split(/\r?\n/)) {
        if (!raw.trim()) { continue; }
        if (!/^\s/.test(raw)) {
            current = { pattern: raw.trim(), headers: [] };
            rules.push(current);
        } else if (current) {
            const index = raw.indexOf(':');
            current.headers.push([raw.slice(0, index).trim(), raw.slice(index + 1).trim()]);
        }
    }
    return rules;
}

function matches(pattern, path) {
    if (pattern === path) { return true; }
    if (pattern.endsWith('/*')) { return path.startsWith(pattern.slice(0, -1)); }
    return false;
}

async function serve() {
    const rules = parseHeaders(readFileSync(join(root, '_headers'), 'utf8'));
    const server = createServer((request, response) => {
        const path = decodeURIComponent(new URL(request.url, 'http://localhost').pathname);
        const send = (status, body, type) => {
            const headers = { 'Content-Type': type };
            for (const rule of rules) {
                if (matches(rule.pattern, path)) { for (const [name, value] of rule.headers) { headers[name] = value; } }
            }
            response.writeHead(status, headers);
            response.end(body);
        };
        const file = join(root, path);
        if (path !== '/' && existsSync(file) && statSync(file).isFile()) {
            return send(200, readFileSync(file), MIME[extname(file)] ?? 'application/octet-stream');
        }
        const index = join(root, path, 'index.html');
        if (path.endsWith('/') && existsSync(index)) {
            return send(200, readFileSync(index), MIME['.html']);
        }
        if (path.includes('.')) { return send(404, 'not found', 'text/plain'); }
        return send(200, readFileSync(join(root, 'index.html')), MIME['.html']);
    });
    await new Promise(done => server.listen(0, '127.0.0.1', done));
    return { server, base: `http://localhost:${server.address().port}` };
}

function monitor(page, problems) {
    page.on('console', message => {
        if (/content security policy|refused to/i.test(message.text())) { problems.push(`csp: ${message.text()}`); }
    });
    page.on('requestfailed', request => problems.push(`failed: ${request.url()}`));
    page.on('response', response => { if (response.status() >= 400) { problems.push(`${response.status()}: ${response.url()}`); } });
}

let browser;
let site;
try {
    cpSync(join(projectDir, 'wwwroot'), root, { recursive: true });
    const render = spawnSync('bash', [join(projectDir, 'deploy', 'render-legal-pages.sh'), root], {
        encoding: 'utf8',
        env: {
            ...process.env,
            ADMIN_LEGAL_OPERATOR_NAME: OPERATOR, ADMIN_LEGAL_OPERATOR_ADDRESS: ADDRESS, ADMIN_LEGAL_CONTACT_EMAIL: EMAIL,
            ADMIN_LEGAL_EFFECTIVE_DATE: EFFECTIVE, ADMIN_LEGAL_BACKUP_RETENTION: RETENTION,
        },
    });
    check('render-legal-pages.sh exits 0', render.status === 0, render.stderr);

    site = await serve();
    browser = await chromium.launch();
    const expectedCsp = parseHeaders(readFileSync(join(root, '_headers'), 'utf8'))[0].headers
        .find(([name]) => name === 'Content-Security-Policy')[1];

    const noScript = await browser.newContext({ javaScriptEnabled: false });
    const withScript = await browser.newContext({ viewport: { width: 390, height: 800 } });
    for (const [path, spec] of Object.entries(PAGES)) {
        const problems = [];
        const page = await noScript.newPage();
        monitor(page, problems);
        const response = await page.goto(`${site.base}${path}`);
        check(`${path} answers 200`, response.status() === 200);
        check(`${path} sends the portal CSP`, response.headers()['content-security-policy'] === expectedCsp);
        check(`${path} is not the single-page shell`, (await page.title()).toLowerCase() !== 'nx admin');
        check(`${path} <h1> is "${spec.h1}"`, (await page.locator('h1').innerText()).trim() === spec.h1);
        for (const id of spec.sections) {
            check(`${path} section #${id} is visible`, await page.locator(`h2#${id}`).isVisible());
        }
        const text = await page.locator('body').innerText();
        check(`${path} shows the operator name`, text.includes(OPERATOR));
        check(`${path} shows the contact e-mail`, text.includes(EMAIL));
        check(`${path} shows the effective date`, text.includes(EFFECTIVE));
        check(`${path} has no leftover token`, !text.includes('{{'));
        const hrefs = await page.locator('a[href^="mailto:"]').evaluateAll(links => links.map(link => link.getAttribute('href')));
        check(`${path} mailto links are correct`, hrefs.length > 0 && hrefs.every(href => href === `mailto:${EMAIL}`), hrefs.join(','));
        const tocTargets = await page.locator('nav.toc a[href^="#"]').evaluateAll(links => links.map(link => link.getAttribute('href').slice(1)));
        const resolved = await page.evaluate(ids => ids.every(id => document.getElementById(id) !== null), tocTargets);
        check(`${path} every table-of-contents link resolves`, tocTargets.length === spec.sections.length && resolved);
        check(`${path} loaded with no CSP violation or failed request`, problems.length === 0, problems.join(' | '));
        await page.close();

        const scripted = await withScript.newPage();
        await scripted.goto(`${site.base}${path}`);
        check(`${path} has no Blazor runtime`, await scripted.evaluate(() => typeof window.Blazor === 'undefined'));
        const overflow = await scripted.evaluate(() => document.documentElement.scrollWidth <= window.innerWidth);
        check(`${path} has no horizontal overflow at 390 px`, overflow);
        await scripted.screenshot({ path: join(work, `${path.replaceAll('/', '')}.png`), fullPage: true });
        await scripted.close();
    }
} finally {
    if (browser) { await browser.close(); }
    if (site) { site.server.close(); }
    rmSync(work, { recursive: true, force: true });
}

if (failures > 0) {
    console.log(`LEGAL PAGES FAILED (${failures})`);
    process.exit(1);
}
console.log('LEGAL PAGES PASSED');
