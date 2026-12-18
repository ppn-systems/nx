// Silent update: when a new build is deployed, swap to it without the user doing anything.
// Build id "dev" disables every check. Exposes window.nxUpdate for the C# side (busy flags, wire mismatch).
(function () {
    'use strict';

    var CHECK_TIMEOUT_MS = 10000;
    var TAKEOVER_TIMEOUT_MS = 15000;
    var INTERVAL_MS = 10 * 60 * 1000;
    var SETTLE_MS = 3000;
    var CACHE_PREFIX = 'nx-admin-';

    var meta = document.querySelector('meta[name="nx-build"]');
    var build = meta && meta.getAttribute('content') ? meta.getAttribute('content') : 'dev';
    var busy = {};
    var pendingReason = null;
    var inFlight = false;
    var reloading = false;
    var timer = null;

    function isBusy() {
        for (var key in busy) {
            if (Object.prototype.hasOwnProperty.call(busy, key) && busy[key]) { return true; }
        }
        return false;
    }

    function guardKey(id) { return 'nx.admin.reload.' + id; }

    function alreadyReloaded(id) {
        try { return window.sessionStorage.getItem(guardKey(id)) === '1'; } catch (e) { return false; }
    }

    function markReloaded(id) {
        try { window.sessionStorage.setItem(guardKey(id), '1'); } catch (e) { /* storage blocked */ }
    }

    function reloadOnce(id) {
        if (reloading) { return; }
        reloading = true;
        markReloaded(id);
        window.location.reload();
    }

    function dropWorkerAndCaches() {
        var tasks = [];
        if ('serviceWorker' in navigator) {
            tasks.push(navigator.serviceWorker.getRegistrations().then(function (list) {
                return Promise.all(list.map(function (r) { return r.unregister(); }));
            }));
        }
        if (window.caches) {
            tasks.push(window.caches.keys().then(function (keys) {
                return Promise.all(keys.filter(function (k) { return k.indexOf(CACHE_PREFIX) === 0; })
                    .map(function (k) { return window.caches.delete(k); }));
            }));
        }
        return Promise.all(tasks).catch(function () { /* best effort */ });
    }

    function applyUpdate(id) {
        if (reloading || alreadyReloaded(id)) { return; }
        if (isBusy()) { pendingReason = id; return; }
        pendingReason = null;

        if (!('serviceWorker' in navigator) || !navigator.serviceWorker.controller) {
            reloadOnce(id);
            return;
        }

        var handled = false;
        var onChange = function () {
            if (handled) { return; }
            handled = true;
            reloadOnce(id);
        };
        navigator.serviceWorker.addEventListener('controllerchange', onChange);

        navigator.serviceWorker.getRegistration().then(function (registration) {
            if (registration) { return registration.update(); }
            return undefined;
        }).catch(function () { /* handled by the take-over timeout */ });

        window.setTimeout(function () {
            if (handled || reloading) { return; }
            handled = true;
            dropWorkerAndCaches().then(function () { reloadOnce(id); });
        }, TAKEOVER_TIMEOUT_MS);
    }

    function check() {
        if (build === 'dev' || inFlight || reloading) { return; }
        inFlight = true;
        var controller = typeof AbortController === 'function' ? new AbortController() : null;
        var abort = window.setTimeout(function () { if (controller) { controller.abort(); } }, CHECK_TIMEOUT_MS);
        window.fetch('version.json', { cache: 'no-store', signal: controller ? controller.signal : undefined })
            .then(function (response) {
                if (!response.ok) { throw new Error('status'); }
                return response.json();
            })
            .then(function (info) {
                if (info && typeof info.build === 'string' && info.build !== build) {
                    applyUpdate(info.build);
                }
            })
            .catch(function () { /* unknown: retried at the next trigger, never reloads */ })
            .then(function () {
                window.clearTimeout(abort);
                inFlight = false;
            });
    }

    function checkSoon() {
        if (build === 'dev') { return; }
        window.setTimeout(check, SETTLE_MS);
    }

    function startTimer() {
        if (timer !== null || build === 'dev') { return; }
        timer = window.setInterval(function () {
            if (document.visibilityState === 'visible') { check(); }
        }, INTERVAL_MS);
    }

    window.nxUpdate = {
        build: function () { return build; },

        setBusy: function (key, value) {
            busy[key] = !!value;
            if (!isBusy() && pendingReason !== null) { applyUpdate(pendingReason); }
        },

        // A WireHello version mismatch means the deployed server is newer than this build.
        updateNow: function () {
            if (build === 'dev') { return; }
            applyUpdate('wire-' + build);
        },

        check: check
    };

    if (build !== 'dev') {
        check();
        startTimer();
        document.addEventListener('visibilitychange', function () {
            if (document.visibilityState === 'visible') { checkSoon(); }
        });
        window.addEventListener('online', checkSoon);
    }
})();
