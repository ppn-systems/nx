// First-load splash driver, service-worker registration and Blazor start. It is the first script of the page, so that it
// hears every later script that does not load; what needs the page itself waits for DOMContentLoaded, when the parser has
// run them all.
(function () {
    'use strict';

    var root = document.documentElement;
    var painting = true;
    var broken = false;
    var started = false;
    var text = null;

    function language() {
        var stored = null;
        try { stored = window.localStorage.getItem('nx.admin.lang'); } catch (e) { /* storage blocked */ }
        if (stored === 'vi' || stored === 'en') { return stored; }
        return (navigator.language || '').toLowerCase().indexOf('vi') === 0 ? 'vi' : 'en';
    }

    function percentage() {
        var raw = window.getComputedStyle(root).getPropertyValue('--blazor-load-percentage');
        var value = parseFloat(raw);
        return isNaN(value) ? 0 : Math.max(0, Math.min(100, value));
    }

    function paint() {
        if (!painting) { return; }
        var label = document.getElementById('boot-text');
        if (label && document.getElementById('boot-bar')) {
            var value = Math.floor(percentage());
            if (value >= 100) {
                root.classList.add('boot-indeterminate');
                label.textContent = text.starting;
            } else {
                label.textContent = text.loading + ' ' + value + '%';
            }
        }
        window.requestAnimationFrame(paint);
    }

    // Says on the splash that the app did not load, with a way to try again. Once the app has drawn itself there is no
    // splash and nothing happens.
    function fail() {
        painting = false;
        var boot = document.getElementById('boot');
        // The app's own splash (Splash.razor) has the same id: it says how the server is reached and is left alone.
        if (!boot || !text || boot.classList.contains('boot-blazor')) { return; }
        boot.classList.add('boot-failed');
        root.classList.add('boot-visible');
        var label = document.getElementById('boot-text');
        if (label) { label.textContent = text.failed; }
        var retry = document.getElementById('boot-retry');
        if (retry && retry.hidden) {
            retry.textContent = text.retry;
            retry.hidden = false;
            retry.addEventListener('click', function () { window.location.reload(); });
        }
    }

    function registerWorker() {
        try {
            if (!('serviceWorker' in navigator)) { return; }
            navigator.serviceWorker.register('service-worker.js', { updateViaCache: 'none' }).then(function () {
                return navigator.serviceWorker.ready;
            }).then(function (registration) {
                // Ask the worker to warm the rest of the bundle when the browser is idle.
                var warm = function () {
                    if (registration.active) { registration.active.postMessage({ type: 'WARM' }); }
                };
                if ('requestIdleCallback' in window) {
                    window.requestIdleCallback(warm, { timeout: 5000 });
                } else {
                    window.setTimeout(warm, 3000);
                }
            }).catch(function () { /* the app runs without a service worker */ });
        } catch (e) { /* the app runs without a service worker */ }
    }

    function start() {
        text = language() === 'vi'
            ? { loading: 'Đang tải…', starting: 'Đang khởi động…', failed: 'Không tải được ứng dụng', retry: 'Tải lại' }
            : { loading: 'Loading…', starting: 'Starting…', failed: 'Could not load the app', retry: 'Reload' };

        root.lang = language();

        if (window.nxBrand && window.nxBrand.domain()) {
            var bootLogo = document.getElementById('boot-logo-img');
            if (bootLogo) { bootLogo.setAttribute('src', window.nxBrand.logo()); }
        }

        // A script of ours that did not load: the app would start without it and stand still.
        if (broken) {
            fail();
        } else {
            // Reveal the splash only after 300 ms so a boot served from cache never flashes it.
            window.setTimeout(function () { root.classList.add('boot-visible'); }, 300);
            window.requestAnimationFrame(paint);
            try {
                window.Blazor.start().then(function () {
                    painting = false;
                    started = true;
                }, fail);
            } catch (e) {
                fail();
            }
        }

        registerWorker();
    }

    // A runtime that does not start: Blazor.start() never answers then, and Blazor throws this where nobody catches it.
    // Any other error nobody caught says nothing about the start, so a good one never shows the failure; an error that does
    // not stop the start leaves no face behind, since the app draws over the splash. Once started, both are ignored.
    function platformFailed(reason) {
        if (String((reason && reason.message) || reason).indexOf('Failed to start platform') >= 0) { fail(); }
    }

    // A script that cannot be fetched says so on its own element only: caught on the way down. Without one of them the app
    // is not started at all.
    window.addEventListener('error', function (event) {
        if (started) { return; }
        if (event.target && event.target.tagName === 'SCRIPT') {
            broken = true;
            fail();
        } else if (event.target === window) {
            platformFailed(event.error || event.message);
        }
    }, true);
    window.addEventListener('unhandledrejection', function (event) {
        if (!started) { platformFailed(event.reason); }
    });
    document.addEventListener('DOMContentLoaded', start);

    // Program.cs calls this when the start throws after Blazor has begun it.
    window.nxBoot = { fail: fail };
})();
