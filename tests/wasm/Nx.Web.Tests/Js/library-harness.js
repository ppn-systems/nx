// Runs js/library.js in Node against a stand-in browser, with stand-ins for transfer.js and decode.js, and checks one
// named behaviour; exits non-zero with the reason when it does not hold. Usage: node library-harness.js <script> <name>.
'use strict';

const assert = require('node:assert/strict');
const fs = require('node:fs');
const vm = require('node:vm');

const [, , scriptPath, name] = process.argv;
const ORIGIN = 'https://store.example.com';

class Element {
    constructor(tag, attributes = {}, children = []) {
        this.tag = tag;
        this.attributes = attributes;
        this.children = [];
        this.hidden = false;
        this.width = 0;
        this.height = 0;
        this.drawn = 0;
        children.forEach(child => this.children.push(child));
    }

    getAttribute(key) { return key in this.attributes ? this.attributes[key] : null; }
    all() { return this.children.flatMap(child => [child, ...child.all()]); }
    querySelector(selector) {
        if (selector === 'canvas') { return this.all().find(e => e.tag === 'canvas') ?? null; }
        const attribute = selector.slice(1, -1);
        return this.all().find(e => attribute in e.attributes) ?? null;
    }
    querySelectorAll(selector) { return this.all().filter(e => selector.slice(1, -1) in e.attributes); }
    contains(other) { return other === this || this.all().includes(other); }
    getContext() { return { drawImage: () => { this.drawn++; } }; }
}

const card = object => {
    const canvas = new Element('canvas');
    canvas.hidden = true;
    return new Element('span', { 'data-library-tile': '', 'data-object': object, 'data-card': object }, [canvas]);
};
const canvasOf = element => element.querySelector('canvas');
const grid = new Element('div');
const dialog = new Element('canvas', { 'data-object': 'a' });

const observers = { intersection: null };
class IntersectionObserver {
    constructor(callback) { this.callback = callback; this.targets = new Set(); observers.intersection = this; }
    observe(target) { this.targets.add(target); }
    unobserve(target) { this.targets.delete(target); }
    disconnect() { this.targets.clear(); }
}
class MutationObserver {
    observe() {}
    disconnect() {}
}
const see = (element, isIntersecting) => observers.intersection.callback([{ target: element, isIntersecting }]);

const fetches = [];
const stopped = [];
let released = 0;
const saves = [];
let held = null;
const nxTransfer = {
    picture: async (url, origin, maxBytes, group) => {
        fetches.push({ url, origin, maxBytes, group });
        return url.endsWith('gone') ? 'failed' : [new Uint8Array(100)];
    },
    stop: group => stopped.push(group),
    release: () => { released++; },
    save: async (...args) => { saves.push(args); return 'ok'; },
};
const made = [];
const nxDecode = {
    picture: async (chunks, wanted, use) => {
        if (held) { await held; }
        if (!wanted()) { return null; }
        return use({ width: 4000, height: 2000 });
    },
};
const document = {
    getElementById: id => (id === 'files-page' ? grid : id === 'files-picture' ? dialog : null),
    createElement: () => { const canvas = new Element('canvas'); made.push(canvas); return canvas; },
};
const window = { nxTransfer, nxDecode, IntersectionObserver, MutationObserver };
vm.runInNewContext(fs.readFileSync(scriptPath, 'utf8'), { window, document, Promise, Math, String, Map, WeakMap, Array });

const library = window.nxLibrary;
const told = [];
const listener = { invokeMethodAsync: (method, rows) => told.push([method, rows && JSON.parse(JSON.stringify(rows))]) };
const link = object => `${ORIGIN}/bucket/${object}`;
const keyOf = object => told.flatMap(([, rows]) => rows ?? []).find(row => row[1] === object)[0] | 0;

function show(...objects) {
    const cards = objects.map(card);
    grid.children.push(...cards);
    library.watch('files-page', listener);
    cards.forEach(c => see(c, true));
    return cards;
}

const scenarios = {
    async aSmallPictureIsFetchedInItsOwnGroup_KeptSmall_AndDrawn() {
        const [a] = show('a');
        const [result, bytes] = await library.load(keyOf('a'), 'a', link('a'), ORIGIN);
        assert.deepEqual([result, bytes], ['ok', '100']);
        assert.deepEqual([fetches[0].maxBytes, fetches[0].group], [3 * 1024 * 1024, 'library']);
        assert.deepEqual([made[0].width, made[0].height], [240, 120]);
        assert.equal(canvasOf(a).hidden, false);

        see(a, false);
        assert.equal(canvasOf(a).width, 0);
        see(a, true);
        assert.equal(library.paint(keyOf('a'), 'a'), true);
        assert.equal(fetches.length, 1);
    },

    async aCardThatIsNowAnotherFile_IsNotDrawn() {
        const [a] = show('a');
        const key = keyOf('a');
        a.attributes['data-object'] = 'b';
        await library.load(key, 'a', link('a'), ORIGIN);
        assert.equal(canvasOf(a).hidden, true);
        assert.equal(library.paint(key, 'a'), false);
    },

    async onlyTwoHundredCopiesAreKept() {
        const objects = Array.from({ length: 201 }, (_, i) => `f${i}`);
        show(...objects);
        for (const object of objects) { await library.load(keyOf(object), object, link(object), ORIGIN); }
        assert.equal(library.paint(keyOf('f0'), 'f0'), false);
        assert.equal(library.paint(keyOf('f1'), 'f1'), true);
        assert.equal(made[0].width, 0);
    },

    async thePictureOfTheDialog_IsDrawnOnlyIntoTheCanvasOfItsFile() {
        assert.equal(await library.open('files-picture', 'b', link('b'), ORIGIN), 'stopped');
        assert.equal(dialog.drawn, 0);
        assert.equal(await library.open('files-picture', 'a', link('a'), ORIGIN), 'ok');
        assert.deepEqual([dialog.width, dialog.height, dialog.hidden], [2048, 1024, false]);
        assert.deepEqual([fetches[1].maxBytes, fetches[1].group], [50 * 1024 * 1024, 'library-detail']);

        library.close();
        assert.equal(dialog.width, 0);
    },

    async aSavedFileGoesThroughTheTransferScript_InItsOwnGroup() {
        assert.equal(await library.save(link('a'), ORIGIN, 'a.pdf', 'application/pdf', 'x'), 'ok');
        assert.deepEqual(saves[0].slice(5), [50 * 1024 * 1024, 'library-save']);
    },

    async clearingStopsItsOwnTransfers_AndNothingLateIsKept() {
        const [a] = show('a', 'b');
        await library.load(keyOf('b'), 'b', link('b'), ORIGIN);
        let release;
        held = new Promise(done => { release = done; });
        const late = library.load(keyOf('a'), 'a', link('a'), ORIGIN);
        const lateOpen = library.open('files-picture', 'a', link('a'), ORIGIN);
        stopped.length = 0;

        library.clear();
        release();

        assert.equal((await late)[0], 'stopped');
        assert.equal(await lateOpen, 'stopped');
        assert.deepEqual([...new Set(stopped)].sort(), ['library', 'library-detail', 'library-save']);
        assert.equal(released, 1);
        assert.equal(library.paint(keyOf('b'), 'b'), false);
        assert.equal(library.paint(keyOf('a'), 'a'), false);
        assert.equal(canvasOf(a).hidden, true);
        assert.equal(dialog.drawn, 0);
        assert.equal(made.every(canvas => canvas.width === 0), true);
    },
};

scenarios[name]().catch(error => { process.stderr.write(String(error.stack || error)); process.exit(1); });
