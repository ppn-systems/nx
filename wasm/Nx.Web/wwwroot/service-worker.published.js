// Production service worker for the Nx admin portal.
//  - install: cache only the shell (index.html); never wait for the bundle.
//  - activate: claim clients; the rest of the manifest is warmed in the background (4 at a time).
//  - fetch: navigations -> cached shell; manifest assets -> cache first with write-through; config and
//    version files are never cached. The static legal pages (/privacy/, /data-deletion/) are left to the
//    network: they are rewritten after publish and must never be answered with the shell.
// Bump REVISION when the fetch routing below changes, so the cache name changes with it.
const REVISION = 4;

self.importScripts('./service-worker-assets.js');

const CACHE_PREFIX = 'nx-admin-';
const CACHE_NAME = `${CACHE_PREFIX}${self.assetsManifest.version}-${REVISION}`;
const HASHES_KEY = '/__nx-admin-hashes__';
const SHELL = 'index.html';
const WARM_CONCURRENCY = 4;
const SELF_WARM_DELAY_MS = 30000;

const scopePath = new URL(self.registration.scope).pathname;

// Always network, never cached.
const NEVER_CACHE = /^(appsettings(\..+)?\.json|version\.json|service-worker\.js|service-worker-assets\.js)$/;
// Not part of the bundle served to browsers.
const NOT_ASSETS = /^(_headers|_redirects)$|\.(br|gz)$|\.pdb$|^(privacy|data-deletion)\//;
// Static legal pages: always handled by the browser from the network.
const LEGAL_PAGES = /^(privacy|data-deletion)(\/.*)?$/;
// Fetched and cached the first time a session asks for them (not warmed in the background).
const LAZY_ASSETS = /(^|\/)icudt[^/]*\.dat$|\.resources(\.[^/.]+)?\.wasm$|^brands\//;

const manifestAssets = self.assetsManifest.assets.filter(asset =>
    !NEVER_CACHE.test(asset.url) && !NOT_ASSETS.test(asset.url));
const manifestHashes = new Map(manifestAssets.map(asset => [asset.url, asset.hash]));
const warmAssets = manifestAssets.filter(asset => asset.url !== SHELL && !LAZY_ASSETS.test(asset.url));

let warmStarted = false;

self.addEventListener('install', event => event.waitUntil(onInstall()));
self.addEventListener('activate', event => event.waitUntil(onActivate()));
self.addEventListener('fetch', event => onFetch(event));
self.addEventListener('message', event => {
    if (event.data && event.data.type === 'WARM') {
        event.waitUntil(warm());
    }
});

async function onInstall() {
    self.skipWaiting();
    const cache = await caches.open(CACHE_NAME);
    const asset = manifestAssets.find(a => a.url === SHELL);
    let response;
    try {
        response = await fetch(new Request(SHELL, { integrity: asset ? asset.hash : undefined, cache: 'no-cache' }));
    } catch (error) {
        // A host that rewrites the page breaks the integrity check; the shell must still be cached.
        console.warn('service worker: shell integrity check failed, caching the served copy');
        response = await fetch(new Request(SHELL, { cache: 'no-cache' }));
    }
    if (!response.ok) {
        throw new Error('shell unavailable');
    }
    // Cloudflare Pages answers /index.html with a redirect to /; a redirected response cannot be served to a navigation.
    await cache.put(SHELL, response.redirected ? await withoutRedirect(response) : response);
}

async function onActivate() {
    await self.clients.claim();
    // The page asks for the warm when idle; start it here too in case it never does.
    setTimeout(() => { warm(); }, SELF_WARM_DELAY_MS);
}

async function withoutRedirect(response) {
    const body = await response.blob();
    return new Response(body, { status: response.status, statusText: response.statusText, headers: response.headers });
}

