// First-load splash driver, service-worker registration and Blazor start.
(function () {
    'use strict';

    var root = document.documentElement;

    function language() {
        var stored = null;
        try { stored = window.localStorage.getItem('nx.admin.lang'); } catch (e) { /* storage blocked */ }
        if (stored === 'vi' || stored === 'en') { return stored; }
        return (navigator.language || '').toLowerCase().indexOf('vi') === 0 ? 'vi' : 'en';
    }

    var text = language() === 'vi'
        ? { loading: 'Đang tải…', starting: 'Đang khởi động…', failed: 'Không tải được ứng dụng', retry: 'Tải lại' }
        : { loading: 'Loading…', starting: 'Starting…', failed: 'Could not load the app', retry: 'Reload' };

    root.lang = language();

    if (window.nxBrand && window.nxBrand.domain()) {
        var bootLogo = document.getElementById('boot-logo-img');
        if (bootLogo) { bootLogo.setAttribute('src', window.nxBrand.logo()); }
    }

    // Reveal the splash only after 300 ms so a boot served from cache never flashes it.
    window.setTimeout(function () { root.classList.add('boot-visible'); }, 300);

    var painting = true;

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

    function fail() {
        painting = false;
        var boot = document.getElementById('boot');
        if (!boot) { return; }
        boot.classList.add('boot-failed');
        root.classList.add('boot-visible');
        var label = document.getElementById('boot-text');
        if (label) { label.textContent = text.failed; }
        var retry = document.getElementById('boot-retry');
        if (retry) {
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

    window.requestAnimationFrame(paint);

    try {
        window.Blazor.start().then(function () {
            painting = false;
        }, fail);
    } catch (e) {
        fail();
    }

    registerWorker();
})();
