// Runs js/theme.js, or js/menu.js, in Node against a stand-in for the parts of the page each one touches.
// Usage: node theme-harness.js <script> <scenario json>; prints the resulting state as one JSON line.
'use strict';

const fs = require('node:fs');
const vm = require('node:vm');

const [, , scriptPath, scenarioJson] = process.argv;
const scenario = JSON.parse(scenarioJson);

const listeners = {};
const listen = (type, handler) => { (listeners[type] ??= []).push(handler); };
const fire = (type, event) => (listeners[type] ?? []).forEach(handler => handler(event));

const attributes = {};
const element = initial => {
    const own = { ...initial };
    return { own, setAttribute: (name, value) => { own[name] = String(value); } };
};
const metas = {
    light: element({ media: '(prefers-color-scheme: light)' }),
    dark: element({ media: '(prefers-color-scheme: dark)' }),
};
let radios = [];
const stored = {};
if (scenario.stored !== null && scenario.stored !== undefined) { stored['nx.admin.theme'] = scenario.stored; }
const refuse = () => { throw new Error('storage is blocked'); };
const storage = {
    getItem: key => (scenario.blocked ? refuse() : stored[key] ?? null),
    setItem: (key, value) => (scenario.blocked ? refuse() : void (stored[key] = String(value))),
    removeItem: key => (scenario.blocked ? refuse() : void delete stored[key]),
};

const openMenu = { getAttribute: () => null, contains: () => true, querySelectorAll: () => [{ focus() {} }], id: 'menu' };
const document = {
    documentElement: {
        setAttribute: (name, value) => { attributes[name] = String(value); },
        removeAttribute: name => { delete attributes[name]; },
    },
    addEventListener: listen,
    querySelector: selector => {
        const scheme = /data-scheme="(light|dark)"/.exec(selector);
        if (scheme) { return metas[scheme[1]]; }
        return selector === '.menu:popover-open' ? openMenu : null;
    },
    querySelectorAll: selector => (selector === 'input[name="nx-theme"]' ? radios : []),
};
const window = { addEventListener: listen, localStorage: storage, matchMedia: () => ({ matches: true }) };

vm.runInNewContext(fs.readFileSync(scriptPath, 'utf8'), { window, document, HTMLElement: { prototype: { popover: null } } });

const prevented = [];
for (const step of scenario.steps ?? []) {
    if (step.type === 'render') {
        // The chooser appears after the script ran, with no button checked.
        radios = ['system', 'light', 'dark'].map(value => ({ value, name: 'nx-theme', checked: false }));
        window.nxTheme.sync();
    } else if (step.type === 'choose') {
        fire('change', { target: { name: 'nx-theme', value: step.value } });
    } else if (step.type === 'change-elsewhere') {
        fire('change', { target: { name: 'role', value: step.value } });
    } else if (step.type === 'storage') {
        fire('storage', { key: step.key, newValue: step.newValue });
    } else if (step.type === 'key') {
        let stopped = false;
        fire('keydown', { key: 'ArrowDown', target: { type: step.target }, preventDefault: () => { stopped = true; } });
        prevented.push(stopped);
    }
}

process.stdout.write(JSON.stringify({
    theme: attributes['data-theme'] ?? null,
    stored: stored['nx.admin.theme'] ?? null,
    light: metas.light.own.media,
    dark: metas.dark.own.media,
    checked: radios.filter(radio => radio.checked).map(radio => radio.value),
    prevented,
}));