function relativePath(url) {
    const path = url.pathname;
    return path.startsWith(scopePath) ? path.substring(scopePath.length) : path.replace(/^\//, '');
}

function onFetch(event) {
    const request = event.request;
    if (request.method !== 'GET') {
        return;
    }
    const url = new URL(request.url);
    if (url.origin !== self.location.origin) {
        return;
    }
    const path = relativePath(url);
    if (LEGAL_PAGES.test(path)) {
        return;
    }
    if (path === 'appsettings.json') {
        // Never cached. When the browser is offline the runtime still needs an answer to boot the shell, so a
        // synthesized (not stored) stub tells the app the configuration is unavailable; it then waits and retries.
        event.respondWith(fetch(request).catch(() => new Response(
            JSON.stringify({ Server: { Unavailable: 'true' } }),
            { status: 200, headers: { 'Content-Type': 'application/json', 'Cache-Control': 'no-store' } })));
        return;
    }
    if (NEVER_CACHE.test(path)) {
        return;
    }
    if (request.mode === 'navigate') {
        event.respondWith(serveShell(request));
        return;
    }
    const hash = manifestHashes.get(path);
    if (hash === undefined) {
        return;
    }
    event.respondWith(serveAsset(path, hash));
}

async function serveShell(request) {
    const cache = await caches.open(CACHE_NAME);
    const cached = await cache.match(SHELL);
    return cached || fetch(request);
}

async function serveAsset(path, hash) {
    const cache = await caches.open(CACHE_NAME);
    const cached = await cache.match(path);
    if (cached) {
        return cached;
    }
    const response = await fetch(new Request(path, { integrity: hash, cache: 'no-cache' }));
    if (response.ok) {
        await cache.put(path, response.clone());
        await rememberHash(cache, path, hash);
    }
    return response;
}

async function readHashes(cache) {
    const stored = await cache.match(HASHES_KEY);
    if (!stored) {
        return {};
    }
    try {
        return await stored.json();
    } catch (error) {
        return {};
    }
}

async function writeHashes(cache, hashes) {
    await cache.put(HASHES_KEY, new Response(JSON.stringify(hashes), { headers: { 'Content-Type': 'application/json' } }));
}

async function rememberHash(cache, path, hash) {
    const hashes = await readHashes(cache);
    hashes[path] = hash;
    await writeHashes(cache, hashes);
}

// Previous deploys' caches, newest manifest first is not needed: any cache holding the same URL and hash will do.
async function previousCaches() {
    const names = (await caches.keys()).filter(name => name.startsWith(CACHE_PREFIX) && name !== CACHE_NAME);
    const result = [];
    for (const name of names) {
        const cache = await caches.open(name);
        result.push({ cache, hashes: await readHashes(cache) });
    }
    return result;
}

async function warm() {
    if (warmStarted) {
        return;
    }
    warmStarted = true;

    const cache = await caches.open(CACHE_NAME);
    const hashes = await readHashes(cache);
    const previous = await previousCaches();
    const queue = warmAssets.filter(asset => hashes[asset.url] !== asset.hash);

    async function worker() {
        while (queue.length > 0) {
            const asset = queue.shift();
            try {
                const old = previous.find(p => p.hashes[asset.url] === asset.hash);
                const copy = old ? await old.cache.match(asset.url) : undefined;
                if (copy) {
                    await cache.put(asset.url, copy);
                } else {
                    const response = await fetch(new Request(asset.url, { integrity: asset.hash, cache: 'no-cache' }));
                    if (!response.ok) {
                        throw new Error(`status ${response.status}`);
                    }
                    await cache.put(asset.url, response);
                }
                hashes[asset.url] = asset.hash;
            } catch (error) {
                // A failed asset is skipped; it is fetched on demand later.
                console.warn(`service worker: skipped ${asset.url}`);
            }
        }
    }

    await Promise.all(Array.from({ length: WARM_CONCURRENCY }, worker));
    await writeHashes(cache, { ...(await readHashes(cache)), ...hashes });

    // Older deploys are no longer needed once this one is warm.
    const names = await caches.keys();
    await Promise.all(names.filter(name => name.startsWith(CACHE_PREFIX) && name !== CACHE_NAME).map(name => caches.delete(name)));
}
