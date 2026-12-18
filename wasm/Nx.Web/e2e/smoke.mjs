// Browser proof for the Nx admin portal (prompt 28, Task 9). Not run in CI.
//
// What it does:
//   1. starts PostgreSQL (a throwaway local cluster, unless NX_SMOKE_PG_PORT points at a running one),
//   2. starts Nx.Host with one bootstrapped organization and owner,
//   3. publishes the portal (non-"dev" build id), writes the host WebSocket URL and pinned public key into the
//      published appsettings.json and serves the folder statically with the rules from wwwroot/_headers,
//   4. drives Chromium through sign-in, members, roles, restore, service worker, offline, cross-tab sign-out,
//      silent update and the first-load splash.
//
// Prerequisites: .NET 10 SDK on PATH (set NX_SMOKE_DOTNET_ARGS for extra publish/build arguments),
// Node 20+, Playwright resolvable by require('playwright'), PostgreSQL server binaries (initdb, pg_ctl, psql).
// Usage: node wasm/Nx.Web/e2e/smoke.mjs   (NX_SMOKE_SHOTS=<dir> also writes screenshots of every screen and checks for horizontal overflow)
// Exit code 0 and the final line "SMOKE PASSED" mean every step passed.

import { spawn, spawnSync } from 'node:child_process';
import { createRequire } from 'node:module';
import { createServer } from 'node:http';
import { existsSync, mkdirSync, mkdtempSync, readFileSync, readdirSync, rmSync, statSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { dirname, extname, join, resolve } from 'node:path';
import { fileURLToPath } from 'node:url';

const require = createRequire(import.meta.url);
const { chromium } = require('playwright');

const here = dirname(fileURLToPath(import.meta.url));
const repoRoot = resolve(here, '..', '..', '..');
const projectDir = join(repoRoot, 'wasm', 'Nx.Web');
const work = mkdtempSync(join(tmpdir(), 'nx-admin-smoke-'));
const extraDotnetArgs = (process.env.NX_SMOKE_DOTNET_ARGS ?? '').split(' ').filter(Boolean);

const BUILD_ID = 'smoke-1';
const OWNER_EMAIL = 'owner@acme.test';
const OWNER_NAME = 'Chủ Sở Hữu';
const OWNER_PASSWORD = 'Smoke-Owner-Pass-1!';
const ORG = 'acme';
const ROLE_SLUG = 'smoke-role';

const cleanups = [];
const results = [];

function log(message) {
    console.log(message);
}

function check(name, condition, detail = '') {
    results.push({ name, ok: Boolean(condition) });
    log(`${condition ? 'PASS' : 'FAIL'}  ${name}${condition || !detail ? '' : ` -- ${detail}`}`);
    if (!condition) {
        throw new Error(`step failed: ${name}${detail ? ` (${detail})` : ''}`);
    }
}

function run(command, args, options = {}) {
    const result = spawnSync(command, args, { encoding: 'utf8', ...options });
    if (result.status !== 0) {
        throw new Error(`${command} ${args.join(' ')} failed:\n${result.stdout}\n${result.stderr}`);
    }
    return result.stdout;
}

function sleep(ms) {
    return new Promise(done => setTimeout(done, ms));
}

async function freePort() {
    return await new Promise((done, fail) => {
        const probe = createServer();
        probe.listen(0, '127.0.0.1', () => {
            const { port } = probe.address();
            probe.close(() => done(port));
        });
        probe.on('error', fail);
    });
}

// ---------------------------------------------------------------- PostgreSQL

function findPgBin() {
    const candidates = ['/usr/lib/postgresql', '/usr/local/pgsql'];
    for (const root of candidates) {
        if (!existsSync(root)) { continue; }
        for (const version of readdirSync(root).sort().reverse()) {
            const bin = join(root, version, 'bin');
            if (existsSync(join(bin, 'initdb'))) { return bin; }
        }
    }
    return dirname(run('which', ['initdb']).trim());
}

async function startPostgres() {
    if (process.env.NX_SMOKE_PG_PORT) {
        return { port: Number(process.env.NX_SMOKE_PG_PORT), user: process.env.NX_SMOKE_PG_USER ?? 'postgres' };
    }
    const bin = findPgBin();
    const pgDir = join(work, 'pg');
    const data = join(pgDir, 'data');
    const port = await freePort();
    const asRoot = process.getuid?.() === 0;
    const wrap = command => (asRoot ? ['su', ['postgres', '-c', command]] : ['sh', ['-c', command]]);
    mkdirSync(pgDir, { recursive: true });
    if (asRoot) {
        // PostgreSQL refuses to run as root: give it its own directory under the (traversable) work folder.
        run('chmod', ['755', work]);
        run('chown', ['postgres', pgDir]);
    }
    const [sh, args] = wrap(`${bin}/initdb -D ${data} -A trust -U postgres`);
    run(sh, args);
    const [sh2, args2] = wrap(`${bin}/pg_ctl -D ${data} -o '-p ${port} -k ${pgDir} -c listen_addresses=127.0.0.1' -l ${pgDir}/pg.log -w start`);
    run(sh2, args2);
    cleanups.push(() => {
        const [s, a] = wrap(`${bin}/pg_ctl -D ${data} -m fast stop`);
        spawnSync(s, a);
    });
    log(`postgres started on 127.0.0.1:${port}`);
    return { port, user: 'postgres' };
}

function psql(pg, database, sql) {
    return run('psql', ['-h', '127.0.0.1', '-p', String(pg.port), '-U', pg.user, '-d', database, '-v', 'ON_ERROR_STOP=1', '-c', sql]);
}

// ------------------------------------------------------------------- Nx.Host

async function startHost(pg) {
    psql(pg, 'postgres', 'CREATE DATABASE nx_admin_smoke');
    const hostProject = join(repoRoot, 'server', 'Nx.Host', 'Nx.Host.csproj');
    log('building Nx.Host…');
    run('dotnet', ['build', hostProject, '-c', 'Release', ...extraDotnetArgs], { cwd: repoRoot, maxBuffer: 1 << 26 });
    const dll = join(repoRoot, 'artifacts', 'bin', 'Nx.Host', 'release', 'Nx.Host.dll');
    const port = await freePort();
    const baseEnv = {
        ...process.env,
        NX_ENVIRONMENT: 'Development',
        NX_WS_HOST: '127.0.0.1',
        NX_WS_PORT: String(port),
        NX_CERT_PATH: join(work, 'host.cert'),
        DOTNET_CLI_TELEMETRY_OPTOUT: '1',
    };
    const owner = {
        NX_BOOTSTRAP_ORG_SLUG: ORG,
        NX_BOOTSTRAP_ORG_NAME: 'Acme',
        NX_BOOTSTRAP_OWNER_EMAIL: OWNER_EMAIL,
        NX_BOOTSTRAP_OWNER_NAME: OWNER_NAME,
        NX_BOOTSTRAP_OWNER_PASSWORD: OWNER_PASSWORD,
    };

    // First start: migrate and bootstrap with the admin role, then switch to the least-privilege runtime role.
    const admin = `Host=127.0.0.1;Port=${pg.port};Database=nx_admin_smoke;Username=${pg.user}`;
    await runHostOnce(dll, { ...baseEnv, ...owner, NX_POSTGRES_CONNECTION_STRING: admin });
    psql(pg, 'nx_admin_smoke',
        "DO $$ BEGIN IF NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname='nx_runtime') THEN " +
        "CREATE USER nx_runtime WITH PASSWORD 'nx_runtime_smoke' NOSUPERUSER NOBYPASSRLS IN ROLE nx_app; END IF; END $$;");
    const runtime = `Host=127.0.0.1;Port=${pg.port};Database=nx_admin_smoke;Username=nx_runtime;Password=nx_runtime_smoke`;
    const host = await runHostOnce(dll, { ...baseEnv, NX_AUTO_MIGRATE: 'false', NX_POSTGRES_CONNECTION_STRING: runtime }, true);
    // The portal CSP allows ws://localhost:* only, so the page and the socket both use "localhost".
    return { wsUrl: `ws://localhost:${port}/ws/`, publicKey: host.publicKey };
}

function runHostOnce(dll, env, keepRunning = false) {
    return new Promise((done, fail) => {
        const child = spawn('dotnet', [dll], { env, stdio: ['ignore', 'pipe', 'pipe'] });
        let output = '';
        const timer = setTimeout(() => { child.kill(); fail(new Error(`Nx.Host did not start:\n${output}`)); }, 90000);
        const onData = chunk => {
            output += chunk.toString();
            const match = /ServerPublicKeyHex=([0-9a-f]{64})/.exec(output);
            if (match) {
                clearTimeout(timer);
                if (keepRunning) {
                    cleanups.push(() => child.kill());
                    done({ publicKey: match[1] });
                } else {
                    child.kill();
                    child.once('exit', () => done({ publicKey: match[1] }));
                }
            }
        };
        child.stdout.on('data', onData);
        child.stderr.on('data', onData);
        child.on('exit', code => { clearTimeout(timer); if (code) { fail(new Error(`Nx.Host exited ${code}:\n${output}`)); } });
    });
}

// --------------------------------------------------------------------- Portal

function publishPortal() {
    const out = join(work, 'publish');
    const filesToRestore = ['index.html', 'version.json'].map(name => join(projectDir, 'wwwroot', name));
    const originals = filesToRestore.map(file => readFileSync(file));
    log('publishing the portal…');
    try {
        run('dotnet', ['publish', join(projectDir, 'Nx.Web.csproj'), '-c', 'Release', '-o', out, `-p:AdminBuildId=${BUILD_ID}`, ...extraDotnetArgs],
            { cwd: repoRoot, maxBuffer: 1 << 27 });
    } finally {
        // The stamp target rewrites the tracked wwwroot files; put them back.
        filesToRestore.forEach((file, i) => writeFileSync(file, originals[i]));
    }
    return join(out, 'wwwroot');
}

const MIME = {
    '.html': 'text/html; charset=utf-8', '.js': 'text/javascript; charset=utf-8', '.css': 'text/css; charset=utf-8',
    '.json': 'application/json; charset=utf-8', '.wasm': 'application/wasm', '.dat': 'application/octet-stream',
    '.png': 'image/png', '.ico': 'image/x-icon', '.svg': 'image/svg+xml', '.webmanifest': 'application/manifest+json',
};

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

async function serve(root) {
    const rules = parseHeaders(readFileSync(join(root, '_headers'), 'utf8'));
    const state = { versionBuild: null, appsettings: null, hits: new Map(), errors: [] };
    const server = createServer((request, response) => {
        const url = new URL(request.url, 'http://localhost');
        let path = decodeURIComponent(url.pathname);
        state.hits.set(path, (state.hits.get(path) ?? 0) + 1);

        const send = (status, body, type, extra = {}) => {
            const headers = { 'Content-Type': type, ...extra };
            for (const rule of rules) {
                if (matches(rule.pattern, path)) {
                    for (const [name, value] of rule.headers) { headers[name] = value; }
                }
            }
            response.writeHead(status, headers);
            response.end(body);
        };

        if (path === '/version.json' && state.versionBuild) {
            return send(200, JSON.stringify({ build: state.versionBuild }), MIME['.json']);
        }
        if (path === '/appsettings.json' && state.appsettings) {
            return send(200, JSON.stringify(state.appsettings), MIME['.json']);
        }

        let file = join(root, path);
        if (path === '/' || !existsSync(file) || !statSync(file).isFile() || path.startsWith('/_headers') || path.startsWith('/_redirects')) {
            // _redirects: /* /index.html 200 (single-page fallback), only for paths that are not files.
            if (path.includes('.') && !path.endsWith('.html')) {
                return send(404, 'not found', 'text/plain');
            }
            file = join(root, 'index.html');
            path = '/index.html';
        }
        const type = MIME[extname(file)] ?? 'application/octet-stream';
        const accepts = request.headers['accept-encoding'] ?? '';
        if (accepts.includes('br') && existsSync(`${file}.br`)) {
            return send(200, readFileSync(`${file}.br`), type, { 'Content-Encoding': 'br', Vary: 'Accept-Encoding' });
        }
        if (accepts.includes('gzip') && existsSync(`${file}.gz`)) {
            return send(200, readFileSync(`${file}.gz`), type, { 'Content-Encoding': 'gzip', Vary: 'Accept-Encoding' });
        }
        return send(200, readFileSync(file), type);
    });
    await new Promise(done => server.listen(0, '127.0.0.1', done));
    cleanups.push(() => server.close());
    state.base = `http://localhost:${server.address().port}`;
    return state;
}

// ---------------------------------------------------------------------- Steps

async function signIn(page, base, { remember = true } = {}) {
    await page.goto(`${base}/login`);
    await page.waitForSelector('#login-submit', { timeout: 60000 });
    if (await page.locator('#login-org').count()) { await page.fill('#login-org', ORG); }
    await page.fill('#login-email', OWNER_EMAIL);
    await page.fill('#login-password', OWNER_PASSWORD);
    const box = page.locator('#login-remember');
    check(`remember-me is ticked by default (${remember ? 'keep' : 'untick'})`, await box.isChecked());
    if (!remember) { await box.uncheck(); }
    await page.click('#login-submit');
}

async function main() {
    const pg = await startPostgres();
    const host = await startHost(pg);
    log(`Nx.Host listening on ${host.wsUrl}`);

    const root = publishPortal();
    check('publish produced index.html, _headers and _redirects',
        ['index.html', '_headers', '_redirects'].every(name => existsSync(join(root, name))));
    const settings = { Server: { WebSocketUrl: host.wsUrl, PublicKeyHex: host.publicKey, OrganizationSlug: '' } };
    writeFileSync(join(root, 'appsettings.json'), JSON.stringify(settings, null, 2));
    // The precompressed copies still hold the template: drop them so the edited file is what gets served.
    rmSync(join(root, 'appsettings.json.br'), { force: true });
    rmSync(join(root, 'appsettings.json.gz'), { force: true });
    const site = await serve(root);
    log(`portal served at ${site.base}`);

    const browser = await chromium.launch();
    cleanups.push(() => browser.close());

    const consoleLines = [];
    const watched = [];
    const watch = page => {
        watched.push(page);
        page.on('console', message => consoleLines.push(`[${message.type()}] ${message.text()}`));
        page.on('pageerror', error => consoleLines.push(`[pageerror] ${error.message}`));
        page.on('requestfailed', request => consoleLines.push(`[requestfailed] ${request.url()} ${request.failure()?.errorText}`));
    };

    try {
        // ---- Configuration error: empty key never opens a WebSocket.
        {
            const context = await browser.newContext({ locale: 'vi-VN' });
            const page = await context.newPage();
            watch(page);
            let sockets = 0;
            page.on('websocket', () => { sockets += 1; });
            site.appsettings = { Server: { WebSocketUrl: host.wsUrl, PublicKeyHex: '', OrganizationSlug: '' } };
            await page.goto(`${site.base}/login`);
            await page.waitForSelector('section.card[role="alert"]', { timeout: 60000 });
            await sleep(1500);
            const configText = await page.evaluate(() => document.body.innerText);
            check('empty PublicKeyHex shows the configuration error page', configText.includes('Cấu hình máy chủ'), configText.slice(0, 200));
            check('empty PublicKeyHex opens no WebSocket', sockets === 0, `sockets=${sockets}`);
            site.appsettings = null;
            await context.close();
        }

        // ---- Sign-in, members, roles, reload.
        const context = await browser.newContext({ locale: 'vi-VN' });
        const page = await context.newPage();
        watch(page);
        await signIn(page, site.base);
        await page.waitForSelector(`td.member-name:has-text("${OWNER_NAME}")`, { timeout: 60000 });
        check('members page lists the owner after sign-in', page.url().endsWith('/members'));

        await page.click('nav a[href="roles"]');
        await page.waitForSelector('#roles-new');
        await page.click('#roles-new');
        await page.fill('#role-slug', ROLE_SLUG);
        await page.fill('#role-name', 'Smoke role');
        await page.locator('.dialog input[type="checkbox"]').first().check();
        await page.click('#role-save');
        await page.waitForSelector(`td.role-slug:text-is("${ROLE_SLUG}")`, { timeout: 30000 });
        check('custom role created and listed', true);

        await page.reload();
        await page.waitForSelector(`td.role-slug:text-is("${ROLE_SLUG}")`, { timeout: 60000 });
        check('still signed in after reload and the role is listed', (await page.locator('#login-submit').count()) === 0);

        // ---- Delete: create a second custom role, delete it after the confirm dialog.
        await page.click('#roles-new');
        await page.fill('#role-slug', `${ROLE_SLUG}-2`);
        await page.fill('#role-name', 'Smoke role 2');
        await page.click('#role-save');
        const rowTwo = page.locator(`tr:has(td.role-slug:text-is("${ROLE_SLUG}-2"))`);
        await rowTwo.waitFor({ timeout: 30000 });
        await rowTwo.locator('button.act-delete').click();
        await page.locator('.dialog button.btn--danger').click();
        await rowTwo.waitFor({ state: 'detached', timeout: 30000 });
        check('custom role deleted after the confirm dialog (DeleteCustomRole against the real server)',
            (await page.locator(`td.role-slug:text-is("${ROLE_SLUG}")`).count()) === 1);

        // ---- Member administration (prompt 29): provision, lock, status cell, audit log, devices.
        {
            const memberName = 'Smoke Member';
            await page.click('nav a[href="members"]');
            await page.waitForSelector('#members-add');
            await page.click('#members-add');
            await page.fill('#pv-name', memberName);
            await page.fill('#pv-email', 'smoke.member@acme.test');
            await page.fill('#pv-password', 'Smoke-Member-Pass-1!');
            await page.locator('.dialog button[type="submit"]').click();
            const memberRow = page.locator(`tr:has(td.member-name:text-is("${memberName}"))`);
            await memberRow.waitFor({ timeout: 30000 });
            check('provisioned member is listed with an active status',
                (await memberRow.locator('td.member-status').innerText()).trim() === 'Hoạt động'
                || (await memberRow.locator('td.member-status').innerText()).trim() === 'Đã mời');
            const ownerRow = page.locator(`tr:has(td.member-name:text-is("${OWNER_NAME}"))`);
            check('the signed-in owner row has no lock, edit or reset action',
                (await ownerRow.locator('.act-lock, .act-edit, .act-reset').count()) === 0);

            await memberRow.locator('.act-lock').click();
            await page.click('#lock-confirm');
            await page.waitForFunction(
                name => [...document.querySelectorAll('tr')].some(r => r.querySelector('td.member-name')?.textContent === name
                    && r.querySelector('td.member-status')?.textContent.trim() === 'Đã khoá'),
                memberName, { timeout: 30000 });
            check('locking the member changes its status cell to "Đã khoá"', true);

            await page.click('nav a[href="audit"]');
            await page.waitForSelector('tr.audit-row', { timeout: 30000 });
            const newest = page.locator('tr.audit-row').first();
            const newestText = await newest.innerText();
            check('/audit newest row names the owner as actor and the locked member as target',
                newestText.includes(OWNER_NAME) && newestText.includes(memberName) && newestText.includes('đã khoá tài khoản'), newestText);
            const unsafe = await page.evaluate(() => document.querySelectorAll('#audit-table img, #audit-table script').length);
            check('the audit table renders data as text only', unsafe === 0);

            await page.click('nav a[href="members"]');
            await memberRow.waitFor({ timeout: 30000 });
            await memberRow.locator('.act-devices').click();
            await page.waitForSelector('#sessions-table');
            check('the devices button opens /members/{id}/sessions', /\/members\/[0-9a-f-]{36}\/sessions$/.test(page.url()));
        }

        // ---- (a) restore on a new page without the sign-in form.
        await page.close();
        const restored = await context.newPage();
        watch(restored);
        await restored.addInitScript(() => {
            window.__sawLogin = false;
            new MutationObserver(() => { if (document.getElementById('login-submit')) { window.__sawLogin = true; } })
                .observe(document, { childList: true, subtree: true });
        });
        await restored.goto(`${site.base}/`);
        await restored.waitForSelector(`td.member-name:has-text("${OWNER_NAME}")`, { timeout: 60000 });
        check('(a) a new page restores the session and lands on /members', restored.url().endsWith('/members'));
        check('(a) the sign-in form never appeared during restore', !(await restored.evaluate(() => window.__sawLogin)));

        // ---- (b) vault contents.
        const storage = await restored.evaluate(() => ({
            local: Object.fromEntries(Object.keys(localStorage).map(key => [key, localStorage.getItem(key)])),
            session: Object.fromEntries(Object.keys(sessionStorage).map(key => [key, sessionStorage.getItem(key)])),
        }));
        const entry = JSON.parse(storage.local['nx.admin.session'] ?? 'null');
        check('(b) localStorage has nx.admin.session and nx.admin.device', Boolean(entry) && Boolean(storage.local['nx.admin.device']));
        check('(b) the vault holds only token, organizationSlug, memberId, displayName',
            JSON.stringify(Object.keys(entry).sort()) === JSON.stringify(['displayName', 'memberId', 'organizationSlug', 'token']));
        check('(b) no password in any browser storage', !JSON.stringify(storage).includes(OWNER_PASSWORD));
        check('(b) no cookie is set', (await context.cookies()).length === 0);

        // ---- (c) service worker: warm, then nothing is downloaded again.
        await restored.evaluate(async () => { await navigator.serviceWorker.ready; });
        const manifestText = await (await restored.request.get(`${site.base}/service-worker-assets.js`)).text();
        const manifest = JSON.parse(manifestText.slice(manifestText.indexOf('{'), manifestText.lastIndexOf('}') + 1));
        const lazy = /(^|\/)icudt[^/]*\.dat$|\.resources(\.[^/.]+)?\.wasm$/;
        const skipped = /^(_headers|_redirects)$|\.(br|gz)$|\.pdb$|^(appsettings(\..+)?\.json|version\.json|service-worker\.js|service-worker-assets\.js|index\.html)$/;
        const expectedWarm = manifest.assets.filter(a => !skipped.test(a.url) && !lazy.test(a.url));
        let warmed = 0;
        for (let i = 0; i < 240 && warmed < expectedWarm.length; i += 1) {
            warmed = await restored.evaluate(async () => {
                const names = (await caches.keys()).filter(n => n.startsWith('nx-admin-'));
                let count = 0;
                for (const name of names) {
                    const cache = await caches.open(name);
                    const stored = await cache.match('/__nx-admin-hashes__');
                    if (stored) { count = Math.max(count, Object.keys(await stored.json()).length); }
                }
                return count;
            });
            if (warmed < expectedWarm.length) { await sleep(500); }
        }
        check('(c) the service worker warmed every manifest asset', warmed >= expectedWarm.length, `${warmed}/${expectedWarm.length}`);
        site.hits.clear();
        const swResponses = [];
        restored.on('response', response => { if (response.url().includes('/_framework/')) { swResponses.push(response); } });
        await restored.reload();
        await restored.waitForSelector(`td.member-name:has-text("${OWNER_NAME}")`, { timeout: 60000 });
        const frameworkHits = [...site.hits.keys()].filter(path => path.startsWith('/_framework/'));
        check('(c) every _framework/ response comes from the service worker',
            swResponses.length > 0 && swResponses.every(response => response.fromServiceWorker()),
            `${swResponses.filter(r => !r.fromServiceWorker()).length} not from the worker`);
        check('(c) the second load downloads nothing from /_framework/', frameworkHits.length === 0, frameworkHits.slice(0, 3).join(', '));

        // ---- (d) offline reload renders the shell with the banner.
        await context.setOffline(true);
        await restored.reload();
        await restored.waitForSelector('#boot-text, #offline-banner', { timeout: 60000 });
        const offlineText = await restored.evaluate(() => document.body.innerText);
        check('(d) offline reload renders the shell with "Mất kết nối"', offlineText.includes('Mất kết nối'), offlineText.slice(0, 120));
        await context.setOffline(false);
        await restored.waitForSelector(`td.member-name:has-text("${OWNER_NAME}")`, { timeout: 60000 });
        check('(d) reconnects by itself when the network returns', (await restored.locator('#offline-banner').count()) === 0);

        // ---- (e) sign-out in one tab signs out the other.
        const second = await context.newPage();
        watch(second);
        await second.goto(`${site.base}/`);
        await second.waitForSelector(`td.member-name:has-text("${OWNER_NAME}")`, { timeout: 60000 });
        await restored.click('#sign-out');
        const started = Date.now();
        await second.waitForSelector('#login-submit', { timeout: 5000 });
        check('(e) the second tab shows /login within 5 s of sign-out', Date.now() - started <= 5000 && second.url().endsWith('/login'));
        await restored.waitForSelector('#login-submit', { timeout: 10000 });
        await second.close();

        // ---- (f) silent update: a different build id reloads exactly once.
        const updater = await context.newPage();
        watch(updater);
        let loads = 0;
        updater.on('load', () => { loads += 1; });
        site.versionBuild = 'smoke-2';
        await updater.goto(`${site.base}/login`);
        await updater.waitForSelector('#login-submit', { timeout: 60000 });
        await sleep(30000);
        check('(f) a changed version.json reloads the page exactly once', loads === 2, `loads=${loads}`);
        site.versionBuild = null;
        await context.close();

        // ---- (g) first-load splash percentage on a throttled fresh context.
        const slowContext = await browser.newContext({ locale: 'vi-VN' });
        const slow = await slowContext.newPage();
        watch(slow);
        const cdp = await slowContext.newCDPSession(slow);
        await cdp.send('Network.enable');
        await cdp.send('Network.emulateNetworkConditions', { offline: false, latency: 40, downloadThroughput: 700 * 1024, uploadThroughput: 700 * 1024 });
        // Sample inside the page on every animation frame: the load can finish in well under a second, which is too
        // fast for polling from Node (a 100 ms poll can miss every intermediate value).
        await slow.addInitScript(() => {
            window.__nxSamples = [];
            const tick = () => {
                const match = /(\d+)%/.exec(document.getElementById('boot-text')?.textContent ?? '');
                if (match) { window.__nxSamples.push(Number(match[1])); }
                window.requestAnimationFrame(tick);
            };
            window.requestAnimationFrame(tick);
        });
        await slow.goto(`${site.base}/login`);
        await slow.waitForSelector('#login-submit', { timeout: 120000 });
        const samples = await slow.evaluate(() => window.__nxSamples);
        const distinct = [...new Set(samples)];
        const increasing = distinct.every((value, index) => index === 0 || value > distinct[index - 1]);
        check('(g) the splash shows a percentage that increases before the app appears',
            distinct.length >= 3 && increasing, `samples=${distinct.join(',')}`);
        await slowContext.close();

        // ---- Not remembered: nothing in localStorage, a new context starts at /login.
        const tabContext = await browser.newContext({ locale: 'vi-VN' });
        const tab = await tabContext.newPage();
        watch(tab);
        await signIn(tab, site.base, { remember: false });
        await tab.waitForSelector(`td.member-name:has-text("${OWNER_NAME}")`, { timeout: 60000 });
        const kept = await tab.evaluate(() => ({ local: localStorage.getItem('nx.admin.session'), session: sessionStorage.getItem('nx.admin.session') }));
        check('unticked "remember": localStorage has no nx.admin.session', kept.local === null && kept.session !== null);
        const fresh = await (await browser.newContext({ locale: 'vi-VN' })).newPage();
        await fresh.goto(`${site.base}/`);
        await fresh.waitForSelector('#login-submit', { timeout: 60000 });
        check('unticked "remember": a new browser context starts at /login', fresh.url().endsWith('/login'));
        await tabContext.close();

        // ---- Optional: NX_SMOKE_SHOTS=<dir> writes screenshots of every screen (light/dark, desktop/narrow) and checks
        // that no page scrolls horizontally. Not part of the pass criteria otherwise.
        if (process.env.NX_SMOKE_SHOTS) {
            const dir = process.env.NX_SMOKE_SHOTS;
            mkdirSync(dir, { recursive: true });
            for (const scheme of ['light', 'dark']) {
                for (const [label, width, height] of [['wide', 1280, 800], ['narrow', 400, 800], ['edge899', 899, 800], ['edge900', 900, 800], ['tiny360', 360, 700]]) {
                    const shotContext = await browser.newContext({ locale: 'vi-VN', colorScheme: scheme, viewport: { width, height } });
                    const shot = await shotContext.newPage();
                    watch(shot);
                    const name = `${scheme}-${label}`;
                    await shot.goto(`${site.base}/login`);
                    await shot.waitForSelector('#login-submit', { timeout: 60000 });
                    await shot.screenshot({ path: join(dir, `${name}-signin.png`) });
                    await signIn(shot, site.base);
                    await shot.waitForSelector(`td.member-name:has-text("${OWNER_NAME}")`, { timeout: 60000 });
                    for (const route of ['members', 'roles', 'audit', 'sessions']) {
                        await shot.click(`nav a[href="${route}"]`);
                        await shot.waitForSelector(route === 'audit' ? '#audit-table' : `#${route}-table`, { timeout: 30000 });
                        await sleep(400);
                        await shot.screenshot({ path: join(dir, `${name}-${route}.png`), fullPage: true });
                        const overflow = await shot.evaluate(() => document.documentElement.scrollWidth - document.documentElement.clientWidth);
                        check(`${name} ${route}: no horizontal page overflow`, overflow <= 0, `overflow ${overflow}px`);
                    }
                    await shot.click('nav a[href="members"]');
                    await shot.waitForSelector('#members-add');
                    await shot.click('#members-add');
                    await shot.waitForSelector('.dialog');
                    await sleep(500);
                    await shot.screenshot({ path: join(dir, `${name}-dialog.png`) });
                    await shotContext.close();
                }
            }
        }

        const bad = consoleLines.filter(line => /OWNER_PASSWORD|Smoke-Owner/.test(line));
        check('the browser console never shows the password', bad.length === 0);
        log('SMOKE PASSED');
    } catch (error) {
        for (const open of watched) {
            if (open.isClosed()) { continue; }
            const body = await open.evaluate(() => `${location.href}\n${document.body.innerText}`).catch(() => '(unreadable)');
            log(`page state:\n${body.slice(0, 600)}`);
        }
        log(`browser console:\n${consoleLines.slice(-60).join('\n')}`);
        throw error;
    }
}

let exitCode = 0;
try {
    await main();
} catch (error) {
    console.error(error);
    log('SMOKE FAILED');
    exitCode = 1;
} finally {
    for (const cleanup of cleanups.reverse()) {
        try { await cleanup(); } catch { /* best effort */ }
    }
    rmSync(work, { recursive: true, force: true });
}
process.exit(exitCode);
