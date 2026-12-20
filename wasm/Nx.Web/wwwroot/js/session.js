// Browser storage and cross-tab helpers for the Nx admin portal (called from C# through JS interop).
// The session token lives only in the per-server vault entry "nx.admin.session:<host:port>"; nothing else sensitive is stored here.
(function () {
    'use strict';

    var ENTRY_PREFIX = 'nx.admin.session:';
    var LEGACY_ENTRY_KEY = 'nx.admin.session';
    var SERVER_CHOICE_KEY = 'nx.admin.server';
    var SCOPE_PATTERN = /^[a-z0-9.\-\[\]:]+$/;
    var SERVER_URL_PATTERN = /^wss?:\/\/[^\s]{1,512}$/;
    var DEVICE_KEY = 'nx.admin.device';
    var LANG_KEY = 'nx.admin.lang';
    var SERVER_KEY_PREFIX = 'nx.admin.server-key:';
    var PUBLIC_KEY_HEX = /^[0-9a-fA-F]{64}$/;
    var listener = null;
    var listenerKey = null;

    function local() {
        try { return window.localStorage; } catch (e) { return null; }
    }

    function session() {
        try { return window.sessionStorage; } catch (e) { return null; }
    }

    function get(store, key) {
        try { return store ? store.getItem(key) : null; } catch (e) { return null; }
    }

    // True only when the value was stored and reads back (a silently dropped write reports false).
    function set(store, key, value) {
        try {
            if (!store) { return false; }
            store.setItem(key, value);
            return store.getItem(key) === value;
        } catch (e) { return false; /* storage blocked or full */ }
    }

    function remove(store, key) {
        try { if (store) { store.removeItem(key); } } catch (e) { /* storage blocked */ }
    }

    function entryKey(scope) {
        return typeof scope === 'string' && SCOPE_PATTERN.test(scope) ? ENTRY_PREFIX + scope : null;
    }

    // A pre-per-server token must never linger or be reused for another server.
    function purgeLegacy() {
        remove(local(), LEGACY_ENTRY_KEY);
        remove(session(), LEGACY_ENTRY_KEY);
    }

    window.nxSession = {
        // "L" + json when remembered (localStorage), "S" + json for the tab only (sessionStorage), null when absent.
        read: function (scope) {
            purgeLegacy();
            var key = entryKey(scope);
            if (!key) { return null; }
            var value = get(local(), key);
            if (value) { return 'L' + value; }
            value = get(session(), key);
            return value ? 'S' + value : null;
        },

        write: function (json, persistent, scope) {
            var key = entryKey(scope);
            if (!key) { return false; }
            var stored = persistent ? set(local(), key, json) : set(session(), key, json);
            if (!stored) { return false; }
            remove(persistent ? session() : local(), key);
            return true;
        },

        clear: function (scope) {
            purgeLegacy();
            var key = entryKey(scope);
            if (!key) { return; }
            remove(local(), key);
            remove(session(), key);
        },

        getDevice: function () {
            return get(local(), DEVICE_KEY);
        },

        // Returns the id that ended up stored, so two tabs racing at first start agree on one.
        setDeviceIfAbsent: function (id) {
            var existing = get(local(), DEVICE_KEY);
            if (existing) { return existing; }
            set(local(), DEVICE_KEY, id);
            return get(local(), DEVICE_KEY) || id;
        },

        // The server public key the user confirmed (64 hex characters, not a secret), keyed by host:port.
        // localStorage only; clear() never touches it, so signing out keeps the pinned server.
        getServerKey: function (serverKey) {
            var value = get(local(), SERVER_KEY_PREFIX + String(serverKey).toLowerCase());
            return value && PUBLIC_KEY_HEX.test(value) ? value : null;
        },

        setServerKey: function (serverKey, hex) {
            if (typeof hex !== 'string' || !PUBLIC_KEY_HEX.test(hex)) { return false; }
            return set(local(), SERVER_KEY_PREFIX + String(serverKey).toLowerCase(), hex);
        },

        removeServerKey: function (serverKey) {
            remove(local(), SERVER_KEY_PREFIX + String(serverKey).toLowerCase());
        },

        // The server address the user typed (normalised URL, not a secret). localStorage only; clear() never touches it.
        getServer: function () {
            var value = get(local(), SERVER_CHOICE_KEY);
            return value && SERVER_URL_PATTERN.test(value) ? value : null;
        },

        setServer: function (url) {
            if (typeof url !== 'string' || !SERVER_URL_PATTERN.test(url)) { return false; }
            return set(local(), SERVER_CHOICE_KEY, url);
        },

        removeServer: function () {
            remove(local(), SERVER_CHOICE_KEY);
        },

        getLanguage: function () {
            var stored = get(local(), LANG_KEY);
            if (stored === 'vi' || stored === 'en') { return stored; }
            return (navigator.language || '').toLowerCase().indexOf('vi') === 0 ? 'vi' : 'en';
        },

        setLanguage: function (lang) {
            set(local(), LANG_KEY, lang);
        },

        // Tells C# when another tab removes or changes the vault entry.
        subscribe: function (ref, scope) {
            this.unsubscribe();
            var key = entryKey(scope);
            if (!key) { return; }
            listenerKey = key;
            listener = function (event) {
                if (event.key !== null && event.key !== listenerKey) { return; }
                if (event.key === null || event.newValue === null) {
                    ref.invokeMethodAsync('OnEntryRemoved');
                } else {
                    ref.invokeMethodAsync('OnEntryChanged');
                }
            };
            window.addEventListener('storage', listener);
        },

        unsubscribe: function () {
            if (listener) {
                window.removeEventListener('storage', listener);
                listener = null;
                listenerKey = null;
            }
        },

        // Offline boot: the service worker answered appsettings.json with a stub. Poll until the real file is
        // reachable again, then reload so the app starts with the real configuration.
        reloadWhenConfigAvailable: function () {
            var poll = function () {
                window.fetch('appsettings.json', { cache: 'no-store' })
                    .then(function (response) { return response.ok ? response.json() : null; })
                    .then(function (config) {
                        if (config && config.Server && config.Server.Unavailable !== 'true') {
                            window.location.reload();
                        } else {
                            window.setTimeout(poll, 2000);
                        }
                    })
                    .catch(function () { window.setTimeout(poll, 2000); });
            };
            window.setTimeout(poll, 2000);
        },

        // Holds the Web Lock until the .NET body (read vault, authenticate, write vault) completes.
        // Without the Web Locks API the same sequence simply runs unlocked.
        withLock: function (name, ref) {
            if (navigator.locks && typeof navigator.locks.request === 'function') {
                return navigator.locks.request(name, function () { return ref.invokeMethodAsync('Run'); });
            }
            return ref.invokeMethodAsync('Run');
        }
    };
})();
