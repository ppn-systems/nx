// The portal's theme: the system's, light or dark. Loaded in <head> before the style sheets, so the attribute is there at
// the first paint. Only "light" and "dark" are stored; no attribute means the style sheets follow the system.
(function () {
    'use strict';

    var KEY = 'nx.admin.theme';
    var RADIOS = 'input[name="nx-theme"]';
    var root = document.documentElement;

    function valid(value) {
        return value === 'light' || value === 'dark' ? value : 'system';
    }

    function read() {
        try { return valid(window.localStorage.getItem(KEY)); } catch (e) { return 'system'; /* storage blocked */ }
    }

    function store(theme) {
        try {
            if (theme === 'system') {
                window.localStorage.removeItem(KEY);
            } else {
                window.localStorage.setItem(KEY, theme);
            }
        } catch (e) { /* storage blocked or full: the choice holds for this visit */ }
    }

    var chosen = read();

    // The radio buttons of ThemeChooser.razor show the choice.
    function sync() {
        Array.prototype.forEach.call(document.querySelectorAll(RADIOS), function (radio) {
            radio.checked = radio.value === chosen;
        });
    }

    // The browser takes the first theme-color whose media matches, so a chosen theme turns one meta on and the other off.
    function paint(scheme) {
        var meta = document.querySelector('meta[name="theme-color"][data-scheme="' + scheme + '"]');
        if (!meta) { return; }
        var media = '(prefers-color-scheme: ' + scheme + ')';
        meta.setAttribute('media', chosen === 'system' ? media : chosen === scheme ? 'all' : 'not all');
    }

    function apply() {
        if (chosen === 'system') {
            root.removeAttribute('data-theme');
        } else {
            root.setAttribute('data-theme', chosen);
        }

        paint('light');
        paint('dark');
        sync();
    }

    document.addEventListener('change', function (event) {
        if (event.target.name !== 'nx-theme') { return; }
        chosen = valid(event.target.value);
        store(chosen);
        apply();
    });

    // Another tab chose a theme, or cleared the storage (no key).
    window.addEventListener('storage', function (event) {
        if (event.key !== null && event.key !== KEY) { return; }
        chosen = valid(event.newValue);
        apply();
    });

    window.nxTheme = { sync: sync };

    apply();
})();
