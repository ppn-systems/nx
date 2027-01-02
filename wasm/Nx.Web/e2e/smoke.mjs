// Browser proof for the Nx admin portal (prompt 28, Task 9). Not run in CI.
//
// What it does:
//   1. starts PostgreSQL (a throwaway local cluster, unless NX_SMOKE_PG_PORT points at a running one),
//   2. starts Nx.Host with one bootstrapped organization and owner, and a stand-in for the Sidecar and the object
//      store on another port,
//   3. publishes the portal (non-"dev" build id), writes the host WebSocket URL and pinned public key into the
//      published appsettings.json and serves the folder statically with the rules from wwwroot/_headers, with the
//      stand-in's address added to connect-src and to Storage:Origin as a deployment does,
//   4. drives Chromium through sign-in, members, roles, dialogs by keyboard, restore, service worker, offline, cross-tab sign-out,
//      silent update and the first-load splash.
//
// Prerequisites: .NET 10 SDK on PATH (set NX_SMOKE_DOTNET_ARGS for extra publish/build arguments),
// Node 20+, Playwright resolvable by require('playwright'), PostgreSQL server binaries (initdb, pg_ctl, psql).
// Usage: node wasm/Nx.Web/e2e/smoke.mjs   (NX_SMOKE_SHOTS=<dir> also writes screenshots of every screen and checks for horizontal overflow)
// Exit code 0 and the final line "SMOKE PASSED" mean every step passed.

import { randomBytes } from 'node:crypto';
import { spawn, spawnSync } from 'node:child_process';
import { createRequire } from 'node:module';
import { createServer } from 'node:http';
import { cpSync, existsSync, mkdirSync, mkdtempSync, readFileSync, readdirSync, rmSync, statSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { deflateSync } from 'node:zlib';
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
const ORGANIZATION = 'acme';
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

// The links to the pages of the open area that are seen: the line of pages below 1280 px, the menu from there.
const PAGE_LINKS = '.strip a:visible, .area-pages a:visible';

function pageLink(page, name) {
    return page.locator(`.strip a[href="${name}"]:visible, .area-pages a[href="${name}"]:visible`);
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


// Channel accounts (prompt 40): the smoke runs no Zalo connector, so it plays the connector's part through the
// database exactly as the real one does (command rows plus pg_notify), and draws a stand-in QR image.

function psqlScalar(pg, database, sql) {
    return run('psql', ['-h', '127.0.0.1', '-p', String(pg.port), '-U', pg.user, '-d', database, '-t', '-A', '-v', 'ON_ERROR_STOP=1', '-c', sql]).trim();
}

// Storage use (prompt 525): stored files are written straight into the database (about 4.3 GB in all), with a public
// room whose name the owner may read and a private one the owner is not in.
function seedStorage(pg) {
    psql(pg, 'nx_admin_smoke', `
        WITH owner AS (SELECT organization_id, id FROM member WHERE email_normalized = '${OWNER_EMAIL}'),
             room_rows AS (
                 INSERT INTO room (organization_id, id, kind, name, created_by)
                 SELECT organization_id, r.id::uuid, r.kind, r.name, owner.id FROM owner,
                     (VALUES ('01930000-0000-7000-8000-0000000052a1', 2, 'Thông báo toàn trường'),
                             ('01930000-0000-7000-8000-0000000052a2', 3, 'Họp kín ban giám hiệu')) AS r(id, kind, name)
                 RETURNING id)
        INSERT INTO storage_object (organization_id, id, uploader_id, room_id, purpose, object_key,
                                    original_file_name, content_type, size_bytes, status, created_at)
        SELECT organization_id, gen_random_uuid(), CASE WHEN f.purpose = 5 THEN NULL ELSE owner.id END, f.room::uuid,
               f.purpose, 'smoke-525/' || f.n, 'f', 'application/pdf', f.mb * 1048576::bigint, f.status,
               now() - f.months * interval '1 month'
        FROM owner, (VALUES
            (1, 4, '01930000-0000-7000-8000-0000000052a1', 1900, 2, 0),
            (2, 4, '01930000-0000-7000-8000-0000000052a2', 700, 2, 1),
            (3, 4, NULL, 300, 2, 2),
            (4, 5, NULL, 900, 2, 3),
            (5, 6, NULL, 500, 2, 1),
            (6, 1, NULL, 4, 2, 5),
            (7, 4, NULL, 100, 3, 4)) AS f(n, purpose, room, mb, status, months)`);
}

function clearStorage(pg) {
    psql(pg, 'nx_admin_smoke', `DELETE FROM storage_object WHERE object_key LIKE 'smoke-525/%';
        DELETE FROM room WHERE id IN ('01930000-0000-7000-8000-0000000052a1', '01930000-0000-7000-8000-0000000052a2');
        UPDATE organization SET storage_limit_bytes = NULL`);
}

function crc32(buffer) {
    let crc = 0xffffffff;
    for (const byte of buffer) {
        crc ^= byte;
        for (let k = 0; k < 8; k += 1) { crc = crc & 1 ? (crc >>> 1) ^ 0xedb88320 : crc >>> 1; }
    }
    return (crc ^ 0xffffffff) >>> 0;
}

function pngChunk(type, data) {
    const body = Buffer.concat([Buffer.from(type, 'ascii'), data]);
    const length = Buffer.alloc(4);
    length.writeUInt32BE(data.length);
    const crc = Buffer.alloc(4);
    crc.writeUInt32BE(crc32(body));
    return Buffer.concat([length, body, crc]);
}

// A 33x33-module grayscale PNG that looks like a QR code (finder squares plus pseudo-random modules); it does not scan.
function standInQrPngBase64() {
    const modules = 33;
    const scale = 8;
    const size = modules * scale;
    const dark = (x, y) => {
        const finder = (fx, fy) => {
            const dx = x - fx;
            const dy = y - fy;
            if (dx < 0 || dy < 0 || dx > 6 || dy > 6) { return null; }
            return dx === 0 || dy === 0 || dx === 6 || dy === 6 || (dx >= 2 && dx <= 4 && dy >= 2 && dy <= 4);
        };
        for (const [fx, fy] of [[0, 0], [modules - 7, 0], [0, modules - 7]]) {
            const hit = finder(fx, fy);
            if (hit !== null) { return hit; }
        }
        if ((x <= 7 && y <= 7) || (x >= modules - 8 && y <= 7) || (x <= 7 && y >= modules - 8)) { return false; }
        return ((x * 7919 + y * 104729 + x * y * 31) % 5) < 2;
    };
    const rows = [];
    for (let y = 0; y < size; y += 1) {
        const row = Buffer.alloc(size + 1);
        for (let x = 0; x < size; x += 1) { row[x + 1] = dark(Math.floor(x / scale), Math.floor(y / scale)) ? 0 : 255; }
        rows.push(row);
    }
    const header = Buffer.alloc(13);
    header.writeUInt32BE(size, 0);
    header.writeUInt32BE(size, 4);
    header[8] = 8; // bit depth
    header[9] = 0; // grayscale
    const png = Buffer.concat([
        Buffer.from([0x89, 0x50, 0x4e, 0x47, 0x0d, 0x0a, 0x1a, 0x0a]),
        pngChunk('IHDR', header),
        pngChunk('IDAT', deflateSync(Buffer.concat(rows))),
        pngChunk('IEND', Buffer.alloc(0)),
    ]);
    return png.toString('base64');
}

function commandCount(pg) {
    return Number(psqlScalar(pg, 'nx_admin_smoke', 'SELECT count(*) FROM omni_connector_command WHERE kind = 1'));
}

async function waitForNewCommand(pg, before) {
    for (let i = 0; i < 60; i += 1) {
        if (commandCount(pg) > before) { return; }
        await sleep(250);
    }
    throw new Error('the server never queued the Zalo login command');
}

// Plays the connector: writes the latest StartQrLogin command's result and notifies the host like the real connector.
function emulateConnector(pg, result, state = 2) {
    const json = JSON.stringify(result).replace(/'/g, "''");
    const latest = '(SELECT id FROM omni_connector_command WHERE kind = 1 ORDER BY created_at DESC LIMIT 1)';
    psql(pg, 'nx_admin_smoke',
        `UPDATE omni_connector_command SET state = ${state}, result = '${json}'::jsonb, updated_at = now() WHERE kind = 1 AND id = ${latest}`);
    psql(pg, 'nx_admin_smoke',
        `SELECT pg_notify('nx_omni_command_result', organization_id::text || ':' || id::text) FROM omni_connector_command WHERE kind = 1 AND id = ${latest}`);
}

// Drives the QR dialog through its phases with the emulated connector; writes a screenshot per phase when shotPrefix is set.
async function qrLoginFlow(page, pg, shotPrefix, qrPng) {
    const shoot = async phase => {
        if (!shotPrefix) { return; }
        await sleep(300);
        await page.screenshot({ path: `${shotPrefix}-qr-${phase}.png` });
    };
    const before = commandCount(pg);
    await addAccount(page, 'ZaloPersonal');
    await page.waitForSelector('#qr-login-start');
    check(`${shotPrefix ?? 'smoke'}: #qr-login-start is disabled until the warning is acknowledged`, await page.locator('#qr-login-start').isDisabled());
    await shoot('warning');
    await page.check('#qr-login-ack');
    await page.click('#qr-login-start');
    await waitForNewCommand(pg, before);
    await shoot('starting');
    emulateConnector(pg, { status: 'PENDING', qrImageBase64: qrPng, expiresAtUnixMs: Date.now() + 170000 });
    await page.waitForSelector('#qr-login-image', { timeout: 15000 });
    const qr = await page.evaluate(() => {
        const img = document.getElementById('qr-login-image');
        return { src: img.getAttribute('src').slice(0, 30), loaded: img.complete && img.naturalWidth > 0, width: img.getBoundingClientRect().width };
    });
    check('the QR is an <img> with a data: URI that decodes', qr.src.startsWith('data:image/png;base64,') && qr.loaded, JSON.stringify(qr));
    check('the QR fits the viewport', qr.width <= page.viewportSize().width, `${qr.width}px`);
    await shoot('pending');
    emulateConnector(pg, { status: 'SCANNED' });
    await page.waitForFunction(() => !document.getElementById('qr-login-image') && /Đã quét mã/.test(document.getElementById('qr-login-status')?.textContent ?? ''), null, { timeout: 15000 });
    check('after the scan there is no QR in the DOM', (await page.locator('#qr-login-image').count()) === 0);
    await shoot('scanned');
    emulateConnector(pg, { status: 'EXPIRED' }, 3);
    await page.waitForSelector('#qr-login-retry', { timeout: 15000 });
    await shoot('expired');
    await page.click('#qr-login-retry');
    await waitForNewCommand(pg, before + 1);
    emulateConnector(pg, { status: 'CONNECTED', displayName: 'Zalo Smoke' }, 3);
    await page.waitForSelector('#qr-login-done', { timeout: 15000 });
    check('connected: the dialog names the account and shows no QR',
        (await page.locator('#qr-login-status').innerText()).includes('Zalo Smoke') && (await page.locator('#qr-login-image').count()) === 0);
    await shoot('connected');
    await toastsClearOfDialog(page);
    await page.click('#qr-login-done');
    await page.waitForSelector('.backdrop', { state: 'detached', timeout: 10000 });
}

// Why a sign-in failed (702): the connector's reason string reaches the dialog as its own text, through the real host.
async function qrFailureReasons(page, pg) {
    const shoot = async name => {
        const dir = process.env.NX_SMOKE_SHOTS;
        if (!dir) { return; }
        mkdirSync(dir, { recursive: true });
        await page.emulateMedia({ colorScheme: 'light' });
        for (const width of [1440, 360]) {
            await page.setViewportSize({ width, height: 800 });
            await sleep(300);
            await page.screenshot({ path: join(dir, `qr-reason-${name}-${width}.png`) });
            const overflow = await page.evaluate(() => document.documentElement.scrollWidth - document.documentElement.clientWidth);
            check(`sign-in reason ${name} ${width}px: no horizontal page overflow`, overflow <= 0, `overflow ${overflow}px`);
        }
        await page.emulateMedia({ colorScheme: null });
        await page.setViewportSize({ width: 1280, height: 800 });
    };
    const status = () => page.locator('#qr-login-status').innerText();
    const fail = async (reason, expected) => {
        const before = commandCount(pg);
        await page.click((await page.locator('#qr-login-retry').count()) === 0 ? '#qr-login-start' : '#qr-login-retry');
        await waitForNewCommand(pg, before);
        emulateConnector(pg, { status: 'FAILED', reason }, 3);
        await page.waitForFunction(text => document.getElementById('qr-login-status')?.textContent.trim() === text, expected, { timeout: 15000 });
        check(`a sign-in that ends with ${reason} says why`, (await status()).trim() === expected, await status());
    };
    await addAccount(page, 'ZaloPersonal');
    await page.check('#qr-login-ack');
    await fail('provider_refused', 'Zalo từ chối lần đăng nhập này. Hãy thử lại sau ít phút.');
    await shoot('refused');
    await fail('login_failed', 'Đã quét mã nhưng Zalo chưa cho đăng nhập. Hãy tạo mã mới và quét lại.');
    await shoot('not-confirmed');
    await fail('listener_unavailable', 'Đã đăng nhập. Tài khoản sẽ kết nối trong ít phút.');
    check('an account that starts later is good news: done, no retry, no error',
        (await page.locator('#qr-login-done').count()) === 1
            && (await page.locator('#qr-login-retry, #qr-login-close, #qr-login-status .error').count()) === 0);
    await shoot('starting-later');
    await page.click('#qr-login-done');
    await page.waitForSelector('.backdrop', { state: 'detached', timeout: 10000 });
}

// A server abroad (708): a sign-in without a proxy is confirmed first, and a refusal says to try a proxy.
async function abroadFlow(browser, host, base, pg, watch) {
    await host.restart({ NX_SERVER_COUNTRY: 'us' });
    const context = await browser.newContext({ locale: 'vi-VN', viewport: { width: 1280, height: 800 } });
    const page = await context.newPage();
    watch(page);
    const shoot = async name => {
        const dir = process.env.NX_SMOKE_SHOTS;
        if (!dir) { return; }
        mkdirSync(dir, { recursive: true });
        await page.emulateMedia({ colorScheme: 'light' });
        for (const width of [1440, 360]) {
            await page.setViewportSize({ width, height: 800 });
            await sleep(300);
            await page.screenshot({ path: join(dir, `abroad-${name}-${width}.png`) });
            const overflow = await page.evaluate(() => document.documentElement.scrollWidth - document.documentElement.clientWidth);
            check(`abroad ${name} ${width}px: no horizontal page overflow`, overflow <= 0, `overflow ${overflow}px`);
        }
        await page.setViewportSize({ width: 1280, height: 800 });
    };
    const start = page.locator('#qr-login-start');
    const notice = 'Máy chủ đang ở nước ngoài (US). Zalo có thể từ chối đăng nhập từ đây. Nên dùng proxy đặt tại Việt Nam.';
    const advice = 'Máy chủ đang ở nước ngoài (US). Hãy thử lại qua một proxy đặt tại Việt Nam.';
    const confirmAndFail = async (label, reason) => {
        await page.check('#qr-login-ack');
        await page.locator('#qr-login-abroad').waitFor();
        check(`abroad ${label}: the notice names the platform and the country`, (await page.locator('#qr-login-abroad').innerText()).includes(notice));
        check(`abroad ${label}: start is disabled until the confirmation is ticked`, await start.isDisabled());
        await shoot(label);
        await page.check('#qr-login-abroad-ack');
        check(`abroad ${label}: the tick enables start`, await start.isEnabled());
        const before = commandCount(pg);
        await start.click();
        await waitForNewCommand(pg, before);
        emulateConnector(pg, { status: 'FAILED', reason }, 3);
        await page.locator('#qr-login-abroad-advice').waitFor({ timeout: 15000 });
        check(`abroad ${label}: a refusal adds the advice`, (await page.locator('#qr-login-abroad-advice').innerText()).trim() === advice);
    };

    await page.goto(`${base}/login`);
    await page.waitForSelector('#login-submit', { timeout: 60000 });
    await signIn(page, base);
    await page.waitForSelector('#overview-verdict', { timeout: 60000 });
    await page.goto(`${base}/channels`);
    await addAccount(page, 'ZaloPersonal', { timeout: 60000 });
    await confirmAndFail('new', 'provider_refused');
    check('abroad new: the notice linked to the proxy page is not on the refusal', (await page.locator('#qr-login-status a[href="proxies"]').count()) === 0);
    await shoot('refused');
    const sent = commandCount(pg);
    await page.click('#qr-login-retry');
    await page.locator('#qr-login-abroad').waitFor();
    check('abroad new: retry goes back to the first step with the ticks kept and sends nothing',
        (await page.isChecked('#qr-login-ack')) && (await page.isChecked('#qr-login-abroad-ack')) && (await start.isEnabled()) && commandCount(pg) === sent);
    await page.click('#qr-login-close');
    await page.waitForSelector('.backdrop', { state: 'detached' });

    psql(pg, 'nx_admin_smoke',
        "INSERT INTO omni_channel_account (organization_id, id, channel_kind, display_name, external_account_uid, state, state_reason, created_by_member_id) " +
        `SELECT o.id, gen_random_uuid(), 1, 'Zalo Abroad', 'abroad-uid', 4, 'session_expired', m.id ` +
        `FROM organization o JOIN member m ON m.organization_id = o.id WHERE o.slug = '${ORGANIZATION}' AND m.email_normalized = '${OWNER_EMAIL}'`);
    await page.reload();
    await page.locator('tr:has(td.channel-name:has-text("Zalo Abroad")) .act-relogin').click({ timeout: 60000 });
    await page.locator('#qr-login-abroad-assign').waitFor();
    check('abroad existing: the dialog says where a proxy is assigned',
        (await page.locator('#qr-login-abroad-assign').innerText()).includes('chọn “Đổi proxy” ở tài khoản'));
    await confirmAndFail('existing', 'login_failed');
    const again = commandCount(pg);
    await page.click('#qr-login-retry');
    await waitForNewCommand(pg, again);
    check('abroad existing: retry starts a new sign-in at once', true);
    await page.click('#qr-login-close');
    await page.waitForSelector('.backdrop', { state: 'detached' });
    await context.close();
}

// ------------------------------------------------------------------- Proxies (521)

const PROXY_PASSWORD = 'Smoke-Proxy-Pass-9';
const PROXY_NAME = 'Proxy Smoke';

// Plays the connector for a proxy check: waits for the queued command, stores the outcome on the proxy and ends it.
async function answerProxyCheck(pg, outcome) {
    const queued = () => psqlScalar(pg, 'nx_admin_smoke', 'SELECT count(*) FROM omni_connector_command WHERE kind = 41 AND state = 1');
    for (let i = 0; i < 60 && queued() === '0'; i += 1) { await sleep(250); }
    check('the server queued the proxy check', queued() !== '0');
    psql(pg, 'nx_admin_smoke', `UPDATE omni_egress_proxy SET checked_at = now(), check_outcome = ${outcome} WHERE name = '${PROXY_NAME}'`);
    psql(pg, 'nx_admin_smoke', 'UPDATE omni_connector_command SET state = 3, updated_at = now() WHERE kind = 41 AND state = 1');
}

// Screenshots of what is on screen in both colour schemes at 1280 and 400 px, with NX_SMOKE_SHOTS only.
async function schemeShots(page, label, fullPage = true) {
    const dir = process.env.NX_SMOKE_SHOTS;
    if (!dir) { return; }
    mkdirSync(dir, { recursive: true });
    for (const colorScheme of ['light', 'dark']) {
        for (const width of [1280, 400]) {
            await page.emulateMedia({ colorScheme });
            await page.setViewportSize({ width, height: 800 });
            await sleep(300);
            await page.screenshot({ path: join(dir, `proxy-${label}-${colorScheme}-${width}.png`), fullPage });
            const overflow = await page.evaluate(() => document.documentElement.scrollWidth - document.documentElement.clientWidth);
            check(`proxy ${label} ${colorScheme} ${width}px: no horizontal page overflow`, overflow <= 0, `overflow ${overflow}px`);
        }
    }
    await page.emulateMedia({ colorScheme: null });
    await page.setViewportSize({ width: 1280, height: 800 });
}

// Selects the whole host box and pastes over it, as an administrator does; fill() raises no paste event.
async function pasteHost(page, text) {
    await page.evaluate(value => navigator.clipboard.writeText(value), text);
    await page.focus('#proxy-host');
    await page.keyboard.press('Control+A');
    await page.keyboard.press('Control+V');
    await sleep(300);
    await page.locator('#proxy-host').blur();
    await sleep(300);
}

// The proxy page, the assignment on the channel accounts page and the choice in the QR dialog. It leaves no proxy behind.
async function proxyFlow(page, pg) {
    await follow(page, page.locator('.areas a.area[href="channels"]'));
    await follow(page, pageLink(page, 'proxies'));
    await page.waitForSelector('#proxies-new:not([disabled])', { timeout: 30000 });
    check('/proxies opens empty', (await page.locator('.state--empty').innerText()).includes('Chưa có proxy nào'));

    await page.context().grantPermissions(['clipboard-read', 'clipboard-write']);
    await page.click('#proxies-new');
    await pasteHost(page, `https://lan:${PROXY_PASSWORD}@proxy.example.com:443`);
    check('a rejected line with a password leaves the box and says why',
        (await page.inputValue('#proxy-host')) === '' && (await page.locator('#proxy-paste-note').innerText()).includes('đã được xóa khỏi ô'),
        await page.inputValue('#proxy-host'));
    await page.fill('#proxy-host', 'proxy.example.com');
    await pasteHost(page, `proxy.example.com:8080:lan:${PROXY_PASSWORD}`);
    check('pasting over the same host leaves only the host in the box',
        (await page.inputValue('#proxy-host')) === 'proxy.example.com', await page.inputValue('#proxy-host'));
    await page.fill('#proxy-host', '');
    await page.fill('#proxy-host', `http://lan:${PROXY_PASSWORD}@proxy.example.com:8080`);
    check('pasting a whole line fills the boxes',
        (await page.inputValue('#proxy-host')) === 'proxy.example.com' && (await page.inputValue('#proxy-port')) === '8080'
        && (await page.inputValue('#proxy-user')) === 'lan' && (await page.inputValue('#proxy-password')) === PROXY_PASSWORD);
    await page.fill('#proxy-name', PROXY_NAME);
    await schemeShots(page, 'form', false);
    await awaitOwnToast(page, () => page.click('#proxy-save'));
    const row = page.locator(`#proxies-table tbody tr:has(td.proxy-name:text-is("${PROXY_NAME}"))`);
    await row.waitFor({ timeout: 30000 });
    check('the saved proxy shows its address and that it has a password',
        (await row.innerText()).includes('proxy.example.com:8080') && (await row.innerText()).includes('có mật khẩu'));
    check('the password is nowhere in the page or in browser storage', await page.evaluate(secret =>
        !document.documentElement.outerHTML.includes(secret) && !location.href.includes(secret)
        && ![...Object.values(localStorage), ...Object.values(sessionStorage)].some(v => v.includes(secret)), PROXY_PASSWORD));

    await fromRowMenu(row, '.act-edit');
    await page.waitForSelector('#proxy-stored');
    check('a stored password shows as saved, without a password box', (await page.locator('#proxy-password').count()) === 0);
    await pasteHost(page, `proxy.example.com:8080:lan:${PROXY_PASSWORD}`);
    check('pasting over the host of a stored proxy leaves only the host in the box',
        (await page.inputValue('#proxy-host')) === 'proxy.example.com' && (await page.inputValue('#proxy-password')) === PROXY_PASSWORD,
        await page.inputValue('#proxy-host'));
    await page.click('.dialog button[data-dialog-cancel]');
    await page.waitForSelector('.backdrop', { state: 'detached' });
    await fromRowMenu(row, '.act-edit');
    await page.waitForSelector('#proxy-stored');
    await page.fill('#proxy-port', '9090');
    await page.waitForSelector('#proxy-retype');
    check('a changed address asks for the password again', (await page.locator('#proxy-password').count()) === 1);
    await schemeShots(page, 'moved', false);
    await page.click('.dialog button[data-dialog-cancel]');
    await page.waitForSelector('.backdrop', { state: 'detached' });

    await row.locator('.act-check').click();
    await page.waitForSelector('#proxies-table .proxy-check .badge--info');
    await answerProxyCheck(pg, 1);
    await row.locator('.proxy-check .badge--success').waitFor({ timeout: 40000 });
    check('a check that works shows without a reload', (await row.locator('.proxy-check').innerText()).includes('Dùng được'));
    await row.locator('.act-check').click();
    await page.waitForSelector('#proxies-table .proxy-check .badge--info');
    await sleep(1100);
    await answerProxyCheck(pg, 3);
    await row.locator('.proxy-check .badge--danger').waitFor({ timeout: 40000 });
    check('a refused password says what to do', (await row.locator('.proxy-check').innerText()).includes('Bấm Sửa rồi nhập lại'));
    await schemeShots(page, 'list');

    await follow(page, pageLink(page, 'channels'));
    const account = page.locator('tr:has(td.channel-name:has-text("Zalo Smoke"))');
    await account.waitFor({ timeout: 30000 });
    await fromRowMenu(account, '.act-proxy');
    const choice = `${PROXY_NAME} (proxy.example.com:8080)`;
    await page.locator('#account-proxy option', { hasText: PROXY_NAME }).waitFor({ state: 'attached' });
    await page.selectOption('#account-proxy', { label: choice });
    await schemeShots(page, 'assign', false);
    await awaitOwnToast(page, () => page.click('#account-proxy-save'));
    await page.waitForFunction(name => [...document.querySelectorAll('.channel-proxy')].some(e => e.textContent.includes(name)), PROXY_NAME);
    const assigned = () => psqlScalar(pg, 'nx_admin_smoke', "SELECT count(*) FROM omni_channel_account WHERE external_account_uid = 'smoke-uid' AND egress_proxy_id IS NOT NULL");
    check('the account is assigned the proxy', assigned() === '1');
    await schemeShots(page, 'accounts');

    await follow(page, pageLink(page, 'proxies'));
    await row.waitFor({ timeout: 30000 });
    await openRowMenu(row);
    await row.locator('.act-delete').click();
    await page.waitForSelector('#proxy-delete-text');
    check('a proxy in use is not deleted: the question names the number of accounts',
        (await page.locator('#proxy-delete-text').innerText()).includes('đang được 1 tài khoản dùng'));
    await page.click('.dialog button[data-dialog-cancel]');
    await page.waitForSelector('.backdrop', { state: 'detached' });

    await follow(page, pageLink(page, 'channels'));
    await addAccount(page, 'ZaloPersonal');
    await page.locator('#qr-login-proxy option', { hasText: PROXY_NAME }).waitFor({ state: 'attached' });
    check('a new account starts with no proxy', (await page.locator('#qr-login-proxy option:checked').innerText()) === 'Không dùng proxy');
    await page.selectOption('#qr-login-proxy', { label: choice });
    await schemeShots(page, 'qr-choice', false);
    const before = commandCount(pg);
    await page.check('#qr-login-ack');
    await page.click('#qr-login-start');
    await waitForNewCommand(pg, before);
    check('the login command carries the chosen proxy', psqlScalar(pg, 'nx_admin_smoke',
        "SELECT (SELECT result ->> 'proxyId' FROM omni_connector_command WHERE kind = 1 ORDER BY created_at DESC LIMIT 1) = (SELECT id::text FROM omni_egress_proxy)") === 't');
    emulateConnector(pg, { status: 'FAILED', reason: 'proxy_unavailable' }, 3);
    await page.waitForSelector('#qr-login-retry', { timeout: 15000 });
    check('a login that ends because of the proxy says so', (await page.locator('#qr-login-status').innerText()).includes('vì proxy không dùng được'));
    await schemeShots(page, 'qr-failed', false);
    await page.click('#qr-login-close');
    await page.waitForSelector('.backdrop', { state: 'detached' });

    await fromRowMenu(account, '.act-proxy');
    await page.locator('#account-proxy option', { hasText: PROXY_NAME }).waitFor({ state: 'attached' });
    await page.selectOption('#account-proxy', { label: 'Không dùng proxy' });
    await awaitOwnToast(page, () => page.click('#account-proxy-save'));
    check('the proxy is removed from the account', assigned() === '0');

    await follow(page, pageLink(page, 'proxies'));
    await row.waitFor({ timeout: 30000 });
    await openRowMenu(row);
    await row.locator('.act-delete').click();
    await awaitOwnToast(page, () => page.click('#proxy-delete-confirm'));
    await page.waitForSelector('#proxies-table ~ .state--empty');
    check('an unused proxy is deleted', psqlScalar(pg, 'nx_admin_smoke', 'SELECT count(*) FROM omni_egress_proxy') === '0');
    await follow(page, pageLink(page, 'channels'));
    await page.waitForSelector('#channels-table');
}

// --------------------------------------------------- Disconnect, and the portal on a phone (516)

function insertAccount(pg, name, uid, state, reason) {
    psql(pg, 'nx_admin_smoke',
        "INSERT INTO omni_channel_account (organization_id, id, channel_kind, display_name, external_account_uid, state, state_reason, created_by_member_id) " +
        `SELECT o.id, gen_random_uuid(), 1, '${name}', '${uid}', ${state}, '${reason ?? ''}', m.id ` +
        `FROM organization o JOIN member m ON m.organization_id = o.id WHERE o.slug = '${ORGANIZATION}' AND m.email_normalized = '${OWNER_EMAIL}'`);
}

// A click changes the address a moment later. A reload, or a name read from the address, has to wait for it.
async function follow(page, link) {
    const path = new URL(await link.evaluate(a => a.href)).pathname;
    await link.click();
    await page.waitForURL(url => url.pathname === path);
}

async function disconnectFlow(page, pg) {
    insertAccount(pg, 'Zalo Ngat Ket Noi', 'phone-disconnect', 2, null);
    await follow(page, page.locator('.areas a.area[href="channels"]'));
    await page.reload();
    const row = page.locator('tr:has(td.channel-name:has-text("Zalo Ngat Ket Noi"))');
    await row.waitFor({ timeout: 60000 });
    await openRowMenu(row);
    await row.locator('.act-disconnect').click();
    await page.waitForSelector('#channel-disconnect-text');
    await awaitOwnToast(page, () => page.click('#channel-disconnect-confirm'));
    check('disconnecting an account says that it was done',
        (await page.locator('.toast__text:text-is("Đã ngắt kết nối tài khoản.")').count()) === 1);
    psql(pg, 'nx_admin_smoke', "DELETE FROM omni_channel_account WHERE external_account_uid = 'phone-disconnect'");
}

// Every page, reached through the menu on a 400 px touch screen: nothing scrolls sideways and every target is 44 px.
async function phoneFlow(browser, base, watch) {
    const context = await browser.newContext({ locale: 'vi-VN', viewport: { width: 400, height: 800 }, hasTouch: true, isMobile: true });
    const page = await context.newPage();
    watch(page);
    await page.goto(`${base}/login`);
    await page.waitForSelector('#login-submit', { timeout: 60000 });
    await signIn(page, base);
    await page.waitForSelector('#overview-verdict', { timeout: 60000 });
    const reached = new Set();
    const small = [];
    const sideways = [];
    const look = async () => {
        await page.waitForSelector('.state--loading', { state: 'detached', timeout: 30000 });
        await sleep(300);
        const route = new URL(page.url()).pathname.slice(new URL(base).pathname.replace(/\/$/, '').length + 1) || 'overview';
        reached.add(route);
        const found = await page.evaluate(() => {
            const targets = [...document.querySelectorAll('a[href], button, input, select, textarea, summary, label.check')];
            // The link of a figure is its whole tile (prompt 733): the tile counts only when its corners answer as the link.
            const target = element => {
                if (!element.matches('.stat__link')) { return element; }
                const tile = element.closest('.stat');
                tile.scrollIntoView({ block: 'center' });
                const box = tile.getBoundingClientRect();
                const whole = [[box.left + 3, box.top + 3], [box.right - 3, box.bottom - 3]]
                    .every(([x, y]) => document.elementFromPoint(x, y) === element);
                return whole ? tile : element;
            };
            return {
                overflow: document.documentElement.scrollWidth - document.documentElement.clientWidth,
                small: targets
                    .filter(e => !(e.matches('input') && e.closest('label.check')) && !e.closest('[popover]:not(:popover-open), .visually-hidden'))
                    .map(e => ({ e, r: target(e).getBoundingClientRect() }))
                    .filter(({ r }) => r.width > 0 && r.height > 0 && (r.height < 43.5 || r.width < 43.5))
                    .map(({ e, r }) => `${e.tagName.toLowerCase()}#${e.id}.${e.className} "${e.textContent.trim().slice(0, 24)}" ${Math.round(r.width)}x${Math.round(r.height)}`),
            };
        });
        if (found.overflow > 0) { sideways.push(`${route}: ${found.overflow}px`); }
        small.push(...found.small.map(item => `${route}: ${item}`));
    };
    const areas = await page.locator('.areas a.area').count();
    for (let area = 0; area < areas; area++) {
        await follow(page, page.locator('.areas a.area').nth(area));
        await look();
        const pages = await page.locator(PAGE_LINKS).count();
        for (let index = 0; index < pages; index++) {
            await follow(page, page.locator(PAGE_LINKS).nth(index));
            await look();
        }
    }
    await page.click('#account-menu');
    await follow(page, page.locator('#account-popover a[href="sessions"]'));
    await look();
    const expected = ['overview', 'members', 'staff-reminders', 'roles', 'units', 'settings', 'announcements', 'channels', 'proxies', 'availability', 'tags', 'quick-replies', 'audit', 'data-requests', 'sessions'];
    check('on a phone the menu reaches every page', expected.every(route => reached.has(route)), [...reached].join(' '));
    check('on a phone no page scrolls sideways', sideways.length === 0, sideways.join('; '));
    check('on a phone every target is at least 44 px', small.length === 0, [...new Set(small)].join('; '));
    await context.close();
}

// The accounts that need a look: from the line of the overview, kept by a reload and by the back button.
async function accountCheck(page) {
    await page.click('nav a[href="overview"]:visible');
    await page.locator('#overview-not-yet-in').click();
    await page.waitForSelector('#people-table tbody tr');
    const names = async () => (await page.locator('#people-table td.person-name').allInnerTexts()).map(t => t.trim()).sort().join(', ');
    check('the line opens its list', page.url().endsWith('/members?check=not-yet-in')
        && (await page.inputValue('#people-sign-in')) === 'NotYetIn', page.url());
    const listed = await names();
    await page.reload();
    await page.waitForSelector('#people-table tbody tr', { timeout: 60000 });
    check('a reload keeps the choice and its rows', (await page.inputValue('#people-sign-in')) === 'NotYetIn' && (await names()) === listed, await names());
    await openPeopleFilter(page);
    await page.selectOption('#people-sign-in', 'All');
    await page.waitForFunction(() => !location.search.includes('check='));
    await page.waitForFunction(count => document.querySelectorAll('#people-table td.person-name').length > count, listed.split(', ').length);
    const all = await names();
    check('every account is more than the accounts not yet in', all !== listed && all.length > listed.length, all);
    await page.goBack();
    await page.waitForFunction(() => location.search === '?check=not-yet-in');
    await sleep(300);
    check('the back button restores the choice', (await page.inputValue('#people-sign-in')) === 'NotYetIn' && (await names()) === listed, await names());
    await openPeopleFilter(page);
    await page.selectOption('#people-sign-in', 'All');
}

// Screenshots of the other pages, of searches that find nothing, and of the portal of a member with only some rights.
async function otherShots(browser, base, dir, watch) {
    const email = 'giam.sat@acme.test';
    const password = 'Smoke-Supervisor-Pass-1!';
    let provisioned = false;
    for (const colorScheme of ['light', 'dark']) {
        for (const width of [1280, 400]) {
            const context = await browser.newContext({ locale: 'vi-VN', colorScheme, viewport: { width, height: 800 } });
            const page = await context.newPage();
            watch(page);
            const snap = async (label, full = true) => {
                await page.waitForSelector('.state--loading', { state: 'detached', timeout: 30000 });
                await sleep(500);
                await page.screenshot({ path: join(dir, `${colorScheme}-${width}-${label}.png`), fullPage: full });
                const overflow = await page.evaluate(() => document.documentElement.scrollWidth - document.documentElement.clientWidth);
                check(`${colorScheme}-${width} ${label}: no horizontal page overflow`, overflow <= 0, `overflow ${overflow}px`);
            };
            await page.goto(`${base}/login`);
            await page.waitForSelector('#login-submit', { timeout: 60000 });
            await signIn(page, base);
            await page.waitForSelector('#overview-verdict', { timeout: 60000 });
            if (!provisioned) {
                await page.goto(`${base}/members`);
                await page.click('#members-add');
                await page.fill('#pa-name', 'Giám sát Lan');
                await page.check('#pa-sign-in');
                await page.fill('#pa-email', email);
                await page.fill('#pa-password', password);
                await page.locator('.dialog label:has-text("Bắt buộc đổi mật khẩu") input').uncheck();
                await page.locator('.dialog label:has-text("Trưởng nhóm chăm sóc khách hàng") input').check();
                await page.click('#pa-submit');
                await page.waitForSelector('#staff-tabs', { timeout: 30000 });
                await openAccounts(page);
                await page.locator('td.person-name a:text-is("Giám sát Lan")').waitFor({ timeout: 30000 });
                await page.goto(`${base}/units`);
                await page.click('#units-new');
                await page.fill('#unit-name', 'Lớp 10A1');
                await page.click('#unit-save');
                await page.locator('td.unit-name:has-text("Lớp 10A1")').waitFor({ timeout: 30000 });
                await page.goto(`${base}/quick-replies`);
                await page.click('#quick-replies-new');
                await page.fill('#quick-shortcut', 'chao');
                await page.fill('#quick-name', 'Chào phụ huynh');
                await page.fill('#quick-body', 'Chào anh/chị {{contact.first_name}}, nhà trường đã nhận được tin nhắn.');
                await page.click('#quick-save');
                await page.locator('td.quick-shortcut').first().waitFor({ timeout: 30000 });
                provisioned = true;
            }
            for (const route of ['units', 'settings', 'tags', 'quick-replies', 'data-requests']) {
                await page.goto(`${base}/${route}`);
                await page.waitForSelector('main h1', { timeout: 60000 });
                await snap(route);
            }
            await page.goto(`${base}/units`);
            await page.locator('td.unit-name a').first().click();
            await page.waitForSelector('#unit-members-assigned', { state: 'attached' });
            await snap('unit-members');
            await page.goto(`${base}/members`);
            await page.waitForSelector('#people-table');
            await page.fill('#people-search', 'khong co ai');
            await snap('members-no-match');
            // The toolbar with both choices, at the narrower phone width too.
            if (width !== 1280) { await page.setViewportSize({ width: 390, height: 800 }); }
            await page.goto(`${base}/members?check=not-yet-in`);
            await page.waitForSelector('#people-table');
            await snap(width === 1280 ? 'members-check' : 'members-check-390');
            await page.goto(`${base}/members?check=elevated`);
            await page.waitForSelector('#people-table tbody tr');
            await snap(width === 1280 ? 'members-elevated' : 'members-elevated-390');
            await page.setViewportSize({ width, height: 800 });
            await page.goto(`${base}/units`);
            await page.selectOption('#units-kind-filter', '3');
            await snap('units-no-match');
            await context.close();

            const limited = await browser.newContext({ locale: 'vi-VN', colorScheme, viewport: { width, height: 800 } });
            const member = await limited.newPage();
            watch(member);
            await member.goto(`${base}/login`);
            await member.waitForSelector('#login-submit', { timeout: 60000 });
            if (await member.locator('#login-organization').count()) { await member.fill('#login-organization', ORGANIZATION); }
            await member.fill('#login-email', email);
            await member.fill('#login-password', password);
            await member.click('#login-submit');
            const gate = await member.waitForSelector('#pn-accept, .areas, .shell', { timeout: 60000 });
            if (await member.locator('#pn-accept').count()) {
                await member.check('#pn-accept');
                await member.click('#pn-continue');
            }
            await member.waitForSelector('main h1', { timeout: 60000 });
            const links = await member.evaluate(async () => [...document.querySelectorAll('.areas a.area')].map(a => a.getAttribute('href')));
            const visit = async (label) => {
                await member.waitForSelector('.state--loading', { state: 'detached', timeout: 30000 });
                await sleep(500);
                await member.screenshot({ path: join(dir, `${colorScheme}-${width}-limited-${label}.png`), fullPage: true });
            };
            await visit('landing');
            // A member with one area has no rail: the strip is the whole menu.
            for (const href of links.length ? links : [null]) {
                if (href) { await follow(member, member.locator(`.areas a.area[href="${href}"]`)); }
                const pages = await member.locator(PAGE_LINKS).count();
                for (let index = 0; index < Math.max(pages, 1); index++) {
                    if (pages > 0) { await follow(member, member.locator(PAGE_LINKS).nth(index)); }
                    await visit(new URL(member.url()).pathname.replaceAll('/', '') || 'home');
                }
            }
            await limited.close();
        }
    }
}

// ------------------------------------------------------------------- Nx.Host

async function startHost(pg, sidecarUrl) {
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
        NX_CHANNEL_PROXY_KEY: Buffer.alloc(32, 7).toString('base64'),
        // Protects the values of staff records; a new one for every run.
        NX_STAFF_RECORD_KEY: randomBytes(32).toString('base64'),
        NX_SIDECAR_INTERNAL_URL: sidecarUrl,
        DOTNET_CLI_TELEMETRY_OPTOUT: '1',
    };
    const owner = {
        NX_BOOTSTRAP_ORGANIZATION_SLUG: ORGANIZATION,
        NX_BOOTSTRAP_ORGANIZATION_NAME: 'Acme',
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
    const serving = { ...baseEnv, NX_AUTO_MIGRATE: 'false', NX_POSTGRES_CONNECTION_STRING: runtime };
    let host = await runHostOnce(dll, serving, true);
    // Same port and identity key, so the portal reconnects to it as to the same server.
    const restart = async extra => {
        const gone = new Promise(done => host.child.once('exit', done));
        host.child.kill();
        await gone;
        host = await runHostOnce(dll, { ...serving, ...extra }, true);
    };
    // The portal CSP allows ws://localhost:* only, so the page and the socket both use "localhost".
    return { wsUrl: `ws://localhost:${port}/ws/`, publicKey: host.publicKey, restart };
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
                    done({ publicKey: match[1], child });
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
    const state = { root, versionBuild: null, appsettings: null, hits: new Map(), errors: [] };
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
            // A directory with an index.html (/privacy/) is served as such, before the single-page fallback.
            const directoryIndex = join(root, path, 'index.html');
            if (path !== '/' && path.endsWith('/') && existsSync(directoryIndex)) {
                const body = readFileSync(directoryIndex);
                return send(200, body, MIME['.html']);
            }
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

// ------------------------------------------------------- The Sidecar and the store

async function listen(handler) {
    const server = createServer(handler);
    await new Promise(done => server.listen(0, '127.0.0.1', done));
    cleanups.push(() => { server.closeAllConnections(); server.close(); });
    return server.address().port;
}

function readBody(request) {
    return new Promise(done => {
        const chunks = [];
        request.on('data', chunk => chunks.push(chunk));
        request.on('end', () => done(Buffer.concat(chunks)));
    });
}

// Stands in for both: it turns the Host's ticket into a link without checking its signature, and keeps the objects in
// memory. It answers the preflight of the one allowed page origin and refuses a request whose headers differ from the
// signed ones. `redirect` sends that method elsewhere; `browser` lists the requests a page made.
async function startStorage() {
    const store = { origin: '', pageOrigin: '', redirect: null, held: null, objects: new Map(), browser: [] };
    // Holds every request of one method until the returned function is called.
    store.hold = method => {
        let release;
        store.held = { method, until: new Promise(done => { release = done; }) };
        return () => { store.held = null; release(); };
    };
    const port = await listen(async (request, response) => {
        const url = new URL(request.url, store.origin);
        const body = await readBody(request);
        const from = request.headers.origin;
        const cors = from && from === store.pageOrigin ? { 'Access-Control-Allow-Origin': from } : {};
        const answer = (status, headers = {}, content) => {
            response.writeHead(status, { ...cors, ...headers });
            response.end(content);
        };
        if (from) { store.browser.push(`${request.method} ${url.pathname}`); }
        if (url.pathname === '/storage/presign') {
            const [method, , , key, contentType, size] =
                Buffer.from(JSON.parse(body.toString()).ticket.split('.')[0], 'base64url').toString().split('|');
            const query = new URLSearchParams({ method, type: contentType, size, signature: 'smoke' });
            return answer(200, { 'Content-Type': 'application/json' }, JSON.stringify({
                url: `${store.origin}/object/${key}?${query}`,
                method,
                expiresAtUnixMs: Date.now() + 300000,
                contentType,
                headers: method === 'PUT' ? { 'If-None-Match': '*' } : null,
            }));
        }
        if (request.method === 'OPTIONS') {
            return answer(cors['Access-Control-Allow-Origin'] ? 204 : 403, {
                'Access-Control-Allow-Methods': 'GET, PUT',
                'Access-Control-Allow-Headers': 'content-type, if-none-match',
            });
        }
        if (url.searchParams.get('method') !== request.method) { return answer(403); }
        if (store.held?.method === request.method) {
            await store.held.until;
            if (request.socket.destroyed) { return; }
        }
        if (store.redirect?.method === request.method) { return answer(307, { Location: store.redirect.to }); }
        const stored = store.objects.get(url.pathname);
        if (request.method === 'PUT') {
            if (request.headers['content-type'] !== url.searchParams.get('type') || request.headers['if-none-match'] !== '*'
                || String(body.length) !== url.searchParams.get('size')) {
                return answer(403);
            }
            if (stored) { return answer(412); }
            store.objects.set(url.pathname, { body, type: request.headers['content-type'] });
            return answer(200);
        }
        if (request.method === 'DELETE') {
            store.objects.delete(url.pathname);
            return answer(204);
        }
        if (!stored) { return answer(404); }
        const headers = { 'Content-Type': stored.type, 'Content-Length': stored.body.length };
        return answer(200, headers, request.method === 'HEAD' ? undefined : stored.body);
    });
    store.origin = `http://localhost:${port}`;
    return store;
}

// An address the policy does not name: nothing may arrive here.
async function startElsewhere() {
    const elsewhere = { url: '', requests: 0 };
    const port = await listen((request, response) => {
        elsewhere.requests += 1;
        response.writeHead(200, { 'Access-Control-Allow-Origin': '*' });
        response.end();
    });
    elsewhere.url = `http://localhost:${port}/away`;
    return elsewhere;
}

// The organization's logo: chosen, sent, shown, kept over a reload and removed, then what must not work.
async function logoFlow(browser, site, settings, store, elsewhere, watch) {
    const png = Buffer.from(standInQrPngBase64(), 'base64');
    const file = { name: 'logo.png', mimeType: 'image/png', buffer: png };
    const shown = `data:image/png;base64,${png.toString('base64')}`;

    const context = await browser.newContext({ locale: 'vi-VN' });
    const page = await context.newPage();
    watch(page);
    await signIn(page, site.base);
    const openSettings = async () => {
        await page.goto(`${site.base}/settings`);
        await page.waitForSelector('#settings-logo', { timeout: 60000 });
    };
    const pictureShown = async () => {
        await page.waitForSelector('#settings-logo-picture', { timeout: 30000 });
        return page.$eval('#settings-logo-picture', image => ({ source: image.src, width: image.naturalWidth }));
    };
    const failure = async () => (await page.locator('#settings-logo-error').innerText({ timeout: 30000 })).trim();
    const failed = 'Không chuyển được tệp. Hãy thử lại sau.';

    await page.waitForSelector('nav a[href="settings"]:visible');
    await openSettings();
    await page.setInputFiles('#settings-logo-file', file);
    let picture = await pictureShown();
    const sent = [...store.objects.values()];
    check('the logo chosen in the page arrives in the store byte for byte', sent.length === 1 && sent[0].body.equals(png), `${sent.length} objects`);
    check('the new logo is shown', picture.source === shown && picture.width > 0, String(picture.width));
    await openSettings();
    picture = await pictureShown();
    check('the logo is shown again after a reload', picture.source === shown);

    // A store that sends the download elsewhere.
    store.redirect = { method: 'GET', to: elsewhere.url };
    await openSettings();
    check('a download redirected elsewhere is shown as failed', (await failure()) === failed);
    check('and nothing arrives there', elsewhere.requests === 0, String(elsewhere.requests));
    store.redirect = null;

    await openSettings();
    await pictureShown();
    await page.click('#settings-logo-remove');
    await page.click('#settings-logo-confirm');
    await page.waitForSelector('#settings-logo-picture', { state: 'detached', timeout: 30000 });
    await openSettings();
    await sleep(500);
    check('a removed logo stays removed', (await page.locator('#settings-logo-picture, #settings-logo-remove').count()) === 0);

    // A store that sends the upload elsewhere.
    store.redirect = { method: 'PUT', to: elsewhere.url };
    await page.setInputFiles('#settings-logo-file', file);
    check('an upload redirected elsewhere is shown as not saved', (await failure()) === `Chưa lưu được. ${failed}`);
    check('and no byte arrives there', elsewhere.requests === 0, String(elsewhere.requests));
    store.redirect = null;

    const blocked = await page.evaluate(address => new Promise(done => {
        document.addEventListener('securitypolicyviolation', event => done(event.effectiveDirective), { once: true });
        fetch(address).catch(() => { });
    }), elsewhere.url);
    check('the policy blocks a request to any other address', blocked === 'connect-src' && elsewhere.requests === 0, blocked);
    await context.close();

    // A deployment without the address: the page says so and sends nothing.
    site.appsettings = { Server: settings.Server };
    const plainContext = await browser.newContext({ locale: 'vi-VN', serviceWorkers: 'block' });
    const plain = await plainContext.newPage();
    watch(plain);
    const before = store.browser.length;
    await signIn(plain, site.base);
    await plain.waitForSelector('nav a[href="settings"]:visible');
    await plain.click('nav a[href="settings"]:visible');
    await plain.waitForSelector('#settings-logo');
    check('without a storage address the page says that the app changes the logo',
        (await plain.locator('#settings-logo').innerText()).includes('chưa được cài đặt để chuyển tệp'));
    check('and offers no upload', (await plain.locator('#settings-logo-file').count()) === 0 && store.browser.length === before);
    await plainContext.close();
    site.appsettings = null;
}

// ----------------------------------------------- Spacing and folding (794). Invented names and numbers only.

// The two measurements of a page: how far each way back stands off the left edge of its title block (the header holds the
// title, and on a person's page the circle before it), and which two visible blocks are nearer than 12 px.
function measureLayout() {
    const shown = element => {
        const box = element.getBoundingClientRect();
        // checkVisibility leaves out what a closed disclosure holds.
        return box.width > 1 && box.height > 1 && element.checkVisibility() && !element.closest('[popover], .backdrop, .toast-region, .save-bar, [hidden]');
    };
    const name = element => `${element.tagName.toLowerCase()}${element.id ? `#${element.id}` : ''}.${[...element.classList].join('.')}`;
    const content = document.querySelector('.content');
    const links = [...content.querySelectorAll('.back-link')].filter(shown).map(link => {
        const header = [...content.querySelectorAll('.page-header')]
            .find(h => link.compareDocumentPosition(h) & Node.DOCUMENT_POSITION_FOLLOWING);
        return { link: name(link), off: header ? Math.round(link.getBoundingClientRect().left - header.getBoundingClientRect().left) : null };
    });
    const blocks = [...content.querySelectorAll('.card, .notice, .table-wrap, .toolbar, .filter-panel')].filter(shown);
    const near = [];
    blocks.forEach((first, at) => blocks.slice(at + 1).forEach(second => {
        if (first.contains(second) || second.contains(first)) { return; }
        const a = first.getBoundingClientRect(), b = second.getBoundingClientRect();
        const across = Math.min(a.right, b.right) - Math.max(a.left, b.left);
        const along = Math.min(a.bottom, b.bottom) - Math.max(a.top, b.top);
        const gap = across > 1 ? Math.max(b.top - a.bottom, a.top - b.bottom) : along > 1 ? Math.max(b.left - a.right, a.left - b.right) : null;
        if (gap !== null && gap < 11.5) { near.push(`${name(first)} / ${name(second)}: ${Math.round(gap)}px`); }
    }));
    // The foot of a list (834): from 900 px on it is one line of controls of equal top and height; on a phone every button
    // of it is 44 px high.
    const feet = [];
    for (const foot of [...content.querySelectorAll('.pager')].filter(shown).filter(f => f.querySelector('.pager__range'))) {
        const parts = [...foot.querySelectorAll('select, input, button, a')].filter(shown);
        const boxes = parts.map(e => ({ part: name(e), box: e.getBoundingClientRect() }));
        if (innerWidth >= 900) {
            const first = boxes[0]?.box;
            const range = foot.querySelector('.pager__range').getBoundingClientRect();
            const middle = range.top + range.height / 2;
            feet.push(...boxes.filter(b => Math.abs(b.box.top - first.top) > 1 || Math.abs(b.box.height - first.height) > 1)
                .map(b => `${b.part} ${Math.round(b.box.top)}+${Math.round(b.box.height)}, the first ${Math.round(first.top)}+${Math.round(first.height)}`));
            if (first && (middle < first.top || middle > first.bottom)) { feet.push('the range stands on another line'); }
        } else {
            feet.push(...boxes.filter(b => b.box.height < 43.5).map(b => `${b.part} is ${Math.round(b.box.height)}px high`));
        }
    }
    return { links, near, feet, sideways: document.documentElement.scrollWidth - document.documentElement.clientWidth };
}

async function settled(page) {
    await page.waitForSelector('.state--loading', { state: 'detached', timeout: 30000 });
    await sleep(400);
}

// Every page of the portal that holds blocks, visited by its address, with the data each one needs.
async function layoutPages(page, base, visit) {
    const go = async (path, ready = '.page-header') => {
        await page.goto(`${base}/${path}`);
        // A phone hides some page headers from the eye and keeps them for a screen reader.
        await page.waitForSelector(ready, { state: ready === '.page-header' ? 'attached' : 'visible', timeout: 60000 });
        await settled(page);
    };
    const hrefs = async selector => page.locator(selector).evaluateAll(links => links.map(a => a.getAttribute('href')));
    await go('members', '#people-table tbody tr');
    const people = await hrefs('#people-table td.person-name a');
    await visit('members');
    for (const [label, person] of people.slice(0, 40).filter(href => href.includes('records/')).entries()) {
        if (label > 3) { break; }
        await go(person, '#staff-tabs');
        for (const tab of ['personal', 'contracts', 'history', 'files', 'sign-in']) {
            await page.click(`#staff-tab-${tab}`);
            await page.waitForSelector(`#staff-tab-${tab}[aria-pressed="true"]`);
            await settled(page);
            await visit(`person-${label}-${tab}`);
        }
    }
    const account = people.find(href => href.includes('accounts/'));
    if (account) {
        await go(account, '.back-link');
        await visit('account');
    }
    for (const path of ['overview', 'staff-reminders', 'roles', 'units', 'channels', 'availability', 'tags', 'quick-replies', 'proxies',
        'settings', 'announcements', 'storage', 'audit', 'data-requests', 'sessions', 'statistics', 'tasks', 'deal-stages']) {
        await go(path);
        await visit(path);
    }
    await go('roles/new', '#role-name');
    await visit('role-new');
    await go('units', '#units-table tbody tr');
    await go((await hrefs('#units-table td.unit-name a'))[0], '.back-link');
    await visit('unit-members');
    await go('channels', 'a.act-routing >> nth=0', 'attached').catch(() => {});
    const routing = await hrefs('a.act-routing');
    if (routing.length) {
        await go(routing[0], '#routing-form');
        await visit('routing');
    }
    await go('files', '#files-grid [data-card]');
    await visit('files');
    await go('rooms', '#rooms-table tbody tr');
    await visit('rooms');
    await page.locator('#rooms-table tbody tr .act-open').first().click();
    await page.waitForSelector('#rooms-back');
    await settled(page);
    await visit('room');
    await go('customers', '#crm-board');
    await visit('board');
    if (await page.locator('#crm-without-step').count()) {
        await page.click('#crm-without-step');
        await settled(page);
        await visit('without-step');
        await page.click('#crm-list-back');
    }
    await page.click('#crm-view-book');
    await page.waitForSelector('#book-table tbody tr');
    await settled(page);
    await visit('book');
    await page.locator('#book-table a:text-is("Zyx Lan")').click();
    await page.waitForSelector('#record-name');
    await settled(page);
    await visit('customer');
}

async function newLayoutPage(browser, base, watch, width, height, { locale = 'vi-VN', colorScheme = 'light' } = {}) {
    const context = await browser.newContext({ locale, colorScheme, viewport: { width, height }, serviceWorkers: 'block' });
    const page = await context.newPage();
    watch(page);
    await signIn(page, base);
    await page.waitForSelector('#overview-verdict', { timeout: 60000 });
    return { context, page };
}

// The layout check of every page (831): what is in one line stands at one height, nothing goes sideways, no text is cut
// without a title, cards, bars and buttons do not touch, and the first row of data shows without scrolling far.
function measureLines() {
    const vw = document.documentElement.clientWidth;
    const shown = e => {
        const r = e.getBoundingClientRect();
        return r.width > 2 && r.height > 2 && r.right > 0 && r.left < vw && e.checkVisibility({ opacityProperty: true, visibilityProperty: true })
            && !e.closest('[popover], .backdrop, .toast-region, .save-bar, .visually-hidden, [hidden]');
    };
    const name = e => {
        const own = n => n.tagName.toLowerCase() + (n.id && !/[0-9a-f]{8}-/.test(n.id) ? `#${n.id}` : '') + [...n.classList].slice(0, 3).map(c => `.${c}`).join('');
        const parent = e.parentElement;
        return `${parent && !e.id ? `${own(parent)}>` : ''}${own(e)}`;
    };
    const content = document.querySelector('.content');
    const page = document.documentElement.scrollWidth - vw;

    // Controls of one row: each against its nearest neighbour to the right under a common parent.
    const controls = [...content.querySelectorAll('button, a.btn, select, textarea, input:not([type=checkbox], [type=radio], [type=hidden], [type=file]), summary.btn, .segmented')]
        .filter(e => shown(e) && !e.parentElement.closest('.segmented, .menu, .search__found'));
    const lines = [];
    for (const first of controls) {
        const a = first.getBoundingClientRect();
        let best = null;
        for (const second of controls) {
            const b = second.getBoundingClientRect();
            const gap = b.left - a.right;
            if (first === second || gap < -1 || gap > 320 || (best && gap >= best.gap)) { continue; }
            let common = first.parentElement;
            while (!common.contains(second)) { common = common.parentElement; }
            if (['TR', 'TBODY', 'TABLE', 'THEAD'].includes(common.tagName) || common.matches('.content, .board, .record')) { continue; }
            const branch = element => { let n = element; while (n.parentElement !== common) { n = n.parentElement; } return n.getBoundingClientRect(); };
            const wa = branch(first), wb = branch(second);
            const overlap = Math.min(wa.bottom, wb.bottom) - Math.max(wa.top, wb.top);
            if (overlap < Math.min(wa.height, wb.height) * 0.5 || Math.min(wa.height, wb.height) > 160 || wb.left < wa.right - 1) { continue; }
            best = { second, b, gap };
        }
        if (best && (Math.abs(best.b.top - a.top) > 1 || Math.abs(best.b.height - a.height) > 1)) {
            lines.push(`${name(first)} ${Math.round(a.top)}+${Math.round(a.height)} / ${name(best.second)} ${Math.round(best.b.top)}+${Math.round(best.b.height)}`);
        }
    }

    const wide = [...content.querySelectorAll('.table-wrap > table')].filter(shown)
        .filter(table => table.scrollWidth > table.parentElement.clientWidth + 1)
        .map(table => `${name(table)} ${table.scrollWidth} in ${table.parentElement.clientWidth}`);

    const cut = [...content.querySelectorAll('*')].filter(e => shown(e) && !e.matches('input, select, textarea, canvas') && !e.closest('[aria-hidden="true"]') && e.innerText?.trim())
        .filter(e => {
            const c = getComputedStyle(e);
            return ['hidden', 'clip'].includes(c.overflowX) && e.scrollWidth > e.clientWidth + 1 && !e.closest('[title]');
        }).map(name);

    // Cards, bars and buttons beside or under one another under one parent.
    const blocks = '.card, .notice, .table-wrap, .toolbar, .chips, .btn, .segmented, .tabs';
    const stuck = [];
    for (const parent of [content, ...content.querySelectorAll('*')]) {
        if (!parent.matches('.segmented, .tabs, .menu') && !parent.closest('table')) {
            const kids = [...parent.children].filter(e => e.matches(blocks) && shown(e));
            for (let i = 1; i < kids.length; i++) {
                const a = kids[i - 1].getBoundingClientRect(), b = kids[i].getBoundingClientRect();
                const beside = Math.min(a.bottom, b.bottom) - Math.max(a.top, b.top) > Math.min(a.height, b.height) * 0.5;
                const gap = beside ? b.left - a.right : b.top - a.bottom;
                if (gap > -0.5 && gap < 7.5) { stuck.push(`${name(kids[i - 1])} / ${name(kids[i])}: ${Math.round(gap)}px`); }
            }
        }
    }

    const rows = [...content.querySelectorAll('tbody tr, .crm-card, [data-card], .task-row, .activity li, .stat, .announcement, article')]
        .filter(shown).map(e => e.getBoundingClientRect().top + scrollY).sort((a, b) => a - b);
    return {
        lines: [...new Set(lines)], sideways: [...(page > 0 ? [`the page by ${page}px`] : []), ...wide], cut: [...new Set(cut)], stuck: [...new Set(stuck)],
        first: rows.length ? Math.round(rows[0]) : null,
        // What stands above the rows, for the line in the table that says why a page starts low.
        above: [...content.children].filter(shown).filter(e => !rows.length || e.getBoundingClientRect().top + scrollY < rows[0])
            .map(e => `${name(e)} ${Math.round(e.getBoundingClientRect().height)}`),
        tabs: content.querySelector('.tabs, [id$="-tabs"]') !== null,
    };
}

// One line for a page of layoutPages: its name there, and what it is excused from. "pending" is a page not redone yet: what
// the check finds there is printed and does not fail. "tall" says why its first row may stand lower.
// No entry is "pending": the line, sideways, cut and spacing rules hold on every page. The pages with "tall" start low
// because of what stands inside them, above their first row, which the frame does not move; every other page starts high.
const LAYOUT_PAGES = {
    'person-sign-in': { tall: 'the head of a person holds the facts asked most and the tabs, and the facts of the account stand before its devices' },
    'person-contracts': { tall: 'the head of a person holds the facts asked most and the tabs above the first contract' },
    overview: { tall: 'stays: two columns of cards for acting, not a list; the five lines that need the reader stand first' },
    availability: { tall: 'the figures that filter and the bar stand before the first row' },
    storage: { tall: 'the use is figures and the limit a field before the first row' },
    files: { tall: 'the sentence that every look is recorded stays under the title, above the bar' },
    rooms: { tall: 'the intro and the bar' },
    statistics: { tall: 'at 1366 px the bar and the head of the first section stand above its figures' },
};

// With NX_SMOKE_SHOTS only: each page of the check as it was measured, some also dark, and the audit page in the other brand.
async function layoutShot(page, name, width) {
    if (!process.env.NX_SMOKE_SHOTS) { return; }
    const dir = `${process.env.NX_SMOKE_SHOTS}/layout`;
    mkdirSync(dir, { recursive: true });
    // A change of colours fades in; the picture waits for it.
    const save = async suffix => { await sleep(400); await page.screenshot({ path: `${dir}/${name}-${width}${suffix}.png`, fullPage: true }); };
    await save('');
    if (!['overview', 'members', 'audit', 'board', 'book'].includes(name)) { return; }
    await page.emulateMedia({ colorScheme: 'dark' });
    await save('-dark');
    await page.emulateMedia({ colorScheme: 'light' });
    if (name !== 'audit') { return; }
    const brand = await page.evaluate(() => document.documentElement.getAttribute('data-brand'));
    await page.evaluate(() => document.documentElement.setAttribute('data-brand', 'sto'));
    await save('-sto');
    await page.evaluate(value => value === null ? document.documentElement.removeAttribute('data-brand') : document.documentElement.setAttribute('data-brand', value), brand);
}

async function layoutCheck(browser, base, watch) {
    for (const [width, height] of [[1440, 900], [1366, 768], [1000, 768], [390, 844]]) {
        const { context, page } = await newLayoutPage(browser, base, watch, width, height);
        const faults = [], pending = [];
        let pages = 0;
        await layoutPages(page, base, async name => {
            const found = await page.evaluate(measureLines);
            await layoutShot(page, name, width);
            const entry = LAYOUT_PAGES[name.replace(/^person-\d+-/, 'person-')] ?? {};
            const out = entry.pending ? pending : faults;
            pages += 1;
            for (const [rule, list] of [['not in line', found.lines], ['sideways', found.sideways], ['cut', found.cut], ['stuck', found.stuck]]) {
                out.push(...list.map(item => `${name}: ${rule}: ${item}`));
            }
            const most = width === 390 ? 300 : width === 1366 ? (found.tabs ? 275 : 230) : null;
            if (most !== null && found.first !== null && found.first > most) {
                log(`layout at ${width} px: ${name} starts at ${found.first}px (${entry.tall ?? 'no reason in the table'}): ${found.above.join(', ')}`);
                if (!entry.tall) { out.push(`${name}: first row at ${found.first}px, at most ${most}`); }
            }
        });
        if (pending.length) { log(`layout at ${width} px, pages not redone yet:\n  ${pending.join('\n  ')}`); }
        check(`at ${width} px the ${pages} pages are in line, not sideways, not cut, not stuck and start high`, pages >= 40 && faults.length === 0, faults.join('; '));
        await context.close();
    }
}

// The last round on the pages (894): what the rules above cannot see. Each rule looks only where its parts are drawn.
function measureRepairs() {
    const faults = [];
    const narrow = innerWidth < 900;
    const shown = e => e.getClientRects().length > 0;
    const all = selector => [...document.querySelectorAll(selector)].filter(shown);
    const box = e => e.getBoundingClientRect();
    const middle = e => box(e).top + box(e).height / 2;
    const oneLine = (what, parts) => {
        if (parts.length > 1 && Math.max(...parts.map(middle)) - Math.min(...parts.map(middle)) > 3) { faults.push(`${what} is not one line`); }
    };
    // The board: the dot of a step stands beside its name, and a card has the same space above its name as under its foot.
    for (const title of all('.board__title')) { oneLine('the head of a column', [...title.children].filter(shown)); }
    for (const card of all('.crm-card').slice(0, 3)) {
        const name = card.querySelector('.crm-card__name');
        const text = document.createRange();
        text.selectNodeContents(name);
        const above = text.getBoundingClientRect().top - box(card).top;
        const under = box(card).bottom - Math.max(...[...card.children].filter(shown).map(e => box(e).bottom));
        if (Math.abs(above - under) > 4) { faults.push(`a card has ${Math.round(above)}px above its name and ${Math.round(under)}px under it`); }
    }
    if (narrow) {
        // The list: no part of a line begins with a dot, which may be the first thing on a line after a wrap.
        if (all('table.book td').some(cell => getComputedStyle(cell, '::before').content.includes('·'))) { faults.push('a part of a customer begins with a dot'); }
        // The step is whole, and on the line that shows.
        for (const step of all('.book__stage')) {
            const deal = box(step.parentElement);
            if (step.scrollWidth > step.clientWidth + 1 || box(step).top < deal.top - 2 || box(step).bottom > deal.bottom + 2) { faults.push(`the step "${step.textContent}" is cut`); }
            // The pipeline stands on the line of the step, or wholly out of sight under it.
            const pipeline = step.parentElement.querySelector('.book__pipeline');
            if (pipeline && Math.abs(box(pipeline).top - box(step).top) > 2 && box(pipeline).top < deal.bottom - 2) { faults.push(`a pipeline is half in sight beside "${step.textContent}"`); }
        }
        for (const row of all('#deal-stages-table tbody tr')) { oneLine('a step', [row.querySelector('td.stage-name'), row.querySelector('td.actions .btn, td.actions .menu__trigger')].filter(e => e && shown(e))); }
        for (const marks of all('#people-table .person-marks, #members-table .person-marks')) { oneLine('the marks of a person', [...marks.querySelectorAll('.badge')].filter(shown)); }
        if (document.getElementById('stats-members')) {
            if (!all('#stats-period-now').length) { faults.push('the chosen period is not said'); }
            if (all('#stats-members thead th').some(th => box(th).height > 1 && box(th).width > 1 && getComputedStyle(th.parentElement.parentElement).position !== 'absolute')) { faults.push('the table of agents still has heads'); }
        }
        const chooser = document.querySelector('.toolbar__end > .check + select');
        if (chooser && shown(chooser)) { oneLine('"Chọn tất cả" and the order', [chooser, chooser.previousElementSibling]); }
    }
    oneLine('the acts of a customer', all('.record__acts > *'));
    for (const cell of all('td.cell-check')) {
        const name = cell.parentElement.querySelector('td.cell-name');
        const tick = cell.querySelector('input');
        if (narrow && name && tick && Math.abs(middle(tick) - middle(name)) < 12 && box(name).left - box(tick).right < 7) { faults.push('a box sticks to its name'); break; }
    }
    oneLine('the tabs of storage', all('#storage-views button'));
    if (all('#storage-views button').some(b => box(b).height > 44.5)) { faults.push('a tab of storage wraps'); }
    const facts = all('#room-panel .facts > div');
    if (facts.length) {
        const lines = new Map();
        for (const fact of facts.slice(narrow ? 1 : 0)) { lines.set(Math.round(box(fact).top), (lines.get(Math.round(box(fact).top)) ?? 0) + 1); }
        if ([...lines.values()].some(count => count !== (narrow ? 2 : 5))) { faults.push(`the facts of a room stand ${[...lines.values()].join(' and ')} in a line`); }
    }
    const rules = document.querySelector('.routing-rules > .choices:first-child > legend');
    const pool = document.getElementById('routing-pool')?.closest('section')?.querySelector('h2');
    if (!narrow && rules && pool && Math.abs(middle(rules) - middle(pool)) > 1.5) { faults.push(`the heads of the two cards are ${Math.round(Math.abs(middle(rules) - middle(pool)))}px apart`); }
    // "Hiện giá trị" starts where its label does.
    const amount = document.getElementById('record-show-amount');
    const label = amount?.closest('dd')?.previousElementSibling;
    if (label) {
        const left = element => { const range = document.createRange(); range.selectNodeContents(element); return range.getBoundingClientRect().left; };
        if (Math.abs(left(amount) - left(label)) > 0.5) { faults.push(`"${amount.textContent.trim()}" stands ${Math.round(left(amount) - left(label))}px off its label`); }
    }
    // On a phone the head over the boxes spans its card.
    for (const cell of narrow ? all('table.grid:not(.people-grid) thead th.cell-check') : []) {
        if (box(cell.parentElement).width < box(cell.closest('table')).width - 2) { faults.push('the head of the boxes does not span the card'); }
    }
    // The gap of the page alone stands above and below "Thành viên".
    const members = document.querySelector('#room-panel ~ .section-title');
    if (members) {
        const above = box(members).top - box(members.previousElementSibling).bottom;
        const under = box(members.nextElementSibling).top - box(members).bottom;
        if (above > 17 || under > 17) { faults.push(`${Math.round(above)}px above the members' heading and ${Math.round(under)}px under it`); }
    }
    // "Mở tất cả" stands one gap under what is above it.
    for (const fold of all('.fold-all')) {
        const gap = fold.previousElementSibling ? box(fold).top - box(fold.previousElementSibling).bottom : 0;
        if (gap > 17) { faults.push(`${Math.round(gap)}px above "Mở tất cả"`); }
    }
    // An import: its acts stand clear of the table, and on a phone a line of the file begins with the name.
    for (const acts of all('.dialog__body > .cluster + .table-wrap')) {
        const gap = box(acts).top - box(acts.previousElementSibling).bottom;
        if (gap < 11) { faults.push(`the buttons over the passwords are ${Math.round(gap)}px from the table`); }
    }
    for (const row of narrow ? all('#import-preview tbody tr') : []) {
        const name = row.querySelector('td.cell-name');
        if (name && [...row.children].filter(shown).some(cell => box(cell).top < box(name).top - 1)) { faults.push('a line of the file does not begin with the name'); break; }
    }
    for (const group of all('.perm-group > .fold:not([open])').slice(0, 3)) {
        const head = group.querySelector(':scope > .card__head') ?? group.querySelector(':scope > summary');
        if (!head) { continue; }
        const above = box(head).top - box(group).top, under = box(group).bottom - box(head).bottom;
        if (Math.abs(above - under) > 2) { faults.push(`a folded group has ${Math.round(above)}px above its head and ${Math.round(under)}px under it`); }
    }
    return faults;
}

// A stage, a customer and a person with names as long as a person writes them; the pass that reads them puts the names back.
const LONG_STAGE = 'Chờ phụ huynh xác nhận lịch học thử';
const LONG_NAME = 'Zyx Nguyễn Hoàng Thị Phương Thảo Nguyên Khánh Linh';
const LONG_PERSON = 'Nguyễn Hoàng Thị Phương Thảo Nguyên Khánh Mai';

async function repairsCheck(browser, base, watch, pg) {
    const passes = [[360, 780], [400, 844], [768, 1024], [1280, 800], [1440, 900],
        [360, 780, { locale: 'en-US' }, ' in English'], [360, 780, { colorScheme: 'dark' }, ' in the dark'], [360, 780, {}, ' with long names', true]];
    const rename = (stage, to, customer, into, person, as) => psql(pg, 'nx_admin_smoke', `UPDATE omni_deal_stage SET name = '${to}' WHERE name = '${stage}';
        UPDATE omni_contact SET display_name = '${into}' WHERE display_name = '${customer}';
        UPDATE member SET display_name = '${as}' WHERE display_name = '${person}';
        UPDATE staff_record SET name = '${as}' WHERE name = '${person}';`);
    for (const [width, height, options = {}, how = '', long = false] of passes) {
        if (long) { rename('Báo giá', LONG_STAGE, 'Zyx Nam', LONG_NAME, 'Cô Mai', LONG_PERSON); }
        const { context, page } = await newLayoutPage(browser, base, watch, width, height, options);
        const faults = [];
        let pages = 0;
        await layoutPages(page, base, async name => {
            pages += 1;
            faults.push(...(await page.evaluate(measureRepairs)).map(item => `${name}: ${item}`));
            if (!how) { await layoutShot(page, name, width); }
            if (name !== 'members') { return; }
            // The bar of several chosen is one line, its menu with it.
            await page.locator('#members-select-all').check();
            const bar = await page.locator('.bulk-bar').evaluate(element => [...element.querySelectorAll('button')]
                .filter(b => b.getClientRects().length > 0 && !b.closest('[role="menu"]')).map(b => Math.round(b.getBoundingClientRect().top)));
            if (width < 900 && Math.max(...bar) - Math.min(...bar) > 3) { faults.push(`members: the bar of several chosen is on more than one line (${bar.join(', ')})`); }
            await page.locator('#members-select-all').uncheck();
        });
        if (long) { rename(LONG_STAGE, 'Báo giá', LONG_NAME, 'Zyx Nam', LONG_PERSON, 'Cô Mai'); }
        check(`at ${width} px${how} the repairs of the last round hold on ${pages} pages`, pages >= 40 && faults.length === 0, [...new Set(faults)].join('; '));
        await context.close();
    }
}

async function layoutFlow(browser, base, watch, pg) {
    seedCustomers(pg);
    seedStorage(pg);
    for (const [width, height] of [[1920, 1080], [390, 844]]) {
        const { context, page } = await newLayoutPage(browser, base, watch, width, height);
        if (width === 1920) {
            await page.goto(`${base}/units`);
            await page.click('#units-new');
            await page.fill('#unit-name', 'Lớp Thử Đo');
            await page.click('#unit-save');
            await page.locator('#units-table td.unit-name').first().waitFor({ timeout: 30000 });
        }
        const off = [], near = [], feet = [];
        let pages = 0, links = 0;
        await layoutPages(page, base, async name => {
            const found = await page.evaluate(measureLayout);
            pages += 1;
            links += found.links.length;
            off.push(...found.links.filter(l => l.off === null || Math.abs(l.off) > 1).map(l => `${name}: ${l.link} ${l.off}px`));
            near.push(...found.near.map(item => `${name}: ${item}`));
            feet.push(...found.feet.map(item => `${name}: ${item}`));
        });
        check(`at ${width} px every way back stands on the left edge of its title (${links} links on ${pages} pages)`, links >= 5 && off.length === 0, off.join('; '));
        check(`at ${width} px the foot of every list is in order`, feet.length === 0, feet.join('; '));
        check(`at ${width} px no two blocks are nearer than 12 px`, pages >= 40 && near.length === 0, [...new Set(near)].join('; '));
        await context.close();
    }
    await layoutCheck(browser, base, watch);
    await repairsCheck(browser, base, watch, pg);
    await pagerFlow(browser, base, watch, pg);
    await startFailureFlow(browser, base, watch);
    await wayBackFlow(browser, base, watch);
    await sharedLooksFlow(browser, base, watch);
    removeCustomers(pg);
    clearStorage(pg);
}

// ----------------------------------------------- The foot of a list (834). Invented words only.

const PAGER_REPLIES = 230;

function seedReplies(pg) {
    psql(pg, 'nx_admin_smoke', `INSERT INTO omni_quick_reply (organization_id, id, scope, shortcut, title, body)
        SELECT o.id, gen_random_uuid(), 1, 'mau' || n, 'Câu mẫu ' || lpad(n::text, 3, '0'), 'Nội dung thử ' || n
        FROM organization o, generate_series(1, ${PAGER_REPLIES}) n WHERE o.slug = '${ORGANIZATION}'`);
}

// The totals of the foot that no seeded list reaches, written over the drawn one: the middle of 5,120 rows, and the end of
// what the server opens of "hơn 10.000".
function writeTotals({ range, of, total, pages, here, note }) {
    const foot = document.querySelector('.pager');
    const strong = foot.querySelectorAll('.pager__range strong');
    strong[0].textContent = range;
    strong[1].textContent = total;
    const word = [...foot.querySelector('.pager__range').childNodes].find(n => n.nodeType === Node.TEXT_NODE && n.textContent.trim() === 'trong'
        || n.nodeType === Node.TEXT_NODE && n.textContent.trim() === 'trong hơn');
    word.textContent = ` ${of} `;
    const links = [...foot.querySelectorAll('.pager__numbers .pager__page')];
    const words = pages.filter(p => p !== '…');
    links.forEach((link, at) => {
        link.textContent = words[Math.min(at, words.length - 1)];
        if (link.textContent === here) { link.setAttribute('aria-current', 'page'); } else { link.removeAttribute('aria-current'); }
    });
    const where = foot.querySelector('.pager__where');
    if (where) { where.textContent = `Trang ${here}/${words.at(-1)}`; }
    foot.querySelector('.pager__note')?.remove();
    if (note) {
        const line = document.createElement('p');
        line.className = 'pager__note';
        line.textContent = note;
        foot.append(line);
    }
}

// Tab until the focused element is the one looked for: the keyboard's own way there.
async function reachByKeys(page, selector) {
    for (let pressed = 0; pressed < 200; pressed++) {
        await page.keyboard.press('Tab');
        if (await page.evaluate(s => document.activeElement?.matches(s) ?? false, selector)) { return true; }
    }
    return false;
}

async function pagerFlow(browser, base, watch, pg) {
    seedReplies(pg);
    const { context, page } = await newLayoutPage(browser, base, watch, 1440, 900);
    const first = () => page.locator('#quick-replies-table tbody td.cell-name').first().innerText();
    const open = async query => {
        await page.goto(`${base}/quick-replies${query}`);
        await page.waitForSelector('#quick-replies-table tbody tr', { timeout: 60000 });
        await settled(page);
    };
    const address = () => page.evaluate(() => location.pathname.split('/').pop() + location.search);
    const current = () => page.locator('.pager [aria-current="page"]').allInnerTexts();
    const arrived = (path, shown) => page.waitForFunction(([wanted, number]) => location.pathname.split('/').pop() + location.search === wanted
        && document.querySelector('.pager [aria-current="page"]')?.textContent.trim() === number, [path, shown], { timeout: 30000 });

    const totals = [
        { label: '5.120', range: '2.501–2.550', of: 'trong', total: '5.120', here: '51', pages: ['1', '…', '50', '51', '52', '…', '103'] },
        { label: 'hơn 10.000', range: '9.951–10.000', of: 'trong hơn', total: '10.000', here: '200', pages: ['1', '…', '196', '197', '198', '199', '200'],
            note: 'Chỉ xem được 10.000 câu trả lời đầu. Hãy lọc hẹp hơn để thấy phần còn lại.' },
    ];
    await open('?size=20&page=6');
    check('a page of the address is the page shown, after a reload too', (await first()).startsWith('Câu mẫu') && (await current()).join() === '6', (await current()).join());
    for (const shown of totals) {
        for (const width of [1440, 1366, 1280, 1000, 900, 390, 320]) {
            await page.setViewportSize({ width, height: 900 });
            await open('?size=20&page=6');
            await page.evaluate(writeTotals, shown);
            const found = await page.evaluate(measureLayout);
            check(`at ${width} px the foot with ${shown.label} is ${width >= 900 ? 'one line' : 'not sideways and 44 px high'}`,
                found.feet.length === 0 && found.sideways <= 0, `${found.feet.join('; ')} sideways ${found.sideways}`);
            if (process.env.NX_SMOKE_SHOTS) {
                mkdirSync(`${process.env.NX_SMOKE_SHOTS}/pager`, { recursive: true });
                await page.locator('.pager').screenshot({ path: `${process.env.NX_SMOKE_SHOTS}/pager/${shown.total}-${width}.png` });
            }
        }
    }

    await page.setViewportSize({ width: 1440, height: 900 });
    await open('');
    await page.focus('#quick-replies-search');
    check('the next page is reached by Tab', await reachByKeys(page, '.pager__pages li:last-child > a'));
    await page.keyboard.press('Enter');
    await arrived('quick-replies?page=2', '2');
    check('Enter on "next" shows page 2, and one item alone is the current page', (await current()).join() === '2', (await current()).join());
    await page.waitForFunction(() => document.activeElement?.closest('#quick-replies-table') !== null, null, { timeout: 10000 });
    const top = await page.locator('#quick-replies-table thead').evaluate(e => e.getBoundingClientRect().top);
    check('the focus goes to the head of the list, and its top is in view', top >= 0 && top < 900, `top ${top}`);
    check('a page by its number is reached by Tab', await reachByKeys(page, '.pager__numbers a[href$="page=5"]'));
    await page.keyboard.press('Enter');
    await arrived('quick-replies?page=5', '5');
    await page.goBack();
    await arrived('quick-replies?page=2', '2');
    check('Back shows the page before', (await current()).join() === '2');
    await page.focus('#quick-replies-search');
    check('the size is reached by Tab', await reachByKeys(page, '.pager__size select'));
    await page.keyboard.press('ArrowDown');
    await page.waitForFunction(() => location.search.includes('size=100'), null, { timeout: 30000 });
    check('the size changes by the keyboard and keeps the first row on the page', (await page.locator('#quick-replies-table tbody tr').count()) === 100
        && (await current()).join() === '1', `${await address()} ${(await current()).join()}`);

    await page.fill('#quick-replies-search', 'mau 2');
    await sleep(400);
    check('a search and its page stay out of the address', !(await address()).includes('mau') && !(await address()).includes('page='), await address());

    // A place in the list of units comes back with the way back from a unit.
    await page.goto(`${base}/units?size=20`);
    await page.waitForSelector('#units-table td.unit-name a', { timeout: 60000 });
    await settled(page);
    await page.locator('#units-table td.unit-name a').first().click();
    await page.waitForSelector('.back-link');
    await page.click('.back-link');
    await page.waitForSelector('#units-table td.unit-name a');
    check('the way back from a unit leads to where the list stood', (await address()) === 'units?size=20', await address());

    await context.close();
    psql(pg, 'nx_admin_smoke', `DELETE FROM omni_quick_reply WHERE shortcut LIKE 'mau%'`);
}

// ------------------------------------------- The shared parts, last round (893). Invented words only.

// A start that cannot go on says so and offers another try, whichever way it stopped.
async function startFailureFlow(browser, base, watch) {
    const gone = route => route.abort();
    for (const [what, pattern, answer] of [['a script that does not load', '**/js/brand.js', gone],
        ['a start script that does not load', '**/js/boot.js', gone],
        ['a start that throws', '**/js/brand.js', route => route.fulfill({ status: 200, contentType: 'text/javascript', body: '' })],
        ['a part of the runtime that does not load', '**/_framework/dotnet.native*.js', gone]]) {
        const context = await browser.newContext({ locale: 'vi-VN', serviceWorkers: 'block' });
        const page = await context.newPage();
        await page.route(pattern, answer);
        await page.goto(`${base}/login`);
        const said = await page.waitForSelector('#boot-retry', { state: 'visible', timeout: 60000 })
            .then(() => page.locator('#boot-text').innerText(), () => '');
        check(`${what} ends the splash with the failure and a retry`, said === 'Không tải được ứng dụng', said);
        await page.unroute(pattern);
        if (said) {
            await page.click('#boot-retry');
            await page.waitForSelector('#login-submit', { timeout: 60000 });
        }
        await context.close();
    }

    const english = await browser.newContext({ locale: 'en-US', serviceWorkers: 'block' });
    const other = await english.newPage();
    await other.route('**/js/boot.js', gone);
    await other.goto(`${base}/login`);
    await other.waitForSelector('#boot-retry', { state: 'visible', timeout: 60000 });
    const words = `${await other.locator('#boot-text').innerText()} / ${await other.locator('#boot-retry').innerText()}`;
    check('without the start script the failure is said in the language of the browser', words === 'Could not load the app / Reload', words);
    await english.close();

    // An error nobody caught while a good start runs: the failure is never shown, not for a moment.
    const context = await browser.newContext({ locale: 'vi-VN', serviceWorkers: 'block' });
    const page = await context.newPage();
    await page.addInitScript(() => {
        new MutationObserver(() => {
            if (document.querySelector('.boot-failed, #boot-retry:not([hidden])')) { window.failureShown = true; }
        }).observe(document, { childList: true, subtree: true, attributes: true });
        document.addEventListener('DOMContentLoaded', () => {
            window.setTimeout(() => { throw new Error('stray'); }, 0);
            window.setTimeout(() => { Promise.reject(new Error('stray')); }, 0);
        });
    });
    await page.goto(`${base}/login`);
    await page.waitForSelector('#login-submit', { timeout: 60000 });
    check('a good start with a stray error never shows the failure', !(await page.evaluate(() => window.failureShown)));
    // The app's own splash, shown while the server is waited for, has the same ids as the first one.
    const said = await page.evaluate(() => {
        const splash = document.createElement('div');
        splash.id = 'boot';
        splash.className = 'boot boot-blazor';
        splash.innerHTML = '<p id="boot-text">đang chờ</p>';
        document.body.prepend(splash);
        window.dispatchEvent(new PromiseRejectionEvent('unhandledrejection',
            { promise: Promise.resolve(), reason: new Error('Failed to start platform. stray') }));
        const text = `${splash.className} ${splash.innerText}`;
        splash.remove();
        return text;
    });
    check('an error after the start leaves the app\'s own splash alone', said === 'boot boot-blazor đang chờ', said);
    await context.close();
}

// The way back from the page of a person, a customer or a room puts the focus on the row that was opened, in view.
async function wayBackFlow(browser, base, watch) {
    const { context, page } = await newLayoutPage(browser, base, watch, 1280, 360);
    const check893 = async (what, row, back) => {
        await settled(page);
        const wanted = await row.evaluate(element => element.getAttribute('data-return') ?? element.getAttribute('href'));
        await row.click();
        await back();
        const held = () => {
            const active = document.activeElement;
            const box = active.getBoundingClientRect();
            return { id: active.getAttribute('data-return') ?? active.getAttribute('href'), inView: box.top >= 0 && box.bottom <= innerHeight };
        };
        await page.waitForFunction(value => (document.activeElement.getAttribute('data-return') ?? document.activeElement.getAttribute('href')) === value,
            wanted, { timeout: 15000 }).catch(() => {});
        await sleep(300);
        const found = await page.evaluate(held);
        check(`the way back from ${what} returns to the row that was opened`, found.id === wanted && found.inView, JSON.stringify(found));
    };
    await page.goto(`${base}/members`);
    const person = page.locator('#people-table td.person-name a').last();
    await person.waitFor({ timeout: 60000 });
    await check893('a person', person, async () => {
        await page.waitForSelector('.back-link', { timeout: 30000 });
        await page.click('.back-link');
    });
    await check893('a person, by the browser', person, async () => {
        await page.waitForSelector('.back-link', { timeout: 30000 });
        await page.goBack();
    });
    await page.goto(`${base}/customers`);
    await page.click('#crm-view-book');
    await page.waitForSelector('#book-table tbody tr', { timeout: 60000 });
    await check893('a customer', page.locator('#book-table a:text-is("Zyx Tú")'), async () => {
        await page.waitForSelector('#record-name', { timeout: 30000 });
        await page.click('.back-link');
    });
    await page.goto(`${base}/rooms`);
    await page.waitForSelector('#rooms-table tbody tr', { timeout: 60000 });
    await check893('a room', page.locator('#rooms-table tbody tr .act-open').last(), async () => {
        await page.waitForSelector('#rooms-back', { timeout: 30000 });
        await page.click('#rooms-back');
    });
    // The room that was open is not in the list that is drawn again.
    await page.locator('#rooms-table tbody tr .act-open').last().click();
    await page.waitForSelector('#rooms-back', { timeout: 30000 });
    await page.evaluate(() => new MutationObserver(() => document.querySelectorAll('[data-return]').forEach(row => row.removeAttribute('data-return')))
        .observe(document.body, { childList: true, subtree: true }));
    await page.click('#rooms-back');
    const onTitle = () => document.activeElement?.matches('.content h1') === true;
    await page.waitForFunction(onTitle, null, { timeout: 15000 }).catch(() => {});
    await sleep(300);
    check('a way back to a list without the row puts the focus on the title of the page', await page.evaluate(onTitle),
        await page.evaluate(() => document.activeElement?.outerHTML.slice(0, 80)));
    await context.close();
}

// The looks of the shared parts: the count beside a title, the number under a list, the toasts, a tab and a card's rows.
async function sharedLooksFlow(browser, base, watch) {
    for (const width of [1280, 390]) {
        const { context, page } = await newLayoutPage(browser, base, watch, width, 800);
        const off = [], inside = [];
        for (const path of ['members', 'roles', 'units', 'channels', 'tags', 'quick-replies', 'sessions', 'availability', 'audit', 'rooms', 'customers']) {
            await page.goto(`${base}/${path}`);
            await page.waitForSelector('.page-header', { state: 'attached', timeout: 60000 });
            await settled(page);
            // The number of the board comes with its cards.
            if (path === 'customers') {
                await page.waitForSelector('#crm-board', { timeout: 60000 });
                await settled(page);
            }
            inside.push(...await page.evaluate(name => document.querySelector('.table-wrap .pager') ? [name] : [], path));
            const found = await page.evaluate(() => {
                const count = document.querySelector('.content .page-header__count');
                if (!count || !count.checkVisibility()) { return null; }
                const header = count.closest('.page-header');
                const baseline = element => {
                    const mark = document.createElement('span');
                    mark.style.display = 'inline-block';
                    element.prepend(mark);
                    const top = mark.getBoundingClientRect().top;
                    mark.remove();
                    return top;
                };
                const title = header.querySelector('h1');
                const actions = header.querySelector('.page-header__actions');
                const box = count.getBoundingClientRect();
                const beside = actions?.checkVisibility() ? actions.getBoundingClientRect() : null;
                return {
                    title: title.getBoundingClientRect().width > 2 ? Math.round(baseline(title) - baseline(count)) : null,
                    own: title.getBoundingClientRect().width <= 2 && beside && box.width > 0 && box.bottom <= beside.top,
                };
            });
            if (found && width >= 900 && found.title !== null && Math.abs(found.title) > 1) { off.push(`${path}: ${found.title}px off the title`); }
            if (found && width < 900 && found.own) { off.push(`${path}: on its own line above the buttons`); }
        }
        check(`at ${width} px the count beside a title stands ${width >= 900 ? 'on its baseline' : 'in the line of the buttons'}`, off.length === 0, off.join('; '));
        check(`at ${width} px the number under a list stands below its card`, inside.length === 0, inside.join('; '));
        if (width < 900) {
            await page.setViewportSize({ width: 360, height: 800 });
            await page.goto(`${base}/customers`);
            await page.waitForSelector('#crm-board', { timeout: 60000 });
            await settled(page);
            const row = await page.evaluate(() => ({
                count: document.querySelector('.content .page-header__count').getBoundingClientRect().height,
                header: document.querySelector('.content .page-header').getBoundingClientRect().height,
            }));
            check('at 360 px the number of the board and its buttons are one row', row.header <= 48 && row.count <= 24, JSON.stringify(row));
            await page.setViewportSize({ width, height: 800 });
        }

        await page.goto(`${base}/settings`);
        const chat = page.locator('#settings-chat-receipts');
        await chat.waitFor({ timeout: 60000 });
        const before = await chat.isChecked();
        await awaitOwnToast(page, () => chat.setChecked(!before));
        await awaitOwnToast(page, () => chat.setChecked(before));
        const toasts = await page.evaluate(() => {
            const shown = [...document.querySelectorAll('.toast')].filter(toast => toast.checkVisibility());
            const button = shown.at(-1).querySelector('button[aria-label]');
            const glyph = button.querySelector('.btn__glyph')?.getBoundingClientRect();
            const box = button.getBoundingClientRect();
            return { all: document.querySelectorAll('.toast').length, shown: shown.length, width: box.width, height: box.height, glyph: glyph?.width ?? 0 };
        });
        check(`at ${width} px ${width < 900 ? 'only the newest message is shown' : 'the messages stand together'}`,
            toasts.all >= 2 && toasts.shown === (width < 900 ? 1 : toasts.all), JSON.stringify(toasts));
        check(`at ${width} px the button that closes a message is as large as an icon button`,
            toasts.width >= 32 && Math.abs(toasts.width - toasts.height) <= 1 && toasts.glyph >= 12, JSON.stringify(toasts));

        // A count in a tab and the last row of a list in a card, drawn with the shared classes alone.
        const drawn = await page.evaluate(() => {
            const probe = document.createElement('div');
            probe.innerHTML = '<div class="tabs"><button type="button">Tạm ẩn<span>1</span></button></div>'
                + '<div class="card"><ul><li class="task-row">một</li><li class="task-row">hai</li></ul></div>';
            document.querySelector('.content').append(probe);
            const button = probe.querySelector('button');
            const text = document.createRange();
            text.selectNodeContents(button.firstChild);
            const rows = [...probe.querySelectorAll('.task-row')].map(row => getComputedStyle(row).borderBottomWidth);
            const found = { gap: button.querySelector('span').getBoundingClientRect().left - text.getBoundingClientRect().right, rows };
            probe.remove();
            return found;
        });
        check(`at ${width} px a count in a tab keeps off its words`, drawn.gap >= 4, String(drawn.gap));
        check(`at ${width} px the last row of a list in a card has no line below it`, drawn.rows[0] !== '0px' && drawn.rows[1] === '0px', drawn.rows.join(' '));
        await context.close();
    }
}

// What was folded stays folded for the next person, a link of "Còn thiếu" opens it, and all fold by the keyboard.
async function foldFlow(browser, base, watch) {
    const { context, page } = await newLayoutPage(browser, base, watch, 1366, 768);
    const person = async name => {
        await openAccounts(page);
        await page.locator(`#people-table td.person-name a:text-is("${name}")`).click();
        await page.waitForSelector('#staff-tabs', { timeout: 30000 });
        await settled(page);
    };
    const toggle = page.locator('#staff-personal .fold__toggle');
    const expanded = () => toggle.getAttribute('aria-expanded');
    await person('Trần Thị Thử');
    await toggle.click();
    check('a part folds: its facts are out of sight', (await expanded()) === 'false' && !(await page.locator('#staff-personal .facts').isVisible()));
    await person('Lê Văn Thử');
    check('the next person has that part folded', (await expanded()) === 'false');
    await page.locator('#staff-missing-data a').first().click();
    await page.locator('#staff-personal .facts').waitFor({ state: 'visible', timeout: 15000 });
    check('a link of "Còn thiếu" opens the part', (await expanded()) === 'true');
    await person('Trần Thị Thử');
    check('the link changed nothing that is remembered', (await expanded()) === 'false');
    await page.click('#staff-tab-sign-in');
    await page.locator('.fold__toggle').nth(2).waitFor({ timeout: 30000 });
    await settled(page);
    const states = () => page.locator('.fold__toggle').evaluateAll(all => all.map(b => b.getAttribute('aria-expanded')).join(' '));
    await page.locator('.act-fold-all').focus();
    await page.keyboard.press('Enter');
    check('all parts fold by the keyboard', (await states()) === 'false false false', await states());
    await page.keyboard.press('Space');
    check('and open again', (await states()) === 'true true true', await states());
    await context.close();
}

// ---------------------------------------------------------------------- Steps

// A row's further actions and the account's own entries sit in menus.
// A success message stays for a few seconds, so one of an earlier step can still be on screen. Waiting for any of them
// would let a step go on before its own request answered.
async function awaitOwnToast(page, action) {
    await page.evaluate(() => document.querySelectorAll('.toast').forEach(toast => toast.setAttribute('data-seen', '')));
    await action();
    await page.waitForSelector('.toast--success:not([data-seen])', { timeout: 15000 });
}

// On a phone a dialog reaches the bottom of the window, where the messages otherwise sit on its buttons.
async function toastsClearOfDialog(page) {
    const size = page.viewportSize();
    await page.setViewportSize({ width: 400, height: 700 });
    await sleep(300);
    const found = await page.evaluate(() => {
        const rects = selector => [...document.querySelectorAll(selector)].map(element => element.getBoundingClientRect());
        const dialogs = rects('.dialog');
        const toasts = rects('.toast');
        return { toasts: toasts.length, covered: toasts.some(t => dialogs.some(d => t.left < d.right && d.left < t.right && t.top < d.bottom && d.top < t.bottom)) };
    });
    check('a success message is clear of the open dialog', found.toasts > 0 && !found.covered, JSON.stringify(found));
    await page.setViewportSize(size);
}

// A tall dialog reaches close to the top of the window: the newest message has its own room above it.
async function tallDialogClearOfToasts(page) {
    const size = page.viewportSize();
    for (const [width, height] of [[1280, 720], [400, 800]]) {
        await page.setViewportSize({ width, height });
        await follow(page, page.locator('.areas a.area[href="settings"]'));
        const chat = page.locator('#settings-chat-receipts');
        await chat.waitFor();
        const before = await chat.isChecked();
        await awaitOwnToast(page, () => chat.setChecked(!before));
        await awaitOwnToast(page, () => chat.setChecked(before));
        await follow(page, page.locator('.areas a.area[href="members"]'));
        // The preview of a long file of accounts: nothing is created from it.
        await openImport(page);
        await page.setInputFiles('#import-file', csvFile(['Họ tên;Email;Vai trò',
            ...Array.from({ length: 30 }, (_, i) => `Cao ${i};tall.${i}@acme.test;`)].join('\r\n')));
        await page.waitForSelector('#import-preview');
        await sleep(300);
        const found = await page.evaluate(() => {
            const dialog = document.querySelector('.dialog').getBoundingClientRect();
            const toasts = [...document.querySelectorAll('.toast')].map(e => e.getBoundingClientRect()).filter(r => r.height > 0);
            return { toasts: toasts.length, top: Math.round(dialog.top), lowest: Math.round(Math.max(0, ...toasts.map(t => t.bottom))), tall: dialog.height > innerHeight * 0.7 };
        });
        check(`${width}x${height}: one message shows, above the title of a tall dialog`,
            found.tall && found.toasts === 1 && found.lowest <= found.top, JSON.stringify(found));
        await page.keyboard.press('Escape');
        await page.waitForSelector('.backdrop', { state: 'detached' });
    }
    await page.setViewportSize(size);
}

// A panel of filters lies over the rows until it is closed.
async function closePanel(page) {
    await page.keyboard.press('Escape');
    await page.locator('.filter-panel:popover-open').waitFor({ state: 'detached', timeout: 15000 });
}

async function openPeopleFilter(page) {
    await page.waitForSelector('#people-filter');
    if (await page.locator('#people-filters').isHidden()) { await page.click('#people-filter'); }
    await page.locator('#people-filters').waitFor();
}

async function openImport(page) {
    await page.click('[popovertarget="members-menu"]');
    await page.click('#members-import');
}

async function openRowMenu(row) {
    await row.locator('.menu__trigger').click();
}

// Connects an account of a platform: with more than one, the platforms are in the menu of one button.
async function addAccount(page, kind, options) {
    await page.locator('#channels-add, #channels-add-' + kind).first().waitFor(options);
    if (await page.locator('#channels-add').count() > 0) { await page.click('#channels-add', options); }
    await page.click(`#channels-add-${kind}`, options);
}

async function fromRowMenu(row, item) {
    await openRowMenu(row);
    await row.locator(item).click();
}

// How customers are shared out: every mode shows only what it uses.
async function routingModes(page) {
    const all = ['#routing-first-replier', '#routing-online', '#routing-more', '#routing-pool'];
    const uses = { Manual: [], SelfClaim: ['#routing-first-replier'], RoundRobin: ['#routing-online', '#routing-more', '#routing-pool'], LoadBalanced: ['#routing-online', '#routing-more', '#routing-pool'] };
    for (const [mode, expected] of Object.entries(uses)) {
        await page.check(`#routing-mode-${mode}`);
        await page.waitForFunction(([ids, shown]) => ids.every(id => !!document.querySelector(id) === shown.includes(id)), [all, expected], { timeout: 10000 });
        check(`sharing by ${mode} shows only what it uses`, true);
    }
}

// The settings page: one save for the name and the sign-in rules, with the question about stricter rules first.
async function settingsOneSave(page) {
    await page.fill('#settings-name', 'Cửa hàng Hoa Sen');
    await page.selectOption('#sr-devices', '3');
    check('the save bar names what is not saved', /Tên tổ chức/.test(await page.locator('#settings-unsaved').innerText())
        && /Đăng nhập/.test(await page.locator('#settings-unsaved').innerText()));
    await page.click('#settings-save');
    await page.waitForSelector('#sr-confirm');
    check('nothing is sent while the question is open', (await page.locator('#organization-name').innerText()).trim() === 'Trường THCS Lê Lợi');
    await awaitOwnToast(page, () => page.click('#sr-confirm'));
    await page.waitForSelector('#settings-save-bar', { state: 'detached', timeout: 15000 });
    await page.reload();
    await page.waitForSelector('#sr-devices', { timeout: 60000 });
    check('one save stores the name and the sign-in rules', (await page.inputValue('#settings-name')) === 'Cửa hàng Hoa Sen'
        && (await page.inputValue('#sr-devices')) === '3');
    await page.fill('#settings-name', 'Trường THCS Lê Lợi');
    await page.selectOption('#sr-devices', '5');
    await awaitOwnToast(page, () => page.click('#settings-save'));
    await page.waitForSelector('#settings-save-bar', { state: 'detached', timeout: 15000 });

    await page.fill('#sr-idle', '45');
    // A number field is read when it is left.
    await page.press('#sr-idle', 'Tab');
    await page.click('#settings-save');
    await page.waitForSelector('#settings-faults', { timeout: 15000 });
    check('the save bar names the fault', (await page.innerText('#settings-faults')).trim() === 'Có 1 ô cần sửa');
    await page.focus('#settings-name');
    await page.click('#settings-faults');
    check('and its link puts the focus on it', await page.evaluate(() => document.activeElement?.id === 'sr-idle'));
    await page.click('#settings-discard');
    await page.waitForSelector('#settings-save-bar', { state: 'detached', timeout: 15000 });
}

// Leaving the settings asks only with a change, and on a phone the save bar covers neither a field nor the bottom bar.
async function settingsLeaving(page) {
    const asked = [];
    let answer = false;
    const listen = dialog => { asked.push(dialog.message()); return answer ? dialog.accept() : dialog.dismiss(); };
    page.on('dialog', listen);
    const desktop = page.viewportSize();
    await page.setViewportSize({ width: 390, height: 844 });
    await page.fill('#settings-name', 'Tên chưa lưu');
    await page.waitForSelector('#settings-save-bar');
    await page.focus('#sr-max');
    await sleep(400);
    const boxes = await page.evaluate(() => {
        const box = selector => document.querySelector(selector)?.getBoundingClientRect();
        return { bar: box('#settings-save-bar'), field: box('#sr-max'), tabs: box('.shell--tabbed .nav, .shell--tabbed nav') };
    });
    check('390px: the save bar leaves the field in focus uncovered', boxes.field.bottom <= boxes.bar.top || boxes.field.top >= boxes.bar.bottom, JSON.stringify(boxes));
    check('390px: the save bar stays above the bottom bar', !boxes.tabs || boxes.tabs.top < 400 || boxes.bar.bottom <= boxes.tabs.top, JSON.stringify(boxes));
    await page.setViewportSize(desktop);
    await page.click('nav a[href="overview"]:visible');
    await sleep(500);
    check('leaving with a change asks, and staying keeps it', asked.length === 1 && /\/settings$/.test(page.url())
        && (await page.inputValue('#settings-name')) === 'Tên chưa lưu', `${asked.length} ${page.url()}`);
    await page.click('#settings-discard');
    await page.waitForSelector('#settings-save-bar', { state: 'detached' });
    await page.click('nav a[href="overview"]:visible');
    await page.waitForSelector('#overview-verdict', { timeout: 30000 });
    check('leaving without a change does not ask', asked.length === 1);
    await page.click('nav a[href="settings"]:visible');
    await page.waitForSelector('#settings-name');
    await page.fill('#settings-name', 'Tên chưa lưu');
    answer = true;
    await page.click('nav a[href="overview"]:visible');
    await page.waitForSelector('#overview-verdict', { timeout: 30000 });
    check('leaving and dropping the change leaves', asked.length === 2);
    page.off('dialog', listen);
    await page.click('nav a[href="settings"]:visible');
    await page.waitForSelector('#settings-chat-receipts');
}

async function openBlock(page, block) {
    if (!await page.locator(block).evaluate(details => details.open)) { await page.click(`${block} > summary`); }
}

async function signIn(page, base, { remember = true } = {}) {
    await page.goto(`${base}/login`);
    await page.waitForSelector('#login-submit', { timeout: 60000 });
    if (await page.locator('#login-organization').count()) { await page.fill('#login-organization', ORGANIZATION); }
    await page.fill('#login-email', OWNER_EMAIL);
    await page.fill('#login-password', OWNER_PASSWORD);
    const box = page.locator('#login-remember');
    check(`remember-me is ticked by default (${remember ? 'keep' : 'untick'})`, await box.isChecked());
    if (!remember) { await box.uncheck(); }
    await page.click('#login-submit');
    // The privacy-notice gate (first sign-in of a member) must be acknowledged before any page loads.
    const gate = await page.waitForSelector('#pn-accept, #overview-verdict', { timeout: 60000 }).catch(() => null);
    if (gate && (await page.locator('#pn-accept').count())) {
        await page.check('#pn-accept');
        await page.click('#pn-continue');
    }
}

// ------------------------------------------------------------ Staff records (715). Invented names and numbers only.

async function staffShots(page, label) {
    const dir = process.env.NX_SMOKE_SHOTS;
    if (!dir) { return; }
    mkdirSync(dir, { recursive: true });
    for (const colorScheme of ['light', 'dark']) {
        for (const width of [1280, 360]) {
            await page.emulateMedia({ colorScheme });
            await page.setViewportSize({ width, height: 800 });
            await sleep(300);
            await page.screenshot({ path: join(dir, `staff-${label}-${colorScheme}-${width}.png`), fullPage: true });
            const overflow = await page.evaluate(() => document.documentElement.scrollWidth - document.documentElement.clientWidth);
            check(`staff ${label} ${colorScheme} ${width}px: no horizontal page overflow`, overflow <= 0, `overflow ${overflow}px`);
        }
    }
    await page.emulateMedia({ colorScheme: null });
    await page.setViewportSize({ width: 1280, height: 800 });
}

async function checkNothingKept(page, where) {
    const kept = await page.evaluate(() => [location.href, decodeURIComponent(location.href), document.title,
        JSON.stringify({ ...localStorage }), JSON.stringify({ ...sessionStorage })].join('\n'));
    const found = ['Trần Thị Thử', 'Lê Văn Thử', 'NV-THU-01', 'tran thi'].filter(text => kept.includes(text));
    check(`${where}: the address, title and browser storage hold no employee and no search text`, found.length === 0, found.join(', '));
}

async function staffRecords(browser, base, watch, pg) {
    const memberName = 'Lê Văn Thử';
    const rows = () => page.locator('#people-table tbody tr');
    const rowOf = name => page.locator(`tr:has(td.person-name a:text-is("${name}"))`);
    const accounts = email => Number(psqlScalar(pg, 'nx_admin_smoke', `SELECT count(*) FROM member WHERE email_normalized = '${email}'`));
    const signsIn = async (email, password) => {
        const context = await browser.newContext({ locale: 'vi-VN' });
        const other = await context.newPage();
        watch(other);
        await other.goto(`${base}/login`);
        await other.waitForSelector('#login-submit', { timeout: 60000 });
        if (await other.locator('#login-organization').count()) { await other.fill('#login-organization', ORGANIZATION); }
        await other.fill('#login-email', email);
        await other.fill('#login-password', password);
        await other.click('#login-submit');
        const done = await other.waitForSelector('#pn-accept, .areas, #cp-current', { timeout: 60000 }).then(() => true, () => false);
        return { context, other, done };
    };
    const own = await browser.newContext({ locale: 'vi-VN', viewport: { width: 1280, height: 800 } });
    const page = await own.newPage();
    watch(page);
    await page.goto(`${base}/login`);
    await page.waitForSelector('#login-submit', { timeout: 60000 });
    await signIn(page, base);
    await page.waitForSelector('#overview-verdict', { timeout: 60000 });

    // A typed password makes an account and no record.
    await openAccounts(page);
    await page.click('#members-add');
    await page.fill('#pa-name', memberName);
    await page.check('#pa-sign-in');
    await page.fill('#pa-email', 'le.van.thu@acme.test');
    await page.fill('#pa-password', 'Smoke-Member-Pass-2!');
    await staffShots(page, 'add-with-sign-in');
    await page.click('#pa-submit');
    await page.waitForSelector('#staff-tabs', { timeout: 30000 });
    check('a typed password makes an account', accounts('le.van.thu@acme.test') === 1);

    // With sign-in left off nobody is asked for an email or a password, and the person does not sign in.
    await openAccounts(page);
    await page.click('#members-add');
    await page.fill('#pa-name', 'Trần Thị Thử');
    check('without sign-in the add form asks neither an email nor a password', (await page.locator('#pa-email, #pa-password').count()) === 0);
    await staffShots(page, 'add-without-sign-in');
    await page.click('#pa-submit');
    await page.waitForSelector('#staff-tabs', { timeout: 30000 });
    const recordUrl = page.url();
    check('a person added without a password opens their page', /\/members\/records\/[0-9a-f-]{36}$/.test(recordUrl), recordUrl);
    check('a person added without a password has no account', accounts('tran.thi.thu@acme.test') === 0);

    await page.click('#staff-tab-personal');
    await page.click('#staff-edit');
    await page.fill('#sp-phone', '0900000000');
    await page.fill('#sp-birth', '1990-01-02');
    await page.click('#staff-save');
    await page.waitForSelector('#staff-edit', { timeout: 30000 });
    await page.click('#staff-work-edit');
    await page.fill('#sw-code', 'NV-THU-01');
    await page.fill('#sw-position', 'Giáo viên');
    await page.click('#staff-save');
    await page.waitForSelector('#staff-work-edit', { timeout: 30000 });
    await page.reload();
    await page.waitForSelector('#staff-edit', { timeout: 60000 });
    check('a reload on the person shows what was saved', (await page.innerText('main')).includes('NV-THU-01'));
    await page.click('#staff-tab-personal');
    check('the saved phone number is there', (await page.innerText('main')).includes('0900000000'));
    await checkNothingKept(page, 'person and form');
    await staffShots(page, 'record');

    // The sign-in is given to that same person, who signs in with it.
    await page.click('#staff-tab-sign-in');
    await page.click('#staff-give-sign-in');
    await page.fill('#si-email', 'tran.thi.thu@acme.test');
    await page.fill('#si-password', 'Smoke-Staff-Pass-3!');
    await page.click('#si-submit');
    await page.waitForSelector('#member-facts', { timeout: 30000 });
    check('a sign-in given to a person makes one account', accounts('tran.thi.thu@acme.test') === 1);
    const given = await signsIn('tran.thi.thu@acme.test', 'Smoke-Staff-Pass-3!');
    check('the person signs in with the sign-in given', given.done);
    await given.context.close();

    // An account without details gets them on the same page, at the first save.
    await openAccounts(page);
    await rowOf(memberName).locator('td.person-name a').click();
    await page.waitForSelector('#staff-edit', { timeout: 30000 });
    check('an account without details shows the same page', (await page.locator('#staff-missing-data').count()) === 1);
    await page.click('#staff-edit');
    await page.fill('#sp-phone', '0900000001');
    await page.click('#staff-save');
    await page.waitForURL(/\/members\/records\/[0-9a-f-]{36}$/, { timeout: 30000 });
    await page.waitForSelector('#staff-edit', { timeout: 30000 });
    check('the first save keeps the details of an account', (await page.innerText('main')).includes('0900000001'));

    // Two entries of one person are merged.
    await openAccounts(page);
    await page.click('#members-add');
    await page.fill('#pa-name', 'Trần Thị Thử Trùng');
    await page.click('#pa-submit');
    await page.waitForSelector('#staff-tabs', { timeout: 30000 });
    await openAccounts(page);
    const before = await rows().count();
    await rowOf('Trần Thị Thử').locator('td.person-name a').click();
    await page.waitForSelector('#staff-tabs', { timeout: 30000 });
    await page.locator('.page-header__actions .menu__trigger').click();
    await page.locator('.act-merge').click();
    await page.locator('#pp-results li', { hasText: 'Trần Thị Thử Trùng' }).locator('.act-pick-person').click();
    await page.waitForSelector('#pm-question', { timeout: 30000 });
    await staffShots(page, 'merge');
    await page.click('#pm-confirm');
    await page.waitForSelector('#pm-question', { state: 'detached', timeout: 30000 });
    await checkChosenTab(page);
    await openAccounts(page);
    await page.waitForFunction(count => document.querySelectorAll('#people-table tbody tr').length === count, before - 1);
    check('merging two entries leaves one', (await rowOf('Trần Thị Thử Trùng').count()) === 0);

    await page.fill('#people-search', 'tran thi');
    await page.waitForFunction(() => document.querySelectorAll('#people-table tbody tr').length === 1);
    check('the search finds a name typed without accents', true);
    await checkNothingKept(page, 'searched list');
    await page.fill('#people-search', '');
    await page.waitForFunction(count => document.querySelectorAll('#people-table tbody tr').length === count, before - 1);
    await staffShots(page, 'list');
    await checkListShape(page);

    // An administrator who holds none of the staff nodes sees the page as it was.
    await page.click('#members-add');
    await page.fill('#pa-name', 'Quản trị Thử');
    await page.check('#pa-sign-in');
    await page.fill('#pa-email', 'quan.tri.thu@acme.test');
    await page.fill('#pa-password', 'Smoke-Admin-Pass-1!');
    await page.locator('.dialog label:has-text("Bắt buộc đổi mật khẩu") input').uncheck();
    await page.locator('.dialog label:has-text("Quản trị viên") input').check();
    await page.click('#pa-submit');
    await page.waitForSelector('#staff-tabs', { timeout: 30000 });
    const session = await signsIn('quan.tri.thu@acme.test', 'Smoke-Admin-Pass-1!');
    const admin = session.other;
    if (await admin.locator('#pn-accept').count()) {
        await admin.check('#pn-accept');
        await admin.click('#pn-continue');
    }
    await admin.waitForSelector('.areas', { timeout: 60000 });
    await follow(admin, admin.locator('.areas a.area[href="members"]'));
    await admin.waitForSelector('#members-table tbody tr', { timeout: 30000 });
    check('an administrator without the nodes sees the previous page, with no one who does not sign in',
        (await admin.locator('#people-table, #people-sign-in, #person-menu').count()) === 0
        && !(await admin.innerText('#members-table')).includes('Trần Thị Thử Trùng'));
    await session.context.close();
    await own.close();
}

// The list never scrolls inside itself on a desktop, and on a phone somebody without trouble takes a short row. The test's
// people all miss something, so a row is measured without its marks and sign-in badge: that is what one without trouble has.
async function checkListShape(page) {
    const size = page.viewportSize();
    for (const width of [1093, 1280, 1366, 390]) {
        await page.setViewportSize({ width, height: 844 });
        await sleep(300);
        const found = await page.evaluate(phone => {
            const table = document.querySelector('#people-table');
            const trouble = phone ? [...table.querySelectorAll('tbody .person-marks, tbody .person-sign-in')] : [];
            trouble.forEach(e => { e.style.display = 'none'; });
            const rows = [...table.querySelectorAll('tbody tr')];
            const tallest = Math.round(Math.max(0, ...rows.map(r => r.getBoundingClientRect().height)));
            trouble.forEach(e => { e.style.display = ''; });
            return { inner: table.parentElement.scrollWidth - table.parentElement.clientWidth, rows: rows.length, tallest };
        }, width === 390);
        if (width === 390) {
            check('on a phone a person without trouble takes at most 120 px', found.rows > 0 && found.tallest <= 120, JSON.stringify(found));
        } else {
            check(`at ${width} px the list does not scroll inside`, found.inner <= 0, JSON.stringify(found));
            const crooked = await page.evaluate(() => {
                const spread = values => values.length ? Math.round(Math.max(...values) - Math.min(...values)) : 0;
                const middle = e => { const r = e.getBoundingClientRect(); return r.top + r.height / 2; };
                // The head of a column that a narrow window leaves out is not drawn and has no line.
                const headings = [...document.querySelectorAll('#people-table thead th:not(.th-sub):not(.cell-select):not(.cell-portrait):not(.actions)')]
                    .filter(th => th.getClientRects().length > 0);
                const stacks = [...document.querySelectorAll('#people-table .person-marks .cluster')]
                    .map(c => spread([...c.querySelectorAll('.badge')].filter((b, _, all) => b.offsetTop !== all[0].offsetTop || b === all[0]).map(b => b.getBoundingClientRect().left)));
                return { headings: spread(headings.map(middle)), stacked: Math.max(0, ...stacks) };
            });
            check(`at ${width} px the headings share a line and stacked badges an edge`, crooked.headings <= 1 && crooked.stacked <= 1, JSON.stringify(crooked));
        }
    }
    await page.setViewportSize(size);
}

// On a phone the tabs are one row, and the chosen one is in view: chosen by a press and by the address.
async function checkChosenTab(page) {
    const size = page.viewportSize();
    await page.setViewportSize({ width: 390, height: 844 });
    const inView = () => page.waitForFunction(() => {
        const tabs = document.querySelector('#staff-tabs');
        const chosen = tabs?.querySelector('[aria-pressed="true"]');
        if (!chosen) { return false; }
        const row = tabs.getBoundingClientRect(), one = chosen.getBoundingClientRect();
        return one.left >= row.left - 1 && one.right <= row.right + 1 && new Set([...tabs.querySelectorAll('button')].map(b => Math.round(b.getBoundingClientRect().top))).size === 1;
    }, null, { timeout: 15000 }).then(() => true, () => false);
    await page.click('#staff-tab-files');
    await page.waitForSelector('#staff-tab-files[aria-pressed="true"]');
    const pressed = await inView();
    await page.reload();
    await page.waitForSelector('#staff-tab-files[aria-pressed="true"]', { timeout: 60000 });
    check('on a phone the tabs are one row with the chosen one in view', pressed && await inView());
    await page.setViewportSize(size);
}

// ----------------------------------------- Staff record details (718). Invented names and numbers only.

// Pictures of every tab and dialog, at a desktop and a phone size. Never taken while a value is open.
async function detailsPicture(page, label, whole = true) {
    const dir = process.env.NX_SMOKE_SHOTS;
    if (!dir) { return; }
    mkdirSync(join(dir, 'details'), { recursive: true });
    check(`no open value in the picture ${label}`, (await page.locator('.secret-value').count()) === 0);
    for (const [width, height] of [[1366, 768], [390, 844]]) {
        await page.setViewportSize({ width, height });
        await sleep(300);
        await page.screenshot({ path: join(dir, 'details', `${label}-${width}x${height}.png`), fullPage: whole });
        const overflow = await page.evaluate(() => document.documentElement.scrollWidth - document.documentElement.clientWidth);
        check(`details ${label} ${width}px: no horizontal page overflow`, overflow <= 0, `overflow ${overflow}px`);
    }
    await page.setViewportSize({ width: 1366, height: 768 });
}

// Everything the browser keeps or shows: address, title, stores and the page with what its fields hold.
function everythingShown(page) {
    return page.evaluate(async () => {
        const databases = [];
        for (const { name } of await indexedDB.databases()) {
            const db = await new Promise((done, fail) => {
                const open = indexedDB.open(name);
                open.onsuccess = () => done(open.result);
                open.onerror = () => fail(open.error);
            });
            for (const store of db.objectStoreNames) {
                const rows = await new Promise(done => {
                    const all = db.transaction(store).objectStore(store).getAll();
                    all.onsuccess = () => done(all.result);
                });
                databases.push(JSON.stringify(rows));
            }
            db.close();
        }
        return [location.href, decodeURIComponent(location.href), document.title, document.documentElement.outerHTML,
            [...document.querySelectorAll('input, textarea, select')].map(e => e.value).join('\n'),
            JSON.stringify({ ...localStorage }), JSON.stringify({ ...sessionStorage }), ...databases].join('\n');
    });
}

async function staffRecordDetails(browser, base, watch, pg, host, consoleLines) {
    const name = 'Đỗ Văn Thử';
    const secrets = { idNumber: '079999000111', taxCode: '8999000222', account: '0099900033344', salary: '13579000' };
    const salaryShown = '13.579.000';
    // The sto copy changes brand.js, which the service worker of the published site would refuse.
    const own = await browser.newContext({
        locale: 'vi-VN', viewport: { width: 1366, height: 768 }, serviceWorkers: process.env.NX_SMOKE_SHOTS ? 'block' : 'allow',
    });
    const page = await own.newPage();
    watch(page);
    const mine = [];
    page.on('console', message => mine.push(message.text()));
    await page.goto(`${base}/login`);
    await page.waitForSelector('#login-submit', { timeout: 60000 });
    await signIn(page, base);
    await page.waitForSelector('#overview-verdict', { timeout: 60000 });

    await openAccounts(page);
    await page.click('#members-add');
    await page.fill('#pa-name', name);
    await page.click('#pa-submit');
    await page.waitForSelector('#staff-tabs', { timeout: 30000 });
    const recordUrl = page.url();
    const tab = async id => {
        await page.click(`#staff-tab-${id}`);
        await page.waitForSelector(`#staff-tab-${id}[aria-pressed="true"]`);
    };
    const saved = () => page.waitForSelector('#staff-save', { state: 'detached', timeout: 30000 });
    const rowSaved = () => page.waitForSelector('#sr-save', { state: 'detached', timeout: 30000 });

    await page.click('#staff-edit');
    await page.fill('#sp-phone', '0900000002');
    await page.click('#staff-save');
    await saved();
    check('after saving, the focus is back on the button that opened the form',
        await page.waitForFunction(() => document.activeElement?.id === 'staff-edit', null, { timeout: 5000 }).then(() => true, () => false));

    await page.click('#staff-papers-edit');
    await page.selectOption('#sd-kind', 'IdCard');
    await page.fill('#sd-issued', '2021-05-04');
    await page.fill('#sd-place', 'Nơi cấp thử');
    // No picture holds a protected value: each form is photographed before one is typed.
    await detailsPicture(page, 'papers-form');
    await page.fill('#sd-number', secrets.idNumber);
    await page.click('#staff-save');
    await saved();

    await tab('contracts');
    await page.click('#staff-contract-add');
    await detailsPicture(page, 'contract-dialog', false);
    await page.selectOption('#sr-type', 'FixedTerm');
    await page.fill('#sr-number', 'HD-THU-01');
    await page.fill('#sr-signed', '2025-01-02');
    await page.fill('#sr-expiry', '2027-01-01');
    await page.click('#sr-save');
    await rowSaved();
    await openRowMenu(page.locator('#staff-contracts tbody tr', { hasText: 'HD-THU-01' }).first());
    await page.locator('.act-annex-add').click();
    await page.fill('#sr-number', 'PL-THU-01');
    await page.fill('#sr-signed', '2025-06-02');
    await page.click('#sr-save');
    await rowSaved();
    await detailsPicture(page, 'contracts');
    await openRowMenu(page.locator('#staff-contracts tbody tr', { hasText: 'HD-THU-01' }).first());
    await page.locator('#staff-contracts .act-row-delete:visible, .menu__item.act-row-delete:visible').first().click();
    await page.waitForSelector('#sr-delete-confirm');
    check('deleting a contract names its annex', (await page.innerText('.dialog')).includes('PL-THU-01'));
    await detailsPicture(page, 'contract-delete', false);
    await page.keyboard.press('Escape');
    await page.waitForSelector('#sr-delete-confirm', { state: 'detached' });

    await tab('contracts');
    await page.click('#staff-insurance-edit');
    await page.selectOption('#si-social', 'Yes');
    await page.fill('#si-since', '2025-01-02');
    await page.fill('#si-bank', 'Ngân hàng thử');
    await detailsPicture(page, 'insurance-form');
    await page.fill('#si-tax', secrets.taxCode);
    await page.fill('#si-account', secrets.account);
    await page.click('#staff-save');
    await saved();
    await page.click('#staff-pay-add');
    await page.fill('#sr-effective', '2025-01-02');
    await page.fill('#sr-grade', 'Bậc 2');
    await detailsPicture(page, 'salary-dialog', false);
    await page.fill('#sr-salary', salaryShown);
    await page.click('#sr-save');
    await rowSaved();
    await detailsPicture(page, 'pay');

    await tab('history');
    await page.click('#staff-event-add');
    await page.selectOption('#sr-kind', 'Training');
    await page.fill('#sr-date', '2025-03-04');
    await page.fill('#sr-text', 'Lớp tập huấn thử');
    await detailsPicture(page, 'event-dialog', false);
    await page.click('#sr-save');
    await rowSaved();
    await page.click('#staff-year-add');
    await page.fill('#sr-year', '2025');
    await page.fill('#sr-days', '7,5');
    await page.fill('#sr-hours', '0');
    await detailsPicture(page, 'year-dialog', false);
    await page.click('#sr-save');
    await rowSaved();
    await detailsPicture(page, 'history');

    // Each value is opened once and waited for until it is gone by itself.
    const focusKept = () => page.waitForFunction(() => document.activeElement && document.activeElement !== document.body, null, { timeout: 5000 })
        .then(() => true, () => false);
    const opened = async (button, shows) => {
        await page.click(button);
        await page.waitForFunction(text => [...document.querySelectorAll('.secret-value')].some(e => e.textContent.includes(text)), shows, { timeout: 30000 });
        const started = Date.now();
        check(`${button}: the focus stays on the page after the press`, await focusKept());
        await page.waitForSelector('.secret-value', { state: 'detached', timeout: 45000 });
        const seconds = (Date.now() - started) / 1000;
        check(`${button}: the opened value goes by itself after about 30 seconds`, seconds > 20 && seconds < 40, `${seconds}s`);
    };
    await tab('personal');
    await detailsPicture(page, 'personal');
    await opened('#reveal-IdNumber', secrets.idNumber);
    await tab('contracts');
    await opened('#reveal-TaxCode', secrets.taxCode);
    await opened('#reveal-AccountNumber', secrets.account);
    await opened('#reveal-Salary', salaryShown);

    const sentinels = [...Object.values(secrets), salaryShown];
    const kept = `${await everythingShown(page)}\n${mine.join('\n')}\n${consoleLines.join('\n')}`;
    const found = sentinels.filter(value => kept.includes(value));
    check('after the values went, no store, address, console line or page holds one', found.length === 0, `${found.length} found`);

    const openings = Number(psqlScalar(pg, 'nx_admin_smoke', 'SELECT count(*) FROM audit_log WHERE action = 84'));
    check('the audit log holds one row per opening', openings === 4, `${openings} rows`);
    await page.goto(`${base}/audit`);
    await page.locator('tr.audit-row').first().waitFor({ timeout: 60000 });
    const newest = await page.locator('tr.audit-row').evaluateAll(rows => rows.slice(0, 4).map(row => row.innerText));
    check('the audit page names who opened, not whose record',
        newest.length === 4 && newest.every(text => text.includes(OWNER_NAME) && !text.includes(name)), newest.join(' | '));

    // A server without the key says so and still saves the rest.
    await host.restart({ NX_STAFF_RECORD_KEY: '' });
    await page.goto(recordUrl);
    await page.waitForSelector('#staff-protection', { timeout: 60000 });
    check('without a key no value can be opened', (await page.locator('.act-reveal').count()) === 0);
    await detailsPicture(page, 'no-key');
    await page.click('#staff-papers-edit');
    check('without a key no number can be typed', (await page.locator('#sd-number, #sd-number-Set').count()) === 0);
    await page.fill('#sd-place', 'Nơi cấp đã sửa');
    await page.click('#staff-save');
    await saved();
    // The form closes before the record that was saved is read back.
    check('the rest is still saved without a key',
        await page.locator('main', { hasText: 'Nơi cấp đã sửa' }).waitFor({ timeout: 30000 }).then(() => true, () => false));
    await host.restart({});
    await page.reload();
    await page.waitForSelector('#reveal-IdNumber', { timeout: 60000 });

    // Leaving, the term of keeping, and deleting.
    await openAccounts(page);
    await page.click('[popovertarget="members-menu"]');
    await page.click('#members-retention');
    await page.fill('#rt-months', '1');
    await detailsPicture(page, 'retention-dialog', false);
    await page.click('#rt-save');
    await page.waitForSelector('#rt-save', { state: 'detached', timeout: 30000 });
    await page.goto(recordUrl);
    await page.waitForSelector('#staff-delete', { state: 'attached', timeout: 60000 });
    await page.locator('#person-menu').evaluate(menu => menu.showPopover());
    await detailsPicture(page, 'delete-not-yet');
    await page.keyboard.press('Escape');
    await tab('history');
    await page.click('#staff-leaving-edit');
    await page.fill('#sl-date', '2020-01-02');
    await page.fill('#sl-reason', 'Chuyển nơi ở (thử)');
    await detailsPicture(page, 'leaving-form');
    await page.click('#staff-save');
    await page.waitForSelector('#staff-empty-contacts, .act-empty-contacts', { timeout: 30000 });
    await detailsPicture(page, 'leaving-contacts');
    await page.locator('.act-empty-contacts').click();
    await page.waitForSelector('.act-empty-contacts', { state: 'detached', timeout: 30000 });
    await openAccounts(page);
    await openPeopleFilter(page);
    await page.locator('#people-retention').check();
    await page.waitForFunction(() => /retention=over/.test(location.search)
        && document.querySelectorAll('#people-table tbody tr').length === 1, null, { timeout: 30000 });
    await closePanel(page);
    check('the filter shows who is past the term', (await page.innerText('#people-table')).includes(name));
    await detailsPicture(page, 'list-retention');
    await page.locator(`tr:has(td.person-name a:text-is("${name}")) td.person-name a`).click();
    await page.click('.page-header__actions .menu__trigger');
    await page.click('#staff-delete-ask');
    await page.waitForSelector('#staff-delete-confirm');
    await detailsPicture(page, 'delete-dialog', false);
    await page.click('#staff-delete-confirm');
    await page.waitForSelector('#people-filter', { timeout: 30000 });
    await openPeopleFilter(page);
    await page.locator('#people-retention').uncheck();
    await closePanel(page);
    await page.waitForSelector('#people-table tbody tr');
    check('a deleted record leaves the list', !(await page.innerText('#people-table')).includes(name));
    await own.close();
}

// Pictures of what is due, on the sto brand, light and dark, at a desktop and a phone size.
async function reminderPictures(page, label) {
    // NX_SMOKE_REMINDER_SHOTS takes these pictures alone, without the long pass over every screen.
    const dir = process.env.NX_SMOKE_REMINDER_SHOTS ?? process.env.NX_SMOKE_SHOTS;
    if (!dir) { return; }
    mkdirSync(join(dir, 'reminders'), { recursive: true });
    for (const colorScheme of ['light', 'dark']) {
        for (const [width, height] of [[1366, 768], [390, 844]]) {
            await page.emulateMedia({ colorScheme });
            await page.setViewportSize({ width, height });
            await sleep(400);
            await page.screenshot({ path: join(dir, 'reminders', `${label}-${colorScheme}-${width}x${height}.png`) });
            const overflow = await page.evaluate(() => document.documentElement.scrollWidth - document.documentElement.clientWidth);
            check(`reminders ${label} ${colorScheme} ${width}px: no horizontal page overflow`, overflow <= 0, `overflow ${overflow}px`);
        }
    }
    await page.emulateMedia({ colorScheme: null });
    await page.setViewportSize({ width: 1366, height: 768 });
}

// What is due (prompt 716): a contract entered on the tab of a person is told by the number of the menu, the notice and
// the overview, and hiding it takes all three away without a reload.
async function staffRemindersFlow(browser, base, watch, pg) {
    const day = offset => new Date(Date.now() + offset * 86400000).toISOString().slice(0, 10);
    // What earlier steps left behind would be counted too.
    psql(pg, 'nx_admin_smoke', 'DELETE FROM staff_contract; UPDATE staff_record SET paper_expiry = NULL, leaving_date = NULL;');
    const own = await browser.newContext({
        locale: 'vi-VN', viewport: { width: 1366, height: 768 }, serviceWorkers: process.env.NX_SMOKE_REMINDER_SHOTS || process.env.NX_SMOKE_SHOTS ? 'block' : 'allow',
    });
    const page = await own.newPage();
    watch(page);
    await page.goto(`${base}/login`);
    await page.waitForSelector('#login-submit', { timeout: 60000 });
    await signIn(page, base);
    await page.waitForSelector('#overview-verdict .verdict--ok, #overview-verdict .verdict-list', { timeout: 60000 });
    const badge = page.locator('.areas a.area--people .nav__badge');
    const contractLine = page.locator('#overview-verdict a[href="staff-reminders"]');
    check('with nothing due there is no number and no line', (await badge.count()) === 0 && (await contractLine.count()) === 0);
    await reminderPictures(page, 'overview-without');

    const addPerson = async name => {
        await openAccounts(page);
        await page.click('#members-add');
        await page.fill('#pa-name', name);
        await page.click('#pa-submit');
        await page.waitForSelector('#staff-tabs', { timeout: 30000 });
    };
    const tab = async id => {
        await page.click(`#staff-tab-${id}`);
        await page.waitForSelector(`#staff-tab-${id}[aria-pressed="true"]`);
    };
    const addContract = async (number, signed, expiry) => {
        await tab('contracts');
        await page.click('#staff-contract-add');
        await page.selectOption('#sr-type', 'FixedTerm');
        await page.fill('#sr-number', number);
        await page.fill('#sr-signed', signed);
        await page.fill('#sr-expiry', expiry);
        await page.click('#sr-save');
        await page.waitForSelector('#sr-save', { state: 'detached', timeout: 30000 });
    };
    const counted = count => page.waitForFunction(
        expected => (document.querySelector('.areas a.area--people .nav__badge')?.textContent.trim() ?? '') === expected,
        count === 0 ? '' : String(count), { timeout: 30000 });

    await addPerson('Phạm Thị Nhắc');
    await addContract('HD-NHAC-01', day(-400), day(-3));
    await counted(1);
    check('a contract that ended is told by the number and the notice', (await page.locator('#reminder-notice').count()) === 1);
    await reminderPictures(page, 'notice-and-number');

    await page.click('#staff-tab-personal');
    await page.click('#staff-papers-edit');
    await page.selectOption('#sd-kind', 'IdCard');
    await page.fill('#sd-expiry', day(12));
    await page.click('#staff-save');
    await page.waitForSelector('#staff-save', { state: 'detached', timeout: 30000 });
    await counted(1);

    await follow(page, page.locator('.areas a.area[href="overview"]'));
    await contractLine.first().waitFor({ timeout: 30000 });
    check('the overview has a line for each kind that is due', (await contractLine.count()) === 2);
    await reminderPictures(page, 'overview-with');

    await follow(page, page.locator('.areas a.area--people'));
    await follow(page, pageLink(page, 'staff-reminders'));
    const rows = page.locator('#reminders-table tbody tr[data-kind]');
    await rows.first().waitFor({ timeout: 30000 });
    check('the reminders page keeps the list of the button, and counts nothing hidden',
        (await page.locator('#reminder-notice').count()) === 1 && (await page.locator('#reminders-hidden-count').count()) === 0);
    check('the reminders page lists both, the one that ended first',
        (await rows.count()) === 2 && (await rows.first().innerText()).includes('đã qua 3 ngày'), await page.innerText('#reminders-table'));
    await reminderPictures(page, 'page');

    const contract = page.locator('#reminders-table tr[data-kind="Contract"]');
    await openRowMenu(contract);
    await contract.locator('.act-hide').click();
    await counted(0);
    await page.waitForSelector('#reminders-hidden-count', { timeout: 30000 });
    await follow(page, pageLink(page, 'members'));
    await page.waitForSelector('#people-table tbody tr');
    check('a hidden item raises no notice elsewhere', (await page.locator('#reminder-notice').count()) === 0);
    await follow(page, pageLink(page, 'staff-reminders'));
    await rows.first().waitFor({ timeout: 30000 });
    check('a hidden item leaves the list', (await rows.count()) === 1);
    await follow(page, page.locator('.areas a.area[href="overview"]'));
    await page.waitForFunction(() => document.querySelectorAll('#overview-verdict a[href="staff-reminders"]').length === 1, null, { timeout: 30000 });
    check('hiding takes the number, the notice and the line without a reload', true);

    // A newer contract takes the place of the one that ended, and the number falls without a reload.
    await addPerson('Vũ Văn Mới');
    await addContract('HD-CU-02', day(-400), day(-3));
    await counted(1);
    await addContract('HD-MOI-02', day(-2), day(400));
    await counted(0);
    check('a newer contract saved on the tab lowers the number', (await page.locator('#reminder-notice').count()) === 0);
    await checkNothingKept(page, 'the reminders');
    check('the address, title and storage hold no name of the reminders',
        !(await everythingShown(page)).includes('Phạm Thị Nhắc'));
    await own.close();
}

// ------------------------------------------------ Files of a staff record (717). Made-up papers only.

const FILE_OWNER_OF_RECORD = 'Phạm Thị Tệp';
const FILE_READER_PASSWORD = 'Smoke-Files-Pass-3!';
const SLOT = { contract: 1, idFront: 2, idBack: 3, degree: 4, cv: 5, decision: 6, health: 7, other: 8 };
const NOT_TAKING = 'Máy chủ này chưa nhận tệp của nhân viên';

function madeUpPapers() {
    const png = Buffer.from(standInQrPngBase64(), 'base64');
    const pdf = name => ({ name, mimeType: 'application/pdf', buffer: Buffer.from(`%PDF-1.4\n% giay to thu: ${name}\n`) });
    return {
        picture: { name: 'bang-cap-thu.png', mimeType: 'image/png', buffer: png },
        contracts: [pdf('Hợp đồng thử việc.pdf'), pdf('Phụ lục thử.pdf')],
        cv: pdf('so-yeu-thu.pdf'),
        newCv: pdf('so-yeu-thu-moi.pdf'),
    };
}

async function filesPicture(page, label, whole = true) {
    const dir = process.env.NX_SMOKE_SHOTS;
    if (!dir) { return; }
    mkdirSync(join(dir, 'files'), { recursive: true });
    const before = page.viewportSize();
    for (const colorScheme of ['light', 'dark']) {
        await page.emulateMedia({ colorScheme });
        for (const [width, height] of [[1366, 768], [1280, 800], [390, 844], [360, 800]]) {
            await page.setViewportSize({ width, height });
            await sleep(300);
            await page.screenshot({ path: join(dir, 'files', `${label}-${colorScheme}-${width}x${height}.png`), fullPage: whole });
            const overflow = await page.evaluate(() => document.documentElement.scrollWidth - document.documentElement.clientWidth);
            check(`files ${label} ${colorScheme} ${width}px: no horizontal page overflow`, overflow <= 0, `overflow ${overflow}px`);
        }
    }
    await page.emulateMedia({ colorScheme: null });
    await page.setViewportSize(before);
}

const slotFiles = (page, kind) => page.locator(`#sf-slot-${kind} .file-item`);

async function slotCount(page, kind, count) {
    await page.waitForFunction(([id, expected]) => document.querySelectorAll(`#sf-slot-${id} .file-item`).length === expected,
        [kind, count], { timeout: 30000 });
}

async function openFilesTab(page, address) {
    await page.goto(address);
    await page.waitForSelector('#staff-files .file-slot', { timeout: 60000 });
}

async function downloaded(page, button) {
    const [download] = await Promise.all([page.waitForEvent('download', { timeout: 30000 }), button.click()]);
    return { name: download.suggestedFilename(), bytes: readFileSync(await download.path()) };
}

const auditRows = (pg, action) => Number(psqlScalar(pg, 'nx_admin_smoke', `SELECT count(*) FROM audit_log WHERE action = ${action}`));

// The tab from empty to full and back: without a store that encrypts, with one, and without it again.
async function staffFiles(browser, site, store, watch, pg, host, consoleLines) {
    const papers = madeUpPapers();
    store.pageOrigin = site.base;
    const context = await browser.newContext({
        locale: 'vi-VN', viewport: { width: 1366, height: 768 }, serviceWorkers: process.env.NX_SMOKE_SHOTS ? 'block' : 'allow',
    });
    const page = await context.newPage();
    watch(page);
    const mine = [];
    page.on('console', message => mine.push(message.text()));
    await page.goto(`${site.base}/login`);
    await page.waitForSelector('#login-submit', { timeout: 60000 });
    await signIn(page, site.base);
    await page.waitForSelector('#overview-verdict', { timeout: 60000 });
    await openAccounts(page);
    await page.click('#members-add');
    await page.fill('#pa-name', FILE_OWNER_OF_RECORD);
    await page.click('#pa-submit');
    await page.waitForSelector('#staff-tabs', { timeout: 30000 });
    const address = `${page.url()}/files`;

    // A host that was not told that its store encrypts.
    const before = store.browser.length;
    await page.click('#staff-tab-files');
    await page.waitForSelector('#staff-files .file-slot', { timeout: 30000 });
    check('a store not said to encrypt: the tab says it takes no file', (await page.innerText('#sf-not-taking')).includes(NOT_TAKING));
    check('it offers no file input', (await page.locator('#staff-files input[type="file"]').count()) === 0);
    check('and nothing reaches the store', store.browser.length === before, store.browser.slice(before).join(', '));
    await filesPicture(page, 'no-uploads');

    await host.restart({ NX_STORAGE_ENCRYPTED_AT_REST: 'true' });
    await openFilesTab(page, address);
    const missingBefore = await page.innerText('#sf-missing');
    check('an empty record misses the papers but decisions and others',
        ['Hợp đồng', 'mặt trước', 'mặt sau', 'Bằng cấp', 'CV', 'khám sức khỏe'].every(part => missingBefore.includes(part))
        && !missingBefore.includes('Quyết định') && !missingBefore.includes('Giấy tờ khác'), missingBefore);
    await filesPicture(page, 'empty');

    // A picture, held so that its progress can be seen.
    let release = store.hold('PUT');
    await page.setInputFiles(`#sf-file-${SLOT.degree}`, papers.picture);
    await page.waitForSelector('#sf-uploads .file-percent', { timeout: 30000 });
    await page.waitForFunction(() => /^\d+%$/.test(document.querySelector('#sf-uploads .file-percent')?.textContent ?? ''), null, { timeout: 30000 });
    check('an upload shows its progress and can be cancelled', (await page.locator('#sf-cancel').count()) === 1);
    await filesPicture(page, 'uploading');
    release();
    await slotCount(page, SLOT.degree, 1);
    await page.waitForSelector('#sf-uploads', { state: 'detached', timeout: 30000 });
    check('the picture arrives byte for byte', [...store.objects.values()].some(o => o.body.equals(papers.picture.buffer)));
    const missingAfter = await page.innerText('#sf-missing');
    check('what was added is no longer missing', !missingAfter.includes('Bằng cấp'), missingAfter);

    await page.setInputFiles(`#sf-file-${SLOT.contract}`, papers.contracts);
    await slotCount(page, SLOT.contract, 2);
    check('two contracts chosen at once are both listed',
        (await page.innerText(`#sf-slot-${SLOT.contract}`)).includes('Hợp đồng thử việc.pdf'));

    // Cancel: the slot stays empty.
    release = store.hold('PUT');
    await page.setInputFiles(`#sf-file-${SLOT.other}`, papers.cv);
    await page.click('#sf-cancel');
    await page.waitForSelector('#sf-uploads', { state: 'detached', timeout: 30000 });
    release();
    await sleep(500);
    await openFilesTab(page, address);
    check('a cancelled upload leaves its slot empty', (await slotFiles(page, SLOT.other).count()) === 0);

    await page.setInputFiles(`#sf-file-${SLOT.cv}`, papers.cv);
    await slotCount(page, SLOT.cv, 1);
    await filesPicture(page, 'with-files');

    // The preview, with no complaint from the policy.
    const opened = auditRows(pg, 91);
    const fetched = auditRows(pg, 92);
    const degree = slotFiles(page, SLOT.degree).first();
    await degree.locator('.act-file-view').click();
    await page.waitForFunction(() => (document.getElementById('staff-file-preview-image')?.naturalWidth ?? 0) > 0, null, { timeout: 30000 });
    await filesPicture(page, 'preview', false);
    check('the preview draws the picture without a policy message', !mine.some(line => /Content Security Policy/i.test(line)));
    await page.click('#sf-preview-close');
    await page.waitForSelector('#sf-preview-close', { state: 'detached' });

    // Escape while the picture is still on its way.
    release = store.hold('GET');
    await degree.locator('.act-file-view').click();
    await page.waitForSelector('#sf-preview-loading', { timeout: 30000 });
    await page.keyboard.press('Escape');
    await page.waitForSelector('#sf-preview-close', { state: 'detached', timeout: 10000 });
    release();
    check('Escape closes a preview that is still loading', (await page.locator('#staff-file-preview-image').count()) === 0);

    const contract = slotFiles(page, SLOT.contract).filter({ hasText: 'Hợp đồng thử việc.pdf' });
    const saved = await downloaded(page, contract.locator('.act-file-download'));
    check('a downloaded PDF has the same bytes and name',
        saved.name === 'Hợp đồng thử việc.pdf' && saved.bytes.equals(papers.contracts[0].buffer), `${saved.name} ${saved.bytes.length}`);
    check('the audit log holds one row per "Xem" and one per "Tải xuống"',
        auditRows(pg, 91) - opened === 2 && auditRows(pg, 92) - fetched === 1, `${auditRows(pg, 91) - opened} ${auditRows(pg, 92) - fetched}`);

    // Correct.
    await openRowMenu(slotFiles(page, SLOT.cv).first());
    await slotFiles(page, SLOT.cv).first().locator('.act-file-edit').click();
    await page.fill('#sf-name', 'so-yeu-da-sua.pdf');
    await page.click('#sf-save');
    await page.waitForSelector('#sf-save', { state: 'detached', timeout: 30000 });
    await page.waitForSelector(`#sf-slot-${SLOT.cv} .file-item__name:text-is("so-yeu-da-sua.pdf")`, { timeout: 30000 });
    check('a corrected name is shown', true);

    // Replace: the new one first, then the old one goes.
    const old = await slotFiles(page, SLOT.cv).first().getAttribute('data-file');
    await page.setInputFiles(`#sf-file-old-${old}`, papers.newCv);
    await page.waitForSelector(`#sf-slot-${SLOT.cv} .file-item__name:text-is("so-yeu-thu-moi.pdf")`, { timeout: 30000 });
    await slotCount(page, SLOT.cv, 1);
    check('a replaced file is gone', (await page.locator(`.file-item[data-file="${old}"]`).count()) === 0);

    await openRowMenu(slotFiles(page, SLOT.cv).first());
    await slotFiles(page, SLOT.cv).first().locator('.act-file-delete').click();
    await page.click('#sf-delete-confirm');
    await slotCount(page, SLOT.cv, 0);
    check('a deleted file leaves its kind among those with none', (await page.locator(`#sf-none #sf-slot-${SLOT.cv}`).count()) === 1);

    await staffFilesWithoutReveal(browser, site, watch, pg, address);
    await staffFilesWithoutAddress(browser, site, store, watch, address);
    await staffFilesOnAPhone(browser, site, watch, address);

    // The host is no longer told: what is there can still be seen and removed, nothing new is taken.
    await host.restart({});
    await openFilesTab(page, address);
    check('without the statement the files are still listed', (await page.locator('#staff-files .file-item').count()) === 3);
    check('and no upload is offered',
        (await page.locator('#staff-files input[type="file"]').count()) === 0 && (await page.innerText('#sf-not-taking')).includes(NOT_TAKING));
    await slotFiles(page, SLOT.degree).first().locator('.act-file-view').click();
    await page.waitForFunction(() => (document.getElementById('staff-file-preview-image')?.naturalWidth ?? 0) > 0, null, { timeout: 30000 });
    await page.click('#sf-preview-close');
    await page.waitForSelector('#sf-preview-close', { state: 'detached' });
    await openRowMenu(slotFiles(page, SLOT.contract).first());
    await slotFiles(page, SLOT.contract).first().locator('.act-file-delete').click();
    await page.click('#sf-delete-confirm');
    await slotCount(page, SLOT.contract, 1);
    check('one file was viewed and one deleted', (await page.locator('#staff-files .file-item').count()) === 2);

    // Sign-out: no name stays anywhere.
    await page.click('#account-menu');
    await page.click('#sign-out');
    await page.waitForSelector('#login-submit', { timeout: 60000 });
    const caches = await page.evaluate(async () => {
        const keys = [];
        for (const name of await window.caches.keys()) {
            keys.push(...(await (await window.caches.open(name)).keys()).map(request => decodeURIComponent(request.url)));
        }
        return keys.join('\n');
    });
    const names = ['Hợp đồng thử việc', 'Phụ lục thử', 'bang-cap-thu', 'so-yeu'];
    const kept = `${await everythingShown(page)}\n${caches}\n${mine.join('\n')}\n${consoleLines.join('\n')}`;
    const found = names.filter(name => kept.includes(name));
    check('after sign-out no file name is in storage, caches, title, address or console', found.length === 0, found.join(', '));
    await context.close();
}

// Somebody who may change the files and may not open them.
async function staffFilesWithoutReveal(browser, site, watch, pg, address) {
    psql(pg, 'nx_admin_smoke', `
        WITH m AS (INSERT INTO member (organization_id, id, display_name, email_normalized, organization_role, status, password_hash)
                   SELECT o.organization_id, gen_random_uuid(), 'Người Giữ Tệp', 'files@acme.test', s.organization_role, o.status, o.password_hash
                   FROM member o JOIN member s ON s.organization_id = o.organization_id AND s.email_normalized = 'le.van.thu@acme.test'
                   WHERE o.email_normalized = '${OWNER_EMAIL}'
                   RETURNING organization_id, id),
             r AS (INSERT INTO organization_role (organization_id, id, slug, display_name, priority, authority_tier, permissions)
                   SELECT m.organization_id, gen_random_uuid(), 'file-keeper', 'File keeper', 107, b.authority_tier,
                          ARRAY['organization.member.read', 'staff.record.read', 'staff.record.manage']
                   FROM m JOIN organization_role b ON b.organization_id = m.organization_id AND b.slug = 'member'
                   RETURNING organization_id, id)
        INSERT INTO member_role (organization_id, member_id, role_id)
        SELECT m.organization_id, m.id, r.id FROM m JOIN r ON r.organization_id = m.organization_id`);
    const context = await browser.newContext({ locale: 'vi-VN', serviceWorkers: 'block' });
    const page = await context.newPage();
    watch(page);
    await page.goto(`${site.base}/login`);
    await page.waitForSelector('#login-submit', { timeout: 60000 });
    if (await page.locator('#login-organization').count()) { await page.fill('#login-organization', ORGANIZATION); }
    await page.fill('#login-email', 'files@acme.test');
    await page.fill('#login-password', OWNER_PASSWORD);
    await page.click('#login-submit');
    await page.waitForSelector('#pn-accept, #account-menu', { timeout: 60000 });
    if (await page.locator('#pn-accept').count()) {
        await page.check('#pn-accept');
        await page.click('#pn-continue');
        await page.waitForSelector('#account-menu', { timeout: 60000 });
    }
    await openFilesTab(page, address);
    check('without the right to open, the tab says why nothing opens', (await page.locator('#sf-no-reveal').count()) === 1);
    check('it offers no view and no download', (await page.locator('.act-file-view, .act-file-download').count()) === 0);
    check('and still correct and delete', (await page.locator('.act-file-edit').count()) > 0 && (await page.locator('.act-file-delete').count()) > 0);
    await context.close();
}

async function staffFilesWithoutAddress(browser, site, store, watch, address) {
    site.appsettings = { Server: JSON.parse(readFileSync(join(site.root, 'appsettings.json'), 'utf8')).Server };
    const context = await browser.newContext({ locale: 'vi-VN', serviceWorkers: 'block' });
    const page = await context.newPage();
    watch(page);
    await page.goto(`${site.base}/login`);
    await page.waitForSelector('#login-submit', { timeout: 60000 });
    const before = store.browser.length;
    await signIn(page, site.base);
    await page.waitForSelector('#overview-verdict', { timeout: 60000 });
    await openFilesTab(page, address);
    check('without a storage address the tab says so', (await page.locator('#sf-not-set-up').count()) === 1);
    check('and offers no upload, view or download',
        (await page.locator('#staff-files input[type="file"], .act-file-view, .act-file-download').count()) === 0 && store.browser.length === before);
    check('the list and the deletion stay', (await page.locator('.act-file-delete').count()) > 0);
    await context.close();
    site.appsettings = null;
}

async function staffFilesOnAPhone(browser, site, watch, address) {
    const context = await browser.newContext({ locale: 'vi-VN', viewport: { width: 360, height: 800 }, hasTouch: true, isMobile: true, serviceWorkers: 'block' });
    const page = await context.newPage();
    watch(page);
    await page.goto(`${site.base}/login`);
    await page.waitForSelector('#login-submit', { timeout: 60000 });
    await signIn(page, site.base);
    await page.waitForSelector('#overview-verdict', { timeout: 60000 });
    await openFilesTab(page, address);
    const found = await page.evaluate(() => ({
        overflow: document.documentElement.scrollWidth - document.documentElement.clientWidth,
        small: [...document.querySelectorAll('#staff-files a[href], #staff-files button, #staff-files label.file-pick')]
            .map(e => ({ e, r: e.getBoundingClientRect() }))
            .filter(({ r }) => r.width > 0 && r.height > 0 && (r.height < 43.5 || r.width < 43.5))
            .map(({ e, r }) => `${e.tagName.toLowerCase()}.${e.className} "${e.textContent.trim().slice(0, 24)}" ${Math.round(r.width)}x${Math.round(r.height)}`),
    }));
    check('on a phone the files tab does not scroll sideways', found.overflow <= 0, `${found.overflow}px`);
    check('on a phone every target of the files tab is at least 44 px', found.small.length === 0, [...new Set(found.small)].join('; '));
    check('on a touch screen the camera is offered too', await page.locator('#staff-files label.file-camera').first().isVisible());
    await context.close();
}

// The members page: one list of people for the owner, who holds the staff record nodes.
async function openAccounts(page) {
    await page.click('nav a[href="members"]:visible');
    await page.waitForSelector('#people-table tbody tr');
}

// A member lands on the overview; the member steps start from the list.
async function openMembers(page) {
    await page.waitForSelector('#overview-verdict', { timeout: 60000 });
    await openAccounts(page);
    await page.waitForSelector(`td.person-name:has-text("${OWNER_NAME}")`, { timeout: 60000 });
}

// ---------------------------------------------------------------- Roles (505)

// The first press shows what changes, the second one saves.
// A part that folds is remembered open or closed, so it is pressed only when it is closed.
async function unfold(page, part) {
    const toggle = page.locator(`${part} .fold__toggle`).first();
    if ((await toggle.getAttribute('aria-expanded')) === 'false') { await toggle.click(); }
}

// Leaves a role by its way back, answering the question about what is unsaved.
async function leaveRole(page) {
    await page.click('a.back-link');
    await page.click('#leave-confirm');
    await page.waitForSelector('#roles-table');
}

async function saveRole(page) {
    await page.click('#role-save');
    await page.waitForSelector('#role-summary');
    await expectFocus(page, 'role review: focus moves to the summary', '#role-summary');
    await awaitOwnToast(page, () => page.click('#role-save'));
}

async function roleShots(page, dir, name) {
    const snap = async (label) => {
        await sleep(400);
        await page.screenshot({ path: join(dir, `${name}-${label}.png`), fullPage: true });
        const overflow = await page.evaluate(() => document.documentElement.scrollWidth - document.documentElement.clientWidth);
        check(`${name} ${label}: no horizontal page overflow`, overflow <= 0, `overflow ${overflow}px`);
    };
    // Leaving a role with something typed asks first.
    const leave = () => leaveRole(page);
    // The strip shows the pages of the current area only: go to people first.
    await openAccounts(page);
    await page.click('nav a[href="roles"]:visible');
    await page.waitForSelector('#roles-table .act-view');
    await page.click('tr[data-role="admin"] a.act-view');
    await page.waitForSelector('#role-manages');
    await snap('role-view');
    await page.click('#role-view-copy');
    await page.waitForSelector('#role-name');
    await snap('role-editor');
    await page.fill('#role-name', 'Shot role');
    await page.click('#role-save');
    await page.waitForSelector('#role-summary');
    await snap('role-review');
    await leave();

    await page.click('#roles-tab-compare');
    await page.waitForSelector('#roles-compare');
    await page.locator('#roles-compare').evaluate(table => {
        table.scrollIntoView();
        table.parentElement.scrollTop = 300;
    });
    await snap('role-compare');

    // A new role manages no account and holds nothing: tick one permission that needs the answer "yes".
    await page.click('#roles-tab-list');
    await page.click('#roles-new');
    await unfold(page, '[data-group="people"]');
    await page.check('input.act-perm[value="organization.member.create"]');
    await page.waitForSelector('.role-warning-rank');
    check(`${name}: a new role warns about the app right and the answer it needs`,
        (await page.locator('.role-warning-app').count()) === 1 && (await page.locator('.perm__needs-yes').count()) === 1);
    await snap('role-warnings');
    await leave();
}

// A role is made from its name and permissions alone, changed, copied and refused (prompt 737).
async function rolePageFlow(page, pg) {
    const row = slug => page.locator(`tr[data-role="${slug}"]`);
    const open = group => unfold(page, `[data-group="${group}"]`);
    const second = `${ROLE_SLUG}-2`;

    await page.click('#roles-new');
    await page.waitForURL(/\/roles\/new$/);
    await page.fill('#role-name', 'Smoke role 2');
    check('the groups of permissions are closed, each with how many it holds',
        (await page.locator('[data-group] .fold__toggle[aria-expanded="true"]').count()) === 0
        && (await page.innerText('[data-group="messages"] .fold__summary')).startsWith('0 '));
    check('neither a code, a number nor a permission node is met on the way',
        !(await page.locator('#role-slug').isVisible()) && !(await page.locator('#role-priority').isVisible())
        && (await page.locator('.perm__node:visible').count()) === 0);
    await open('messages');
    await page.check('input.act-perm[value="chat.message.post"]');
    await saveRole(page);
    await row(second).waitFor({ timeout: 30000 });
    check('a role made by name is saved under the code of its name, with its purpose', (await row(second).locator('.role-purpose').innerText()).includes('Tin nhắn'));

    await row(second).locator('a.act-view').click();
    await page.waitForSelector('#role-name');
    await open('messages');
    await page.check('input.act-perm[value="chat.message.pin"]');
    await saveRole(page);
    await row(second).locator('a.act-view').click();
    await page.waitForSelector('#role-name');
    check('the change is kept and the code did not change',
        await page.locator('input.act-perm[value="chat.message.pin"]').isChecked() && (await page.inputValue('#role-slug')) === second);

    check('the bar of unsaved changes is not there before a change', (await page.locator('#role-save-bar').count()) === 0);
    await page.fill('#role-name', 'Smoke role 2 đổi');
    await page.click('a.back-link');
    await page.waitForSelector('#leave-confirm');
    await page.click('.dialog--confirm [data-dialog-cancel]');
    await page.waitForSelector('#leave-confirm', { state: 'detached' });
    check('leaving with a change asks, and staying keeps what was typed',
        page.url().endsWith(second) && (await page.inputValue('#role-name')) === 'Smoke role 2 đổi');
    await page.click('#role-cancel');
    await page.waitForSelector('#role-save-bar', { state: 'detached' });
    await expectFocus(page, 'discarding a role: focus goes to its name', '#role-name');
    check('discarding shows what is saved', (await page.inputValue('#role-name')) === 'Smoke role 2');
    await page.fill('#role-name', 'Smoke role 2 đổi');

    await page.click('#role-save');
    await page.waitForSelector('#role-summary');
    psql(pg, 'nx_admin_smoke', `UPDATE organization_role SET revision = nextval('organization_role_revision_seq') WHERE slug = '${second}'`);
    await page.click('#role-save');
    await page.waitForSelector('#role-form .act-load-present');
    check('a role written by somebody else is refused and said so', (await page.innerText('#role-form [role="alert"].error')).includes('Người khác'));
    await page.click('#role-form .act-load-present');
    await page.waitForFunction(() => document.getElementById('role-name')?.value === 'Smoke role 2');
    await page.fill('#role-name', 'Quản trị viên');
    await page.click('#role-save');
    await page.waitForSelector('#role-form [role="alert"].error');
    check('the name of a system role is refused', (await page.locator('#role-summary').count()) === 0);
    await leaveRole(page);

    await openRowMenu(row(second));
    await row(second).locator('button.act-copy').click();
    await page.waitForSelector('#role-name');
    await page.fill('#role-name', 'Smoke role 3');
    await saveRole(page);
    await row(`${ROLE_SLUG}-3`).waitFor({ timeout: 30000 });
    check('a copy made from the list is saved', true);

    for (const slug of [`${ROLE_SLUG}-3`, second]) {
        await openRowMenu(row(slug));
        await row(slug).locator('button.act-delete').click();
        await page.locator('.dialog button.btn--danger').click();
        await row(slug).waitFor({ state: 'detached', timeout: 30000 });
    }
    check('custom role deleted after the confirm dialog (DeleteOrganizationRole against the real server)',
        (await row(ROLE_SLUG).count()) === 1);
}

async function rolesInsight(page) {
    const row = slug => page.locator(`tr[data-role="${slug}"]`);
    await row('owner').locator('.role-members').waitFor({ timeout: 30000 });
    check('the owner role counts its one member', (await row('owner').locator('.role-members').innerText()).trim() === '1');

    await row('owner').locator('a.act-view').click();
    await page.waitForSelector('#role-manages');
    await unfold(page, '#role-advanced');
    check('a system role is read without fields, with its permissions named and their nodes under "Nâng cao"',
        (await page.locator('#role-form').count()) === 0
        && (await page.locator('#role-advanced .perm__node:text-is("compliance.erase")').count()) === 1);
    await page.click('a.back-link');

    await openRowMenu(row('auditor'));
    await row('auditor').locator('button.act-copy').click();
    await page.waitForSelector('#role-omitted');
    await unfold(page, '#role-omitted');
    check('a copy leaves the explicit-only permission out and says so',
        (await page.locator('#role-omitted li[data-node="compliance.oversee.read"]').count()) === 1
        && !(await page.locator('input.act-perm[value="compliance.oversee.read"]').isChecked()));
    await page.fill('#role-name', 'Smoke copy');
    await page.fill('#role-search', 'nhat ky');
    check('search ignores Vietnamese accents and opens what it finds', (await page.locator('input.act-perm[value="compliance.audit.read"]').isVisible())
        && (await page.locator('input.act-perm[value="chat.message.post"]').count()) === 0);
    await page.press('#role-search', 'Enter');
    await sleep(500);
    check('Enter in the search stays on the form', (await page.locator('#role-summary').count()) === 0);
    await saveRole(page);
    await row('smoke-copy').waitFor({ timeout: 30000 });
    check('the copied role is saved by the real server', true);

    await page.click('#roles-tab-compare');
    await page.waitForSelector('#roles-compare');
    const rows = () => page.locator('#roles-compare tbody th[scope="row"]').count();
    const all = await rows();
    for (const box of await page.locator('fieldset .cluster input[type="checkbox"]').all()) { await box.uncheck(); }
    await page.locator('fieldset .cluster label:has-text("Smoke copy") input').check();
    await page.locator('fieldset .cluster label:has-text("Kiểm soát viên") input').check();
    await page.check('#roles-only-differences');
    check('only differences narrows the comparison to the permission the copy lacks',
        (await rows()) === 1 && all > 30, `rows ${await rows()} of ${all}`);
    await page.click('#roles-tab-list');
    await page.waitForSelector('#roles-table');
}

// The requests for personal data: overdue first, the rest of one opens with its row (prompt 737).
async function requestsFlow(page, pg) {
    // One queued request ten days past its time; its next attempt is far off, so no worker takes it up.
    psql(pg, 'nx_admin_smoke', `
        INSERT INTO data_subject_request (organization_id, id, kind, subject_member_id, status, requested_by, requested_at, due_at, next_attempt_at)
        SELECT organization_id, gen_random_uuid(), 1, id, 1, id, now() - interval '30 days', now() - interval '10 days', now() + interval '10 years'
        FROM member WHERE email_normalized = '${OWNER_EMAIL}'`);
    await page.click('nav a[href="data-requests"]:visible');
    await page.waitForSelector('#dsr-table tr.dsr-row');
    const first = page.locator('#dsr-table tr.dsr-row').first();
    check('an overdue request says so with its date', (await first.locator('.dsr-overdue').count()) === 1);
    check('what only the panel tells is not in the list', (await page.locator('#dsr-detail').count()) === 0);
    await first.locator('.act-open').click();
    await page.waitForSelector('#dsr-detail');
    check('the panel says whose data, its state, when it was asked and due, its size and until when it can be downloaded',
        (await page.locator('#dsr-detail dt').count()) === 6);
    await page.keyboard.press('Escape');
    await page.waitForSelector('#dsr-detail', { state: 'detached' });
    check('and Escape closes it, with the focus back on its row',
        await page.evaluate(() => document.activeElement?.classList.contains('act-open') === true));
    // The overview counts open requests: take it away again.
    psql(pg, 'nx_admin_smoke', 'DELETE FROM data_subject_request WHERE status = 1');
}

// ------------------------------------------------------------ Many members, accounts from a file

const csvFile = text => ({ name: 'members.csv', mimeType: 'text/csv', buffer: Buffer.from(`\uFEFF${text}`, 'utf8') });

async function bulkAndImport(page, base, browser) {
    const row = name => page.locator(`tr:has(td.person-name a:text-is("${name}"))`);
    const statusBecomes = (names, status) => page.waitForFunction(
        ([wanted, text]) => wanted.every(name => [...document.querySelectorAll('tr')].some(r => r.querySelector('td.person-name')?.textContent === name
            && (r.querySelector('td.person-sign-in .badge')?.title || r.querySelector('td.person-sign-in .badge')?.textContent.trim()) === text)),
        [names, status], { timeout: 30000 });

    await openAccounts(page);
    await page.waitForSelector('#members-import', { state: 'attached' });
    check('the selection bar is absent without a selection', (await page.locator('#bulk-bar').count()) === 0);

    await openImport(page);
    await page.setInputFiles('#import-file', csvFile([
        'Họ tên;Email;Vai trò',
        '"Bulk Một";bulk.one@acme.test;',
        'Bulk Hai;bulk.two@acme.test;member',
        'Sai Email;not-an-address;',
        `Trùng;${OWNER_EMAIL};`,
    ].join('\r\n')));
    await page.waitForSelector('#import-preview');
    check('the preview names each problem at its line and creates nothing',
        (await page.locator('#import-preview tbody tr').count()) === 4
        && (await page.locator('#import-preview .badge--success').count()) === 2
        && (await row('Bulk Một').count()) === 0);
    await page.click('#import-confirm');
    await page.waitForSelector('#import-result', { timeout: 30000 });
    const passwords = await page.locator('#import-result td code').allInnerTexts();
    check('two accounts are created, each with its own password', passwords.length === 2 && passwords[0].length === 16 && passwords[0] !== passwords[1]);
    check('the password list stays out of the address and browser storage', !page.url().includes(passwords[0])
        && !(await page.evaluate(p => JSON.stringify({ ...localStorage }).includes(p) || JSON.stringify({ ...sessionStorage }).includes(p), passwords[0])));

    await page.keyboard.press('Escape');
    check('closing an unsaved list asks first', (await page.locator('#import-discard').count()) === 1);
    await page.keyboard.press('Escape');
    const download = page.waitForEvent('download');
    await page.click('#import-save');
    const saved = readFileSync(await (await download).path(), 'utf8');
    check('the saved file holds the passwords', saved.includes(passwords[0]) && saved.includes('bulk.two@acme.test'));
    await page.click('#import-close');
    await row('Bulk Một').waitFor({ timeout: 30000 });
    check('a saved list closes at once and is gone', (await page.locator('#import-result').count()) === 0);

    const other = await browser.newContext({ locale: 'vi-VN' });
    const first = await other.newPage();
    await first.goto(`${base}/login`);
    await first.waitForSelector('#login-submit', { timeout: 60000 });
    if (await first.locator('#login-organization').count()) { await first.fill('#login-organization', ORGANIZATION); }
    await first.fill('#login-email', 'bulk.one@acme.test');
    await first.fill('#login-password', passwords[0]);
    await first.click('#login-submit');
    // Accepted, and held at the change-password form: a wrong password stays on the sign-in form.
    const forced = await first.waitForSelector('#cp-current', { timeout: 60000 }).then(() => true, () => false);
    check('the generated password signs its account in and has to be changed', forced, forced ? '' : await first.locator('body').innerText());
    await other.close();

    await page.fill('#people-search', 'bulk');
    await page.waitForFunction(() => document.querySelectorAll('#people-table tbody tr').length === 2);
    await page.check('#members-select-all');
    await page.click('#bulk-lock');
    check('the confirmation states the number', (await page.locator('#bulk-question').innerText()).includes('2'));
    await page.click('#bulk-confirm');
    await page.waitForSelector('#bulk-close', { timeout: 30000 });
    await page.click('#bulk-close');
    await statusBecomes(['Bulk Một', 'Bulk Hai'], 'Đã khóa');
    check('both selected accounts are locked', true);

    await page.check('#members-select-all');
    await page.click('#bulk-unlock');
    await page.click('#bulk-confirm');
    await page.click('#bulk-close', { timeout: 30000 });
    // The first signed in and still has the generated password; the second never did.
    await statusBecomes(['Bulk Một'], 'Chưa đổi mật khẩu');
    await statusBecomes(['Bulk Hai'], 'Chưa đăng nhập');
    check('both selected accounts are unlocked', true);

    const roles = name => row(name).locator('td.person-roles').innerText();
    for (const [button, expected, label] of [['#bulk-add-role', true, 'added to'], ['#bulk-remove-role', false, 'removed from']]) {
        await page.check('#members-select-all');
        await page.click(button);
        await page.selectOption('#bulk-role', ROLE_SLUG);
        await page.click('#bulk-confirm');
        await page.click('#bulk-close', { timeout: 30000 });
        await page.waitForFunction(([slug, want]) => [...document.querySelectorAll('td.person-roles')].filter(c => c.textContent.includes(slug)).length === (want ? 2 : 0),
            ['Smoke role', expected], { timeout: 30000 });
        check(`the role is ${label} both and the other role stays`, (await roles('Bulk Hai')).includes('Thành viên'));
    }

    await page.$eval('#people-search', box => { box.value = ''; box.dispatchEvent(new Event('input', { bubbles: true })); });
}

// Screenshots of the screens of the two flows above, at the current size and theme.
async function bulkShots(page, dir, name) {
    const overflow = () => page.evaluate(() => document.documentElement.scrollWidth - document.documentElement.clientWidth);
    await openAccounts(page);
    await page.waitForSelector('#members-select-all');
    await page.check('#members-select-all');
    await sleep(300);
    await page.screenshot({ path: join(dir, `${name}-bulk-selection.png`), fullPage: true });
    check(`${name} selection: no horizontal page overflow`, (await overflow()) <= 0);
    // A narrow bar shows its first act alone: locking is in its menu.
    if (await page.locator('#bulk-lock').isVisible()) {
        await page.click('#bulk-lock');
    } else {
        await page.click('#bulk-bar .bulk-bar__menu .menu__trigger');
        await page.click('#bulk-bar .act-lock');
    }
    await sleep(500);
    await page.screenshot({ path: join(dir, `${name}-bulk-confirm.png`) });
    await page.keyboard.press('Escape');
    await page.click('#bulk-clear');
    await openImport(page);
    await page.setInputFiles('#import-file', csvFile(`Họ tên,Email,Vai trò\nNguyễn Thị Hoa,hoa.${name}@acme.test,member\nTrần Văn Bình,binh.${name}@acme.test,\nThiếu Email,,\nSai Vai Trò,sai.${name}@acme.test,khong-co`));
    await page.waitForSelector('#import-preview');
    await sleep(500);
    await page.screenshot({ path: join(dir, `${name}-import-preview.png`) });
    const previewFaults = await page.evaluate(measureRepairs);
    check(`${name} import: the file reads name first`, previewFaults.length === 0, previewFaults.join('; '));
    await page.click('#import-confirm');
    await page.waitForSelector('#import-result', { timeout: 30000 });
    await sleep(500);
    await page.screenshot({ path: join(dir, `${name}-import-result.png`) });
    check(`${name} import: no horizontal page overflow`, (await overflow()) <= 0);
    const resultFaults = await page.evaluate(measureRepairs);
    check(`${name} import: the buttons stand clear of the passwords`, resultFaults.length === 0, resultFaults.join('; '));
    await page.click('#import-close');
    await page.click('#import-discard');
}

// ---------------------------------------------------------------- Member page

// The smoke member never signs in (no administration rights), so their devices are written as the server would.
function insertDevices(pg, email, names) {
    for (const name of names) {
        psql(pg, 'nx_admin_smoke',
            'INSERT INTO device_session (organization_id, id, member_id, device_id, device_name, token_hash, idle_expires_at, absolute_expires_at) ' +
            `SELECT organization_id, gen_random_uuid(), id, gen_random_uuid(), '${name}', decode(md5(gen_random_uuid()::text), 'hex'), ` +
            `now() + interval '1 day', now() + interval '1 day' FROM member WHERE email_normalized = '${email}'`);
    }
}

function liveDevices(pg, email) {
    return Number(psqlScalar(pg, 'nx_admin_smoke',
        `SELECT count(*) FROM device_session s JOIN member m ON m.organization_id = s.organization_id AND m.id = s.member_id WHERE m.email_normalized = '${email}' AND s.revoked_at IS NULL`));
}

// The own devices page: this device cannot be ended there, and one question ends every other.
async function ownDevicesFlow(browser, base, watch, pg) {
    const { context, page } = await newLayoutPage(browser, base, watch, 1366, 768);
    insertDevices(pg, OWNER_EMAIL, ['Smoke Tablet', 'Smoke Desk']);
    await page.click('#account-menu');
    await page.click('#account-popover a[href="sessions"]');
    await page.waitForSelector('#sessions-revoke-others', { timeout: 60000 });
    const others = liveDevices(pg, OWNER_EMAIL) - 1;
    check('the button counts every other device', (await page.innerText('#sessions-revoke-others')).includes(`(${others})`));
    const first = page.locator('#sessions-table tbody tr').first();
    check('this device is first and has no button', (await first.locator('.badge').count()) === 1 && (await first.locator('.act-revoke').count()) === 0);
    await page.click('#sessions-revoke-others');
    await expectFocus(page, 'end the others: the confirmation starts on Cancel', '[data-dialog-cancel]');
    await page.click('#revoke-others-confirm');
    await page.waitForSelector('#sessions-revoke-others', { state: 'detached', timeout: 60000 });
    check('only this device stays signed in', liveDevices(pg, OWNER_EMAIL) === 1
        && (await page.locator('#sessions-table tbody tr').count()) === 1);
    await context.close();
}

async function openMemberPage(page, name) {
    await openAccounts(page);
    await page.click(`td.person-name a:text-is("${name}")`);
    await page.click('#staff-tab-sign-in');
    await page.waitForSelector('#member-facts', { timeout: 30000 });
}

async function memberPage(page, pg, base) {
    const email = 'smoke.member@acme.test';
    const status = () => page.locator('#member-status').innerText();
    const rows = () => page.locator('#sessions-table .session-name').count();
    const waitRows = count => page.waitForFunction(n => document.querySelectorAll('#sessions-table .session-name').length === n, count, { timeout: 30000 });

    await openMemberPage(page, 'Smoke Member');
    const memberUrl = page.url();
    check('a name in the list opens /members/{id}', /\/members\/[0-9a-f-]{36}\/sign-in$/.test(memberUrl), memberUrl);
    check('the member page shows the name as its heading and the status in words',
        (await page.locator('main h1').innerText()) === 'Smoke Member' && (await status()).trim() === 'Đã khóa', await status());

    await page.click('#member-actions .menu__trigger');
    await page.click('#member-actions .act-lock');
    await page.click('#lock-confirm');
    await page.waitForFunction(() => /Hoạt động|Đã mời/.test(document.getElementById('member-status')?.textContent ?? ''), null, { timeout: 30000 });
    check('unlocking from the member page shows the new status there', true);
    await page.waitForSelector('#member-audit-table tbody tr:has-text("đã mở khóa tài khoản")', { timeout: 30000 });
    check('the member page lists the audit entry about the member', true);

    await page.click('a:has-text("Mở nhật ký hoạt động")');
    await page.waitForSelector('#audit-active .chip:has-text("Smoke Member")', { timeout: 30000 });
    check('the member page opens the audit log filtered to that member', /[?&]target=[0-9a-f-]{36}/.test(page.url()), page.url());
    await page.goBack();
    await page.waitForSelector('#member-audit-table tbody tr', { timeout: 30000 });

    insertDevices(pg, email, ['Smoke Phone', 'Smoke Laptop']);
    await page.reload();
    await page.waitForSelector('#sessions-table .session-name', { timeout: 60000 });
    await waitRows(2);
    check('the member page lists the devices and counts them', (await page.locator('#member-device-count').innerText()).trim() === '2');

    await page.locator('#sessions-table .act-revoke').first().click();
    await expectFocus(page, 'end one session: the confirmation starts on Cancel', '[data-dialog-cancel]');
    check('end one session: it asks before anything is ended', liveDevices(pg, email) === 2);
    await awaitOwnToast(page, () => page.click('#revoke-confirm'));
    await waitRows(1);
    await page.waitForFunction(() => document.getElementById('member-device-count')?.textContent.trim() === '1', null, { timeout: 30000 });
    check('ending one session updates the list and the count', liveDevices(pg, email) === 1);

    insertDevices(pg, email, ['Smoke Tablet', 'Smoke Desk', 'Smoke Old Phone']);
    await page.reload();
    await page.waitForSelector('#sessions-table .session-name', { timeout: 60000 });
    await waitRows(4);
    await page.click('#member-end-all');
    await expectFocus(page, 'end all: the confirmation starts on Cancel', '[data-dialog-cancel]');
    check('end all: the confirmation names the member and the number of devices',
        /Smoke Member khỏi 4 thiết bị/.test(await page.locator('.dialog').innerText()));
    await page.click('#end-all-confirm');
    await waitRows(0);
    await page.waitForFunction(() => document.getElementById('member-device-count')?.textContent.trim() === '0', null, { timeout: 30000 });
    check('end all ends every listed session and reports no failure',
        liveDevices(pg, email) === 0 && (await page.locator('#member-end-failures').count()) === 0 && (await rows()) === 0);

    await page.goto(memberUrl.replace(/sign-in$/, 'sessions'));
    await page.waitForSelector('#sessions-table', { timeout: 60000 });
    await expectFocus(page, 'the old devices address leads to the devices part', '#devices');

    await page.goto(`${base}/members/00000000-0000-7000-8000-000000000001`);
    await page.waitForSelector('#member-not-found', { timeout: 60000 });
    check('an unknown member id gets a page that says so', (await page.locator('#member-facts').count()) === 0);

    await openMemberPage(page, 'Smoke Member');
    await page.click('#member-actions .menu__trigger');
    await page.click('#member-actions .act-lock');
    await page.click('#lock-confirm');
    await page.waitForFunction(() => /Đã khóa/.test(document.getElementById('member-status')?.textContent ?? ''), null, { timeout: 30000 });
    await openAccounts(page);
    await page.waitForSelector('#people-table');
}

// ------------------------------------------------------------ Dialogs by keyboard

// What has focus: its id, else "Tag:text".
function focusedName(page) {
    return page.evaluate(() => {
        const e = document.activeElement;
        return !e || e === document.body ? 'body' : e.id || `${e.tagName}:${(e.textContent ?? '').trim()}`;
    });
}

function focusInDialog(page) {
    return page.evaluate(() => [...document.querySelectorAll('[aria-modal="true"]')].at(-1)?.contains(document.activeElement) ?? false);
}

async function expectFocus(page, name, expected) {
    const done = await page.waitForFunction(([want]) => {
        const e = document.activeElement;
        return !!e && e !== document.body && e.matches(want);
    }, [expected], { timeout: 5000 }).then(() => true, () => false);
    check(name, done, `focus is on ${await focusedName(page)}, expected ${expected}`);
}

async function staysInside(page, name) {
    for (const key of ['Tab', 'Shift+Tab']) {
        for (let i = 0; i < 14; i += 1) {
            await page.keyboard.press(key);
            if (!(await focusInDialog(page))) { check(`${name}: ${key} stays inside`, false, await focusedName(page)); }
        }
    }
    check(`${name}: Tab and Shift+Tab stay inside`, true);
}

async function pressOn(page, selector, key = 'Enter') {
    await page.locator(selector).focus();
    await page.keyboard.press(key);
}

async function tabTo(page, selector) {
    for (let i = 0; i < 20; i += 1) {
        if (await page.evaluate(want => document.activeElement?.matches(want) ?? false, selector)) { return; }
        await page.keyboard.press('Tab');
    }
    check(`Tab reaches ${selector}`, false, await focusedName(page));
}

const closed = page => page.waitForSelector('.backdrop', { state: 'detached', timeout: 15000 });
const CANCEL = '[data-dialog-cancel]';
const HEADING = 'main h1';

// Holds a table lock from a second psql session, so a submit stays busy until release() is called.
async function lockTable(pg, table) {
    const child = spawn('psql', ['-h', '127.0.0.1', '-p', String(pg.port), '-U', pg.user, '-d', 'nx_admin_smoke', '-q', '-t', '-A'],
        { stdio: ['pipe', 'pipe', 'inherit'] });
    await new Promise(done => {
        child.stdout.on('data', chunk => { if (chunk.toString().includes('locked')) { done(); } });
        child.stdin.write(`BEGIN;\nLOCK TABLE ${table} IN ACCESS EXCLUSIVE MODE;\nSELECT 'locked';\n`);
    });
    return async () => {
        child.stdin.end('COMMIT;\n');
        await new Promise(done => child.once('exit', done));
    };
}

async function keyboardDialogs(page, pg) {
    await openAccounts(page);
    await page.waitForSelector('#members-add');

    // A form dialog: first field, Tab, Escape, Cancel.
    await pressOn(page, '#members-add');
    await expectFocus(page, 'add member: focus starts on the first field', '#pa-sign-in');
    await staysInside(page, 'add member');
    await page.check('#pa-sign-in');
    await page.locator('#pa-password').focus();
    await page.keyboard.type('Typed-Secret-1!');
    await page.keyboard.press('Escape');
    await closed(page);
    await expectFocus(page, 'add member: Escape closes it and focus returns to the opener', '#members-add');
    await page.keyboard.press('Enter');
    await expectFocus(page, 'add member: reopened on the first field', '#pa-sign-in');
    await page.check('#pa-sign-in');
    check('add member: Escape cleared the typed password', (await page.inputValue('#pa-password')) === '');

    // An Escape that ends a composition is the input method's.
    await page.locator('#pa-name').focus();
    const cdp = await page.context().newCDPSession(page);
    await cdp.send('Input.imeSetComposition', { text: 'ê', selectionStart: 1, selectionEnd: 1 });
    await page.keyboard.press('Escape');
    await sleep(300);
    check('add member: Escape during a composition keeps the dialog', (await page.locator('#pa-name').count()) === 1);
    await cdp.send('Input.insertText', { text: 'ê' });

    await tabTo(page, CANCEL);
    await page.keyboard.press('Enter');
    await closed(page);
    await expectFocus(page, 'add member: Cancel returns focus to the opener', '#members-add');

    // A dialog opened from a row menu returns to the menu's button.
    const row = page.locator('tr:has(td.person-name a:text-is("Smoke Member"))');
    const trigger = row.locator('.menu__trigger');
    for (const [entry, first] of [['act-lock', CANCEL], ['act-reset', '#rs-password'], ['act-roles', 'input[type="checkbox"]'],
        ['act-export', CANCEL], ['act-erase', CANCEL]]) {
        await trigger.press('Enter');
        await page.waitForSelector('.menu.is-placed');
        await tabTo(page, `.${entry}`);
        await page.keyboard.press('Enter');
        await expectFocus(page, `row menu ${entry}: first focus`, first);
        await page.keyboard.press('Escape');
        await closed(page);
        check(`row menu ${entry}: Escape returns focus to the row's menu button`,
            await trigger.evaluate(button => button === document.activeElement), await focusedName(page));
    }

    // A body without a control is a Tab stop only while it scrolls (the export text in a short window).
    const bodyReached = async () => {
        for (let i = 0; i < 4; i += 1) {
            await page.keyboard.press('Shift+Tab');
            if (await page.evaluate(() => document.activeElement?.classList.contains('dialog__body') ?? false)) { return true; }
        }
        return false;
    };
    await trigger.press('Enter');
    await page.waitForSelector('.menu.is-placed');
    await tabTo(page, '.act-export');
    await page.keyboard.press('Enter');
    await expectFocus(page, 'export: first focus', CANCEL);
    check('export: a body that does not scroll is no Tab stop', !(await bodyReached()), await focusedName(page));
    const size = page.viewportSize();
    await page.setViewportSize({ width: size.width, height: 260 });
    check('export: a scrolling body is reached with Shift+Tab', await bodyReached(), await focusedName(page));
    await staysInside(page, 'export, short window');
    await page.setViewportSize(size);
    await page.keyboard.press('Escape');
    await closed(page);

    await trigger.press('Enter');
    await page.waitForSelector('.menu.is-placed');
    await tabTo(page, '.act-edit');
    await page.keyboard.press('Enter');
    await expectFocus(page, 'edit member: focus starts on the first field', '#ed-name');

    // Nested: the portal opens no dialog over another today, so one is added to the open editor the way a render would.
    await page.locator('#ed-email').focus();
    await page.evaluate(() => {
        const over = document.createElement('div');
        over.className = 'backdrop';
        over.innerHTML = '<div id="nested" class="dialog dialog--sm dialog--confirm" role="alertdialog" aria-modal="true">'
            + '<div class="dialog__footer"><button type="button" data-dialog-cancel>x</button><button type="button">y</button></div></div>';
        over.querySelector('button').addEventListener('click', () => over.remove());
        document.querySelector('#ed-email').closest('.backdrop').after(over);
    });
    await expectFocus(page, 'nested: focus moves to the second dialog', '#nested [data-dialog-cancel]');
    await staysInside(page, 'nested');
    await page.keyboard.press('Escape');
    await page.waitForSelector('#nested', { state: 'detached' });
    await expectFocus(page, 'nested: Escape closes the top one and returns to the first', '#ed-email');
    await page.keyboard.press('Escape');
    await closed(page);
    await expectFocus(page, 'nested: the next Escape returns to the opener', '.menu__trigger');

    // A submit, a destructive confirmation and busy.
    await page.click('nav a[href="units"]:visible');
    await page.waitForSelector('#units-new');
    await pressOn(page, '#units-new');
    await expectFocus(page, 'new unit: focus starts on the first field', '#unit-kind');
    await page.locator('#unit-name').focus();
    await page.keyboard.type('Keyboard unit');
    const release = await lockTable(pg, 'organization_unit');
    try {
        await page.keyboard.press('Enter');
        await page.waitForSelector('#unit-save[aria-busy="true"]', { timeout: 10000 });
        await page.keyboard.press('Escape');
        await sleep(500);
        check('new unit: Escape does nothing while the dialog is busy', (await page.locator('#unit-name').count()) === 1);
        await page.keyboard.press('Tab');
        check('new unit: Tab stays inside while busy', await focusInDialog(page), await focusedName(page));
    } finally {
        await release();
    }
    await closed(page);
    await expectFocus(page, 'new unit: submit returns focus to the opener', '#units-new');
    await page.waitForSelector('.toast__text:text-is("Đã lưu nhóm.")', { timeout: 15000 });

    const unit = page.locator('tr:has(td.unit-name:has-text("Keyboard unit"))');
    const remove = unit.locator('.act-delete');
    const more = unit.locator('.menu__trigger');
    await more.press('Enter');
    await remove.waitFor();
    await remove.press('Enter');
    await expectFocus(page, 'delete unit: a destructive confirmation starts on Cancel', CANCEL);
    await staysInside(page, 'delete unit');
    await page.keyboard.press('Escape');
    await closed(page);
    check('delete unit: Escape returns focus to the opener', await more.evaluate(b => b === document.activeElement), await focusedName(page));
    await page.keyboard.press('Enter');
    await remove.waitFor();
    await remove.press('Enter');
    await tabTo(page, '.btn--danger');
    await page.keyboard.press('Enter');
    await unit.waitFor({ state: 'detached', timeout: 30000 });
    await closed(page);
    await expectFocus(page, 'delete unit: with the row gone, focus goes to the page heading', HEADING);

    // The channel dialogs.
    await page.click('nav a[href="channels"]:visible');
    await page.waitForSelector('#channels-table .menu__trigger');
    const firstRow = '#channels-table tbody tr:first-child .menu__trigger';
    for (const [menu, item, first] of [[firstRow, '.act-manager', '#channel-manager-search'], ['#channels-add', '#channels-add-ZaloPersonal', '#qr-login-ack'],
        ['#channels-add', '#channels-add-FacebookPage', '#access-token-external-id']]) {
        await pressOn(page, menu);
        await page.locator(`${item} >> visible=true`).waitFor();
        await pressOn(page, `${item} >> visible=true`);
        await expectFocus(page, `${item}: first focus`, first);
        await staysInside(page, item);
        await page.keyboard.press('Escape');
        await closed(page);
        await expectFocus(page, `${item}: Escape returns focus to the menu button`, menu);
    }
    await openAccounts(page);
    await page.waitForSelector('#people-table');
}

// Tags and shared quick replies (prompt 508), against the real server, with a second tab as "somebody else".
// The announcement page: Vietnamese input, the preview with its sentence, sending, the planned list and withdrawing.
async function announcementsFlow(page, base) {
    const dir = process.env.NX_SMOKE_SHOTS;
    const shoot = async name => {
        if (!dir) { return; }
        mkdirSync(dir, { recursive: true });
        const before = page.viewportSize();
        for (const scheme of ['light', 'dark']) {
            for (const width of [1280, 400]) {
                await page.emulateMedia({ colorScheme: scheme });
                await page.setViewportSize({ width, height: 900 });
                await sleep(300);
                check(`${name} ${scheme} ${width}px has no horizontal overflow`,
                    await page.evaluate(() => document.documentElement.scrollWidth <= window.innerWidth));
                await page.screenshot({ path: join(dir, `${name}-${scheme}-${width}.png`) });
            }
        }
        await page.emulateMedia({ colorScheme: null });
        await page.setViewportSize(before);
    };

    await page.click('nav a[href="settings"]:visible');
    await page.click('nav a[href="announcements"]:visible');
    // With nothing running the section is empty, so it has no size.
    await page.waitForSelector('#announcements-active', { state: 'attached', timeout: 30000 });

    await page.click('#announcements-new');
    await page.fill('#announcement-name', 'Nghỉ Tết Nguyên đán');
    await page.fill('#announcement-body', 'Trường nghỉ từ ngày 28.\nLịch học: https://vi.du/lich');
    await page.check('#announcement-important');
    await shoot('announcements-editor');
    await page.click('#announcement-submit');
    await page.waitForSelector('#announcement-preview', { timeout: 15000 });
    check('the preview says that everybody will see it',
        (await page.locator('#announcement-everybody').innerText()).includes('Mọi thành viên'));
    check('Vietnamese input and line breaks arrive in the preview',
        (await page.locator('#announcement-preview').innerText()).includes('Nghỉ Tết Nguyên đán')
        && (await page.locator('#announcement-preview .message-preview').innerText()).includes('\n'));
    check('a link is shown as text only', (await page.locator('#announcement-preview a').count()) === 0);
    await shoot('announcements-preview');
    await page.click('#announcement-submit');
    await closed(page);
    await page.locator('#announcements-active h3:has-text("Nghỉ Tết Nguyên đán")').waitFor({ timeout: 30000 });
    check('an announcement sent now is listed as active with its confirmations',
        (await page.locator('#announcements-active .announcement-count').innerText()).includes('0'));

    await page.click('#announcements-new');
    await page.fill('#announcement-name', 'Họp phụ huynh');
    await page.uncheck('#announcement-now');
    const later = new Date(Date.now() + 3 * 86400000);
    const local = new Date(later.getTime() - later.getTimezoneOffset() * 60000).toISOString().slice(0, 16);
    await page.fill('#announcement-start', local);
    const ends = () => page.locator('#announcement-ends').innerText();
    const aWeek = await ends();
    await page.click('#announcement-end-day');
    check('choosing how long an announcement is shown moves the date it ends', (await ends()) !== aWeek, aWeek);
    await page.click('#announcement-end-week');
    await page.click('#announcement-submit');
    await page.waitForSelector('#announcement-preview', { timeout: 15000 });
    await page.click('#announcement-submit');
    await closed(page);
    await page.locator('#announcements-planned h3:has-text("Họp phụ huynh")').waitFor({ timeout: 30000 });
    check('a later start is listed as planned and can be corrected',
        (await page.locator('#announcements-planned .act-edit').count()) === 1);
    await shoot('announcements');

    await page.locator('#announcements-active .act-end').click();
    await shoot('announcements-end');
    await page.click('#announcement-confirm');
    await page.locator('#announcements-past [aria-expanded="false"]').click();
    await page.locator('#announcements-past h3:has-text("Nghỉ Tết Nguyên đán")').waitFor({ timeout: 30000 });
    check('an ended announcement moves to the ended list, which starts folded', true);
    await page.locator('#announcements-planned .act-withdraw').click();
    await page.click('#announcement-confirm');
    await page.locator('#announcements-past .badge--danger').waitFor({ timeout: 30000 });
    check('a withdrawn announcement is marked so', true);
}

async function catalogFlow(page, context, base) {
    const dir = process.env.NX_SMOKE_SHOTS;
    const row = (table, cell, text) => page.locator(`${table} tbody tr:has(${cell}:has-text("${text}"))`);
    const errorShown = async () => (await page.locator('.dialog p.error').innerText({ timeout: 15000 })).trim();
    const shoot = async name => {
        if (!dir) { return; }
        mkdirSync(dir, { recursive: true });
        const before = page.viewportSize();
        for (const scheme of ['light', 'dark']) {
            for (const width of [1280, 900, 400]) {
                await page.emulateMedia({ colorScheme: scheme });
                await page.setViewportSize({ width, height: 900 });
                await sleep(300);
                check(`${name} ${scheme} ${width}px has no horizontal overflow`,
                    await page.evaluate(() => document.documentElement.scrollWidth <= window.innerWidth));
                await page.screenshot({ path: join(dir, `${name}-${scheme}-${width}.png`) });
            }
        }
        await page.emulateMedia({ colorScheme: null });
        await page.setViewportSize(before);
    };

    await page.click('nav a[href="channels"]:visible');
    await page.click('nav a[href="tags"]:visible');
    await page.click('#tags-new');
    await page.fill('#tag-name', 'Khách quen');
    await page.check('#tag-color-teal');
    await page.click('#tag-save');
    await closed(page);
    await row('#tags-table', 'td.tag-name', 'Khách quen').waitFor({ timeout: 15000 });
    check('a tag is created and listed with its colour in words',
        (await row('#tags-table', 'td.tag-name', 'Khách quen').innerText()).includes('Xanh ngọc'));

    await page.click('#tags-new');
    await page.fill('#tag-name', 'khach quen');
    await page.click('#tag-save');
    check('a duplicate tag name is explained and the text stays',
        (await errorShown()).includes('tên này') && (await page.inputValue('#tag-name')) === 'khach quen');
    await page.click('.dialog [data-dialog-cancel]');
    await closed(page);

    const other = await context.newPage();
    await other.goto(`${base}/tags`);
    await other.waitForSelector('#tags-table tbody tr', { timeout: 60000 });
    await row('#tags-table', 'td.tag-name', 'Khách quen').locator('.act-edit').click();
    await page.fill('#tag-name', 'Tên tôi gõ');
    await other.locator('#tags-table .act-edit').first().click();
    await other.fill('#tag-name', 'Khách thân');
    await other.click('#tag-save');
    await page.waitForSelector('#tag-changed', { timeout: 15000 });
    check('a change by somebody else is announced, the typed text stays and saving waits for a choice',
        (await page.inputValue('#tag-name')) === 'Tên tôi gõ' && await page.locator('#tag-save').isDisabled());
    await shoot('tags-editor-changed');
    await page.click('#tag-take-theirs');
    check('their version can be loaded', (await page.inputValue('#tag-name')) === 'Khách thân');
    await page.click('.dialog [data-dialog-cancel]');
    await closed(page);

    await row('#tags-table', 'td.tag-name', 'Khách thân').locator('.act-archive').click();
    await shoot('tags-archive');
    await page.click('#tag-archive-confirm');
    await page.locator('#tags-archived').waitFor({ timeout: 15000 });
    await openBlock(page, '#tags-archived');
    await row('#tags-archived-table', 'td.tag-name', 'Khách thân').waitFor({ timeout: 15000 });
    check('an archived tag is listed apart', (await row('#tags-table', 'td.tag-name', 'Khách thân').count()) === 0);
    await row('#tags-archived-table', 'td.tag-name', 'Khách thân').locator('.act-restore').click();
    await row('#tags-table', 'td.tag-name', 'Khách thân').waitFor({ timeout: 15000 });
    check('an archived tag can be restored', true);
    await shoot('tags');

    await page.click('nav a[href="quick-replies"]:visible');
    await page.click('#quick-replies-new');
    await page.fill('#quick-shortcut', 'hocphi');
    await page.fill('#quick-name', 'Học phí');
    await page.fill('#quick-body', 'Chào phụ huynh,\nHọc phí đóng trước ngày 5.');
    check('the preview keeps line breaks', (await page.locator('#quick-preview').innerText()).includes('\n'));
    await shoot('quick-replies-editor');
    await page.click('#quick-save');
    await closed(page);
    await row('#quick-replies-table', 'td.quick-shortcut', '/hocphi').waitFor({ timeout: 15000 });
    check('a shared quick reply is created and listed', true);

    await page.fill('#quick-replies-search', 'hoc phi');
    check('search ignores accents', (await row('#quick-replies-table', 'td.quick-shortcut', '/hocphi').count()) === 1);
    await page.fill('#quick-replies-search', 'khong co');
    check('search hides what does not match', (await page.locator('#quick-replies-table tbody tr').count()) === 0);
    await page.fill('#quick-replies-search', '');

    await page.click('#quick-replies-new');
    await page.fill('#quick-shortcut', '/HocPhi');
    await page.fill('#quick-name', 'Trùng');
    await page.fill('#quick-body', 'x');
    await page.click('#quick-save');
    check('a duplicate shortcut is explained and the text stays',
        (await errorShown()).includes('đã dùng') && (await page.inputValue('#quick-body')) === 'x');
    await page.click('.dialog [data-dialog-cancel]');
    await closed(page);
    await shoot('quick-replies');

    await other.goto(`${base}/quick-replies`);
    await other.waitForSelector('#quick-replies-table tbody tr', { timeout: 60000 });
    await page.locator('#quick-replies-table .act-edit').click();
    await fromRowMenu(other.locator('#quick-replies-table tbody tr'), '.act-delete');
    await other.click('#quick-delete-confirm');
    await page.waitForSelector('#quick-deleted', { timeout: 15000 });
    check('a deletion by somebody else is announced to the open editor', await page.locator('#quick-save').isDisabled());
    await page.click('#quick-keep-as-new');
    await page.click('#quick-save');
    await closed(page);
    await row('#quick-replies-table', 'td.quick-shortcut', '/hocphi').waitFor({ timeout: 15000 });
    await fromRowMenu(page.locator('#quick-replies-table tbody tr'), '.act-delete');
    await page.click('#quick-delete-confirm');
    await page.waitForSelector('#quick-replies-table tbody tr', { state: 'detached', timeout: 15000 });
    check('delete asks first and removes the reply', true);
    await other.close();
    await openAccounts(page);
    await page.waitForSelector('#people-table');
}

// A step without a pipeline belongs to the organization's first one.
const OF_FIRST_PIPELINE = `(s.pipeline_id IS NULL OR s.pipeline_id IN
    (SELECT p.id FROM omni_deal_pipeline p WHERE p.organization_id = s.organization_id AND p.is_first))`;
const SECOND_PIPELINE = 'Chăm sóc lại';

// The steps of a deal (prompt 681): every organization starts with three.
async function dealStagesFlow(page, context, pg, base) {
    const dir = process.env.NX_SMOKE_SHOTS;
    const row = text => page.locator(`#deal-stages-table tbody tr:has(td.stage-name:has-text("${text}"))`);
    const names = async () => (await page.locator('#deal-stages-table td.stage-name').allInnerTexts()).map(t => t.trim());
    const listed = expected => page.waitForFunction(
        want => [...document.querySelectorAll('#deal-stages-table td.stage-name')].map(c => c.textContent.trim()).join('|') === want,
        expected.join('|'), { timeout: 30000 });
    const shoot = async name => {
        if (!dir) { return; }
        mkdirSync(dir, { recursive: true });
        for (const button of await page.locator('.toast button').all()) { await button.click().catch(() => {}); }
        const before = page.viewportSize();
        for (const scheme of ['light', 'dark']) {
            for (const width of [1280, 400]) {
                await page.emulateMedia({ colorScheme: scheme });
                await page.setViewportSize({ width, height: 900 });
                await sleep(300);
                check(`${name} ${scheme} ${width}px has no horizontal overflow`,
                    await page.evaluate(() => document.documentElement.scrollWidth <= window.innerWidth));
                await page.screenshot({ path: join(dir, `${name}-${scheme}-${width}.png`) });
            }
        }
        await page.emulateMedia({ colorScheme: null });
        await page.setViewportSize(before);
    };

    await page.click('nav a[href="customers"]:visible');
    await page.click('nav a[href="deal-stages"]:visible');
    await listed(['Mới', 'Tư vấn', 'Báo giá']);
    check('the steps of a deal start as three, and the two outcomes are said to be there',
        (await page.locator('main').innerText()).includes('Có đơn và Không mua luôn có sẵn.'));

    await page.click('#deal-stages-new');
    await page.fill('#stage-name', 'Chốt lịch');
    await page.check('#stage-color-teal');
    await page.click('#stage-save');
    await closed(page);
    await listed(['Mới', 'Tư vấn', 'Báo giá', 'Chốt lịch']);
    check('a step is added at the end with its colour in words', (await row('Chốt lịch').innerText()).includes('Xanh ngọc'));

    await page.click('#deal-stages-new');
    await page.fill('#stage-name', 'chot lich');
    await page.click('#stage-save');
    check('a duplicate step name is explained and the text stays',
        (await page.locator('.dialog p.error').innerText({ timeout: 15000 })).includes('tên này')
        && (await page.inputValue('#stage-name')) === 'chot lich');
    await page.click('.dialog [data-dialog-cancel]');
    await closed(page);

    const moveByKeyboard = async (name, act) => {
        await row(name).locator('.menu__trigger').press('Enter');
        // The menu shows once it is placed; an item cannot take the focus before that.
        await row(name).locator(act).waitFor();
        await row(name).locator(act).press('Enter');
    };
    const focusIsOnEdit = name => page.waitForFunction(step => document.activeElement?.classList.contains('act-edit')
        && document.activeElement.closest('tr')?.innerText.includes(step), name, { timeout: 15000 });
    await moveByKeyboard('Chốt lịch', '.act-up');
    await listed(['Mới', 'Tư vấn', 'Chốt lịch', 'Báo giá']);
    await focusIsOnEdit('Chốt lịch');
    check('a step moves up with the keyboard and the focus stays on its row',
        await row('Chốt lịch').locator('.act-edit').evaluate(button => button === document.activeElement));
    await moveByKeyboard('Chốt lịch', '.act-up');
    await listed(['Mới', 'Chốt lịch', 'Tư vấn', 'Báo giá']);
    await focusIsOnEdit('Chốt lịch');
    await moveByKeyboard('Chốt lịch', '.act-down');
    await listed(['Mới', 'Tư vấn', 'Chốt lịch', 'Báo giá']);
    check('the new order is what the server holds', (await names())[2] === 'Chốt lịch');

    const other = await context.newPage();
    await other.goto(`${base}/deal-stages`);
    await other.waitForSelector('#deal-stages-table tbody tr', { timeout: 60000 });
    await row('Chốt lịch').locator('.act-edit').click();
    await page.fill('#stage-name', 'Tên tôi gõ');
    await other.locator('#deal-stages-table tbody tr:has-text("Chốt lịch") .act-edit').click();
    await other.fill('#stage-name', 'Hẹn gặp');
    await other.click('#stage-save');
    await page.waitForSelector('#stage-changed', { timeout: 15000 });
    check('a change of a step by somebody else is announced, the typed text stays and saving waits',
        (await page.inputValue('#stage-name')) === 'Tên tôi gõ' && await page.locator('#stage-save').isDisabled());
    await shoot('deal-stages-editor-changed');
    await page.click('#stage-take-theirs');
    check('their version of the step can be loaded', (await page.inputValue('#stage-name')) === 'Hẹn gặp');
    await page.click('.dialog [data-dialog-cancel]');
    await closed(page);
    await other.close();

    await openRowMenu(row('Hẹn gặp'));
    await row('Hẹn gặp').locator('.act-archive').click();
    await page.click('#stage-archive-confirm');
    await closed(page);
    const archived = page.locator('#deal-stages-archived-table tbody tr:has-text("Hẹn gặp")');
    await archived.waitFor({ state: 'attached', timeout: 15000 });
    await openBlock(page, '#deal-stages-archived');
    check('an archived step is listed apart', (await row('Hẹn gặp').count()) === 0);
    await shoot('deal-stages');
    await archived.locator('.act-restore').click();
    await row('Hẹn gặp').waitFor({ timeout: 15000 });
    check('an archived step can be restored', true);

    // The portal opens no deal, so one open deal is written through the database, on the step about to be archived.
    insertAccount(pg, 'Trang của đơn', 'deal-smoke', 1);
    psql(pg, 'nx_admin_smoke', `
        WITH c AS (INSERT INTO omni_contact (organization_id, id, display_name)
                   SELECT id, gen_random_uuid(), 'Khách thử' FROM organization WHERE slug = '${ORGANIZATION}'
                   RETURNING organization_id, id)
        INSERT INTO omni_deal (organization_id, id, contact_id, stage_id, channel_account_id, opened_at, changed_at)
        SELECT c.organization_id, gen_random_uuid(), c.id, s.id, a.id, now(), now()
        FROM c
        JOIN omni_deal_stage s ON s.organization_id = c.organization_id AND s.name = 'Hẹn gặp' AND ${OF_FIRST_PIPELINE}
        JOIN omni_channel_account a ON a.organization_id = c.organization_id AND a.external_account_uid = 'deal-smoke'`);
    await openRowMenu(row('Hẹn gặp'));
    await row('Hẹn gặp').locator('.act-archive').click();
    await page.click('#stage-archive-confirm');
    await page.waitForSelector('#stage-move-to', { timeout: 15000 });
    check('a step with an open deal asks where to move it before it is archived', (await row('Hẹn gặp').count()) === 1);
    await page.selectOption('#stage-move-to', { label: 'Tư vấn' });
    await shoot('deal-stages-archive-move');
    await page.click('#stage-archive-confirm');
    await closed(page);
    await archived.waitFor({ state: 'attached', timeout: 15000 });
    check('the open deal moved to the chosen step', psqlScalar(pg, 'nx_admin_smoke',
        'SELECT s.name FROM omni_deal d JOIN omni_deal_stage s ON s.organization_id = d.organization_id AND s.id = d.stage_id') === 'Tư vấn');
    psql(pg, 'nx_admin_smoke', `
        DELETE FROM omni_deal_step;
        DELETE FROM omni_deal;
        DELETE FROM omni_contact WHERE display_name = 'Khách thử';
        DELETE FROM omni_channel_account WHERE external_account_uid = 'deal-smoke'`);
    await openAccounts(page);
    await page.waitForSelector('#people-table');
}

// The CRM on the web (prompt 701). The portal writes no customer, so they are written through the database.
const CRM_PHONE = '0912345123';
const CRM_SECRETS = ['Zyx', CRM_PHONE, 'zyx-note', 'zyx-need', '0900000001', '0900000777', 'zyx.hand@example.com', 'Chăm sóc lại'];

function seedCustomers(pg) {
    insertAccount(pg, 'Trang CRM', 'crm-smoke', 1);
    psql(pg, 'nx_admin_smoke', `
        WITH o AS (SELECT m.organization_id, m.id AS member_id, a.id AS account_id
                   FROM member m JOIN omni_channel_account a ON a.organization_id = m.organization_id AND a.external_account_uid = 'crm-smoke'
                   WHERE m.email_normalized = '${OWNER_EMAIL}'),
             v(name, step, note, hours) AS (VALUES ('Zyx Lan', 'Mới', 'zyx-note gọi lại', -2), ('Zyx Minh', 'Tư vấn', '', 30), ('Zyx Nam', 'Báo giá', '', NULL::int),
                                           ('Zyx Sang', 'Báo giá', '', 5), ('Zyx Tú', 'Báo giá', '', NULL::int)),
             c AS (INSERT INTO omni_contact (organization_id, id, display_name, phone)
                   SELECT o.organization_id, gen_random_uuid(), v.name, '${CRM_PHONE}' FROM o, v
                   RETURNING organization_id, id, display_name),
             t AS (INSERT INTO omni_conversation (organization_id, id, channel_account_id, contact_id, provider_thread_id, state, last_message_at, assignee_member_ids)
                   SELECT c.organization_id, gen_random_uuid(), o.account_id, c.id, 'crm-' || c.display_name, 1, now(), ARRAY[o.member_id] FROM c, o
                   RETURNING organization_id, id, contact_id),
             d AS (INSERT INTO omni_deal (organization_id, id, contact_id, stage_id, channel_account_id, need, amount, opened_at, changed_at)
                   SELECT c.organization_id, gen_random_uuid(), c.id, s.id, o.account_id, 'zyx-need', 1500000, now(), now()
                   FROM c JOIN o ON o.organization_id = c.organization_id JOIN v ON v.name = c.display_name
                   JOIN omni_deal_stage s ON s.organization_id = c.organization_id AND s.name = v.step AND NOT s.archived AND ${OF_FIRST_PIPELINE})
        INSERT INTO omni_follow_up (organization_id, id, contact_id, conversation_id, kind, note, due_at, member_id, created_by_member_id, created_at)
        SELECT c.organization_id, gen_random_uuid(), c.id, t.id, 2, v.note, now() + make_interval(hours => v.hours), o.member_id, o.member_id, now()
        FROM c JOIN t ON t.contact_id = c.id JOIN o ON o.organization_id = c.organization_id JOIN v ON v.name = c.display_name
        WHERE v.hours IS NOT NULL`);
}

// A member who may read conversations and do nothing about them, with the owner's password.
function seedReader(pg) {
    psql(pg, 'nx_admin_smoke', `
        WITH m AS (INSERT INTO member (organization_id, id, display_name, email_normalized, organization_role, status, password_hash)
                   SELECT o.organization_id, gen_random_uuid(), 'Người Đọc', 'reader@acme.test', s.organization_role, o.status, o.password_hash
                   FROM member o JOIN member s ON s.organization_id = o.organization_id AND s.email_normalized = 'smoke.member@acme.test'
                   WHERE o.email_normalized = '${OWNER_EMAIL}'
                   RETURNING organization_id, id),
             r AS (INSERT INTO organization_role (organization_id, id, slug, display_name, priority, authority_tier, permissions)
                   SELECT m.organization_id, gen_random_uuid(), 'crm-reader', 'CRM reader', 105, b.authority_tier,
                          ARRAY['omnichannel.conversation.read']
                   FROM m JOIN organization_role b ON b.organization_id = m.organization_id AND b.slug = 'member'
                   RETURNING organization_id, id)
        INSERT INTO member_role (organization_id, member_id, role_id)
        SELECT m.organization_id, m.id, r.id FROM m JOIN r ON r.organization_id = m.organization_id`);
}

// A member who may read the log and nothing else, with the owner's password: no right to the care figures.
async function overviewWithoutReports(browser, base, pg, watch) {
    psql(pg, 'nx_admin_smoke', `
        WITH m AS (INSERT INTO member (organization_id, id, display_name, email_normalized, organization_role, status, password_hash)
                   SELECT o.organization_id, gen_random_uuid(), 'Người Xem Nhật Ký', 'auditor@acme.test', s.organization_role, o.status, o.password_hash
                   FROM member o JOIN member s ON s.organization_id = o.organization_id AND s.email_normalized = 'smoke.member@acme.test'
                   WHERE o.email_normalized = '${OWNER_EMAIL}'
                   RETURNING organization_id, id),
             r AS (INSERT INTO organization_role (organization_id, id, slug, display_name, priority, authority_tier, permissions)
                   SELECT m.organization_id, gen_random_uuid(), 'log-reader', 'Log reader', 106, b.authority_tier, ARRAY['compliance.audit.read']
                   FROM m JOIN organization_role b ON b.organization_id = m.organization_id AND b.slug = 'member'
                   RETURNING organization_id, id)
        INSERT INTO member_role (organization_id, member_id, role_id)
        SELECT m.organization_id, m.id, r.id FROM m JOIN r ON r.organization_id = m.organization_id`);
    const context = await browser.newContext({ locale: 'vi-VN' });
    const page = await context.newPage();
    watch(page);
    await page.goto(`${base}/login`);
    await page.waitForSelector('#login-submit', { timeout: 60000 });
    if (await page.locator('#login-organization').count()) { await page.fill('#login-organization', ORGANIZATION); }
    await page.fill('#login-email', 'auditor@acme.test');
    await page.fill('#login-password', OWNER_PASSWORD);
    await page.click('#login-submit');
    await page.waitForSelector('#pn-accept, #overview-verdict', { timeout: 60000 });
    if (await page.locator('#pn-accept').count()) {
        await page.check('#pn-accept');
        await page.click('#pn-continue');
    }
    await page.waitForSelector('#overview-activity .activity', { timeout: 60000 });
    check('a reader without report.read gets no customer block and no first steps',
        (await page.locator('#overview-care, #overview-start, #overview-members').count()) === 0);
    check('the green line of such a reader speaks of the system only', (await page.innerText('#overview-verdict')).trim() === 'Hệ thống đang ổn');
    await context.close();
    psql(pg, 'nx_admin_smoke', `
        DELETE FROM device_session WHERE member_id IN (SELECT id FROM member WHERE email_normalized = 'auditor@acme.test');
        DELETE FROM member_privacy_ack WHERE member_id IN (SELECT id FROM member WHERE email_normalized = 'auditor@acme.test');
        DELETE FROM local_data_key_share WHERE member_id IN (SELECT id FROM member WHERE email_normalized = 'auditor@acme.test');
        DELETE FROM member WHERE email_normalized = 'auditor@acme.test';
        DELETE FROM organization_role WHERE slug = 'log-reader'`);
}

function removeCustomers(pg) {
    psql(pg, 'nx_admin_smoke', `
        DELETE FROM omni_follow_up;
        DELETE FROM omni_deal_step;
        DELETE FROM omni_deal;
        DELETE FROM omni_conversation WHERE provider_thread_id LIKE 'crm-%';
        DELETE FROM omni_contact WHERE display_name LIKE 'Zyx %';
        DELETE FROM omni_channel_account WHERE external_account_uid = 'crm-smoke';
        DELETE FROM omni_deal_pipeline_member;
        DELETE FROM omni_deal_stage WHERE pipeline_id IN (SELECT id FROM omni_deal_pipeline WHERE NOT is_first);
        DELETE FROM omni_deal_pipeline WHERE NOT is_first;
        DELETE FROM device_session WHERE member_id IN (SELECT id FROM member WHERE email_normalized = 'reader@acme.test');
        DELETE FROM member_privacy_ack WHERE member_id IN (SELECT id FROM member WHERE email_normalized = 'reader@acme.test');
        DELETE FROM local_data_key_share WHERE member_id IN (SELECT id FROM member WHERE email_normalized = 'reader@acme.test');
        DELETE FROM member WHERE email_normalized = 'reader@acme.test';
        DELETE FROM organization_role WHERE slug = 'crm-reader'`);
}

async function customerFound(page) {
    return page.evaluate(async secrets => {
        const found = [];
        const look = (where, text) => { for (const secret of secrets) { if (text.includes(secret)) { found.push(`${where}: ${secret}`); } } };
        look('localStorage', JSON.stringify({ ...localStorage }));
        look('sessionStorage', JSON.stringify({ ...sessionStorage }));
        look('title', document.title);
        look('address', decodeURIComponent(location.href));
        look('cookie', document.cookie);
        for (const { name } of await indexedDB.databases()) {
            const db = await new Promise((done, fail) => { const open = indexedDB.open(name); open.onsuccess = () => done(open.result); open.onerror = fail; });
            for (const store of db.objectStoreNames) {
                const rows = await new Promise((done, fail) => { const all = db.transaction(store).objectStore(store).getAll(); all.onsuccess = () => done(all.result); all.onerror = fail; });
                look(`indexedDB ${name}`, JSON.stringify(rows));
            }
            db.close();
        }
        for (const key of await caches.keys()) {
            const cache = await caches.open(key);
            for (const request of await cache.keys()) { look(`cache ${key}`, decodeURIComponent(request.url)); }
        }
        return found;
    }, CRM_SECRETS);
}

// The table of all customers (prompt 704). Twenty made-up customers, long names among them.
const BOOK_NAMES = [
    'An', 'Bảo Châu', 'Cẩm Tú', 'Đặng Thị Hoàng Yến Phương Thảo Nguyên', 'Gia Hân', 'Hải Đăng', 'Khánh Ly', 'Lê Nguyễn Trần Phạm Quỳnh Anh Thư',
    'Mỹ Duyên', 'Ngọc Bích', 'Oanh', 'Phúc Khang', 'Quốc Bảo', 'Rạng Đông', 'Song Thư', 'Trường Giang', 'Uyên Nhi', 'Văn Toàn', 'Xuân Mai', 'Yên Bình'];

function seedBook(pg) {
    const values = BOOK_NAMES.map((name, i) => `(${i + 1}, 'Zyx ${name}')`).join(', ');
    psql(pg, 'nx_admin_smoke', `
        INSERT INTO omni_tag (organization_id, id, name)
        SELECT m.organization_id, gen_random_uuid(), 'Sổ khách thử' FROM member m WHERE m.email_normalized = '${OWNER_EMAIL}';
        WITH o AS (SELECT m.organization_id, m.id AS member_id, a.id AS account_id
                   FROM member m JOIN omni_channel_account a ON a.organization_id = m.organization_id AND a.external_account_uid = 'crm-smoke'
                   WHERE m.email_normalized = '${OWNER_EMAIL}'),
             v(n, name) AS (VALUES ${values}),
             c AS (INSERT INTO omni_contact (organization_id, id, display_name, phone, birth_day, birth_month, last_message_at)
                   SELECT o.organization_id, gen_random_uuid(), v.name, CASE WHEN v.n % 5 = 0 THEN NULL ELSE '09000000' || lpad(v.n::text, 2, '0') END,
                          CASE WHEN v.n % 3 = 0 THEN v.n ELSE 0 END, CASE WHEN v.n % 3 = 0 THEN 4 ELSE 0 END, now() - make_interval(days => v.n::int)
                   FROM o, v
                   RETURNING organization_id, id, display_name, last_message_at),
             t AS (INSERT INTO omni_conversation (organization_id, id, channel_account_id, contact_id, provider_thread_id, state, last_message_at, assignee_member_ids)
                   SELECT c.organization_id, gen_random_uuid(), o.account_id, c.id, 'crm-book-' || v.n, 1, c.last_message_at,
                          CASE WHEN v.n % 2 = 0 THEN ARRAY[o.member_id] ELSE ARRAY[]::uuid[] END
                   FROM c JOIN o ON o.organization_id = c.organization_id JOIN v ON v.name = c.display_name
                   RETURNING organization_id, id, contact_id, provider_thread_id),
             g AS (INSERT INTO omni_conversation_tag (organization_id, conversation_id, tag_id)
                   SELECT t.organization_id, t.id, g.id FROM t JOIN omni_tag g ON g.organization_id = t.organization_id AND g.name = 'Sổ khách thử'
                   WHERE t.provider_thread_id LIKE '%4')
        INSERT INTO omni_deal (organization_id, id, contact_id, stage_id, channel_account_id, outcome, opened_at, changed_at, closed_at)
        SELECT c.organization_id, gen_random_uuid(), c.id, s.id, o.account_id, 1, now() - interval '40 days', now(), now() - make_interval(days => v.n::int)
        FROM c JOIN o ON o.organization_id = c.organization_id JOIN v ON v.name = c.display_name
        CROSS JOIN LATERAL generate_series(1, CASE WHEN v.n % 4 = 1 THEN 2 ELSE 1 END)
        JOIN LATERAL (SELECT s.id FROM omni_deal_stage s WHERE s.organization_id = c.organization_id AND NOT s.archived AND ${OF_FIRST_PIPELINE} ORDER BY s.sort_order LIMIT 1) s ON true
        WHERE v.n % 4 IN (1, 2)`);
}

function removeBookTag(pg) {
    psql(pg, 'nx_admin_smoke', `
        DELETE FROM omni_conversation_tag WHERE tag_id IN (SELECT id FROM omni_tag WHERE name = 'Sổ khách thử');
        DELETE FROM omni_tag WHERE name = 'Sổ khách thử'`);
}

async function openBook(page) {
    await page.click('nav a[href="customers"]:visible');
    await page.click('#crm-view-book');
    await page.waitForSelector('#book-table tbody tr', { timeout: 30000 });
}

async function bookFlow(page, pg) {
    seedBook(pg);
    const names = () => page.locator('#book-table tbody td.cell-name a').allInnerTexts();
    const shows = count => page.waitForFunction(n => document.querySelectorAll('#book-table tbody tr').length === n
        && document.querySelector('#book-table').getAttribute('aria-busy') === 'false', count, { timeout: 15000 });
    const known = () => Number(psqlScalar(pg, 'nx_admin_smoke', "SELECT count(*) FROM omni_contact WHERE display_name LIKE 'Zyx %'"));

    await openBook(page);
    await shows(known());
    check('the book lists every customer and says how many', (await page.locator('#book-count').innerText()).includes(String(known())));
    check('the view of all customers is in the address', page.url().endsWith('/customers?view=all'), page.url());
    check('the book shows no amount and no whole phone number', !(await page.locator('#book-table').innerText()).includes('₫')
        && !(await page.locator('#book-table').innerText()).includes('0900000001'));

    await page.fill('#book-search', 'Zyx Đặng');
    await shows(1);
    check('the search finds the customer, and its text is not in the address', (await names())[0].startsWith('Zyx Đặng') && page.url().endsWith('/customers?view=all'), page.url());
    await page.fill('#book-search', '');
    await shows(known());

    await page.click('#book-filter');
    await page.selectOption('#book-bought', 'Bought');
    const bought = Number(psqlScalar(pg, 'nx_admin_smoke', 'SELECT count(DISTINCT contact_id) FROM omni_deal WHERE outcome = 1'));
    await shows(bought);
    check('a filter narrows the book, is counted and is in the address', (await page.locator('#book-filter-count').innerText()).trim() === '1' && page.url().includes('bought=yes'), page.url());
    await closePanel(page);

    await page.click('#book-sort-Name');
    await page.waitForSelector('th[aria-sort="ascending"] #book-sort-Name', { timeout: 15000 });
    await shows(bought);
    check('a head orders the book and says which way', (await names())[0] === 'Zyx An' && page.url().includes('order=name'), (await names())[0]);
    await page.click('#book-filter-chips-clear');
    await shows(known());

    await page.click('#book-add');
    await page.fill('#book-add-name', 'Zyx Thêm Tay');
    await page.fill('#book-add-phone', '0900000777');
    await page.click('#book-add-more');
    await page.fill('#book-add-email', 'zyx.hand@example.com');
    await page.click('#book-add-save');
    await page.waitForSelector('#record-email:has-text("zyx.hand@example.com")', { timeout: 30000 });
    const added = () => psqlScalar(pg, 'nx_admin_smoke', "SELECT birth_day || '/' || birth_month || '/' || birth_year FROM omni_contact WHERE display_name = 'Zyx Thêm Tay'");
    check('a customer is added by hand and their record opens', added() === '0/0/0' && page.url().includes('/customers/'), added());

    await openBook(page);
    await page.click('#book-add');
    await page.fill('#book-add-name', 'Zyx Trùng Số');
    await page.fill('#book-add-phone', '0900000001');
    await page.click('#book-add-save');
    await page.waitForSelector('#book-add-holder', { timeout: 15000 });
    check('a number in use is said, with a link to its customer', psqlScalar(pg, 'nx_admin_smoke', "SELECT count(*) FROM omni_contact WHERE display_name = 'Zyx Trùng Số'") === '0');
    await page.click('#book-add-form [data-dialog-cancel]');
    await closed(page);

    await page.locator('#book-table a:text-is("Zyx Thêm Tay")').click();
    await page.click('#record-details-edit', { timeout: 30000 });
    await page.fill('#record-details-day', '5');
    await page.fill('#record-details-month', '9');
    await page.click('#record-details-save');
    await page.waitForSelector('#record-birthday', { timeout: 15000 });
    check('a birthday is kept without a year', (await page.locator('#record-birthday').innerText()).trim() === '05/09' && added() === '5/9/0', added());
    await page.reload();
    await page.waitForSelector('#record-birthday', { timeout: 60000 });
    check('a reload of the record keeps the birthday', (await page.locator('#record-birthday').innerText()).trim() === '05/09');

    await openBook(page);
    await page.click('#book-sort-Name');
    await page.waitForSelector('th[aria-sort="ascending"] #book-sort-Name', { timeout: 15000 });
    await page.reload();
    await page.waitForSelector('#book-table tbody tr', { timeout: 60000 });
    check('a reload keeps the view and its order', (await page.locator('th[aria-sort="ascending"] #book-sort-Name').count()) === 1
        && (await names())[0] === 'Zyx An', page.url());

    await bookFileFlow(page, pg);
}

// Customers from a file and as a file (prompt 706). One line is fine twice, one number is in use, one has no name and
// one repeats a number of the file.
const BOOK_FILE = 'Tên khách,Số điện thoại\r\nZyx Tệp Một,0900 000 881\r\nZyx Tệp Hai,0900000882\r\n'
    + ',0900000883\r\nZyx Tệp Trùng,0900000001\r\nZyx Tệp Lặp,0900000881\r\n';

async function chooseBookFile(page, content) {
    await openRowMenu(page.locator('.page-header__actions'));
    await page.click('#book-import');
    await page.setInputFiles('#book-import-file', { name: 'khach.csv', mimeType: 'text/csv', buffer: Buffer.from(content, 'utf8') });
    await page.waitForSelector('#book-import-summary', { timeout: 30000 });
}

async function savedText(page, button) {
    const download = page.waitForEvent('download');
    await page.click(button);
    return readFileSync(await (await download).path(), 'utf8');
}

async function bookFileFlow(page, pg) {
    const fromFile = () => psqlScalar(pg, 'nx_admin_smoke', "SELECT string_agg(display_name || ' ' || phone, ', ' ORDER BY display_name) FROM omni_contact WHERE display_name LIKE 'Zyx Tệp %'");

    await openBook(page);
    await chooseBookFile(page, BOOK_FILE);
    const summary = await page.locator('#book-import-summary').innerText();
    const problems = await page.locator('#book-import-problems tbody').innerText();
    check('a file is previewed: what will be added and each problem, with nothing written', summary.includes('Sẽ thêm 3 khách')
        && problems.includes('Thiếu tên khách') && problems.includes('Trùng số với dòng 2') && fromFile() === '', `${summary} / ${problems}`);
    await page.click('#book-import-confirm');
    await page.waitForSelector('#book-import-result', { timeout: 30000 });
    const result = await page.locator('#book-import-result').innerText();
    check('the good lines are added and a number in use is not', result.includes('Đã thêm 2 khách') && result.includes('Bỏ qua 3 dòng')
        && fromFile() === 'Zyx Tệp Hai 0900000882, Zyx Tệp Một 0900000881', `${result} / ${fromFile()}`);
    const skipped = await savedText(page, '#book-import-skipped');
    check('the skipped lines are saved with why', skipped.includes('"Zyx Tệp Trùng","0900 000 001"') && skipped.includes('Số đã có khách khác')
        && !skipped.includes('Zyx Tệp Một'), skipped);
    await page.click('#book-import-close');
    await closed(page);

    await page.click('#book-filter');
    await page.selectOption('#book-bought', 'Bought');
    const bought = Number(psqlScalar(pg, 'nx_admin_smoke', 'SELECT count(DISTINCT contact_id) FROM omni_deal WHERE outcome = 1'));
    await page.waitForFunction(n => document.querySelectorAll('#book-table tbody tr').length === n
        && document.querySelector('#book-table').getAttribute('aria-busy') === 'false', bought, { timeout: 15000 });
    await closePanel(page);
    await openRowMenu(page.locator('.page-header__actions'));
    await page.click('#book-export');
    await page.waitForSelector('#book-export-warning');
    const saved = await savedText(page, '#book-export-confirm');
    const rows = saved.trim().split('\r\n');
    check('a filtered list is saved with whole numbers and no amount', rows.length === bought + 1 && saved.includes('"Zyx An","0900 000 001"')
        && !saved.includes('Zyx Tệp') && !saved.includes('₫'), saved);
    const audit = psqlScalar(pg, 'nx_admin_smoke', 'SELECT string_agg(detail_json::text, \' \' ORDER BY action) FROM audit_log WHERE action IN (78, 79)');
    check('the audit log holds how many and which filters, and no name or number', audit.includes('bought') && !audit.includes('Zyx')
        && !audit.includes('0900'), audit);
    await page.click('#book-filter-chips-clear');
}

async function bookShots(browser, base, watch) {
    const dir = process.env.NX_SMOKE_SHOTS;
    if (!dir) { return; }
    mkdirSync(dir, { recursive: true });
    for (const colorScheme of ['light', 'dark']) {
        for (const width of [1440, 360]) {
            const context = await browser.newContext({ locale: 'vi-VN', colorScheme, viewport: { width, height: 800 }, deviceScaleFactor: 2 });
            const page = await context.newPage();
            watch(page);
            await signIn(page, base);
            await page.waitForSelector('#overview-verdict', { timeout: 60000 });
            const shoot = async (name, fullPage) => {
                await page.waitForSelector('.state--loading', { state: 'detached', timeout: 30000 });
                await sleep(600);
                check(`book ${name} ${colorScheme} ${width}px has no horizontal overflow`,
                    await page.evaluate(() => document.documentElement.scrollWidth <= window.innerWidth));
                await page.screenshot({ path: join(dir, `book-${name}-${colorScheme}-${width}.png`), fullPage });
            };
            await page.goto(`${base}/customers?view=all`);
            await page.waitForSelector('#book-table tbody tr', { timeout: 60000 });
            await shoot('table', width !== 360);
            await page.click('#book-filter');
            await page.waitForSelector('#book-tags');
            await shoot('filters', false);
            await page.click('#book-filter');
            await page.click('#book-add');
            await page.click('#book-add-more');
            await page.waitForSelector('#book-add-gender');
            await shoot('add', false);
            await page.click('#book-add-form [data-dialog-cancel]');
            await closed(page);
            await chooseBookFile(page, `Tên khách,Số điện thoại\r\nZyx Nhập ${colorScheme} ${width},\r\n,0900000883\r\nZyx Tệp Trùng,0900000001\r\n`
                + 'Zyx Tệp Sai,12345\r\n');
            await shoot('import-preview', false);
            await page.click('#book-import-confirm');
            await page.waitForSelector('#book-import-result', { timeout: 30000 });
            await shoot('import-result', false);
            await page.click('#book-import-close');
            await closed(page);
            await openRowMenu(page.locator('.page-header__actions'));
            await page.click('#book-export');
            await page.waitForSelector('#book-export-warning');
            await shoot('export-confirm', false);
            await page.click('#book-export-cancel');
            await closed(page);
            await page.locator('#book-table a:text-is("Zyx Thêm Tay")').click();
            await page.waitForSelector('#record-birthday');
            await shoot('record', width !== 360);
            await context.close();
        }
    }
}

// The book on a phone and on a small laptop (prompt 735): customers are at sight without scrolling, and the table never
// scrolls inside its own box.
async function bookFitsFlow(page) {
    await openBook(page);
    const boxes = () => page.locator('#book-table tbody tr').evaluateAll(rows => rows.map(row => {
        const box = row.getBoundingClientRect();
        return { top: box.top, bottom: box.bottom, height: box.height };
    }));
    // The notice of a channel account that needs attention is about the run's earlier steps, not about the book.
    const settle = async (width, height) => {
        await page.setViewportSize({ width, height });
        await page.evaluate(() => { document.getElementById('relogin-notice')?.remove(); window.scrollTo(0, 0); });
        await sleep(300);
    };

    await settle(360, 640);
    const fold = await page.evaluate(() => Math.min(window.innerHeight,
        ...[...document.querySelectorAll('.areas')].map(bar => bar.getBoundingClientRect()).filter(bar => bar.top > window.innerHeight / 2).map(bar => bar.top)));
    const shown = (await boxes()).filter(row => row.bottom <= fold);
    check('at 360x640 the book shows at least three customers', shown.length >= 3, JSON.stringify((await boxes()).slice(0, 3)));

    await settle(390, 844);
    const first = (await boxes())[0];
    check('at 390x844 the first customer starts above 320 px', first.top < 320, JSON.stringify(first));

    for (const width of [1093, 1280, 1366]) {
        await settle(width, 768);
        const inside = await page.locator('#book-table').evaluate(table => ({ need: table.parentElement.scrollWidth, has: table.parentElement.clientWidth }));
        check(`at ${width} px the book does not scroll inside`, inside.need <= inside.has, JSON.stringify(inside));
    }
    await page.setViewportSize({ width: 1280, height: 800 });
}

async function crmShots(browser, base, watch) {
    const dir = process.env.NX_SMOKE_SHOTS;
    if (!dir) { return; }
    mkdirSync(dir, { recursive: true });
    for (const colorScheme of ['light', 'dark']) {
        for (const width of [1440, 360]) {
            const context = await browser.newContext({ locale: 'vi-VN', colorScheme, viewport: { width, height: 800 }, deviceScaleFactor: 2 });
            const page = await context.newPage();
            watch(page);
            await signIn(page, base);
            await page.waitForSelector('#overview-verdict', { timeout: 60000 });
            const shoot = async name => {
                await page.waitForSelector('.state--loading', { state: 'detached', timeout: 30000 });
                await sleep(600);
                check(`crm ${name} ${colorScheme} ${width}px has no horizontal overflow`,
                    await page.evaluate(() => document.documentElement.scrollWidth <= window.innerWidth));
                await page.screenshot({ path: join(dir, `crm-${name}-${colorScheme}-${width}.png`), fullPage: width !== 360 });
            };
            await page.goto(`${base}/customers`);
            await page.waitForSelector('#crm-board', { timeout: 60000 });
            await shoot('board');
            await page.click('#crm-view-book');
            await page.waitForSelector('#book-table tbody tr');
            await shoot('all');
            await page.locator('#book-table a:text-is("Zyx Lan")').click();
            await page.waitForSelector('#record-name');
            await shoot('record');
            await page.goto(`${base}/tasks`);
            await page.waitForSelector('#tasks-table', { timeout: 60000 });
            await shoot('tasks');
            await page.goto(`${base}/deal-stages`);
            await page.waitForSelector('#pipeline-tabs', { timeout: 60000 });
            await shoot('pipelines');
            await page.click(`#pipeline-tabs button:has-text("${SECOND_PIPELINE}")`);
            await openRowMenu(page.locator('#pipeline-head'));
            await page.click('#pipeline-head .act-pipeline-edit');
            await page.check('#pipeline-members');
            await page.click('#pipeline-member');
            await page.locator('.person-results button').first().click();
            await page.locator('#pipeline-chosen li').first().waitFor({ timeout: 15000 });
            await shoot('pipeline-members');
            await page.click('#pipeline-cancel');
            await closed(page);
            await page.goto(`${base}/customers`);
            await page.waitForSelector('#crm-board .crm-card', { state: 'attached', timeout: 60000 });
            const advise = page.locator('.board-steps button:has-text("Tư vấn")');
            if (await advise.isVisible()) { await advise.click(); }
            const open = page.locator('#crm-board .crm-card:has(.crm-card__name:text-is("Zyx Lan"))');
            await openRowMenu(open);
            await open.locator('.act-won').click();
            await page.waitForSelector('#close-amount');
            await shoot('closing');
            await page.click('#close-cancel');
            await closed(page);
            if (width === 360) {
                await page.click('#crm-chip-Lost');
                await shoot('board-closed');
            }
            await context.close();
        }
    }
}

// Several pipelines (prompt 711): a second one is made, given out, made the default and given back, and deals move and
// close from the board. The database says what the server holds.
async function pipelineFlow(page, pg) {
    const read = sql => psqlScalar(pg, 'nx_admin_smoke', sql);
    const settled = async (sql, want) => {
        for (let attempt = 0; attempt < 75 && read(sql) !== want; attempt++) { await sleep(200); }
        return read(sql);
    };
    const second = `FROM omni_deal_pipeline WHERE name = '${SECOND_PIPELINE}'`;
    const pipelineAction = async (name, act) => {
        const tab = page.locator(`#pipeline-tabs button:has-text("${name}")`);
        await tab.click();
        await page.waitForSelector(`#stages-of:has-text("${name}")`, { timeout: 15000 });
        await openRowMenu(page.locator('#pipeline-head'));
        await page.click(`#pipeline-head ${act}`);
    };
    const card = name => page.locator(`#crm-board .crm-card:has(.crm-card__name:text-is("${name}"))`);
    const closing = outcome => page.locator(`#crm-board .board__col[data-outcome="${outcome}"]`);
    const dealOf = (name, what) => `SELECT ${what} FROM omni_deal d JOIN omni_contact c
        ON c.organization_id = d.organization_id AND c.id = d.contact_id WHERE c.display_name = '${name}'`;
    const pipelineOf = name => dealOf(name, `(SELECT p.name FROM omni_deal_stage s JOIN omni_deal_pipeline p
        ON p.organization_id = s.organization_id AND (s.pipeline_id = p.id OR (s.pipeline_id IS NULL AND p.is_first))
        WHERE s.organization_id = d.organization_id AND s.id = d.stage_id)`);

    await page.click('nav a[href="deal-stages"]:visible');
    await page.waitForSelector('#stages-of:has-text("Bán hàng")', { timeout: 30000 });
    check('one pipeline opens on its steps, without tabs', (await page.locator('#pipeline-tabs').count()) === 0);
    await page.click('#pipelines-new');
    await page.fill('#pipeline-name', SECOND_PIPELINE);
    await page.click('#pipeline-save');
    await closed(page);
    await page.waitForSelector(`#stages-of:has-text("${SECOND_PIPELINE}")`, { timeout: 30000 });
    check('a second pipeline is made and opened at once', page.url().includes('deal-stages?pipeline='), page.url());
    await page.click('#deal-stages-new');
    await page.fill('#stage-name', 'Gọi lại');
    await page.click('#stage-save');
    await closed(page);
    await page.locator('#deal-stages-table td.stage-name:text-is("Gọi lại")').waitFor({ timeout: 15000 });
    check('a step is added to the chosen pipeline, not the first', read(`SELECT p.name FROM omni_deal_stage s JOIN omni_deal_pipeline p
        ON p.organization_id = s.organization_id AND p.id = s.pipeline_id WHERE s.name = 'Gọi lại'`) === SECOND_PIPELINE);

    await pipelineAction(SECOND_PIPELINE, '.act-pipeline-edit');
    await page.check('#pipeline-members');
    await page.click('#pipeline-member');
    await page.locator('.person-results button').first().click();
    await page.locator('#pipeline-chosen li').first().waitFor({ timeout: 15000 });
    await page.click('#pipeline-save');
    await closed(page);
    const members = 'SELECT count(*) FROM omni_deal_pipeline_member';
    check('a pipeline is given to one chosen member', await settled(members, '1') === '1'
        && read(`SELECT for_everybody ${second}`) === 'f');
    await pipelineAction(SECOND_PIPELINE, '.act-pipeline-edit');
    await page.check('#pipeline-everybody');
    await page.click('#pipeline-save');
    await closed(page);
    check('and then to everybody', await settled(`SELECT for_everybody ${second}`, 't') === 't');

    await pipelineAction(SECOND_PIPELINE, '.act-pipeline-default');
    check('it becomes the default', await settled(`SELECT is_default ${second}`, 't') === 't');
    await pipelineAction('Bán hàng', '.act-pipeline-default');
    check('and gives the default back', await settled(`SELECT is_default ${second}`, 'f') === 'f'
        && read("SELECT name FROM omni_deal_pipeline WHERE is_default") === 'Bán hàng');

    await page.setViewportSize({ width: 360, height: 800 });
    check('at 360 px the pipelines page does not scroll sideways',
        await page.evaluate(() => document.documentElement.scrollWidth <= window.innerWidth));
    await page.setViewportSize({ width: 1280, height: 800 });

    await page.click('nav a[href="customers"]:visible');
    await card('Zyx Minh').waitFor({ timeout: 30000 });
    await openRowMenu(card('Zyx Minh'));
    await card('Zyx Minh').locator('.act-move-pipeline').click();
    await page.click('#move-pipeline-confirm');
    await closed(page);
    await card('Zyx Minh').waitFor({ state: 'detached', timeout: 15000 });
    check('a customer moves to the second pipeline by the card', await settled(pipelineOf('Zyx Minh'), SECOND_PIPELINE) === SECOND_PIPELINE);

    // Its task is listed beside those of the first pipeline, and finished there.
    await pageLink(page, 'tasks').click();
    const task = page.locator('tr.tasks__row:has(.task-row__name:text-is("Zyx Minh"))');
    await task.locator('.act-done').click({ timeout: 30000 });
    await task.waitFor({ state: 'detached', timeout: 15000 });
    check('the task of a customer of the second pipeline is finished on the tasks page', await settled(`SELECT count(*) FROM omni_follow_up f
        JOIN omni_contact c ON c.organization_id = f.organization_id AND c.id = f.contact_id
        WHERE c.display_name = 'Zyx Minh' AND f.done_at IS NULL AND f.cancelled_at IS NULL`, '0') === '0'
        && read(`SELECT count(*) FROM omni_follow_up f JOIN omni_contact c ON c.organization_id = f.organization_id AND c.id = f.contact_id
            WHERE c.display_name = 'Zyx Minh' AND f.done_at IS NOT NULL`) === '1');

    // Wide enough for the five columns side by side: a drag does not scroll the board.
    await page.setViewportSize({ width: 1920, height: 900 });
    await page.click('nav a[href="customers"]:visible');
    await card('Zyx Sang').waitFor({ timeout: 30000 });
    await card('Zyx Sang').dragTo(closing('Won'));
    await page.waitForSelector('#close-amount', { timeout: 15000 });
    await page.click('#close-cancel');
    await closed(page);
    await sleep(1000);
    check('a drop on "Có đơn" that is cancelled writes nothing', read(dealOf('Zyx Sang', 'd.outcome')) === '0'
        && (await card('Zyx Sang').count()) === 1);
    await card('Zyx Sang').dragTo(closing('Won'));
    await page.fill('#close-amount', '1700000');
    await page.click('#close-confirm');
    await closed(page);
    await closing('Won').locator('.crm-card__name:text-is("Zyx Sang")').waitFor({ timeout: 15000 });
    check('"Có đơn" keeps the outcome and the amount', read(dealOf('Zyx Sang', "d.outcome || ' ' || d.amount")) === '1 1700000');

    await card('Zyx Tú').dragTo(closing('Lost'));
    await page.waitForSelector('#close-reason-Price', { timeout: 15000 });
    await page.click('#close-cancel');
    await closed(page);
    await sleep(1000);
    check('a drop on "Không mua" that is cancelled writes nothing', read(dealOf('Zyx Tú', 'd.outcome')) === '0');
    await card('Zyx Tú').dragTo(closing('Lost'));
    await page.check('#close-reason-Price');
    await page.click('#close-confirm');
    await closed(page);
    await closing('Lost').locator('.crm-card__name:text-is("Zyx Tú")').waitFor({ timeout: 15000 });
    check('"Không mua" keeps the outcome and the reason', read(dealOf('Zyx Tú', "d.outcome || ' ' || d.lost_reason")) === '2 1');
    await page.setViewportSize({ width: 1280, height: 800 });
}

// After the pictures: the second pipeline is archived, and its open deal moves.
async function archivePipelineFlow(page, pg) {
    const read = sql => psqlScalar(pg, 'nx_admin_smoke', sql);
    await page.click('nav a[href="deal-stages"]:visible');
    await page.click(`#pipeline-tabs button:has-text("${SECOND_PIPELINE}")`, { timeout: 30000 });
    await page.waitForSelector(`#stages-of:has-text("${SECOND_PIPELINE}")`, { timeout: 15000 });
    await openRowMenu(page.locator('#pipeline-head'));
    await page.click('#pipeline-head .act-pipeline-archive');
    await page.click('#pipeline-archive-confirm');
    await page.waitForSelector('#pipeline-move-to', { timeout: 15000 });
    check('a pipeline with an open deal asks where to move it', read(`SELECT archived FROM omni_deal_pipeline WHERE name = '${SECOND_PIPELINE}'`) === 'f');
    await page.selectOption('#pipeline-move-to', { label: 'Bán hàng' });
    await page.selectOption('#pipeline-move-step', { label: 'Tư vấn' });
    await page.click('#pipeline-archive-confirm');
    await closed(page);
    await page.locator(`#pipelines-archived-table tbody tr:has-text("${SECOND_PIPELINE}")`).waitFor({ state: 'attached', timeout: 15000 });
    check('it is archived and the deal stands on the chosen step', read(`SELECT s.name FROM omni_deal d
        JOIN omni_deal_stage s ON s.organization_id = d.organization_id AND s.id = d.stage_id
        JOIN omni_contact c ON c.organization_id = d.organization_id AND c.id = d.contact_id WHERE c.display_name = 'Zyx Minh'`) === 'Tư vấn');
}

async function crmFlow(browser, page, pg, base, watch) {
    seedCustomers(pg);
    const logged = [];
    const listen = message => logged.push(message.text());
    page.on('console', listen);
    const column = name => page.locator(`#crm-board .board__col:has(.board__name:text-is("${name}"))`);
    const card = name => page.locator(`#crm-board .crm-card:has(.crm-card__name:text-is("${name}"))`);
    const stepOf = name => psqlScalar(pg, 'nx_admin_smoke', `
        SELECT s.name FROM omni_deal d JOIN omni_deal_stage s ON s.organization_id = d.organization_id AND s.id = d.stage_id
        JOIN omni_contact c ON c.organization_id = d.organization_id AND c.id = d.contact_id WHERE c.display_name = '${name}'`);
    const openTasks = name => psqlScalar(pg, 'nx_admin_smoke', `
        SELECT count(*) FROM omni_follow_up f JOIN omni_contact c ON c.organization_id = f.organization_id AND c.id = f.contact_id
        WHERE c.display_name = '${name}' AND f.done_at IS NULL AND f.cancelled_at IS NULL`);

    await page.click('nav a[href="customers"]:visible');
    await column('Mới').locator('.crm-card').waitFor({ timeout: 30000 });
    check('the board has a column for each step in use and the two outcomes', (await page.locator('#crm-board .board__col').count()) === 5);
    check('a card shows no amount and no phone number', !(await card('Zyx Lan').innerText()).includes('₫')
        && !(await page.locator('#crm-board').innerText()).includes(CRM_PHONE));

    const middles = await page.locator('.toolbar__quick .segmented, #crm-more-filters')
        .evaluateAll(items => items.map(item => { const box = item.getBoundingClientRect(); return box.top + box.height / 2; }));
    check('the filters stand on one line, centred on each other', middles.length === 2 && Math.max(...middles) - Math.min(...middles) <= 1.5, middles.join());

    await page.fill('#book-search', 'Zyx Lan');
    await page.waitForSelector('#book-table a:text-is("Zyx Lan")', { timeout: 30000 });
    check('a search typed on the board shows the hits as the list, and its words stay out of the address',
        (await page.locator('#crm-board').count()) === 0 && page.url().endsWith('/customers'), page.url());
    await page.fill('#book-search', '');
    await column('Mới').locator('.crm-card').waitFor({ timeout: 15000 });
    check('clearing the search brings the board back, with the focus still in the field',
        await page.locator('#book-search').evaluate(input => input === document.activeElement));

    await openRowMenu(card('Zyx Lan'));
    await card('Zyx Lan').locator('.act-move:has-text("Tư vấn")').click();
    await column('Tư vấn').locator('.crm-card__name:text-is("Zyx Lan")').waitFor({ timeout: 15000 });
    await page.waitForFunction(() => document.activeElement?.classList.contains('crm-card__name'), null, { timeout: 15000 });
    check('a card moves through its menu and keeps the focus', stepOf('Zyx Lan') === 'Tư vấn');

    await card('Zyx Minh').dragTo(column('Báo giá'));
    await column('Báo giá').locator('.crm-card__name:text-is("Zyx Minh")').waitFor({ timeout: 15000 });
    for (let attempt = 0; attempt < 50 && stepOf('Zyx Minh') !== 'Báo giá'; attempt++) { await sleep(200); }
    check('a card moves by dragging, and the server holds the step', stepOf('Zyx Minh') === 'Báo giá');

    await page.click('#crm-filter-Overdue');
    await column('Tư vấn').locator('.crm-card__name:text-is("Zyx Lan")').waitFor({ timeout: 15000 });
    await page.waitForFunction(() => location.search === '?filter=overdue');
    await page.reload();
    await page.waitForSelector('#crm-filter-Overdue[aria-pressed="true"]', { timeout: 60000 });
    await column('Tư vấn').locator('.crm-card').waitFor({ timeout: 30000 });
    check('a reload keeps the filter and its cards', (await page.locator('#crm-board .crm-card').count()) === 1);
    await page.click('#crm-filter-All');

    await card('Zyx Lan').locator('.crm-card__name').click();
    await page.waitForSelector('#record-task-done', { timeout: 30000 });
    check('the record shows no amount at sight', !(await page.locator('main').innerText()).includes('₫'));
    check('the record masks the phone number', (await page.locator('#record-phone').innerText()).trim() === '09•• ••• 123');
    await page.click('#record-show-phone');
    check('the number is shown when asked for', (await page.locator('#record-phone').innerText()).trim() === CRM_PHONE);
    await page.locator('#record-steps button:has-text("Báo giá")').press('Enter');
    await page.waitForSelector('#record-steps button[aria-current="step"]:has-text("Báo giá")', { timeout: 15000 });
    for (let attempt = 0; attempt < 50 && stepOf('Zyx Lan') !== 'Báo giá'; attempt++) { await sleep(200); }
    check('a step is pressed on the line of the record, which keeps the focus', stepOf('Zyx Lan') === 'Báo giá'
        && await page.evaluate(() => document.activeElement?.getAttribute('aria-current') === 'step'));
    await page.locator('#record-steps button:has-text("Tư vấn")').click();
    await page.waitForSelector('#record-steps button[aria-current="step"]:has-text("Tư vấn")', { timeout: 15000 });
    await page.click('#record-task-done');
    await page.waitForSelector('#record-task-new', { timeout: 30000 });
    check('a task is finished from the record', openTasks('Zyx Lan') === '0');
    await page.click('#record-task-new');
    await page.fill('#task-note', 'zyx-note hẹn mới');
    await page.click('#task-save');
    await closed(page);
    await page.waitForSelector('#record-task', { timeout: 30000 });
    check('a task is added from the record', openTasks('Zyx Lan') === '1');

    await pageLink(page, 'tasks').click();
    const taskRow = page.locator('tr.tasks__row:has(.task-row__name:text-is("Zyx Lan"))');
    await taskRow.waitFor({ timeout: 30000 });
    await taskRow.locator('.act-done').click();
    await taskRow.waitFor({ state: 'detached', timeout: 15000 });
    check('a task is finished from the list of tasks', openTasks('Zyx Lan') === '0');

    await pipelineFlow(page, pg);

    await page.setViewportSize({ width: 360, height: 800 });
    await page.click('nav a[href="customers"]:visible');
    await page.waitForSelector('#crm-board .crm-card', { state: 'attached', timeout: 30000 });
    check('at 360 px one step shows at a time', (await page.locator('#crm-board .board__col:visible').count()) === 1
        && (await page.locator('.board-steps').isVisible()));
    check('at 360 px the board has no step select', !(await page.locator('#crm-step').isVisible()));
    await page.click('#crm-more-filters');
    await page.locator('#crm-filter-All-panel').waitFor();
    check('at 360 px the choices of the bar are in "Lọc"', await page.locator('#crm-filter-All-panel').isVisible()
        && !(await page.locator('#crm-filter-All').isVisible()));
    await closePanel(page);
    await page.click('.board-steps button:has-text("Báo giá")');
    check('at 360 px the step is chosen above the board', (await column('Báo giá').isVisible()) && !(await column('Mới').isVisible()));
    check('at 360 px the customers page does not scroll sideways', await page.evaluate(() => document.documentElement.scrollWidth <= window.innerWidth));
    await page.setViewportSize({ width: 1280, height: 800 });

    await bookFlow(page, pg);
    await bookFitsFlow(page);
    check('no customer data in any browser store, the title or the address', (await customerFound(page)).length === 0,
        (await customerFound(page)).join('; '));
    page.off('console', listen);
    check('no customer data on the console', !logged.some(text => CRM_SECRETS.some(secret => text.includes(secret))));
    await crmShots(browser, base, watch);
    await bookShots(browser, base, watch);
    removeBookTag(pg);

    seedReader(pg);
    const context = await browser.newContext({ locale: 'vi-VN' });
    const reader = await context.newPage();
    watch(reader);
    await reader.goto(`${base}/login`);
    await reader.waitForSelector('#login-submit', { timeout: 60000 });
    if (await reader.locator('#login-organization').count()) { await reader.fill('#login-organization', ORGANIZATION); }
    await reader.fill('#login-email', 'reader@acme.test');
    await reader.fill('#login-password', OWNER_PASSWORD);
    await reader.click('#login-submit');
    await reader.waitForSelector('#pn-accept, .strip', { timeout: 60000 });
    if (await reader.locator('#pn-accept').count()) {
        await reader.check('#pn-accept');
        await reader.click('#pn-continue');
    }
    await reader.locator('.strip a[href="customers"]').click();
    await reader.waitForSelector('#crm-board .crm-card', { timeout: 60000 });
    check('a member who only reads conversations reaches the customers', reader.url().endsWith('/customers'), reader.url());
    const offered = await reader.locator('.strip a').evaluateAll(links => links.map(a => a.getAttribute('href')));
    check('a member who only reads conversations is offered the CRM pages only', offered.join() === 'customers,tasks', offered.join());
    for (const width of [1280, 390]) {
        await reader.setViewportSize({ width, height: 800 });
        await sleep(200);
        check(`${width}px: a member with one area gets the strip alone, no rail and no bottom bar`,
            (await reader.locator('.areas, .shell--tabbed').count()) === 0 && await reader.locator('.strip a').first().isVisible());
    }
    await reader.setViewportSize({ width: 1280, height: 800 });
    check('a reader can move nothing', (await reader.locator('#crm-board .crm-card[draggable="true"], #crm-board .act-move, #crm-board .act-won').count()) === 0);
    check('a reader chooses a pipeline and sees both closing columns', (await reader.locator('#crm-pipeline').count()) === 1
        && (await reader.locator('#crm-board .board__col--closed').count()) === 2);
    await reader.locator('#crm-board .crm-card__name').first().click();
    await reader.waitForSelector('#record-name', { timeout: 30000 });
    check('a reader changes nothing on a record', (await reader.locator('main button:not(#record-show-phone):not(#record-show-amount):not(.act-amount):not(.fold__toggle):not(.act-fold-all):not(.act-more), main select').count()) === 0);
    check('a reader leaves no customer data in the browser', (await customerFound(reader)).length === 0);
    await context.close();

    await archivePipelineFlow(page, pg);
    removeCustomers(pg);
    await openAccounts(page);
    await page.waitForSelector('#people-table');
}

// Administration of chat rooms (prompt 524). The portal creates no room, so the rooms are written through the database.
async function roomsFlow(page, pg) {
    const dir = process.env.NX_SMOKE_SHOTS;
    const row = name => page.locator(`#rooms-table tbody tr:has(td.cell-name:has-text("${name}"))`);
    const memberRow = name => page.locator(`#room-members tbody tr:has(td.cell-name:text-is("${name}"))`);
    const shoot = async name => {
        if (!dir) { return; }
        mkdirSync(dir, { recursive: true });
        // Toasts of earlier steps would cover what the shot is for.
        for (const button of await page.locator('.toast button').all()) { await button.click().catch(() => {}); }
        const before = page.viewportSize();
        for (const scheme of ['light', 'dark']) {
            for (const width of [1280, 400]) {
                await page.emulateMedia({ colorScheme: scheme });
                await page.setViewportSize({ width, height: 900 });
                await sleep(300);
                check(`${name} ${scheme} ${width}px has no horizontal overflow`,
                    await page.evaluate(() => document.documentElement.scrollWidth <= window.innerWidth));
                await page.screenshot({ path: join(dir, `${name}-${scheme}-${width}.png`), fullPage: true });
            }
        }
        await page.emulateMedia({ colorScheme: null });
        await page.setViewportSize(before);
    };
    const confirm = async () => {
        await page.click('#room-confirm');
        await closed(page);
    };

    // Two people of its own: earlier steps leave their members locked or signed out.
    psql(pg, 'nx_admin_smoke', `
        INSERT INTO member (organization_id, id, display_name, email_normalized, organization_role, status, password_hash)
        SELECT organization_id, gen_random_uuid(), v.name, v.email, organization_role, 2, password_hash
        FROM member, (VALUES ('Cô Mai', 'mai@acme.test'), ('Nguyễn Văn An', 'an@acme.test')) AS v(name, email)
        WHERE email_normalized = 'smoke.member@acme.test'`);
    // Room kind 3 is a private channel; role 3 is an owner and 1 a member.
    psql(pg, 'nx_admin_smoke', `
        WITH m AS (SELECT organization_id, id FROM member WHERE email_normalized = 'mai@acme.test'),
             r AS (INSERT INTO room (organization_id, id, kind, name, created_by, member_count, managed_source)
                   SELECT m.organization_id, gen_random_uuid(), 3, v.name, m.id, 1, v.source FROM m,
                          (VALUES ('Lớp 10A - Phụ huynh', NULL), ('Tổ Toán', NULL), ('Lớp 11B', 'unit:smoke')) AS v(name, source)
                   RETURNING organization_id, id, name)
        INSERT INTO room_member (organization_id, room_id, member_id, role)
        SELECT r.organization_id, r.id, m.id, CASE WHEN r.name = 'Tổ Toán' THEN 1 ELSE 3 END FROM r, m`);

    // The strip shows the pages of the current area only: go to the organization first.
    await page.click('nav a[href="settings"]:visible');
    await pageLink(page, 'rooms').click();
    await row('Tổ Toán').waitFor({ timeout: 30000 });
    check('/rooms lists the channels with their owners', (await row('Lớp 10A - Phụ huynh').innerText()).includes('Cô Mai'));
    check('a channel without an owner says so', (await row('Tổ Toán').innerText()).includes('Chưa có'));

    await page.fill('#rooms-query', 'lop 10a');
    await page.click('#rooms-find');
    await row('Tổ Toán').waitFor({ state: 'detached', timeout: 15000 });
    // The rows go while the answer is on its way: wait for the one it should hold.
    await row('Lớp 10A').waitFor({ timeout: 15000 });
    check('search ignores accents', (await row('Lớp 10A').count()) === 1);
    await page.fill('#rooms-query', '');
    await page.click('#rooms-find');
    await row('Tổ Toán').waitFor({ timeout: 15000 });
    await page.click('#rooms-filter');
    await page.check('#rooms-no-owner');
    await row('Lớp 10A').waitFor({ state: 'detached', timeout: 15000 });
    await row('Tổ Toán').waitFor({ timeout: 15000 });
    check('the filter keeps only channels without an owner', (await row('Tổ Toán').count()) === 1);
    await page.uncheck('#rooms-no-owner');
    await row('Lớp 10A').waitFor({ timeout: 15000 });
    await closePanel(page);
    await shoot('rooms-list');

    await page.click('#rooms-sort-members');
    await page.waitForURL(url => url.search === '?sort=members&dir=desc', { timeout: 15000 });
    check('the channels are ordered by a column head, and the address says so', true);
    await page.click('#rooms-sort-name');
    await page.waitForURL(url => url.search === '', { timeout: 15000 });

    await row('Lớp 11B').locator('.act-open').click();
    await page.waitForSelector('#room-members tbody tr', { timeout: 15000 });
    check('an automatic group offers no change',
        (await page.locator('#room-managed').count()) === 1
        && (await page.locator('#room-close, #room-add, #room-members .btn').count()) === 0);
    await page.click('#rooms-back');

    await row('Lớp 10A').locator('.act-open').click();
    await memberRow('Cô Mai').waitFor({ timeout: 15000 });
    await page.fill('#room-add', OWNER_NAME);
    await page.locator(`.person-results button:has-text("${OWNER_NAME}")`).click();
    await page.waitForSelector('#room-pick-notice', { timeout: 15000 });
    check('adding yourself is refused in words', (await page.locator('.backdrop').count()) === 0);

    await page.fill('#room-add', 'Nguyen');
    await page.locator('.person-results button:has-text("Nguyễn Văn An")').click();
    await page.waitForSelector('#room-confirm');
    await shoot('rooms-confirm-add');
    await confirm();
    await page.waitForFunction(() => document.querySelectorAll('#room-members tbody tr').length === 2, null, { timeout: 15000 });
    check('a person is added to a private channel', true);

    await memberRow('Cô Mai').locator('.act-demote').click();
    await confirm();
    await memberRow('Cô Mai').locator('.act-appoint').waitFor({ timeout: 15000 });
    check('the last owner can be demoted', (await page.locator('#room-panel').innerText()).includes('Chưa có'));
    await memberRow('Cô Mai').locator('.act-appoint').click();
    await confirm();
    await memberRow('Cô Mai').locator('.act-demote').waitFor({ timeout: 15000 });
    check('an owner is appointed from the members', true);

    const shown = () => page.locator('#room-members tbody td.cell-name').allInnerTexts();
    check('the owner is listed first', (await shown())[0] === 'Cô Mai', (await shown()).join(', '));
    await page.fill('#room-members-query', 'nguyen van');
    await memberRow('Cô Mai').waitFor({ state: 'detached', timeout: 15000 });
    check('the member search ignores accents', (await shown()).join() === 'Nguyễn Văn An');
    await page.fill('#room-members-query', 'khong co ai');
    await page.locator('.state--empty:has-text("Không có ai khớp")').waitFor({ timeout: 15000 });
    check('a search nobody matches says so', (await shown()).length === 0);
    await page.fill('#room-members-query', '');
    await memberRow('Cô Mai').waitFor({ timeout: 15000 });
    check('clearing the search shows everybody', (await shown()).length === 2);

    await page.click('[popovertarget="room-menu"]');
    await page.click('#room-close');
    await confirm();
    await page.waitForSelector('#room-reopen', { state: 'attached', timeout: 15000 });
    check('a closed channel takes no new member', (await page.locator('#room-add').count()) === 0);
    await shoot('rooms-panel-closed');
    await page.click('[popovertarget="room-menu"]');
    await page.click('#room-reopen');
    await confirm();
    await page.waitForSelector('#room-close', { state: 'attached', timeout: 15000 });
    await page.waitForSelector('#room-add', { timeout: 15000 });
    check('a closed channel can be reopened', true);
    await shoot('rooms-panel');
    await page.click('#rooms-back');
    await openAccounts(page);
    await page.waitForSelector('#people-table');
}

// The audit page's filters live in the address: ready question, member search without accents, reload, back and a link
// opened signed out.
async function auditFlow(page, base, memberName, watch) {
    const rows = page.locator('tr.audit-row');
    const texts = () => rows.locator('.audit-what').allInnerTexts();
    const onlyRoles = async () => (await texts()).length > 0 && (await texts()).every(t => t.includes('vai trò'));
    const settled = () => page.waitForFunction(() => !document.querySelector('.state--loading'), null, { timeout: 30000 });
    const filters = async () => {
        if (!(await page.locator('#audit-filter-panel').isVisible())) { await page.click('#audit-filter'); }
        await page.locator('#audit-filter-panel').waitFor();
    };
    // A ready question and a single action are one choice; "own range" opens the panel with the two days.
    const what = value => page.selectOption('#au-action', value);
    const chosen = () => page.inputValue('#au-action');
    const custom = async () => {
        await page.selectOption('#au-range', 'Custom');
        await filters();
    };

    check('/audit opens with one person search and the filters closed', (await page.locator('#au-person').count()) === 1
        && !(await page.locator('#audit-filter-panel').isVisible()));
    check('/audit groups entries under a day heading', (await page.locator('tr.audit-day').first().innerText()).includes('Hôm nay'));
    await what('q-Roles');
    await page.waitForURL(/[?&]question=roles/);
    await settled();
    await page.locator('tr.audit-row').first().waitFor();
    check('a ready question over several actions lists only those, and is in the address', await onlyRoles(), (await texts()).join(' | '));
    await rows.locator('button.act-detail').first().click();
    await page.locator('#audit-entry').waitFor();
    check('the detail opens in a panel with labelled values and takes the focus', (await page.locator('#audit-entry dl.audit-facts dt').count()) > 2
        && await page.evaluate(() => !!document.activeElement.closest('#audit-entry')));
    await page.keyboard.press('Escape');
    await page.locator('#audit-entry').waitFor({ state: 'detached' });
    check('Escape closes the panel and gives the focus back to its row',
        await page.evaluate(() => document.activeElement.classList.contains('act-detail')));

    await page.reload();
    await page.locator('tr.audit-row').first().waitFor({ timeout: 60000 });
    check('a reload shows the same view, with the filter counted', (await page.innerText('#audit-filter .filter-count')) === '1' && (await chosen()) === 'q-Roles' && await onlyRoles());

    await page.click('#audit-clear');
    await page.waitForURL(/\/audit$/);
    await filters();
    await page.click('#audit-side-target');
    await closePanel(page);
    await page.fill('#au-person', memberName.toLowerCase().normalize('NFD').replace(/\p{M}/gu, ''));
    await page.locator(`.person-results button:text-is("${memberName}")`).waitFor();
    const person = () => page.$eval('#au-person', box => ({
        role: box.getAttribute('role'), expanded: box.getAttribute('aria-expanded'),
        active: document.getElementById(box.getAttribute('aria-activedescendant') ?? '')?.textContent.trim() ?? '',
        focused: document.activeElement === box,
    }));
    await page.focus('#au-person');
    await page.keyboard.press('ArrowDown');
    const walked = await person();
    check('the people found are a combobox walked with the arrows, the focus staying in the box',
        walked.role === 'combobox' && walked.expanded === 'true' && walked.active === memberName && walked.focused, JSON.stringify(walked));
    await page.keyboard.press('Escape');
    await page.waitForFunction(() => document.getElementById('au-person').getAttribute('aria-expanded') === 'false');
    check('Escape closes the list and leaves the focus in the box', (await person()).focused);
    await page.fill('#au-person', '');
    await page.fill('#au-person', memberName.toLowerCase().normalize('NFD').replace(/\p{M}/gu, ''));
    await page.locator(`.person-results button:text-is("${memberName}")`).waitFor();
    await page.keyboard.press('ArrowDown');
    await page.keyboard.press('Enter');
    await page.waitForURL(/[?&]target=[0-9a-f-]{36}/);
    await settled();
    check('a member found by search filters the log, by id only', !page.url().includes('Smoke') && (await texts()).length > 0 && (await texts()).every(t => t.includes(memberName)), page.url());

    await filters();
    await page.click('#audit-side-actor');
    await page.waitForURL(/[?&]actor=[0-9a-f-]{36}/);
    await closePanel(page);
    check('changing the side moves the person picked', !page.url().includes('target='), page.url());
    await page.goBack();
    await page.waitForURL(/[?&]target=/);
    await page.goBack();
    await page.waitForURL(/\/audit$/);
    await page.waitForFunction(() => !document.getElementById('audit-active'), null, { timeout: 30000 });
    check('the back button returns to the view before', true);

    for (const range of ['Today', 'Month', 'Week']) {
        await page.selectOption('#au-range', range);
        await page.waitForFunction(value => document.getElementById('au-range').value === value, range);
    }
    await settled();
    check('each quick range can be chosen, and seven days is the plain view', page.url().endsWith('/audit'), page.url());

    await rows.first().locator('.audit-actor button').click();
    await page.waitForURL(/[?&]actor=/);
    check('a person in a row filters by them', (await page.locator('#audit-active .chip').count()) === 1);

    await what('q-Oversee');
    await page.waitForSelector('.state--empty .act-clear-filters', { timeout: 30000 });
    check('an empty result names the filters and offers to clear them', (await page.locator('.state--empty').innerText()).includes(OWNER_NAME));
    await page.click('.state--empty .act-clear-filters');
    await page.waitForURL(/\/audit$/);

    // Back and forward move every control of the filter bar with the address, also a select the user has touched.
    await what('13');
    await page.waitForURL(/[?&]action=13/);
    await page.click('#audit-clear');
    await page.waitForURL(/\/audit$/);
    await page.goBack();
    await page.waitForURL(/[?&]action=13/);
    await settled();
    check('back after clearing shows the action in the select', (await page.inputValue('#au-action')) === '13', await page.inputValue('#au-action'));
    await page.selectOption('#au-action', '6');
    await page.waitForURL(/[?&]action=6/);
    await page.goBack();
    await page.waitForURL(/[?&]action=13/);
    await settled();
    check('back after another action shows the action before in the select', (await page.inputValue('#au-action')) === '13', await page.inputValue('#au-action'));
    await page.goForward();
    await page.waitForURL(/[?&]action=6/);
    await settled();
    check('forward shows the next action in the select', (await page.inputValue('#au-action')) === '6', await page.inputValue('#au-action'));

    await what('q-Roles');
    await page.waitForURL(/[?&]question=roles/);
    await page.fill('#au-person', 'typed and left');
    await page.goBack();
    await page.waitForURL(/[?&]action=6/);
    await settled();
    check('back releases the question button and empties a people search',
        (await chosen()) === '6' && (await page.inputValue('#au-person')) === '',
        await page.inputValue('#au-person'));

    await custom();
    await page.fill('#au-from', '2021-03-04');
    await page.click('#audit-apply');
    await page.waitForURL(/from=2021-03-04/);
    await page.fill('#au-from', '');
    await page.goBack();
    await page.waitForURL(/[?&]action=6/);
    await page.goForward();
    await page.waitForURL(/from=2021-03-04/);
    await settled();
    check('back and forward bring the dates of the address into the date fields', (await page.inputValue('#au-from')) === '2021-03-04', await page.inputValue('#au-from'));
    await closePanel(page);
    await page.click('#audit-clear');
    await page.waitForURL(/\/audit$/);

    await custom();
    await page.fill('#au-from', '2020-01-01');
    await page.fill('#au-to', '2020-01-02');
    await page.click('#audit-apply');
    await page.waitForURL(/from=2020-01-01&to=2020-01-02/);
    await page.waitForSelector('.state--empty .act-clear-filters', { timeout: 30000 });
    check('an own range is in the address', true);
    const link = `${base}/audit?from=2020-01-01&to=2030-01-01&question=roles`;

    const other = await page.context().browser().newContext({ locale: 'vi-VN' });
    const shared = await other.newPage();
    watch(shared);
    await shared.goto(link);
    await shared.waitForSelector('#login-submit', { timeout: 60000 });
    if (await shared.locator('#login-organization').count()) { await shared.fill('#login-organization', ORGANIZATION); }
    await shared.fill('#login-email', OWNER_EMAIL);
    await shared.fill('#login-password', OWNER_PASSWORD);
    await shared.click('#login-submit');
    await shared.locator('tr.audit-row').first().waitFor({ timeout: 60000 });
    check('a link opened signed out shows its view after sign-in', shared.url() === link, shared.url());
    await other.close();

    await page.click('nav a[href="audit"]:visible');
    await page.locator('tr.audit-row').first().waitFor({ timeout: 30000 });
}

// The theme (prompt 687): each choice with the system emulated as the opposite, the page's real background after a
// reload and before the app starts, the second tab, and "system" following the system live. With NX_SMOKE_SHOTS also
// every screen in the chosen light and dark at 1440 and 390 px.
// The first --surface-page of tokens.css is the light one; the dark blocks follow.
const PAGE_HEX = [...readFileSync(join(projectDir, 'wwwroot', 'css', 'tokens.css'), 'utf8').matchAll(/--surface-page:\s*(#[0-9a-f]{6})/gi)]
    .map(found => found[1]);
const rgb = hex => `rgb(${[1, 3, 5].map(at => parseInt(hex.slice(at, at + 2), 16)).join(', ')})`;
const THEME_HEX = { light: PAGE_HEX[0], dark: PAGE_HEX[1] };
const PAGE_BACKGROUND = { light: rgb(THEME_HEX.light), dark: rgb(THEME_HEX.dark) };

async function themeFlow(browser, base, watch) {
    const background = page => page.evaluate(() => getComputedStyle(document.body).backgroundColor);
    const themeColor = page => page.evaluate(() => [...document.querySelectorAll('meta[name="theme-color"]')]
        .find(meta => window.matchMedia(meta.media).matches)?.content);
    const open = async page => {
        await page.waitForSelector('#account-menu', { timeout: 60000 });
        await page.click('#account-menu');
        await page.waitForSelector('#account-popover:popover-open #theme-system');
    };
    for (const [choice, system] of [['light', 'dark'], ['dark', 'light']]) {
        const context = await browser.newContext({ locale: 'vi-VN', colorScheme: system, serviceWorkers: 'block' });
        const page = await context.newPage();
        watch(page);
        await signIn(page, base);
        await page.waitForSelector('#overview-verdict', { timeout: 60000 });
        await open(page);
        check(`theme: nothing stored follows the ${system} system`,
            (await page.locator('#theme-system').isChecked()) && (await background(page)) === PAGE_BACKGROUND[system]);
        const second = await context.newPage();
        watch(second);
        await second.goto(`${base}/overview`);
        await second.waitForSelector('#overview-verdict', { timeout: 60000 });

        await page.check(`#theme-${choice}`);
        check(`theme: choosing ${choice} shows at once`, (await background(page)) === PAGE_BACKGROUND[choice], await background(page));
        check(`theme: ${choice} sets the browser's theme colour`, (await themeColor(page)) === THEME_HEX[choice]);
        check(`theme: ${choice} sets the color scheme of controls`,
            (await page.evaluate(() => getComputedStyle(document.documentElement).colorScheme)) === choice);
        await second.waitForFunction(value => document.documentElement.getAttribute('data-theme') === value, choice);
        check(`theme: the second tab follows to ${choice}`, (await background(second)) === PAGE_BACKGROUND[choice]
            && (await second.locator(`#theme-${choice}`).isChecked()));
        await second.close();

        // With the app's script held back, only the script in <head> can have set the attribute.
        await page.route('**/_framework/blazor.webassembly.js', route => route.abort());
        await page.reload();
        check(`theme: ${choice} is there before the app starts`, (await background(page)) === PAGE_BACKGROUND[choice], await background(page));
        await page.unroute('**/_framework/blazor.webassembly.js');
        await page.reload();
        await open(page);
        check(`theme: ${choice} is remembered after a reload`, (await background(page)) === PAGE_BACKGROUND[choice]
            && (await page.locator(`#theme-${choice}`).isChecked()));

        await page.check('#theme-system');
        check('theme: choosing the system removes the stored value',
            (await page.evaluate(() => window.localStorage.getItem('nx.admin.theme'))) === null && (await background(page)) === PAGE_BACKGROUND[system]);
        await page.emulateMedia({ colorScheme: choice });
        check('theme: with the system chosen a change of the system is followed live', (await background(page)) === PAGE_BACKGROUND[choice]);
        await page.emulateMedia({ colorScheme: system });

        await page.focus('#theme-system');
        await page.keyboard.press('ArrowDown');
        check('theme: the arrow keys move in the radio buttons of the menu',
            (await page.evaluate(() => document.activeElement?.id)) === 'theme-light' && (await page.locator('#theme-light').isChecked()));

        await page.check(`#theme-${choice}`);
        await page.click('#sign-out');
        await page.waitForSelector('#login-submit', { timeout: 30000 });
        check(`theme: ${choice} stays after signing out`, (await background(page)) === PAGE_BACKGROUND[choice]);
        if (process.env.NX_SMOKE_SHOTS) { await themeShots(page, base, choice); }
        await context.close();
    }
}

// The chooser is one pill group like the language's, in one line in both languages, 44 px high for a finger.
async function themeChooserLook(browser, base, watch) {
    for (const language of ['vi', 'en']) {
        const context = await browser.newContext({ locale: 'vi-VN', viewport: { width: 360, height: 700 }, hasTouch: true, isMobile: true });
        await context.addInitScript(value => window.localStorage.setItem('nx.admin.lang', value), language);
        const page = await context.newPage();
        watch(page);
        await signIn(page, base);
        await page.waitForSelector('#overview-verdict', { timeout: 60000 });
        await page.click('#account-menu');
        await page.waitForSelector('#account-popover:popover-open #theme-system');
        await page.focus('#theme-system');
        await page.keyboard.press('ArrowRight');
        const look = await page.evaluate(() => {
            const spans = [...document.querySelectorAll('.account__theme .segmented label span')];
            const boxes = spans.map(span => span.getBoundingClientRect());
            const checked = document.querySelector('.account__theme input:checked + span');
            const popover = document.getElementById('account-popover');
            return {
                tops: new Set(boxes.map(box => Math.round(box.top))).size,
                heights: boxes.map(box => Math.round(box.height)),
                inside: boxes.every(box => box.left >= 0 && box.right <= window.innerWidth),
                sideways: popover.scrollWidth - popover.clientWidth,
                filled: getComputedStyle(checked).backgroundColor !== getComputedStyle(spans[0]).backgroundColor,
                // What is chosen is never drawn with a shadow, so a shadow on the focused choice is its ring.
                ring: getComputedStyle(checked).boxShadow !== 'none',
                chosenShadow: getComputedStyle(document.querySelector('.account__language button[aria-pressed="true"]')).boxShadow,
                checked: document.querySelector('.account__theme input:checked').id,
            };
        });
        check(`theme ${language} 360px: the three choices are one line inside the menu`, look.tops === 1 && look.inside && look.sideways <= 0,
            JSON.stringify(look));
        check(`theme ${language} 360px: each choice is 44 px high for a finger`, look.heights.every(height => height >= 44), JSON.stringify(look));
        check(`theme ${language}: the right arrow chooses the next one, filled and with a focus ring`,
            look.checked === 'theme-light' && look.filled && look.ring && look.chosenShadow === 'none', JSON.stringify(look));

        await page.keyboard.press('Escape');
        await page.setViewportSize({ width: 390, height: 844 });
        await follow(page, page.locator('.areas a.area[href="members"]'));
        const current = page.locator('.strip a[aria-current]');
        const resting = await current.evaluate(link => getComputedStyle(link).boxShadow);
        await page.keyboard.press('Shift+Tab');
        await current.focus();
        const focused = await current.evaluate(link => getComputedStyle(link).boxShadow);
        check(`${language} 390px: the current page of the strip has no shadow of its own and a ring when focused`,
            resting === 'none' && focused !== 'none', `${resting} / ${focused}`);
        await context.close();
    }
}

// The frame (prompt 733) at the widths the rail, the strip and the tables are tightest, in both languages.
async function frameFlow(browser, base, watch) {
    for (const language of ['vi', 'en']) {
        const context = await browser.newContext({ locale: 'vi-VN', viewport: { width: 1366, height: 768 } });
        await context.addInitScript(value => window.localStorage.setItem('nx.admin.lang', value), language);
        const page = await context.newPage();
        watch(page);
        await signIn(page, base);
        await page.waitForSelector('#overview-verdict', { timeout: 60000 });
        const settle = async () => {
            await page.waitForSelector('.state--loading', { state: 'detached', timeout: 30000 });
            await sleep(300);
        };
        for (const width of [900, 1000, 1024, 1093, 1280, 1366]) {
            await page.setViewportSize({ width, height: 768 });
            const hidden = [];
            const rail = [];
            const inner = [];
            const look = async () => {
                await settle();
                const found = await page.evaluate(() => {
                    const bar = document.querySelector('.areas').getBoundingClientRect();
                    const links = [...document.querySelectorAll('.strip a, .area-pages a')].filter(a => a.checkVisibility());
                    // From 1280 px the pages stand in the menu, all seen; below, the line scrolls and shows the page one is on.
                    // A link of the line that is scrolled past an edge is meant to be: only the present page must be in view.
                    const outside = a => {
                        const r = a.getBoundingClientRect();
                        return a.closest('.area-pages') ? r.right > bar.right + 0.5
                            : a.hasAttribute('aria-current') && (r.left < bar.right - 0.5 || r.right > window.innerWidth + 0.5);
                    };
                    // What the line itself owes in return: it stays beside the rail, inside the page, and holds the present
                    // page's link whole.
                    const line = [...document.querySelectorAll('.strip')].find(e => e.checkVisibility());
                    const lineOut = [];
                    if (line) {
                        const box = line.getBoundingClientRect();
                        if (box.left < bar.right - 0.5 || box.right > window.innerWidth + 0.5) { lineOut.push('the line runs out of the page'); }
                        const present = line.querySelector('a[aria-current]')?.getBoundingClientRect();
                        if (present && (present.left < box.left - 0.5 || present.right > box.right + 0.5)) { lineOut.push('the present link is not whole in the line'); }
                    }
                    return {
                        cut: [...lineOut, ...links.filter(a => a.getBoundingClientRect().width === 0 || outside(a) || a.scrollWidth > a.clientWidth)
                            .map(a => a.textContent.trim())],
                        full: bar.top === 0 && bar.left === 0 && Math.round(bar.height) === window.innerHeight,
                        covered: document.querySelector('.content').getBoundingClientRect().left < bar.right - 0.5,
                        tables: [...document.querySelectorAll('.table-wrap')].filter(w => w.offsetParent && w.scrollWidth > w.clientWidth)
                            .map(w => `${w.querySelector('table')?.id} ${w.scrollWidth - w.clientWidth}px`),
                    };
                });
                const route = new URL(page.url()).pathname.split('/').pop() || 'overview';
                if (found.cut.length) { hidden.push(`${route}: ${found.cut.join(', ')}`); }
                if (!found.full || found.covered) { rail.push(route); }
                if (found.tables.length) { inner.push(`${route}: ${found.tables.join(', ')}`); }
            };
            const areas = await page.locator('.areas a.area').count();
            for (let area = 0; area < areas; area++) {
                await follow(page, page.locator('.areas a.area').nth(area));
                await look();
                const pages = await page.locator(PAGE_LINKS).count();
                for (let index = 0; index < pages; index++) {
                    await follow(page, page.locator(PAGE_LINKS).nth(index));
                    await look();
                }
            }
            check(`${language} ${width}px: every page link is whole, and the present one is seen`, hidden.length === 0, hidden.join('; '));
            check(`${language} ${width}px: the rail is as high as the window and covers nothing`, rail.length === 0, rail.join(' '));
            if (width >= 1093) {
                check(`${language} ${width}px: no table scrolls inside its box`, inner.length === 0, inner.join('; '));
            }
        }

        // Tab goes through the frame in the order it is seen, and each stop shows a ring. The button for what waits is
        // there only while something does.
        for (const [width, height, order] of [[1440, 900, ['areas', 'alerts', 'account']], [1000, 768, ['areas', 'alerts', 'account', 'strip']], [390, 844, ['alerts', 'account', 'strip', 'areas']]]) {
            await page.setViewportSize({ width, height });
            await page.goto(`${base}/members`);
            await page.waitForSelector('#account-menu', { timeout: 60000 });
            await settle();
            const { links, waits } = await page.evaluate(() => {
                const alerts = document.querySelector('#alerts-button') !== null;
                const seen = [...document.querySelectorAll('.areas a, .strip a')].filter(a => a.checkVisibility()).length;
                return { links: seen + 1 + (alerts ? 1 : 0), waits: alerts };
            });
            const expected = order.filter(part => waits || part !== 'alerts');
            await page.evaluate(() => { document.body.tabIndex = -1; document.body.focus(); });
            const stops = [];
            for (let step = 0; step < 60 && stops.length < links; step++) {
                await page.keyboard.press('Tab');
                const stop = await page.evaluate(() => {
                    const element = document.activeElement;
                    const part = element.closest('.areas') ? 'areas' : element.closest('.strip') ? 'strip' : element.id === 'alerts-button' ? 'alerts' : element.id === 'account-menu' ? 'account' : null;
                    const box = element.getBoundingClientRect();
                    return part && { part, ring: getComputedStyle(element).boxShadow !== 'none', seen: box.top >= 0 && box.bottom <= window.innerHeight && box.left >= 0 && box.right <= window.innerWidth };
                });
                if (stop) { stops.push(stop); }
            }
            const seen = stops.map(stop => stop.part).filter((part, at, all) => part !== all[at - 1]);
            check(`${language} ${width}px: Tab goes through the whole frame in the order seen`,
                stops.length === links && seen.join() === expected.join(), `${stops.length}/${links} ${seen.join(' > ')}`);
            if (width >= 1280) {
                // No browser needs reading-flow here: the markup itself is in the order seen.
                const markup = await page.evaluate(() => ({
                    flow: getComputedStyle(document.querySelector('.nav')).getPropertyValue('reading-flow'),
                    parts: [...document.querySelectorAll('.nav .areas, .nav .strip, .nav .alerts, .nav .account')].filter(e => e.checkVisibility()).map(e => e.classList[0]),
                }));
                check(`${language} ${width}px: the markup of the frame is in the order seen, without reading-flow`,
                    markup.flow !== 'source-order' && markup.parts.join() === expected.join(), JSON.stringify(markup));
            }
            check(`${language} ${width}px: every stop of the frame is on screen with a ring`,
                stops.every(stop => stop.ring && stop.seen), JSON.stringify(stops.filter(stop => !stop.ring || !stop.seen)));
        }

        // On a phone the line of pages brings the present page into view by itself, and the document stays where it is.
        await page.setViewportSize({ width: 360, height: 700 });
        await page.goto(`${base}/proxies`);
        await page.waitForSelector('.strip a[aria-current]', { timeout: 60000 });
        await settle();
        const line = await page.evaluate(() => {
            const strip = document.querySelector('.strip');
            const link = strip.querySelector('a[aria-current]').getBoundingClientRect();
            return { moved: Math.round(strip.scrollLeft), seen: link.left >= 0 && link.right <= window.innerWidth, page: [window.scrollX, window.scrollY] };
        });
        check(`${language} 360px: the present page of the line is in view and the page did not move`,
            line.moved > 0 && line.seen && line.page.join() === '0,0', JSON.stringify(line));

        // The bottom bar at the narrowest phone: every name fits its part.
        await page.setViewportSize({ width: 360, height: 700 });
        await settle();
        const bar = await page.evaluate(() => ({
            cut: [...document.querySelectorAll('.areas a.area')].filter(a => a.scrollWidth > a.clientWidth).map(a => `${a.textContent.trim()} ${a.scrollWidth}>${a.clientWidth}`),
            wrapped: [...document.querySelectorAll('.areas a > span:not(.area__glyph):not(.nav__badge)')]
                .filter(s => s.getBoundingClientRect().height > 1.6 * parseFloat(getComputedStyle(s).lineHeight)).map(s => s.textContent.trim()),
            height: document.querySelector('.areas').getBoundingClientRect().height,
            reserved: parseFloat(getComputedStyle(document.querySelector('.shell')).paddingBottom),
        }));
        check(`${language} 360px: every name of the bottom bar fits and the page leaves room for the bar`,
            bar.cut.length === 0 && bar.wrapped.length === 0 && bar.reserved >= bar.height - 0.5, JSON.stringify(bar));
        await context.close();
    }
}

// A copy of the published site on which localhost is a host of the sto brand.
function brandedCopy(root) {
    const copy = join(work, 'brand-sto');
    cpSync(root, copy, { recursive: true });
    const script = join(copy, 'js', 'brand.js');
    const table = readFileSync(script, 'utf8');
    const entry = /"sto\.asia": (\{[^}]*\})/.exec(table)[1];
    writeFileSync(script, table.replace('var BRANDS = {', `var BRANDS = {"localhost": ${entry},`));
    rmSync(`${script}.br`, { force: true });
    rmSync(`${script}.gz`, { force: true });
    cpSync(join(copy, 'brands', 'sto.asia'), join(copy, 'brands', 'localhost'), { recursive: true });
    return copy;
}

// The colours of another brand, chosen by the host: brand.js of the published site is told that localhost is one.
async function brandFlow(browser, root, watch) {
    const site = await serve(brandedCopy(root));
    const colours = JSON.parse(readFileSync(join(repoRoot, 'brands', 'sto', 'brand.json'), 'utf8')).portalColors;
    for (const scheme of ['light', 'dark']) {
        const context = await browser.newContext({ locale: 'vi-VN', colorScheme: scheme, serviceWorkers: 'block' });
        const page = await context.newPage();
        watch(page);
        await page.goto(`${site.base}/login`);
        await page.waitForSelector('#login-submit', { timeout: 60000 });
        const seen = await page.evaluate(() => ({
            brand: document.documentElement.getAttribute('data-brand'),
            button: getComputedStyle(document.getElementById('login-submit')).backgroundColor,
            hero: getComputedStyle(document.querySelector('.auth__hero')).backgroundColor,
        }));
        check(`${scheme}: a host of the sto brand shows its colours`,
            seen.brand === 'sto' && seen.button === rgb(colours[scheme].accent) && seen.hero === rgb(colours[scheme].heroBg), JSON.stringify(seen));
        await context.close();
    }
}

async function themeShots(page, base, theme) {
    const dir = process.env.NX_SMOKE_SHOTS;
    mkdirSync(dir, { recursive: true });
    const shoot = async (name, width, fullPage = true) => {
        await sleep(500);
        await page.screenshot({ path: join(dir, `theme-${name}-${theme}-${width}.png`), fullPage });
        const overflow = await page.evaluate(() => document.documentElement.scrollWidth - document.documentElement.clientWidth);
        check(`theme ${name} ${theme} ${width}px: no horizontal page overflow`, overflow <= 0, `overflow ${overflow}px`);
    };
    const sizes = [[1440, 900], [390, 844]];
    for (const [width, height] of sizes) {
        await page.setViewportSize({ width, height });
        await page.waitForSelector('#login-submit', { timeout: 60000 });
        await shoot('signin', width);
    }
    await signIn(page, base);
    await page.waitForSelector('#overview-verdict', { timeout: 60000 });
    for (const [width, height] of sizes) {
        await page.setViewportSize({ width, height });
        for (const route of ['overview', 'customers', 'tasks', 'members', 'roles', 'units', 'sessions', 'channels', 'proxies', 'availability', 'statistics', 'tags',
            'quick-replies', 'deal-stages', 'settings', 'storage', 'announcements', 'rooms', 'audit', 'data-requests']) {
            await page.goto(`${base}/${route}`);
            await page.waitForSelector('main h1', { timeout: 60000 });
            await sleep(700);
            await shoot(route, width);
        }
        await page.goto(`${base}/members`);
        await page.waitForSelector('#members-add', { timeout: 60000 });
        await page.click('#members-add');
        await page.waitForSelector('.dialog');
        await shoot('dialog', width, false);
        await page.keyboard.press('Escape');
        await page.click('#account-menu');
        await page.waitForSelector('#account-popover:popover-open #theme-system');
        await shoot('chooser', width, false);
        await page.keyboard.press('Escape');
    }
}

// ----------------------------------------- Pictures members set of themselves (719). Drawn faces and invented names.

const PICTURE_OWNERS = { png: 'Lê Văn Thử', turned: 'Trần Thị Thử', below: 'Ỷ Thử Cuối' };

// Draws a face in the browser and returns the file's bytes. The "turned" one is stored lying on its side, red left and
// blue right, and says so (EXIF orientation 6): shown the right way up, red is on top.
async function drawnFace(page, kind) {
    const data = await page.evaluate(kind => {
        const canvas = document.createElement('canvas');
        canvas.width = 240;
        canvas.height = 240;
        const pen = canvas.getContext('2d');
        if (kind === 'turned') {
            pen.fillStyle = 'rgb(210,40,40)';
            pen.fillRect(0, 0, 120, 240);
            pen.fillStyle = 'rgb(30,60,200)';
            pen.fillRect(120, 0, 120, 240);
            pen.translate(120, 120);
            pen.rotate(-Math.PI / 2);
            pen.translate(-120, -120);
        } else {
            pen.fillStyle = kind === 'png' ? 'rgb(0,150,90)' : 'rgb(230,120,0)';
            pen.fillRect(0, 0, 240, 240);
        }
        const dot = (x, y, radius, colour) => {
            pen.fillStyle = colour;
            pen.beginPath();
            pen.arc(x, y, radius, 0, 2 * Math.PI);
            pen.fill();
        };
        dot(120, 125, 72, 'rgb(250,215,170)');
        dot(95, 105, 9, 'rgb(40,30,30)');
        dot(145, 105, 9, 'rgb(40,30,30)');
        pen.strokeStyle = 'rgb(150,60,60)';
        pen.lineWidth = 7;
        pen.beginPath();
        pen.arc(120, 135, 34, 0.2 * Math.PI, 0.8 * Math.PI);
        pen.stroke();
        return canvas.toDataURL(kind === 'turned' ? 'image/jpeg' : 'image/png', 0.95).split(',')[1];
    }, kind);
    const bytes = Buffer.from(data, 'base64');
    if (kind !== 'turned') { return bytes; }
    // An APP1 segment with one TIFF entry: orientation (0x0112) = 6.
    const exif = Buffer.from('ffe100224578696600004d4d002a000000080001011200030000000100060000' + '00000000', 'hex');
    return Buffer.concat([bytes.subarray(0, 2), exif, bytes.subarray(2)]);
}

// Gives a member the picture, in the database and in the store, as the app would have.
function setPicture(pg, store, name, number, body, type) {
    const key = `smoke-719/${number}`;
    psql(pg, 'nx_admin_smoke', `
        WITH who AS (SELECT organization_id, id FROM member WHERE display_name = '${name}'),
             stored AS (
                 INSERT INTO storage_object (organization_id, id, uploader_id, purpose, object_key, original_file_name,
                                             content_type, size_bytes, status)
                 SELECT organization_id, gen_random_uuid(), id, 1, '${key}', 'f', '${type}', ${body.length}, 2 FROM who
                 RETURNING organization_id, id, uploader_id)
        UPDATE member m SET avatar_object_id = stored.id FROM stored
        WHERE m.organization_id = stored.organization_id AND m.id = stored.uploader_id`);
    store.objects.set(`/object/${key}`, { body, type });
}

// The pixel of a circle's canvas, or null while it shows the initials.
function circlePixel(canvas, x, y) {
    return canvas.evaluate((element, at) => element.hidden || element.width === 0 ? null
        : Array.from(element.getContext('2d').getImageData(at[0], at[1], 1, 1).data).slice(0, 3), [x, y]);
}

const near = (pixel, colour) => pixel !== null && pixel.every((value, i) => Math.abs(value - colour[i]) < 40);

async function drawn(where, canvas, x, y, colour) {
    let pixel = null;
    // Only a circle on screen has a picture, and the list may have been left scrolled.
    await canvas.evaluate(element => element.parentElement.scrollIntoView({ block: 'center' }), undefined, { timeout: 30000 });
    for (let tries = 0; tries < 100 && !near(pixel, colour); tries++) {
        await sleep(100);
        pixel = await circlePixel(canvas, x, y).catch(() => null);
    }
    check(`${where}: the picture is drawn`, near(pixel, colour), JSON.stringify(pixel));
}

async function pictureShots(page, name, top) {
    const dir = process.env.NX_SMOKE_SHOTS;
    if (!dir) { return; }
    mkdirSync(join(dir, 'pictures'), { recursive: true });
    for (const colorScheme of ['light', 'dark']) {
        for (const [width, height] of [[1366, 768], [390, 844], [360, 800], [1280, 800]]) {
            await page.emulateMedia({ colorScheme });
            await page.setViewportSize({ width, height });
            // On a phone the rows start below the filters: the picture is taken from the first row on.
            if (top) { await top.evaluate(element => element.scrollIntoView({ block: 'start' })); }
            await sleep(900);
            await page.screenshot({ path: join(dir, 'pictures', `${name}-${colorScheme}-${width}.png`) });
            const overflow = await page.evaluate(() => document.documentElement.scrollWidth - document.documentElement.clientWidth);
            check(`pictures ${name} ${colorScheme} ${width}px: no horizontal page overflow`, overflow <= 0, `overflow ${overflow}px`);
        }
    }
    await page.emulateMedia({ colorScheme: null });
    await page.setViewportSize({ width: 1366, height: 768 });
}

async function memberPictures(browser, base, store, watch, pg, consoleLines) {
    const green = [0, 150, 90];
    const red = [210, 40, 40];
    const blue = [30, 60, 200];
    const orange = [230, 120, 0];
    const origin = store.pageOrigin;
    const linesBefore = consoleLines.length;
    store.pageOrigin = base;
    const options = {
        locale: 'vi-VN', viewport: { width: 1366, height: 768 }, deviceScaleFactor: process.env.NX_SMOKE_SHOTS ? 2 : 1,
        serviceWorkers: process.env.NX_SMOKE_SHOTS ? 'block' : 'allow',
    };
    const own = await browser.newContext(options);
    const page = await own.newPage();
    watch(page);
    await page.goto(`${base}/login`);
    await page.waitForSelector('#login-submit', { timeout: 60000 });
    await signIn(page, base);
    await page.waitForSelector('#overview-verdict', { timeout: 60000 });

    // Somebody who sorts after everybody else, for a row below the fold.
    psql(pg, 'nx_admin_smoke', `
        INSERT INTO member (organization_id, id, display_name, email_normalized, organization_role, status)
        SELECT organization_id, gen_random_uuid(), '${PICTURE_OWNERS.below}', 'cuoi.thu@acme.test', organization_role, status
        FROM member WHERE display_name = '${PICTURE_OWNERS.png}'`);
    setPicture(pg, store, PICTURE_OWNERS.png, 1, await drawnFace(page, 'png'), 'image/png');
    setPicture(pg, store, PICTURE_OWNERS.turned, 2, await drawnFace(page, 'turned'), 'image/jpeg');
    setPicture(pg, store, PICTURE_OWNERS.below, 3, await drawnFace(page, 'below'), 'image/png');

    const rowCircle = (table, name) => page.locator(`${table} tbody tr:has(td.cell-name a:text-is("${name}")) .portrait canvas`);
    const asked = number => store.browser.filter(line => line === `GET /object/smoke-719/${number}`).length;

    // The one list, in a window too low for its last row.
    await page.setViewportSize({ width: 1366, height: 420 });
    await openAccounts(page);
    const last = page.locator(`#people-table tbody tr:has(td.cell-name a:text-is("${PICTURE_OWNERS.below}"))`);
    await last.waitFor({ state: 'attached', timeout: 30000 });
    check('the last row of the list is below the fold', (await last.boundingBox()).y > 420);
    await sleep(1500);
    check('a row nobody has seen has no transfer', asked(3) === 0, String(asked(3)));
    await last.scrollIntoViewIfNeeded();
    await drawn('the row scrolled to', rowCircle('#people-table', PICTURE_OWNERS.below), 5, 5, orange);
    check('it was transferred once', asked(3) === 1, String(asked(3)));
    await page.setViewportSize({ width: 1366, height: 768 });
    await drawn('the one list', rowCircle('#people-table', PICTURE_OWNERS.png), 5, 5, green);
    await drawn('the one list, turned as the file says, its top', rowCircle('#people-table', PICTURE_OWNERS.turned), 48, 5, red);
    await drawn('the one list, turned as the file says, its bottom', rowCircle('#people-table', PICTURE_OWNERS.turned), 48, 90, blue);
    await pictureShots(page, 'list', page.locator('#people-table tbody tr').first());

    await page.locator(`#people-table td.cell-name a:text-is("${PICTURE_OWNERS.png}")`).click();
    await page.waitForSelector('#staff-tabs', { timeout: 30000 });
    await drawn('the head of a person', page.locator('#person-head canvas'), 5, 5, green);
    await pictureShots(page, 'person');

    await page.click('#staff-tab-personal');
    await page.click('#staff-work-edit');
    await page.click('#sw-manager-pick');
    await page.waitForSelector('#pp-results li', { timeout: 30000 });
    const found = page.locator('#pp-results li', { hasText: PICTURE_OWNERS.turned }).first().locator('.portrait canvas');
    await drawn('the search for a manager', found, 48, 5, red);
    await pictureShots(page, 'manager-search');
    await page.locator('.dialog [data-dialog-cancel]').click();

    // An administrator who holds none of the staff nodes: the table of accounts and the page of one.
    const other = await browser.newContext(options);
    const admin = await other.newPage();
    watch(admin);
    await admin.goto(`${base}/login`);
    await admin.waitForSelector('#login-submit', { timeout: 60000 });
    if (await admin.locator('#login-organization').count()) { await admin.fill('#login-organization', ORGANIZATION); }
    await admin.fill('#login-email', 'quan.tri.thu@acme.test');
    await admin.fill('#login-password', 'Smoke-Admin-Pass-1!');
    await admin.click('#login-submit');
    await admin.waitForSelector('.areas', { timeout: 60000 });
    await follow(admin, admin.locator('.areas a.area[href="members"]'));
    const account = admin.locator(`#members-table tbody tr:has(td.cell-name a:text-is("${PICTURE_OWNERS.png}"))`);
    await account.waitFor({ timeout: 30000 });
    await drawn('the table of accounts', account.locator('.portrait canvas'), 5, 5, green);
    await pictureShots(admin, 'accounts', admin.locator('#members-table tbody tr').first());
    await account.locator('td.cell-name a').click();
    await drawn('the page of an account', admin.locator('#person-head canvas'), 5, 5, green);
    await other.close();

    await page.click('#account-menu');
    await page.click('#sign-out');
    await page.waitForSelector('#login-submit', { timeout: 60000 });
    const caches = await page.evaluate(async () => {
        const keys = [];
        for (const name of await window.caches.keys()) {
            keys.push(...(await (await window.caches.open(name)).keys()).map(request => request.url));
        }
        return keys.join('\n');
    });
    const kept = `${await everythingShown(page)}\n${caches}`;
    check('after sign-out no store, cache, address or page holds a picture', !kept.includes('smoke-719') && !kept.includes(store.origin + '/object'));
    const policy = consoleLines.slice(linesBefore).filter(line => /Content Security Policy/i.test(line));
    check('the pictures raised no policy message', policy.length === 0, policy.join(' | '));
    await own.close();
    store.pageOrigin = origin;
}

// ----------------------------------------------- The file library (801). Invented rooms, names and pictures only.

const LIBRARY_ROOMS = { open: '01930000-0000-7000-8000-000000008011', closed: '01930000-0000-7000-8000-000000008012', direct: '01930000-0000-7000-8000-000000008013' };

// A drawn landscape of about the size a phone would send after shrinking: nobody is in it.
async function drawnScene(page, number) {
    const data = await page.evaluate(number => {
        const canvas = document.createElement('canvas');
        canvas.width = 1280;
        canvas.height = 960;
        const pen = canvas.getContext('2d');
        const hue = (number * 47) % 360;
        const sky = pen.createLinearGradient(0, 0, 0, 960);
        sky.addColorStop(0, `hsl(${hue}, 60%, 55%)`);
        sky.addColorStop(1, `hsl(${(hue + 60) % 360}, 70%, 85%)`);
        pen.fillStyle = sky;
        pen.fillRect(0, 0, 1280, 960);
        pen.fillStyle = 'hsl(45, 90%, 70%)';
        pen.beginPath();
        pen.arc(200 + (number * 131) % 880, 220, 90, 0, Math.PI * 2);
        pen.fill();
        let seed = number * 7919 + 1;
        const random = () => (seed = (seed * 48271) % 2147483647) / 2147483647;
        for (let hill = 0; hill < 3; hill += 1) {
            pen.fillStyle = `hsl(${(hue + 120) % 360}, 35%, ${45 - hill * 10}%)`;
            pen.beginPath();
            pen.moveTo(0, 960);
            for (let x = 0; x <= 1280; x += 80) { pen.lineTo(x, 540 + hill * 110 + random() * 120); }
            pen.lineTo(1280, 960);
            pen.fill();
        }
        for (let dot = 0; dot < 6000; dot += 1) {
            pen.fillStyle = `hsla(${(hue + 100 + random() * 60) % 360}, 30%, ${20 + random() * 50}%, 0.6)`;
            pen.fillRect(random() * 1280, 600 + random() * 360, 4, 4);
        }
        return canvas.toDataURL('image/jpeg', 0.85).split(',')[1];
    }, number);
    return Buffer.from(data, 'base64');
}

function seedLibraryFile(pg, store, number, room, body, type, name, minutesAgo, sender = null) {
    const key = `smoke-801/${number}`;
    psql(pg, 'nx_admin_smoke', `
        WITH who AS (SELECT organization_id, id FROM member WHERE ${sender ?? `display_name = '${number % 2 === 0 ? PICTURE_OWNERS.png : PICTURE_OWNERS.turned}'`}),
             stored AS (
                 INSERT INTO storage_object (organization_id, id, uploader_id, room_id, purpose, object_key, original_file_name,
                                             content_type, size_bytes, status, created_at)
                 SELECT organization_id, gen_random_uuid(), id, '${room}', 4, '${key}', '${name}', '${type}', ${body.length}, 2,
                        now() - interval '${minutesAgo} minutes' FROM who
                 RETURNING organization_id, id, uploader_id, created_at)
        INSERT INTO message (organization_id, id, room_id, seq, mod_seq, sender_id, kind, attachment_count, attachment_object_id,
                             attachment_file_name, attachment_content_type, attachment_size_bytes, attachment_width, attachment_height, created_at)
        SELECT organization_id, gen_random_uuid(), '${room}', ${number}, ${number}, uploader_id, 0, 1, id, '${name}', '${type}',
               ${body.length}, ${type === 'image/jpeg' ? 1280 : 0}, ${type === 'image/jpeg' ? 960 : 0}, created_at FROM stored`);
    store.objects.set(`/object/${key}`, { body, type });
}

const CUSTOMER_FILES = {
    account: '01930000-0000-7000-8000-000000008271', contact: '01930000-0000-7000-8000-000000008272',
    conversation: '01930000-0000-7000-8000-000000008273', name: 'Khách Ảnh Thử',
};

// An invented customer with two files sent in messages, and a picture of their own that no message holds.
function seedCustomerFiles(pg, store, picture, paper) {
    const { account, contact, conversation, name } = CUSTOMER_FILES;
    psql(pg, 'nx_admin_smoke', `
        WITH owner AS (SELECT organization_id, id FROM member WHERE email_normalized = '${OWNER_EMAIL}'),
             a AS (INSERT INTO omni_channel_account (organization_id, id, channel_kind, display_name, state, created_by_member_id)
                   SELECT organization_id, '${account}', 1, 'Trang thử', 2, id FROM owner RETURNING organization_id),
             c AS (INSERT INTO omni_contact (organization_id, id, display_name)
                   SELECT organization_id, '${contact}', '${name}' FROM a RETURNING organization_id)
        INSERT INTO omni_conversation (organization_id, id, channel_account_id, contact_id, provider_thread_id, state, kind, last_seq)
        SELECT organization_id, '${conversation}', '${account}', '${contact}', 'smoke-827', 1, 0, 2 FROM c`);
    const files = [['c1', picture, 'image/jpeg', 'anh-khach-thu.jpg'], ['c2', paper, 'application/pdf', 'don-thu.pdf'], ['avatar', picture, 'image/jpeg', 'dai-dien-thu.jpg']];
    files.forEach(([number, body, type, file], index) => {
        const key = `smoke-801/${number}`;
        const id = `01930000-0000-7000-8000-00000000828${index}`;
        psql(pg, 'nx_admin_smoke', `
            INSERT INTO storage_object (organization_id, id, purpose, object_key, original_file_name, content_type, size_bytes, status, created_at)
            SELECT organization_id, '${id}', 5, '${key}', '${file}', '${type}', ${body.length}, 2, now() - interval '${index + 1} minutes'
            FROM omni_conversation WHERE id = '${conversation}'`);
        psql(pg, 'nx_admin_smoke', number === 'avatar'
            ? `UPDATE omni_contact SET avatar_object_id = '${id}' WHERE id = '${contact}'`
            : `INSERT INTO omni_message (organization_id, conversation_id, seq, id, direction, attachment_object_id, attachment_file_name,
                                         attachment_content_type, attachment_size_bytes, delivery_state)
               SELECT organization_id, id, ${index + 1}, gen_random_uuid(), 1, '${id}', '${file}', '${type}', ${body.length}, 0
               FROM omni_conversation WHERE id = '${conversation}'`);
        store.objects.set(`/object/${key}`, { body, type });
    });
}

// ------------------------------------- Files of customer conversations: filtered from the figures and deleted (827).

async function customerFilesFlow(page, base, store, pg, shots) {
    const { contact, conversation, name } = CUSTOMER_FILES;
    await page.goto(`${base}/files`);
    await page.waitForSelector('#files-figures-open', { timeout: 60000 });

    // With the figures of senders and places open, a phone does not scroll sideways.
    const wide = page.viewportSize();
    await page.setViewportSize({ width: 390, height: 844 });
    await page.click('#files-figures-open');
    await page.waitForSelector(`.act-sender[data-id="${contact}"]`, { state: 'visible' });
    check('the files page with its figures open fits a phone', await page.evaluate(() => document.documentElement.scrollWidth <= document.documentElement.clientWidth));
    await page.keyboard.press('Escape');
    await page.waitForSelector('#files-figures', { state: 'detached' });
    await page.setViewportSize(wide);

    const press = async row => {
        if ((await page.locator('#files-figures').count()) === 0) { await page.click('#files-figures-open'); }
        await page.click(row);
    };
    const cards = page.locator('#files-grid [data-card]');
    const shows = count => page.waitForFunction(n => document.querySelectorAll('#files-grid [data-card]').length === n, count, { timeout: 15000 });

    await press(`.act-sender[data-id="${contact}"]`);
    await page.waitForURL(url => url.search === `?contact=${contact}`, { timeout: 15000 });
    await shows(2);
    check('a contact as sender shows what they sent, by id in the address',
        (await page.innerText('#files-chip-contact')).includes(name) && !(await page.title()).includes(name) && !page.url().includes('Kh'));
    await page.click('#files-chip-contact');
    await page.waitForURL(url => url.search === '', { timeout: 15000 });

    await press(`.act-place[data-id="${conversation}"]`);
    await page.waitForURL(url => url.search === `?conversation=${conversation}`, { timeout: 15000 });
    await shows(2);
    check('a customer conversation as place has a chip', (await page.innerText('#files-chip-conversation')).includes(name));
    await page.click('#files-choose-all');
    await page.waitForSelector('#files-bar', { timeout: 15000 });
    await shots('customer', false);
    await page.click('#files-bar-delete');
    await page.waitForSelector('#files-delete-dialog', { timeout: 15000 });
    check('the question says that the platform keeps its copy',
        (await page.innerText('#files-delete-platform')) === 'Zalo hoặc Facebook vẫn giữ bản của họ.');
    await shots('customer-delete', false);
    await page.click('#files-delete-confirm');
    await page.waitForSelector('#files-result-deleted', { timeout: 30000 });
    check('both files of the customer are deleted', (await page.innerText('#files-result-deleted')).includes('Đã xóa 2 tệp'));
    await page.click('#files-result-close');
    check('the server marked the file of both customer messages removed', psqlScalar(pg, 'nx_admin_smoke',
        `SELECT count(*) FROM omni_message WHERE conversation_id = '${conversation}' AND attachment_removed_at IS NOT NULL`) === '2');

    // What is left of the customer is their own picture.
    await page.goto(`${base}/files?where=customers`);
    await shows(1);
    check('a file of a customer that no message holds has no tick box', (await page.locator('#files-grid [data-tick]').count()) === 0);
    await cards.first().click();
    await page.waitForSelector('#files-not-deleted-here', { timeout: 15000 });
    check('and its detail says why', (await page.innerText('#files-not-deleted-here')).includes('Không tin nhắn nào'));
    await shots('customer-picture', false);
    await page.click('#files-close');
}

function clearLibrary(pg) {
    psql(pg, 'nx_admin_smoke', `
        DELETE FROM omni_message WHERE conversation_id = '${CUSTOMER_FILES.conversation}';
        DELETE FROM omni_conversation WHERE id = '${CUSTOMER_FILES.conversation}';
        DELETE FROM omni_contact WHERE id = '${CUSTOMER_FILES.contact}';
        DELETE FROM omni_channel_account WHERE id = '${CUSTOMER_FILES.account}'`);
    const rooms = Object.values(LIBRARY_ROOMS).map(id => `'${id}'`).join(',');
    psql(pg, 'nx_admin_smoke', `
        DELETE FROM message WHERE room_id IN (${rooms});
        DELETE FROM storage_object WHERE object_key LIKE 'smoke-801/%';
        DELETE FROM room WHERE id IN (${rooms})`);
}

async function fileLibraryFlow(browser, base, store, watch, pg, consoleLines) {
    const origin = store.pageOrigin;
    const linesBefore = consoleLines.length;
    store.pageOrigin = base;
    const context = await browser.newContext({
        locale: 'vi-VN', viewport: { width: 1366, height: 768 }, deviceScaleFactor: process.env.NX_SMOKE_SHOTS ? 2 : 1,
        serviceWorkers: process.env.NX_SMOKE_SHOTS ? 'block' : 'allow',
    });
    const page = await context.newPage();
    watch(page);
    await signIn(page, base);
    await page.waitForSelector('#overview-verdict', { timeout: 60000 });

    psql(pg, 'nx_admin_smoke', `
        WITH owner AS (SELECT organization_id, id FROM member WHERE email_normalized = '${OWNER_EMAIL}'),
             other AS (SELECT id FROM member WHERE display_name = '${PICTURE_OWNERS.png}')
        INSERT INTO room (organization_id, id, kind, name, dm_low, dm_high, created_by)
        SELECT organization_id, r.id::uuid, r.kind, r.name,
               CASE WHEN r.kind = 1 THEN LEAST(owner.id, other.id) END, CASE WHEN r.kind = 1 THEN GREATEST(owner.id, other.id) END, owner.id
        FROM owner, other,
             (VALUES ('${LIBRARY_ROOMS.open}', 2, 'Ảnh hoạt động thử'), ('${LIBRARY_ROOMS.closed}', 3, 'Nhóm kín thử'),
                     ('${LIBRARY_ROOMS.direct}', 1, NULL)) AS r(id, kind, name)`);
    let bytes = 0;
    for (let number = 1; number <= 24; number += 1) {
        const body = await drawnScene(page, number);
        bytes += body.length;
        seedLibraryFile(pg, store, number, LIBRARY_ROOMS.open, body, 'image/jpeg', `canh-thu-${number}.jpg`, 10 + number);
    }
    const paper = Buffer.from('%PDF-1.4\n% a stand-in document\n%%EOF\n');
    seedLibraryFile(pg, store, 25, LIBRARY_ROOMS.open, paper, 'application/pdf', 'ke-hoach-thu.pdf', 3);
    seedLibraryFile(pg, store, 26, LIBRARY_ROOMS.closed, paper, 'application/pdf', 'bi-mat-kin.pdf', 1);
    seedLibraryFile(pg, store, 27, LIBRARY_ROOMS.direct, paper, 'application/pdf', 'bi-mat-rieng.pdf', 2);
    log(`file library: 24 pictures of ${bytes} bytes in all`);

    const asked = () => store.browser.filter(line => line.startsWith('GET /object/smoke-801/')).length;
    const drawnCards = () => page.locator('#files-grid canvas').evaluateAll(all => all.filter(c => !c.hidden && c.width > 0).length);
    const shots = async (label, fullPage) => {
        const dir = process.env.NX_SMOKE_SHOTS;
        if (!dir) { return; }
        mkdirSync(dir, { recursive: true });
        for (const colorScheme of ['light', 'dark']) {
            for (const [width, height] of [[1920, 1080], [1366, 768], [390, 844]]) {
                await page.emulateMedia({ colorScheme });
                await page.setViewportSize({ width, height });
                await sleep(2500);
                await page.screenshot({ path: join(dir, `files-${label}-${colorScheme}-${width}.png`), fullPage });
                const overflow = await page.evaluate(() => document.documentElement.scrollWidth - document.documentElement.clientWidth);
                check(`files ${label} ${colorScheme} ${width}px: no horizontal page overflow`, overflow <= 0, `overflow ${overflow}px`);
            }
        }
        await page.emulateMedia({ colorScheme: null });
        await page.setViewportSize({ width: 1366, height: 768 });
    };

    await page.click('nav a[href="settings"]:visible');
    await pageLink(page, 'files').click();
    await page.waitForSelector('#files-grid [data-card]', { timeout: 30000 });
    await page.waitForFunction(() => [...document.querySelectorAll('#files-grid canvas')].filter(c => !c.hidden && c.width > 0).length >= 3,
        null, { timeout: 30000 });
    check('the pictures on screen are drawn, and at most 240 px', await page.locator('#files-grid canvas').evaluateAll(
        all => all.filter(c => !c.hidden).every(c => c.width <= 240 && c.height <= 240)), String(await drawnCards()));
    const closed = page.locator('#files-grid .file-card:has(.file-mark--lock)');
    check('the files of the private channel and of the 1-1 message are closed cards', (await closed.count()) === 2, String(await closed.count()));
    check('and name neither the file nor the private room', !(await page.content()).includes('bi-mat')
        && !(await closed.allInnerTexts()).join().includes('Nhóm kín thử'));
    // Reaching the card brings other cards into view, whose small pictures load by themselves: let them finish first.
    await closed.first().scrollIntoViewIfNeeded();
    await closed.last().scrollIntoViewIfNeeded();
    await closed.first().scrollIntoViewIfNeeded();
    for (let seen = -1; seen !== asked();) {
        seen = asked();
        await sleep(2500);
    }
    const beforeClosed = asked();
    await closed.first().click();
    await page.waitForSelector('#files-why', { timeout: 15000 });
    check('a closed file offers no download and asks the store for nothing',
        (await page.locator('#files-download, #files-picture').count()) === 0 && asked() === beforeClosed);
    await shots('closed', false);
    await page.click('#files-close');
    await shots('page', false);

    await page.selectOption('#files-kind', 'Picture').catch(async () => {
        await page.click('#files-filter-toggle');
        await page.selectOption('#files-kind', 'Picture');
    });
    await page.waitForURL(/files\?kind=picture$/, { timeout: 15000 });
    await page.waitForSelector('#files-grid .file-mark--lock', { state: 'detached', timeout: 15000 });
    // The run's other steps keep pictures of their own: this is the newest of the ones seeded here.
    const card = page.locator('#files-grid [data-card]:has-text("canh-thu-")').first();
    await card.click();
    await page.waitForFunction(() => { const c = document.getElementById('files-picture'); return c && !c.hidden && c.width > 0; },
        null, { timeout: 30000 });
    check('the picture of the dialog is drawn', true);
    await shots('dialog', false);
    const download = page.waitForEvent('download', { timeout: 30000 });
    await page.click('#files-download');
    const saved = await download;
    check('the download is saved under its name', saved.suggestedFilename() === 'canh-thu-1.jpg', saved.suggestedFilename());
    await page.click('#files-close');
    await page.waitForSelector('#files-picture', { state: 'detached' });
    const kept = await page.evaluate(() => [location.href, document.title, JSON.stringify({ ...localStorage }),
        JSON.stringify({ ...sessionStorage })].join('\n'));
    check('the address, title and browser storage name no file, person or place',
        !['canh-thu', PICTURE_OWNERS.png, PICTURE_OWNERS.turned, 'hoạt động thử', 'signature='].some(t => kept.includes(t)), kept);
    check('the browser console shows no link', !consoleLines.slice(linesBefore).some(line => line.includes('smoke-801')));

    // Before the deletion: it makes the server read the figures afresh, which it otherwise keeps for a while.
    seedCustomerFiles(pg, store, await drawnScene(page, 31), Buffer.from('%PDF-1.4\n%%EOF\n'));
    await deleteTwoLibraryFiles(page, shots, pg);
    await customerFilesFlow(page, base, store, pg, shots);
    await context.close();
    await refuseALibraryFileForItsRank(browser, base, store, watch, pg);
    clearLibrary(pg);
    store.pageOrigin = origin;
}

// ------------------------------------------------ Deleting from the file library (802).

const LIBRARY_CARD = '#files-grid li:has([data-card]:has-text("canh-thu-"))';

async function deleteTwoLibraryFiles(page, shots, pg) {
    const cards = page.locator('#files-grid [data-card]');
    const before = await cards.count();
    const ticks = page.locator(`${LIBRARY_CARD} [data-tick]`);
    const chosen = [await ticks.nth(0).getAttribute('data-tick'), await ticks.nth(1).getAttribute('data-tick')];
    const size = await ticks.nth(0).boundingBox();
    check('the tick box of a card is at least 44 px to press', size.width >= 44 && size.height >= 44, `${size.width}x${size.height}`);
    await ticks.nth(0).focus();
    await page.keyboard.press('Space');
    await ticks.nth(1).click();
    await page.waitForSelector('#files-bar', { timeout: 15000 });
    check('the bar counts the two files chosen', (await page.innerText('#files-bar-count')).startsWith('Đã chọn 2 tệp'));
    await shots('bar', false);
    await page.evaluate(() => window.scrollTo(0, document.documentElement.scrollHeight));
    const last = await page.locator('#files-grid li').last().boundingBox();
    const bar = await page.locator('#files-bar').boundingBox();
    check('at the end of the list the bar covers no card', last.y + last.height <= bar.y + 1, `${last.y + last.height} > ${bar.y}`);

    await page.click('#files-bar-delete');
    await page.waitForSelector('#files-delete-dialog', { timeout: 15000 });
    check('the question starts on Cancel', await page.evaluate(() => document.activeElement?.id === 'files-delete-cancel'));
    check('the forwarded copies are not ticked', !(await page.isChecked('#files-delete-copies')));
    await shots('delete-dialog', false);
    await page.click('#files-delete-confirm');
    await page.waitForSelector('#files-result-deleted', { timeout: 30000 });
    check('the result says that both files are deleted', (await page.innerText('#files-result-deleted')).includes('Đã xóa 2 tệp'));
    check('and what will be freed, not what was', (await page.innerText('#files-result-freed')).includes('sẽ được giải phóng'));
    await shots('delete-result', false);
    await page.click('#files-result-close');
    await page.waitForSelector('#files-delete-dialog', { state: 'detached' });
    check('the two cards are gone and the others stay', (await cards.count()) === before - 2
        && (await page.locator(chosen.map(id => `[data-card="${id}"]`).join(',')).count()) === 0, `${await cards.count()} of ${before}`);
    check('the server marked the file of both messages removed', psqlScalar(pg, 'nx_admin_smoke',
        `SELECT count(*) FROM message WHERE attachment_object_id IN ('${chosen.join("','")}') AND attachment_removed_at IS NOT NULL`) === '2');
}

// Both rights, and a lower rank than the sender of the file: the server refuses that one file.
async function refuseALibraryFileForItsRank(browser, base, store, watch, pg) {
    seedLibraryFile(pg, store, 30, LIBRARY_ROOMS.open, Buffer.from('%PDF-1.4\n%%EOF\n'), 'application/pdf', 'cua-chu-thu.pdf', 0,
        `email_normalized = '${OWNER_EMAIL}'`);
    psql(pg, 'nx_admin_smoke', `
        WITH m AS (INSERT INTO member (organization_id, id, display_name, email_normalized, organization_role, status, password_hash)
                   SELECT o.organization_id, gen_random_uuid(), 'Người Dọn Tệp', 'cleaner@acme.test', s.organization_role, o.status, o.password_hash
                   FROM member o JOIN member s ON s.organization_id = o.organization_id AND s.email_normalized = 'le.van.thu@acme.test'
                   WHERE o.email_normalized = '${OWNER_EMAIL}'
                   RETURNING organization_id, id),
             r AS (INSERT INTO organization_role (organization_id, id, slug, display_name, priority, authority_tier, permissions)
                   SELECT m.organization_id, gen_random_uuid(), 'library-cleaner', 'Library cleaner', 108, b.authority_tier,
                          ARRAY['compliance.file.read', 'compliance.file.delete']
                   FROM m JOIN organization_role b ON b.organization_id = m.organization_id AND b.slug = 'member'
                   RETURNING organization_id, id)
        INSERT INTO member_role (organization_id, member_id, role_id)
        SELECT m.organization_id, m.id, r.id FROM m JOIN r ON r.organization_id = m.organization_id`);
    const context = await browser.newContext({ locale: 'vi-VN', viewport: { width: 1366, height: 768 }, serviceWorkers: 'block' });
    const page = await context.newPage();
    watch(page);
    await page.goto(`${base}/login`);
    await page.waitForSelector('#login-submit', { timeout: 60000 });
    if (await page.locator('#login-organization').count()) { await page.fill('#login-organization', ORGANIZATION); }
    await page.fill('#login-email', 'cleaner@acme.test');
    await page.fill('#login-password', OWNER_PASSWORD);
    await page.click('#login-submit');
    await page.waitForSelector('#pn-accept, #account-menu', { timeout: 60000 });
    if (await page.locator('#pn-accept').count()) {
        await page.check('#pn-accept');
        await page.click('#pn-continue');
        await page.waitForSelector('#account-menu', { timeout: 60000 });
    }
    await page.goto(`${base}/files`);
    await page.waitForSelector('#files-grid [data-card]', { timeout: 60000 });
    // The newest file is the owner's.
    const tick = page.locator('#files-grid li:has([data-card]:has-text("cua-chu-thu")) [data-tick]');
    const id = await tick.getAttribute('data-tick');
    await tick.click();
    await page.click('#files-bar-delete');
    await page.click('#files-delete-confirm');
    await page.waitForSelector('#files-result-refused', { timeout: 30000 });
    check('a file of a sender of a higher rank is refused', (await page.innerText('#files-result-refused')).includes('1 tệp')
        && (await page.innerText('#files-result-deleted')).includes('Đã xóa 0 tệp'));
    await page.click('#files-result-close');
    check('it stays on the page, unticked', (await page.locator(`[data-card="${id}"]`).count()) === 1
        && (await page.locator('#files-bar').count()) === 0);
    await context.close();
}

async function main() {
    const pg = await startPostgres();
    const store = await startStorage();
    const elsewhere = await startElsewhere();
    const host = await startHost(pg, store.origin);
    log(`Nx.Host listening on ${host.wsUrl}`);

    const root = publishPortal();
    check('publish produced index.html, _headers and _redirects',
        ['index.html', '_headers', '_redirects'].every(name => existsSync(join(root, name))));
    const settings = {
        Server: { WebSocketUrl: host.wsUrl, PublicKeyHex: host.publicKey, OrganizationSlug: '' },
        Storage: { Origin: store.origin },
    };
    writeFileSync(join(root, 'appsettings.json'), JSON.stringify(settings, null, 2));
    // The precompressed copies still hold the template: drop them so the edited file is what gets served.
    rmSync(join(root, 'appsettings.json.br'), { force: true });
    rmSync(join(root, 'appsettings.json.gz'), { force: true });
    // What the deploy workflow does to the policy: the one address after "wss:", nothing else.
    const headersFile = join(root, '_headers');
    const headers = readFileSync(headersFile, 'utf8');
    check('the published policy has one connect-src with wss:', headers.split("connect-src 'self' wss:").length === 2);
    writeFileSync(headersFile, headers.replace("connect-src 'self' wss:", `connect-src 'self' wss: ${store.origin}`));
    const site = await serve(root);
    store.pageOrigin = site.base;
    log(`portal served at ${site.base}`);

    // A download keeps a Vietnamese name only under a UTF-8 locale.
    const browser = await chromium.launch({ env: { ...process.env, LANG: 'C.UTF-8' } });
    cleanups.push(() => browser.close());

    const consoleLines = [];
    const watched = [];
    // A link is a credential: the browser's own lines lose their query strings before anything prints them.
    const keep = line => consoleLines.push(line.replace(/\?[^\s'"]*/g, '?…'));
    const watch = page => {
        watched.push(page);
        page.on('console', message => keep(`[${message.type()}] ${message.text()}`));
        page.on('pageerror', error => keep(`[pageerror] ${error.message}`));
        page.on('requestfailed', request => keep(`[requestfailed] ${request.url()} ${request.failure()?.errorText}`));
    };

    try {
        // ---- Configuration error: a malformed (non-empty) key never opens a WebSocket and never falls back to TOFU.
        {
            const context = await browser.newContext({ locale: 'vi-VN' });
            const page = await context.newPage();
            watch(page);
            let sockets = 0;
            page.on('websocket', () => { sockets += 1; });
            site.appsettings = { Server: { WebSocketUrl: host.wsUrl, PublicKeyHex: 'zz', OrganizationSlug: '' } };
            await page.goto(`${site.base}/login`);
            await page.waitForSelector('section.card[role="alert"]', { timeout: 60000 });
            await sleep(1500);
            const configText = await page.evaluate(() => document.body.innerText);
            check('malformed PublicKeyHex shows the configuration error page', configText.includes('Cấu hình máy chủ'), configText.slice(0, 200));
            check('malformed PublicKeyHex opens no WebSocket', sockets === 0, `sockets=${sockets}`);
            site.appsettings = null;
            await context.close();
        }

        // ---- Empty key: warning, fingerprint confirmation, stored key, hard mismatch.
        {
            const context = await browser.newContext({ locale: 'vi-VN' });
            const page = await context.newPage();
            watch(page);
            const wsUri = new URL(host.wsUrl);
            const storageKey = `nx.admin.server-key:${wsUri.hostname}:${wsUri.port || '443'}`.toLowerCase();
            site.appsettings = { Server: { WebSocketUrl: host.wsUrl, PublicKeyHex: '', OrganizationSlug: '' } };
            await page.goto(`${site.base}/login`);
            await page.waitForSelector('#trust-fingerprint', { timeout: 60000 });
            const fingerprint = (await page.textContent('#trust-fingerprint')) ?? '';
            check('empty PublicKeyHex shows a non-empty fingerprint', /^[0-9A-F]{4}(-[0-9A-F]{4}){5}$/.test(fingerprint.trim()), fingerprint);
            check('empty PublicKeyHex shows no sign-in form before confirmation', (await page.locator('#login-email, form input[type=password]').count()) === 0);
            check('nothing is stored before confirmation', (await page.evaluate(k => window.localStorage.getItem(k), storageKey)) === null);

            // Language and theme can be chosen before there is a server or an account.
            await page.click('#lang-switch');
            await page.waitForSelector('html[lang="en"] #trust-fingerprint', { timeout: 60000 });
            check('before sign-in the language can be changed', (await page.textContent('#trust-confirm'))?.includes('Trust') ?? false,
                String(await page.textContent('#trust-confirm')));
            await page.check('#theme-dark');
            check('before sign-in the theme can be changed',
                (await page.evaluate(() => document.documentElement.getAttribute('data-theme'))) === 'dark');
            await page.check('#theme-system');
            for (const width of [1440, 900, 360]) {
                await page.setViewportSize({ width, height: 800 });
                const places = await page.evaluate(() => {
                    const boxes = [...document.querySelectorAll('.auth__preferences .segmented')].map(e => e.getBoundingClientRect());
                    const title = document.querySelector('.auth h1').getBoundingClientRect();
                    const form = document.querySelector('.auth .card').getBoundingClientRect();
                    const narrow = window.innerWidth < 900;
                    return {
                        inside: boxes.length === 2 && boxes.every(b => b.left >= 0 && b.right <= window.innerWidth && (narrow ? b.top >= form.bottom : b.bottom <= title.top)),
                        sideways: document.documentElement.scrollWidth - document.documentElement.clientWidth,
                    };
                });
                check(`before sign-in ${width}px: both choices stand ${width < 900 ? 'below' : 'above'} the form`, places.inside && places.sideways <= 0, JSON.stringify(places));
                if (process.env.NX_SMOKE_SHOTS) {
                    mkdirSync(process.env.NX_SMOKE_SHOTS, { recursive: true });
                    await page.screenshot({ path: join(process.env.NX_SMOKE_SHOTS, `entry-${width}.png`) });
                }
            }
            await page.setViewportSize({ width: 1280, height: 720 });
            await page.click('#lang-switch');
            await page.waitForSelector('html[lang="vi"] #trust-fingerprint', { timeout: 60000 });

            await page.click('#trust-confirm');
            await page.waitForSelector('input[type=password]', { timeout: 60000 });
            const stored = await page.evaluate(k => window.localStorage.getItem(k), storageKey);
            check('confirming stores the server key under nx.admin.server-key:<host:port>', /^[0-9a-fA-F]{64}$/.test(stored ?? ''), String(stored));

            await page.reload();
            await page.waitForSelector('input[type=password]', { timeout: 60000 });
            check('a reload goes straight to sign-in without a prompt', (await page.locator('#trust-confirm').count()) === 0);
            await page.setViewportSize({ width: 390, height: 844 });
            const inView = await page.evaluate(() => ['#login-email', '#login-password', '#login-submit']
                .every(selector => document.querySelector(selector).getBoundingClientRect().bottom <= window.innerHeight)
                && document.querySelector('.auth__hero').getBoundingClientRect().height <= 96);
            check('390x844: e-mail, password and button are seen without scrolling, under a low strip', inView);
            check('390x844: the language can be changed', await page.locator('#lang-switch').isVisible());
            await page.setViewportSize({ width: 1280, height: 720 });

            // ---- Choose another server by typing it (per-server session scope, wss-only transport).
            const firstHost = storageKey.slice('nx.admin.server-key:'.length);
            const sessionKey = `nx.admin.session:${firstHost}`;
            const shownHost = (await page.locator('#login-server').innerText()).trim();
            await page.click('#login-change-server');
            await page.fill('#server-input', wsUri.host);
            await page.click('#server-submit');
            await page.waitForSelector('#login-server', { timeout: 60000 });
            check('typing the same host keeps #login-server unchanged', (await page.locator('#login-server').innerText()).trim() === shownHost);
            check('the typed server is stored under nx.admin.server', (await page.evaluate(() => window.localStorage.getItem('nx.admin.server'))) !== null);

            await page.click('#login-change-server');
            await page.fill('#server-input', 'ws://example.com');
            await page.click('#server-submit');
            await page.waitForSelector('#server-error', { timeout: 10000 });
            check('ws:// to a non-loopback host shows #server-error', await page.locator('#server-error').isVisible());

            await page.evaluate(([key, value]) => window.sessionStorage.setItem(key, value), [sessionKey, '{"token":"nxs_probe"}']);
            await page.fill('#server-input', '127.0.0.1:9');
            await page.click('#server-submit');
            await page.waitForSelector('#trust-change-server', { timeout: 60000 });
            const otherSession = await page.evaluate(() => Object.keys(window.sessionStorage).filter(k => k.startsWith('nx.admin.session:')));
            check('after switching to a second host the first host session entry is left untouched and unused',
                otherSession.includes(sessionKey) && (await page.locator('#login-email').count()) === 0, JSON.stringify(otherSession));
            await page.click('#trust-change-server');
            await page.click('#server-reset');
            await page.waitForSelector('#login-server', { timeout: 60000 });
            check('"use the configured server" returns to the first host', (await page.locator('#login-server').innerText()).trim() === shownHost);

            await page.evaluate(k => window.localStorage.setItem(k, 'f'.repeat(64)), storageKey);
            await page.reload();
            await page.waitForSelector('[role=alert]', { timeout: 60000 });
            check('a changed key is a hard mismatch with no confirm button', (await page.locator('#trust-confirm').count()) === 0);
            site.appsettings = null;
            await context.close();
        }

        // ---- Sign-in, members, roles, reload.
        const context = await browser.newContext({ locale: 'vi-VN' });
        const page = await context.newPage();
        watch(page);
        await signIn(page, site.base);
        await page.waitForSelector('#overview-activity .activity li', { timeout: 60000 });
        await page.waitForSelector('#overview-care .stat');
        const [labelSize, valueSize] = await page.$eval('#overview-care .stat', stat =>
            ['dt', 'dd'].map(tag => parseFloat(getComputedStyle(stat.querySelector(tag)).fontSize)));
        check('overview: a figure is larger than its label', valueSize > labelSize, `label ${labelSize}px, figure ${valueSize}px`);
        check('a member lands on /overview after sign-in', page.url().endsWith('/overview'));
        check('the overview comes first in the navigation', (await page.locator('.areas a.area').first().getAttribute('href')) === 'overview');
        const verdict = (await page.innerText('#overview-verdict')).trim();
        const noChannel = 'Chưa kết nối kênh nào, nên khách chưa nhắn tới được.';
        check('with no channel account the overview says so and never that all is well', verdict === noChannel, verdict);
        const team = (await page.innerText('#overview-members')).replace(/\s+/g, ' ');
        check('the team card counts the owner as active',
            team.includes('Kênh đang hoạt động 0 / 0') && team.includes('Nhân viên đang hoạt động 1'), team);
        check('on a first day both first steps are offered',
            (await page.locator('#overview-start-channel').count()) === 1 && (await page.locator('#overview-start-member').count()) === 1);
        check('the customer block shows its four numbers', (await page.locator('#overview-care .stat').count()) === 4);

        // The customer block fails on its own: the figures it alone reads are taken away for one load.
        psql(pg, 'nx_admin_smoke', 'REVOKE SELECT ON omni_care_count FROM nx_app');
        await page.reload();
        await page.waitForSelector('#overview-care .notice', { timeout: 60000 });
        await page.waitForSelector('#overview-activity .activity li', { timeout: 60000 });
        check('a failing customer block leaves the verdict as it is and offers no retry of it',
            (await page.innerText('#overview-verdict')).trim() === noChannel && (await page.locator('#overview-verdict-retry').count()) === 0);
        psql(pg, 'nx_admin_smoke', 'GRANT SELECT ON omni_care_count TO nx_app');
        await page.click('#overview-care .act-retry');
        await page.waitForSelector('#overview-care .stat', { timeout: 30000 });
        check('its own retry loads it', (await page.locator('#overview-care .notice').count()) === 0);

        await page.goto(`${site.base}/khong-co-trang-nay`);
        await page.waitForSelector('#not-found-home', { timeout: 60000 });
        check('an unknown address says so inside the frame',
            (await page.innerText('main h1')).trim() === 'Không có trang này' && (await page.locator('.areas').count()) === 1);
        await page.click('#not-found-home');
        await page.waitForSelector('#overview-verdict', { timeout: 30000 });
        check('its button opens the overview', page.url().endsWith('/overview'));
        await openMembers(page);
        check('members page lists the owner', page.url().endsWith('/members'), page.url());

        await page.click('nav a[href="roles"]:visible');
        await page.waitForSelector('#roles-new');
        await page.click('#roles-new');
        await page.fill('#role-name', 'Smoke role');
        await unfold(page, '[data-group="account"]');
        await page.locator('input.act-perm').first().check();
        await saveRole(page);
        await page.waitForSelector(`tr[data-role="${ROLE_SLUG}"]`, { timeout: 30000 });
        check('custom role created and listed', true);

        await page.reload();
        await page.waitForSelector(`tr[data-role="${ROLE_SLUG}"]`, { timeout: 60000 });
        check('still signed in after reload and the role is listed', (await page.locator('#login-submit').count()) === 0);

        await rolePageFlow(page, pg);
        await rolesInsight(page);

        // ---- Member administration (prompt 29): provision, lock, status cell, audit log, devices.
        {
            const memberName = 'Smoke Member';
            await openAccounts(page);
            await page.waitForSelector('#members-add');
            await page.click('#members-add');
            await page.fill('#pa-name', memberName);
            await page.check('#pa-sign-in');
            await page.fill('#pa-email', 'smoke.member@acme.test');
            await page.fill('#pa-password', 'Smoke-Member-Pass-1!');
            await page.click('#pa-submit');
            await page.waitForSelector('#staff-tabs', { timeout: 30000 });
            await openAccounts(page);
            const memberRow = page.locator(`tr:has(td.person-name a:text-is("${memberName}"))`);
            await memberRow.waitFor({ timeout: 30000 });
            check('provisioned member is listed with an active status',
                !(await memberRow.locator('td.person-sign-in').innerText()).includes('Đã khóa'));
            const ownerRow = page.locator(`tr:has(td.person-name a:text-is("${OWNER_NAME}"))`);
            check('the signed-in owner row has no lock, edit or reset action',
                (await ownerRow.locator('.act-lock, .act-edit, .act-reset').count()) === 0);
            await accountCheck(page);
            await ownerRow.waitFor();

            // Row menus: the keyboard, focus that leaves, and a list that changes under an open menu.
            const openMenus = () => page.locator('.menu:popover-open').count();
            const focused = () => page.evaluate(() => document.activeElement?.id || document.activeElement?.className || '');
            const trigger = memberRow.locator('.menu__trigger');
            await trigger.press('Enter');
            await page.waitForSelector('.menu.is-placed');
            await page.keyboard.press('ArrowDown');
            const onItem = (await focused()).includes('menu__item');
            await page.keyboard.press('Escape');
            check('a row menu opens and moves by keyboard, and Escape puts focus back on its button',
                onItem && (await openMenus()) === 0 && (await focused()).includes('menu__trigger'), await focused());

            await openRowMenu(memberRow);
            await page.focus('#people-search');
            await page.keyboard.press('End');
            check('focus that leaves an open row menu closes it and keeps its own keys',
                (await openMenus()) === 0 && (await focused()) === 'people-search', await focused());

            await page.fill('#people-search', memberName);
            await ownerRow.waitFor({ state: 'detached' });
            await openRowMenu(memberRow);
            // Cleared without taking focus: the list is asked again, and the owner's row comes back above.
            await page.$eval('#people-search', box => { box.value = ''; box.dispatchEvent(new Event('input', { bubbles: true })); });
            await ownerRow.waitFor();
            const menuOwner = await page.evaluate(() => document.querySelector('.menu:popover-open')?.closest('tr')?.querySelector('.person-name')?.textContent ?? null);
            check('an open row menu never ends up on another member when a row appears above', menuOwner === null || menuOwner === memberName, String(menuOwner));
            await page.keyboard.press('Escape');

            await openRowMenu(memberRow);
            await memberRow.locator('.act-lock').click();
            await page.click('#lock-confirm');
            await page.waitForFunction(
                name => [...document.querySelectorAll('tr')].some(r => r.querySelector('td.person-name')?.textContent === name
                    && r.querySelector('td.person-sign-in .badge')?.textContent.trim() === 'Đã khóa'),
                memberName, { timeout: 30000 });
            check('locking the member changes its status cell to "Đã khóa"', true);

            await page.click('nav a[href="audit"]:visible');
            await page.waitForSelector('tr.audit-row', { timeout: 30000 });
            const newest = page.locator('tr.audit-row').first();
            const newestText = await newest.innerText();
            check('/audit newest row names the owner as actor and the locked member as target',
                newestText.includes(OWNER_NAME) && newestText.includes(memberName) && newestText.includes('đã khóa tài khoản'), newestText);
            const unsafe = await page.evaluate(() => document.querySelectorAll('#audit-table img, #audit-table script').length);
            check('the audit table renders data as text only', unsafe === 0);
            await auditFlow(page, site.base, memberName, watch);
            await requestsFlow(page, pg);

            await openAccounts(page);
            await memberRow.waitFor({ timeout: 30000 });
            await openRowMenu(memberRow);
            await memberRow.locator('.act-devices').click();
            await page.waitForSelector('#sessions-table');
            check('the devices button opens /members/{id}/sessions', /\/members\/[0-9a-f-]{36}\/sessions$/.test(page.url()));
        }


        await bulkAndImport(page, site.base, browser);

        // ---- Channel accounts (prompt 40): list, shell notice, Zalo QR dialog, responsive nav, storage hygiene.
        {
            await page.click('nav a[href="channels"]:visible');
            await page.waitForSelector('#channels-table', { timeout: 30000 });
            await page.waitForSelector('.state--empty', { timeout: 30000 });
            check('/channels shows the empty state and no relogin notice',
                (await page.locator('.state--empty').innerText()).includes('Chưa có tài khoản kênh nào')
                && (await page.locator('#relogin-notice').count()) === 0
                && (await page.locator('.areas a.area--channels .nav__badge').count()) === 0);

            psql(pg, 'nx_admin_smoke',
                "INSERT INTO omni_channel_account (organization_id, id, channel_kind, display_name, external_account_uid, state, state_reason, created_by_member_id) " +
                "SELECT o.id, gen_random_uuid(), 1, 'Zalo Smoke', 'smoke-uid', 4, 'session_expired', m.id " +
                `FROM organization o JOIN member m ON m.organization_id = o.id WHERE o.slug = '${ORGANIZATION}' AND m.email_normalized = '${OWNER_EMAIL}'`);
            await page.reload();
            await page.waitForSelector('tr:has(td.channel-name:has-text("Zalo Smoke"))', { timeout: 60000 });
            const channelRow = page.locator('tr:has(td.channel-name:has-text("Zalo Smoke"))');
            check('the account row shows the danger badge "Cần đăng nhập lại" with the reason text',
                (await channelRow.locator('.badge--danger').innerText()).trim() === 'Cần đăng nhập lại'
                && (await channelRow.innerText()).includes('Phiên Zalo đã hết hạn'));
            check('a Zalo account that needs a login shows the relogin button (no "unsupported" text)',
                (await channelRow.locator('.act-relogin').count()) === 1 && !(await channelRow.innerText()).includes('chưa hỗ trợ đăng nhập lại'));
            await page.click('#alerts-button');
            await page.locator('#relogin-notice').waitFor({ timeout: 10000 });
            check('the list behind the button names the account on /channels', await page.locator('#relogin-notice').isVisible());
            check('the number of the button is what its list names and what the menu counts',
                (await page.locator('#alerts-count').innerText()).trim() === '1'
                && (await page.locator('#alerts-menu a').count()) === 1
                && (await page.locator('.areas a.area .nav__badge').evaluateAll(badges => badges.reduce((sum, b) => sum + Number(b.textContent), 0))) === 1);
            await page.keyboard.press('Escape');
            // The red numbers a person sees, at each of the three widths: none may be drawn twice.
            const wide = page.viewportSize();
            for (const width of [1440, 1000, 390]) {
                await page.setViewportSize({ width, height: 768 });
                const seen = await page.locator('.nav__badge').evaluateAll(badges => badges.filter(b => b.checkVisibility()).map(b => Number(b.textContent)));
                check(`at ${width} px the red numbers seen add up to the number of the button`, seen.reduce((sum, n) => sum + n, 0) === 1, seen.join(', '));
            }
            await page.setViewportSize(wide);
            check('the nav badge reads 1', (await page.locator('.areas a.area--channels .nav__badge').innerText()).trim() === '1');
            await page.click('nav a[href="overview"]:visible');
            const reloginItem = page.locator('#overview-verdict .verdict-list a[href="channels"]');
            await reloginItem.waitFor({ timeout: 30000 });
            check('the overview verdict names the account that needs a sign-in',
                (await reloginItem.innerText()).replace(/\s+/g, ' ').trim() === 'Tài khoản kênh cần đăng nhập lại 1', await reloginItem.innerText());
            check('the overview does not repeat it in the relogin notice', (await page.locator('#relogin-notice').count()) === 0);
            const size = page.viewportSize();
            await page.setViewportSize({ width: 1366, height: 768 });
            await page.waitForSelector('#overview-care .stat', { timeout: 30000 });
            const bottom = await page.evaluate(() => document.querySelector('#overview-care').getBoundingClientRect().bottom);
            check('1366x768: with a trouble the first two blocks are seen without scrolling', bottom <= 768, `${bottom}px`);
            await page.setViewportSize(size);
            await reloginItem.click();
            await page.waitForSelector('#channels-table');
            check('the verdict item opens /channels', page.url().endsWith('/channels'));
            await openAccounts(page);
            await page.waitForSelector('#people-table');
            await page.click('#alerts-button');
            await page.locator('#relogin-notice').waitFor({ timeout: 10000 });
            check('the list behind the button names the account on /members too', await page.locator('#relogin-notice').isVisible());
            await page.keyboard.press('Escape');

            // Live update: a second account that needs a login raises the count without a reload, and clears when fixed.
            psql(pg, 'nx_admin_smoke',
                "INSERT INTO omni_channel_account (organization_id, id, channel_kind, display_name, external_account_uid, state, state_reason, created_by_member_id) " +
                "SELECT organization_id, gen_random_uuid(), 1, 'Zalo Live', 'live-uid', 4, 'duplicate_connection', created_by_member_id FROM omni_channel_account WHERE external_account_uid = 'smoke-uid'");
            psql(pg, 'nx_admin_smoke',
                "SELECT pg_notify('nx_omni_account', organization_id::text || ':' || id::text) FROM omni_channel_account WHERE external_account_uid = 'live-uid'");
            await page.waitForFunction(() => document.querySelector('.areas a.area--channels .nav__badge')?.textContent.trim() === '2', null, { timeout: 15000 });
            check('a second account that needs a login raises the nav badge to 2 without a reload', true);
            psql(pg, 'nx_admin_smoke', "DELETE FROM omni_channel_account WHERE external_account_uid = 'live-uid'");
            await page.waitForFunction(() => document.querySelector('.areas a.area--channels .nav__badge')?.textContent.trim() === '1', null, { timeout: 90000 });
            check('the 60 s poll lowers the badge back to 1 when the account is gone', true);

            await page.click('nav a[href="channels"]:visible');
            await addAccount(page, 'ZaloPersonal');
            await page.waitForSelector('#qr-login-start');
            check('#qr-login-start is disabled until the warning is acknowledged', await page.locator('#qr-login-start').isDisabled());
            await page.check('#qr-login-ack');
            await page.click('#qr-login-start');
            await page.waitForFunction(() => /chưa phản hồi/.test(document.getElementById('qr-login-status')?.textContent ?? ''), null, { timeout: 30000 });
            check('without a connector the dialog shows the "no response" text and no QR', (await page.locator('#qr-login-image').count()) === 0);
            await page.click('#qr-login-close');
            await page.waitForSelector('.backdrop', { state: 'detached', timeout: 10000 });
            check('closing the dialog removes it', (await page.locator('#qr-login-status').count()) === 0);

            const qrPng = standInQrPngBase64();
            await qrLoginFlow(page, pg, null, qrPng);
            await qrFailureReasons(page, pg);
            await proxyFlow(page, pg);


            // Routing settings: edit, save, reload and see the saved values come back from the real server.
            await fromRowMenu(page.locator('tr:has(td.channel-name:has-text("Zalo Smoke"))'), '.act-routing');
            await page.waitForSelector('#routing-form', { timeout: 30000 });
            check('the routing page opens at /channels/{id}/routing', /\/channels\/[0-9a-f-]{36}\/routing$/.test(page.url()));
            await routingModes(page);
            await page.check('#routing-mode-RoundRobin');
            // More than one page of people for the box, removed again below.
            psql(pg, 'nx_admin_smoke',
                'INSERT INTO member (organization_id, id, display_name, email_normalized, organization_role, status) ' +
                "SELECT m.organization_id, gen_random_uuid(), 'Zz Seed ' || n, 'seed-' || n || '@acme.test', m.organization_role, m.status " +
                `FROM member m, generate_series(1, 40) n WHERE m.email_normalized = '${OWNER_EMAIL}'`);
            const found = page.locator('.person-results button');
            const addBoxFocused = () => page.evaluate(() => document.activeElement?.id === 'routing-add-member');
            const closeAfterFocusMoved = () => page.waitForTimeout(600); // longer than the box waits before it closes
            await page.focus('#routing-add-member');
            await found.nth(29).waitFor();
            await page.click('.member-search-load-more');
            await found.nth(30).waitFor();
            await closeAfterFocusMoved();
            check('the add-member box loads its second page by mouse and stays open', (await found.count()) > 30 && await addBoxFocused());
            await page.keyboard.press('Escape');
            await found.first().waitFor({ state: 'detached' });
            await closeAfterFocusMoved();
            check('Escape closes the list and leaves focus in the box', (await found.count()) === 0 && await addBoxFocused());
            await page.click('#routing-add-member');
            await found.nth(29).waitFor();
            await page.locator('.member-search-load-more').press('Enter');
            await found.nth(30).waitFor();
            await closeAfterFocusMoved();
            check('the add-member box loads its second page by keyboard and stays open', (await found.count()) > 30 && await addBoxFocused());
            await page.fill('#routing-add-member', 'bulk');
            await found.first().waitFor();
            // Messages of earlier steps expire during the wait, so they are marked rather than counted.
            await page.evaluate(() => document.querySelectorAll('.toast').forEach(toast => toast.setAttribute('data-seen', '')));
            const pool = () => page.locator('#routing-pool tbody tr').allInnerTexts();
            const members = JSON.stringify(await pool());
            await page.press('#routing-add-member', 'Enter');
            await page.waitForTimeout(1500);
            check('Enter in the add-member box saves nothing',
                (await page.locator('.toast--success:not([data-seen])').count()) === 0 && JSON.stringify(await pool()) === members);

            // The server search, typed without accents, adds the person it finds.
            await page.fill('#routing-add-member', 'chu so huu');
            await page.click(`.person-results button:text-is("${OWNER_NAME}")`);
            await page.locator(`#routing-pool tbody tr:has-text("${OWNER_NAME}")`).waitFor();
            check('the routing page finds a member by search and adds them', (await page.locator('#routing-pool tbody tr').count()) === 1);
            await closeAfterFocusMoved();
            check('after a pick focus is back in the box', await addBoxFocused());
            await page.click('#routing-more > summary');
            await page.fill('#routing-max-unreplied', '7');
            await page.locator('#routing-pool .agent-weight').first().fill('3');
            const sharingFaults = await page.evaluate(measureRepairs);
            check('the heads of the two cards of sharing stand level', sharingFaults.length === 0, sharingFaults.join('; '));
            await awaitOwnToast(page, () => page.click('#routing-save'));
            check('saving the routing settings shows the success toast', true);
            await page.reload();
            await page.waitForSelector('#routing-form', { timeout: 60000 });
            check('the saved routing settings come back from the server',
                await page.locator('#routing-mode-RoundRobin').isChecked()
                && (await page.inputValue('#routing-max-unreplied')) === '7'
                && (await page.locator('#routing-pool tbody tr').count()) === 1
                && (await page.locator('#routing-pool tbody tr').innerText()).includes(OWNER_NAME)
                && (await page.locator('#routing-pool .agent-weight').inputValue()) === '3');

            // The manager dialog keeps focus in its search when the next page is loaded.
            await page.click('nav a[href="channels"]:visible');
            await fromRowMenu(page.locator('tr:has(td.channel-name:has-text("Zalo Smoke"))'), '.act-manager');
            await page.locator('#channel-manager-dialog .pick').nth(29).waitFor();
            await page.locator('.member-search-load-more').press('Enter');
            await page.locator('#channel-manager-dialog .pick').nth(30).waitFor();
            check('loading more in the manager dialog keeps focus in its search',
                await page.evaluate(() => document.activeElement?.id === 'channel-manager-search'));
            await page.keyboard.press('Escape');
            await page.waitForSelector('#channel-manager-dialog', { state: 'detached' });
            psql(pg, 'nx_admin_smoke', "DELETE FROM member WHERE email_normalized LIKE 'seed-%@acme.test'");

            // Availability (prompt 509): the owner is the only one on the list, so setting them away needs a confirmation.
            await page.click('nav a[href="channels"]:visible');
            await pageLink(page, 'availability').click();
            await page.waitForSelector('#availability-agents tbody tr', { timeout: 30000 });
            const stateShots = async (state, full = true) => {
                if (!process.env.NX_SMOKE_SHOTS) { return; }
                mkdirSync(process.env.NX_SMOKE_SHOTS, { recursive: true });
                for (const colorScheme of ['light', 'dark']) {
                    for (const [width, height] of [[1280, 800], [400, 800]]) {
                        await page.emulateMedia({ colorScheme });
                        await page.setViewportSize({ width, height });
                        await sleep(300);
                        await page.screenshot({ path: join(process.env.NX_SMOKE_SHOTS, `${state}-${colorScheme}-${width}.png`), fullPage: full });
                    }
                }
                await page.emulateMedia({ colorScheme: null });
                await page.setViewportSize({ width: 1280, height: 800 });
            };
            const ready = () => page.locator('#availability-ready').innerText();
            await page.waitForFunction(() => document.getElementById('availability-ready')?.textContent === '1');
            check('the availability page counts the owner as able to receive', (await ready()) === '1'
                && (await page.locator('#availability-nobody').count()) === 0);
            check('the availability page says a returning customer may still go to their old agent',
                (await page.locator('#availability-caveat').innerText()).includes('Khách cũ quay lại'));
            const ownerAgent = page.locator(`#availability-agents tr:has(td.cell-name:has-text("${OWNER_NAME}"))`);
            await ownerAgent.locator('.act-set-Away').click();
            await page.waitForSelector('#availability-confirm');
            check('setting the last agent away asks for a confirmation', (await ready()) === '1');
            await stateShots('confirm', false);
            await page.click('#availability-confirm');
            await page.waitForSelector('#availability-nobody', { timeout: 15000 });
            check('after confirming, the server holds the change and the page warns that nobody can receive', (await ready()) === '0');
            check('the warning speaks of new customers', (await page.locator('#availability-nobody').innerText()).includes('Khách mới'));
            await openRowMenu(ownerAgent);
            await ownerAgent.locator('.act-set-Locked').click();
            await page.waitForSelector('#availability-agents .agent-state.badge--danger', { timeout: 15000 });
            await stateShots('nobody');
            await pageLink(page, 'channels').click();
            await fromRowMenu(page.locator('tr:has(td.channel-name:has-text("Zalo Smoke"))'), '.act-routing');
            await page.waitForSelector('#routing-nobody-warning', { timeout: 30000 });
            check('the routing page marks the away agent and warns about the whole list',
                (await page.locator('#routing-pool .agent-blocked').count()) === 1);
            await stateShots('routing-warning');
            await page.click('#routing-nobody-warning a');
            await page.waitForSelector('#availability-agents tbody tr', { timeout: 30000 });
            await ownerAgent.locator('.act-set-Available').click();
            await page.waitForFunction(() => document.getElementById('availability-ready')?.textContent === '1');
            check('setting the agent back to available clears the warning', (await page.locator('#availability-nobody').count()) === 0);

            // Customer-care figures (prompt 523): the smoke writes the recorded waits and counters itself, five days of them.
            const careSeed = `FROM omni_channel_account a JOIN member m ON m.organization_id = a.organization_id AND m.display_name = '${OWNER_NAME}', generate_series(0, 4) AS d
                WHERE a.external_account_uid = 'smoke-uid'`;
            const careDay = "date_trunc('day', now() AT TIME ZONE 'Asia/Ho_Chi_Minh') AT TIME ZONE 'Asia/Ho_Chi_Minh' - make_interval(days => d)";
            psql(pg, 'nx_admin_smoke',
                `INSERT INTO omni_answered_wait (organization_id, reply_message_id, conversation_id, channel_account_id, member_id, started_at, ended_at)
                 SELECT a.organization_id, gen_random_uuid(), gen_random_uuid(), a.id, m.id, ${careDay}, ${careDay} + make_interval(mins => 2 + d * 7) ${careSeed}`);
            psql(pg, 'nx_admin_smoke',
                `INSERT INTO omni_care_count (organization_id, bucket_at, channel_account_id, member_id, customer_messages, replies)
                 SELECT a.organization_id, ${careDay}, a.id, '00000000-0000-0000-0000-000000000000', 12 + (d * 5) % 9, 0 ${careSeed}
                 UNION ALL SELECT a.organization_id, ${careDay}, a.id, m.id, 0, 9 + (d * 3) % 7 ${careSeed}`);
            await page.click('nav a[href="customers"]:visible');
            await pageLink(page, 'statistics').click();
            await page.waitForSelector('#stats-members tbody tr', { timeout: 30000 });
            check('the statistics page shows a week, one bar column per day', (await page.locator('#stats-day-table tbody tr').count()) === 7
                && (await page.locator('.chart .chart__col').count()) === 7);
            check('the statistics page names the member who replied', (await page.locator('#stats-members tbody th').innerText()) === OWNER_NAME);
            const csvDownload = page.waitForEvent('download');
            await page.click('#stats-export');
            const csvText = readFileSync(await (await csvDownload).path(), 'utf8');
            check('the exported figures name the member', csvText.includes(OWNER_NAME));
            await page.click('.act-sort-AnsweredWaits');
            check('the member table says how it is sorted', (await page.locator('#stats-members th[aria-sort="descending"]').count()) === 1);
            await page.click('.act-period-Own');
            await page.waitForSelector('#stats-from');
            await closePanel(page);
            await page.click('.act-period-Month');
            await page.waitForFunction(() => document.querySelectorAll('#stats-day-table tbody tr').length === 30);
            await stateShots('statistics');
            for (const [width, height] of [[1280, 800], [400, 800]]) {
                await page.setViewportSize({ width, height });
                await sleep(300);
                const overflow = await page.evaluate(() => document.documentElement.scrollWidth - document.documentElement.clientWidth);
                check(`${width}px: the statistics page does not scroll sideways`, overflow <= 0, `${overflow}px`);
            }
            await page.setViewportSize({ width: 1280, height: 800 });
            await page.click('nav a[href="channels"]:visible');
            await page.waitForSelector('#channels-table');

            // Responsive navigation: nothing past the viewport edge but what the line of pages scrolls to, no horizontal
            // scroll, and the bar stays in view exactly from 1280 px.
            for (const [width, height] of [[360, 700], [400, 800]]) {
                await page.setViewportSize({ width, height });
                await sleep(300);
                const nav = await page.evaluate(() => ({
                    overflow: document.documentElement.scrollWidth - document.documentElement.clientWidth,
                    links: [...document.querySelectorAll('.nav nav a')].filter(a => a.checkVisibility() && (!a.closest('.strip') || a.hasAttribute('aria-current')))
                        .map(a => Math.round(a.getBoundingClientRect().right)),
                    width: window.innerWidth,
                }));
                check(`${width}px: every nav link is fully visible and the page does not scroll sideways`,
                    nav.links.every(right => right <= nav.width) && nav.overflow <= 0, JSON.stringify(nav));
            }
            for (const [width, expected] of [[1280, 'sticky'], [1279, 'static']]) {
                await page.setViewportSize({ width, height: 800 });
                await sleep(200);
                const position = await page.evaluate(() => getComputedStyle(document.querySelector('.nav')).position);
                check(`.nav is position: ${expected} at ${width}px`, position === expected, position);
            }
            await page.setViewportSize({ width: 1280, height: 800 });

            const hygiene = await page.evaluate(() => JSON.stringify({ l: { ...localStorage }, s: { ...sessionStorage } }).toLowerCase());
            check('no QR image and no Zalo data in localStorage or sessionStorage', !hygiene.includes('data:image') && !hygiene.includes('zalo'));

            await openAccounts(page);
            await page.waitForSelector('#people-table');
            await openRowMenu(page.locator('tr:has(td.person-name a:text-is("Smoke Member"))'));
            await page.click('tr:has(td.person-name a:text-is("Smoke Member")) .act-devices');
            await page.waitForSelector('#sessions-table');
        }

        // ---- Organization settings (prompt 175): flip the chat privacy switch, reload, flip it back.
        {
            await page.click('nav a[href="settings"]:visible');
            await page.waitForSelector('#settings-chat-receipts');

            // The organization's own name (prompt 526): the header follows the rename and a reload keeps it.
            const header = async () => (await page.locator('#organization-name').innerText()).trim();
            check('the header shows the organization name', (await header()) === 'Acme', await header());
            await page.fill('#settings-name', '   ');
            await page.click('#settings-save');
            await page.waitForSelector('#settings-name-error');
            check('a blank organization name is explained and changes nothing', (await header()) === 'Acme');
            await page.fill('#settings-name', '  Trường THCS Lê Lợi ');
            await page.click('#settings-save');
            await page.waitForFunction(() => document.getElementById('organization-name').textContent.trim() === 'Trường THCS Lê Lợi', null, { timeout: 15000 });
            check('saving the name shows it, trimmed, in the header', true);
            await page.reload();
            await page.waitForSelector('#settings-chat-receipts', { timeout: 60000 });
            check('the new name is there after a reload', (await header()) === 'Trường THCS Lê Lợi'
                && (await page.inputValue('#settings-name')) === 'Trường THCS Lê Lợi', await header());

            // The longest name the server takes neither pushes the page sideways nor squeezes the account button.
            const saveName = async name => {
                await page.fill('#settings-name', name);
                await page.click('#settings-save');
                await page.waitForFunction(v => document.getElementById('organization-name').textContent.trim() === v, name, { timeout: 15000 });
            };
            const desktop = page.viewportSize();
            for (const long of ['A'.repeat(120), 'Trường Trung học cơ sở '.repeat(6).slice(0, 120).trim()]) {
                await saveName(long);
                for (const width of [320, 400, 768, 1280]) {
                    await page.setViewportSize({ width, height: 800 });
                    const fit = await page.evaluate(() => {
                        const button = document.getElementById('account-menu').getBoundingClientRect();
                        const inside = document.getElementById('account-menu').firstElementChild.getBoundingClientRect();
                        const root = document.documentElement;
                        return { overflow: root.scrollWidth - root.clientWidth, left: button.left, right: button.right,
                            view: root.clientWidth, width: button.width, inside: inside.width };
                    });
                    check(`${width}px with a 120-character name: no sideways scroll and the account button is whole`,
                        fit.overflow <= 0 && fit.left >= 0 && fit.right <= fit.view && fit.width >= fit.inside, JSON.stringify(fit));
                }
            }
            await page.setViewportSize(desktop);
            await saveName('Trường THCS Lê Lợi');
            const before = await page.locator('#settings-chat-receipts').isChecked();
            await awaitOwnToast(page, () => page.locator('#settings-chat-receipts').setChecked(!before));
            check('toggling the chat privacy switch shows the success toast', true);
            await page.reload();
            await page.waitForSelector('#settings-chat-receipts', { timeout: 60000 });
            check('the chat privacy switch keeps its new value after reload', (await page.locator('#settings-chat-receipts').isChecked()) === !before);
            await awaitOwnToast(page, () => page.locator('#settings-chat-receipts').setChecked(before));

            // Sign-in rules (prompt 522): a longer password is saved at once, a device limit only after the confirmation.
            const shootRules = async name => {
                if (!process.env.NX_SMOKE_SHOTS) { return; }
                mkdirSync(process.env.NX_SMOKE_SHOTS, { recursive: true });
                for (const colorScheme of ['light', 'dark']) {
                    for (const width of [1280, 400]) {
                        await page.emulateMedia({ colorScheme });
                        await page.setViewportSize({ width, height: 1400 });
                        await sleep(300);
                        check(`${name} ${colorScheme} ${width}px has no horizontal overflow`,
                            await page.evaluate(() => document.documentElement.scrollWidth <= window.innerWidth));
                        await page.screenshot({ path: join(process.env.NX_SMOKE_SHOTS, `${name}-${colorScheme}-${width}.png`) });
                    }
                }
                await page.emulateMedia({ colorScheme: null });
                await page.setViewportSize({ width: 1280, height: 800 });
            };
            await page.waitForSelector('#sr-password');
            await shootRules('sign-in-rules');
            await page.fill('#sr-password', '12');
            await page.locator('#sr-password').blur();
            await page.click('#settings-save');
            await page.waitForSelector('#settings-save-bar', { state: 'detached', timeout: 15000 });
            await page.reload();
            await page.waitForSelector('#sr-password', { timeout: 60000 });
            check('the changed sign-in rule is still there after reload', (await page.inputValue('#sr-password')) === '12');
            await page.selectOption('#sr-devices', '5');
            await page.click('#settings-save');
            await page.waitForSelector('#sr-confirm');
            check('a device limit is confirmed before it is saved', true);
            await shootRules('sign-in-rules-confirm');
            await page.click('#sr-confirm');
            await page.waitForSelector('#sr-confirm', { state: 'detached', timeout: 15000 });
            await page.reload();
            await page.waitForSelector('#sr-devices', { timeout: 60000 });
            check('the confirmed device limit is still there after reload', (await page.inputValue('#sr-devices')) === '5');
            await page.fill('#sr-password', '8');
            await page.locator('#sr-password').blur();
            await page.selectOption('#sr-devices', '0');
            await page.click('#settings-save');
            await page.waitForSelector('#settings-save-bar', { state: 'detached', timeout: 15000 });
            await settingsOneSave(page);
            await settingsLeaving(page);
            await page.selectOption('#sr-devices', '0');
            await page.click('#settings-save');
            await page.waitForSelector('#settings-save-bar', { state: 'detached', timeout: 15000 });
            await openAccounts(page);
            await page.waitForSelector('#people-table');
        }

        // ---- Storage use and limit (prompt 525).
        {
            seedStorage(pg);
            await page.click('nav a[href="settings"]:visible');
            await pageLink(page, 'storage').click();
            await page.waitForSelector('#storage-total', { timeout: 30000 });
            await page.click('#storage-by-rooms');
            const rooms = await page.locator('#storage-rooms').innerText();
            check('storage names a public room and folds a private one the owner is not in into the other rooms',
                rooms.includes('Thông báo toàn trường') && !(await page.content()).includes('Họp kín'), rooms);
            check('storage shows no warning without a limit', (await page.locator('#storage-warning').count()) === 0);
            await page.click('#storage-limit-more > summary');
            await page.fill('#storage-limit-input', '5');
            await page.click('#storage-limit-save');
            await page.waitForSelector('#storage-warning', { timeout: 15000 });
            check('a limit of 5 GB over 4,3 GB of files warns', (await page.locator('#storage-total').innerText()).includes('5 GB'));
            await page.click('nav a[href="overview"]:visible');
            await page.waitForSelector('#overview-verdict .verdict-list a[href="storage"]', { timeout: 30000 });
            check('the overview shows the storage warning', true);
            await page.click('nav a[href="settings"]:visible');
            await pageLink(page, 'storage').click();
            await page.click('#storage-limit-more > summary');
            await page.fill('#storage-limit-input', '');
            await page.click('#storage-limit-save');
            await page.waitForSelector('#storage-warning', { state: 'detached', timeout: 15000 });
            check('an emptied limit is no limit', true);
            clearStorage(pg);
            await openAccounts(page);
            await page.waitForSelector('#people-table');
        }

        // ---- Dialogs by keyboard (prompt 499).
        await keyboardDialogs(page, pg);

        // ---- One page per member (prompt 503).
        await memberPage(page, pg, site.base);
        // ---- Tags and shared quick replies (prompt 508).
        await catalogFlow(page, context, site.base);
        await dealStagesFlow(page, context, pg, site.base);
        await crmFlow(browser, page, pg, site.base, watch);
        await announcementsFlow(page, site.base);
        await disconnectFlow(page, pg);
        await tallDialogClearOfToasts(page);
        await phoneFlow(browser, site.base, watch);

        // ---- Administration of chat rooms (prompt 524).
        await roomsFlow(page, pg);
        await themeFlow(browser, site.base, watch);
        await themeChooserLook(browser, site.base, watch);
        await frameFlow(browser, site.base, watch);
        await overviewWithoutReports(browser, site.base, pg, watch);
        await brandFlow(browser, root, watch);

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
        await restored.waitForSelector('#overview-verdict', { timeout: 60000 });
        check('(a) a new page restores the session and lands on /overview', restored.url().endsWith('/overview'));
        check('(a) the sign-in form never appeared during restore', !(await restored.evaluate(() => window.__sawLogin)));
        await openMembers(restored);

        // ---- (b) vault contents.
        const storage = await restored.evaluate(() => ({
            local: Object.fromEntries(Object.keys(localStorage).map(key => [key, localStorage.getItem(key)])),
            session: Object.fromEntries(Object.keys(sessionStorage).map(key => [key, sessionStorage.getItem(key)])),
        }));
        const vaultKey = `nx.admin.session:${new URL(host.wsUrl).host}`;
        const entry = JSON.parse(storage.local[vaultKey] ?? 'null');
        check('(b) localStorage has nx.admin.session:<host:port> and nx.admin.device', Boolean(entry) && Boolean(storage.local['nx.admin.device']));
        check('(b) the vault holds only token, organizationSlug, memberId, displayName',
            JSON.stringify(Object.keys(entry).sort()) === JSON.stringify(['displayName', 'memberId', 'organizationSlug', 'token']));
        check('(b) no password in any browser storage', !JSON.stringify(storage).includes(OWNER_PASSWORD));
        check('(b) no cookie is set', (await context.cookies()).length === 0);

        // ---- (c) service worker: warm, then nothing is downloaded again.
        await restored.evaluate(async () => { await navigator.serviceWorker.ready; });
        const manifestText = await (await restored.request.get(`${site.base}/service-worker-assets.js`)).text();
        const manifest = JSON.parse(manifestText.slice(manifestText.indexOf('{'), manifestText.lastIndexOf('}') + 1));
        const lazy = /(^|\/)icudt[^/]*\.dat$|\.resources(\.[^/.]+)?\.wasm$|^brands\//;
        const skipped = /^(_headers|_redirects)$|\.(br|gz)$|\.pdb$|^(appsettings(\..+)?\.json|version\.json|service-worker\.js|service-worker-assets\.js|index\.html)$|^(privacy|data-deletion)\//;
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
        await restored.waitForSelector(`td.person-name:has-text("${OWNER_NAME}")`, { timeout: 60000 });
        const frameworkHits = [...site.hits.keys()].filter(path => path.startsWith('/_framework/'));
        check('(c) every _framework/ response comes from the service worker',
            swResponses.length > 0 && swResponses.every(response => response.fromServiceWorker()),
            `${swResponses.filter(r => !r.fromServiceWorker()).length} not from the worker`);
        check('(c) the second load downloads nothing from /_framework/', frameworkHits.length === 0, frameworkHits.slice(0, 3).join(', '));

        // ---- (c2) the static legal pages are never answered with the shell by the service worker.
        const legalPage = await context.newPage();
        await legalPage.goto(`${site.base}/privacy/`);
        const legalTitle = await legalPage.title();
        check('(c2) /privacy/ opened under the active worker is the legal page, not the shell', legalTitle !== 'Nx Admin' && /privacy/i.test(legalTitle), legalTitle);
        await legalPage.close();
        const popupPromise = context.waitForEvent('page');
        await restored.click('#account-menu');
        await restored.click('#legal-privacy');
        const popup = await popupPromise;
        await popup.waitForLoadState('load');
        check('(c2) #legal-privacy opens the static page in a new tab', new URL(popup.url()).pathname === '/privacy/', popup.url());
        check('(c2) the new tab is a full page load of the static page (no Blazor)', await popup.evaluate(() => typeof window.Blazor === 'undefined'));
        check('(c2) the portal tab was not navigated', restored.url().endsWith('/members'), restored.url());
        await popup.close();
        await restored.keyboard.press('Escape');

        // ---- (d) offline reload renders the shell with the banner.
        await context.setOffline(true);
        await restored.reload();
        // #boot-text exists from the start and first reads as progress, so wait for the offline text itself. A timeout
        // is left to the check below, which then shows what was on screen.
        await restored.waitForFunction(() => ['boot-text', 'offline-banner']
            .some(id => document.getElementById(id)?.textContent.includes('Mất kết nối')), null, { timeout: 60000 })
            .catch(() => {});
        const offlineText = await restored.evaluate(() => document.body.innerText);
        check('(d) offline reload renders the shell with "Mất kết nối"', offlineText.includes('Mất kết nối'), offlineText.slice(0, 120));
        await context.setOffline(false);
        await restored.waitForSelector(`td.person-name:has-text("${OWNER_NAME}")`, { timeout: 60000 });
        check('(d) reconnects by itself when the network returns', (await restored.locator('#offline-banner').count()) === 0);

        // ---- (e) sign-out in one tab signs out the other.
        const second = await context.newPage();
        watch(second);
        await second.goto(`${site.base}/`);
        await second.waitForSelector('#overview-verdict', { timeout: 60000 });
        await restored.click('#account-menu');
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
        await tab.waitForSelector('#overview-verdict', { timeout: 60000 });
        const kept = await tab.evaluate(k => ({ local: localStorage.getItem(k), session: sessionStorage.getItem(k) }), vaultKey);
        check('unticked "remember": localStorage has no vault entry', kept.local === null && kept.session !== null);
        const fresh = await (await browser.newContext({ locale: 'vi-VN' })).newPage();
        await fresh.goto(`${site.base}/`);
        await fresh.waitForSelector('#login-submit', { timeout: 60000 });
        check('unticked "remember": a new browser context starts at /login', fresh.url().endsWith('/login'));
        await tabContext.close();

        // ---- "End all" on the own page is the sign-out of every device (prompt 503).
        {
            const ownContext = await browser.newContext({ locale: 'vi-VN' });
            const own = await ownContext.newPage();
            watch(own);
            await signIn(own, site.base);
            await openMembers(own);
            await openMemberPage(own, OWNER_NAME);
            await own.click('#member-end-all');
            await own.click('#end-all-confirm');
            await own.waitForSelector('#login-submit', { timeout: 30000 });
            check('"end all" on the own page signs out every device, this one included', liveDevices(pg, OWNER_EMAIL) === 0);
            await ownContext.close();
        }

        // ---- A browser without the popover API (Safari 16 and older), imitated: the property is removed before any
        // script runs and the style sheets' fallback blocks are switched on. Every menu entry must still be reachable.
        {
            const oldContext = await browser.newContext({ locale: 'vi-VN', serviceWorkers: 'block' });
            await oldContext.addInitScript(() => { delete HTMLElement.prototype.popover; });
            let fallbacks = 0;
            await oldContext.route(/\/css\/(controls|layout)\.css$/, async route => {
                const response = await route.fetch();
                const css = await response.text();
                fallbacks += css.split('@supports not selector(:popover-open)').length - 1;
                await route.fulfill({ response, body: css.replaceAll('@supports not selector(:popover-open)', '@supports selector(:popover-open)') });
            });
            const old = await oldContext.newPage();
            const errors = [];
            old.on('pageerror', error => errors.push(error.message));
            await signIn(old, site.base);
            await openMembers(old);
            await old.waitForSelector('td.person-name a:text-is("Smoke Member")', { timeout: 60000 });
            await old.locator('body').press('End');
            await old.mouse.wheel(0, 200);
            await sleep(300);
            const reachable = await Promise.all(['#sign-out', 'a.menu__item[href="sessions"]', '#lang-switch', 'tr:has(td.person-name a:text-is("Smoke Member")) .act-lock']
                .map(selector => old.locator(selector).isVisible()));
            check('without the popover API, sign out, my devices, language and row actions are on the page',
                fallbacks === 2 && reachable.every(Boolean), `${fallbacks} ${JSON.stringify(reachable)}`);
            check('without the popover API, no script throws', errors.length === 0, errors.join(' | '));
            const overflow = await old.evaluate(() => document.documentElement.scrollWidth - document.documentElement.clientWidth);
            check('without the popover API, the page does not scroll sideways', overflow <= 0, `overflow ${overflow}px`);
            if (process.env.NX_SMOKE_SHOTS) {
                mkdirSync(process.env.NX_SMOKE_SHOTS, { recursive: true });
                await old.screenshot({ path: join(process.env.NX_SMOKE_SHOTS, 'no-popover-members.png'), fullPage: true });
            }
            await old.click('#sign-out');
            await old.waitForSelector('#login-submit');
            await oldContext.close();
        }

        // ---- Optional: NX_SMOKE_SHOTS=<dir> writes screenshots of every screen (light/dark, desktop/narrow) and checks
        // that no page scrolls horizontally. Not part of the pass criteria otherwise.
        if (process.env.NX_SMOKE_SHOTS) {
            const dir = process.env.NX_SMOKE_SHOTS;
            mkdirSync(dir, { recursive: true });
            insertDevices(pg, 'smoke.member@acme.test', ['Điện thoại của Smoke', 'Máy tính phòng giáo vụ']);
            seedStorage(pg);
            psql(pg, 'nx_admin_smoke', `UPDATE organization SET storage_limit_bytes = 5 * 1073741824::bigint`);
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
                    await shot.waitForSelector('#overview-activity .activity li', { timeout: 60000 });
                    await shot.click('nav a[href="channels"]:visible');
                    await pageLink(shot, 'availability').click();
                    await shot.waitForSelector('#availability-agents tbody tr', { timeout: 30000 });
                    await shot.screenshot({ path: join(dir, `${name}-availability.png`), fullPage: true });
                    const sideways = await shot.evaluate(() => document.documentElement.scrollWidth - document.documentElement.clientWidth);
                    check(`${name}: the availability page does not scroll sideways`, sideways <= 0, `${sideways}px`);
                    await shot.click('nav a[href="settings"]:visible');
                    await pageLink(shot, 'storage').click();
                    await shot.click('#storage-by-rooms', { timeout: 30000 });
                    await shot.waitForSelector('#storage-rooms', { timeout: 30000 });
                    await sleep(400);
                    await shot.screenshot({ path: join(dir, `${name}-storage.png`), fullPage: true });
                    const storageOverflow = await shot.evaluate(() => document.documentElement.scrollWidth - document.documentElement.clientWidth);
                    check(`${name} storage: no horizontal page overflow`, storageOverflow <= 0, `overflow ${storageOverflow}px`);
                    for (const route of ['overview', 'members', 'roles', 'settings', 'channels', 'audit', 'sessions']) {
                        if (route === 'sessions') { await shot.click('#account-menu'); }
                        await shot.click(`nav a[href="${route}"]:visible`);
                        await shot.waitForSelector(route === 'overview' ? '#overview-activity .activity li' : route === 'settings' ? '#settings-chat-receipts' : route === 'members' ? '#people-table tbody tr, #people-table ~ .state--empty' : `#${route}-table`, { timeout: 30000 });
                        await sleep(400);
                        await shot.screenshot({ path: join(dir, `${name}-${route}.png`), fullPage: true });
                        const overflow = await shot.evaluate(() => document.documentElement.scrollWidth - document.documentElement.clientWidth);
                        check(`${name} ${route}: no horizontal page overflow`, overflow <= 0, `overflow ${overflow}px`);
                    }
                    for (const [view, query] of [['audit-roles', '?from=2020-01-01&to=2030-01-01&question=roles'], ['audit-empty', '?from=2020-01-01&to=2020-01-02&action=13']]) {
                        await shot.goto(`${site.base}/audit${query}`);
                        await shot.waitForSelector(view === 'audit-empty' ? '.state--empty .act-clear-filters' : 'tr.audit-row', { timeout: 60000 });
                        if (view === 'audit-roles') {
                            await shot.locator('tr.audit-row button.act-detail').first().click();
                            await shot.click('#audit-entry-close');
                            await shot.click('#audit-filter');
                            await shot.fill('#au-person', 'chu');
                        }
                        await sleep(400);
                        await shot.screenshot({ path: join(dir, `${name}-${view}.png`), fullPage: true });
                        const overflow = await shot.evaluate(() => document.documentElement.scrollWidth - document.documentElement.clientWidth);
                        check(`${name} ${view}: no horizontal page overflow`, overflow <= 0, `overflow ${overflow}px`);
                    }
                    await shot.click('nav a[href="channels"]:visible');
                    await shot.waitForSelector('#channels-table .menu__trigger');
                    await fromRowMenu(shot.locator('#channels-table tbody tr').first(), '.act-routing');
                    await shot.waitForSelector('#routing-form');
                    await sleep(400);
                    await shot.screenshot({ path: join(dir, `${name}-routing.png`), fullPage: true });
                    const routingOverflow = await shot.evaluate(() => document.documentElement.scrollWidth - document.documentElement.clientWidth);
                    check(`${name} routing: no horizontal page overflow`, routingOverflow <= 0, `overflow ${routingOverflow}px`);
                    if (label === 'wide' || label === 'narrow') { await roleShots(shot, dir, name); }
                    if (label === 'wide' || label === 'narrow') { await bulkShots(shot, dir, name); }
                    await openMemberPage(shot, 'Smoke Member');
                    await shot.waitForSelector('#sessions-table .session-name');
                    await shot.waitForSelector('#member-audit-table tbody tr');
                    await sleep(400);
                    await shot.screenshot({ path: join(dir, `${name}-member.png`), fullPage: true });
                    const memberOverflow = await shot.evaluate(() => document.documentElement.scrollWidth - document.documentElement.clientWidth);
                    check(`${name} member: no horizontal page overflow`, memberOverflow <= 0, `overflow ${memberOverflow}px`);
                    await shot.click('#member-end-all');
                    await shot.waitForSelector('.dialog');
                    await sleep(500);
                    await shot.screenshot({ path: join(dir, `${name}-member-end-all.png`) });
                    await shot.keyboard.press('Escape');
                    await openAccounts(shot);
                    await shot.waitForSelector('#members-add');
                    await shot.click('#members-add');
                    await shot.waitForSelector('.dialog');
                    await sleep(500);
                    await shot.screenshot({ path: join(dir, `${name}-dialog.png`) });
                    await shot.keyboard.press('Escape');
                    if (label === 'wide' || label === 'narrow') {
                        await shot.goto(`${site.base}/channels`);
                        await shot.waitForSelector('#channels-table', { timeout: 60000 });
                        await qrLoginFlow(shot, pg, join(dir, name), standInQrPngBase64());
                        await shot.screenshot({ path: join(dir, `${name}-channels-after-login.png`), fullPage: true });
                    }
                    await shotContext.close();
                }
            }
            await otherShots(browser, site.base, dir, watch);
            // Left behind, these files show up later in the file library.
            clearStorage(pg);
        }

        // ---- Optional (NX_SMOKE_SHOTS): every channel state at 360 / 768 / 1280 px in light and dark: empty list, Active,
        // NeedsRelogin and Disabled rows, the QR dialog (pending, expired, account mismatch), routing and the splash.
        if (process.env.NX_SMOKE_SHOTS) {
            const dir = process.env.NX_SMOKE_SHOTS;
            const insertAccount = (name, uid, state, reason) => psql(pg, 'nx_admin_smoke',
                "INSERT INTO omni_channel_account (organization_id, id, channel_kind, display_name, external_account_uid, state, state_reason, created_by_member_id) " +
                `SELECT o.id, gen_random_uuid(), 1, '${name}', '${uid}', ${state}, '${reason ?? ''}', m.id ` +
                `FROM organization o JOIN member m ON m.organization_id = o.id WHERE o.slug = '${ORGANIZATION}' AND m.email_normalized = '${OWNER_EMAIL}'`);
            for (const scheme of ['light', 'dark']) {
                for (const width of [360, 768, 1280]) {
                    const name = `states-${scheme}-${width}`;
                    const ctx = await browser.newContext({ locale: 'vi-VN', colorScheme: scheme, viewport: { width, height: 800 } });
                    const sp = await ctx.newPage();
                    watch(sp);
                    const overflowOf = () => sp.evaluate(() => document.documentElement.scrollWidth - document.documentElement.clientWidth);
                    const snap = async (label, full = true) => {
                        await sleep(500);
                        await sp.screenshot({ path: join(dir, `${name}-${label}.png`), fullPage: full });
                        const overflow = await overflowOf();
                        check(`${name} ${label}: no horizontal page overflow`, overflow <= 0, `overflow ${overflow}px`);
                    };
                    await sp.goto(`${site.base}/login`);
                    await sp.waitForSelector('#login-submit', { timeout: 60000 });
                    await signIn(sp, site.base);
                    await sp.waitForSelector('#overview-verdict', { timeout: 60000 });
                    psql(pg, 'nx_admin_smoke', 'TRUNCATE omni_channel_account CASCADE');
                    await sp.goto(`${site.base}/channels`);
                    await sp.waitForSelector('.state--empty', { timeout: 60000 });
                    await snap('channels-empty');
                    insertAccount('Zalo Hoat Dong', 'shot-active', 2, null);
                    insertAccount('Zalo Het Phien', 'shot-relogin', 4, 'session_expired');
                    insertAccount('Zalo Da Tat', 'shot-disabled', 5, null);
                    await sp.reload();
                    await sp.waitForSelector('tr:has(td.channel-name:has-text("Zalo Het Phien"))', { timeout: 60000 });
                    await snap('channels-rows');
                    await sp.click('nav a[href="overview"]:visible');
                    await sp.waitForSelector('#overview-verdict .verdict-list a[href="channels"]', { timeout: 30000 });
                    await sp.waitForSelector('#overview-activity .activity li', { timeout: 30000 });
                    await snap('overview-attention');
                    await sp.click('nav a[href="channels"]:visible');
                    await sp.waitForSelector('tr:has(td.channel-name:has-text("Zalo Het Phien"))', { timeout: 30000 });
                    await sp.click('tr:has(td.channel-name:has-text("Zalo Het Phien")) .act-relogin');
                    await sp.waitForSelector('#qr-login-start');
                    await snap('qr-warning', false);
                    const before = commandCount(pg);
                    await sp.check('#qr-login-ack');
                    await sp.click('#qr-login-start');
                    await waitForNewCommand(pg, before);
                    emulateConnector(pg, { status: 'PENDING', qrImageBase64: standInQrPngBase64(), expiresAtUnixMs: Date.now() + 170000 });
                    await sp.waitForSelector('#qr-login-image', { timeout: 15000 });
                    await snap('qr-pending', false);
                    emulateConnector(pg, { status: 'EXPIRED' }, 3);
                    await sp.waitForSelector('#qr-login-retry', { timeout: 15000 });
                    await snap('qr-expired', false);
                    await sp.click('#qr-login-retry');
                    await waitForNewCommand(pg, before + 1);
                    emulateConnector(pg, { status: 'ACCOUNT_MISMATCH' }, 3);
                    await sp.waitForFunction(() => /Channels_Login_AccountMismatch|khác|không khớp/i.test(document.getElementById('qr-login-status')?.textContent ?? ''), null, { timeout: 15000 });
                    await snap('qr-mismatch', false);
                    await sp.click('#qr-login-close');
                    await sp.waitForSelector('.backdrop', { state: 'detached', timeout: 10000 });
                    await fromRowMenu(sp.locator('tr:has(td.channel-name:has-text("Zalo Hoat Dong"))'), '.act-routing');
                    await sp.waitForSelector('#routing-form', { timeout: 30000 });
                    await snap('routing');
                    await ctx.close();

                    const splashCtx = await browser.newContext({ locale: 'vi-VN', colorScheme: scheme, viewport: { width, height: 800 } });
                    const splash = await splashCtx.newPage();
                    await splash.route('**/_framework/**', () => { /* never answered: the app stays on the splash */ });
                    await splash.goto(`${site.base}/`, { waitUntil: 'commit' });
                    await splash.waitForSelector('#boot-text', { state: 'attached', timeout: 30000 });
                    await splash.evaluate(() => { document.documentElement.classList.add('boot-visible'); document.getElementById('boot-text').textContent = 'Đang khởi động… 40%'; document.getElementById('boot-fill').style.width = '40%'; });
                    await sleep(700);
                    await splash.screenshot({ path: join(dir, `${name}-splash.png`) });
                    await splashCtx.close();
                }
            }
            psql(pg, 'nx_admin_smoke', 'TRUNCATE omni_channel_account CASCADE');
        }

        await abroadFlow(browser, host, site.base, pg, watch);
        await logoFlow(browser, site, settings, store, elsewhere, watch);

        await staffRecords(browser, site.base, watch, pg);
        // The pictures of the details are taken on a host of the sto brand.
        const detailsSite = process.env.NX_SMOKE_SHOTS ? await serve(brandedCopy(root)) : site;
        await staffRecordDetails(browser, detailsSite.base, watch, pg, host, consoleLines);
        await staffFiles(browser, detailsSite, store, watch, pg, host, consoleLines);
        const remindersBase = process.env.NX_SMOKE_REMINDER_SHOTS && !process.env.NX_SMOKE_SHOTS ? (await serve(brandedCopy(root))).base : detailsSite.base;
        await staffRemindersFlow(browser, remindersBase, watch, pg);
        await memberPictures(browser, detailsSite.base, store, watch, pg, consoleLines);
        await fileLibraryFlow(browser, detailsSite.base, store, watch, pg, consoleLines);
        await foldFlow(browser, site.base, watch);
        await ownDevicesFlow(browser, site.base, watch, pg);
        await layoutFlow(browser, site.base, watch, pg);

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
