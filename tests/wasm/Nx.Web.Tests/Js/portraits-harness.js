// Runs js/portraits.js in Node against a stand-in browser and checks one named behaviour; exits non-zero with the
// reason when it does not hold. Usage: node portraits-harness.js <script> <name>.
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
        this.parent = null;
        this.hidden = false;
        this.width = 0;
        this.height = 0;
        this.drawn = 0;
        children.forEach(child => this.add(child));
    }

    add(child) { child.parent = this; this.children.push(child); return child; }
    remove() { this.parent.children.splice(this.parent.children.indexOf(this), 1); this.parent = null; }
    getAttribute(key) { return key in this.attributes ? this.attributes[key] : null; }
    all() { return this.children.flatMap(child => [child, ...child.all()]); }
    querySelector(tag) { return this.all().find(e => e.tag === tag) ?? null; }
    querySelectorAll() { return this.all().filter(e => 'data-portrait' in e.attributes); }
    contains(other) { return other === this || this.all().includes(other); }
    getContext() { return { drawImage: () => { this.drawn++; } }; }
}

const circle = (member, extra = {}) => {
    const canvas = new Element('canvas');
    canvas.hidden = true;
    return new Element('span', { 'data-portrait': 'row', 'data-member': member, ...extra }, [canvas]);
};
const canvasOf = element => element.querySelector('canvas');
const table = new Element('table');

const observers = { intersection: null, mutation: null };
class IntersectionObserver {
    constructor(callback) { this.callback = callback; this.targets = new Set(); observers.intersection = this; }
    observe(target) { this.targets.add(target); }
    unobserve(target) { this.targets.delete(target); }
    disconnect() { this.targets.clear(); }
}
class MutationObserver {
    constructor(callback) { this.callback = callback; observers.mutation = this; }
    observe() {}
    disconnect() {}
}
const see = (element, isIntersecting) => observers.intersection.callback([{ target: element, isIntersecting }]);
const mutated = () => observers.mutation.callback([]);

const decodes = [];
let decoding = 0;
let mostAtOnce = 0;
let held = null;
const createImageBitmap = async (blob, options) => {
    const record = { type: blob.type, orientation: options.imageOrientation, closed: false };
    decodes.push(record);
    mostAtOnce = Math.max(mostAtOnce, ++decoding);
    await new Promise(done => (held ? held.push(done) : setImmediate(done)));
    decoding--;
    if (blob.broken) { throw new Error('cannot decode'); }
    return { width: 200, height: 100, close: () => { record.closed = true; } };
};
class Blob {
    constructor(parts, options) {
        this.type = options.type;
        // The last byte of a file that the decoder refuses.
        this.broken = parts[0][parts[0].length - 1] === 0xEE;
    }
}

const ascii = text => [...text].map(c => c.charCodeAt(0));
const be = (value, length) => Array.from({ length }, (_, i) => (value >>> (8 * (length - 1 - i))) & 0xFF);
const le = (value, length) => be(value, length).reverse();
const png = (width, height) => [0x89, ...ascii('PNG\r\n\x1a\n'), ...be(13, 4), ...ascii('IHDR'), ...be(width, 4), ...be(height, 4)];
const jpeg = (width, height) => [0xFF, 0xD8, 0xFF, 0xE0, ...be(4, 2), 0, 0, 0xFF, 0xC2, ...be(17, 2), 8, ...be(height, 2), ...be(width, 2), 3, 0, 0, 0, 0, 0, 0];
const gif = (width, height, frame = [width, height]) => [...ascii('GIF89a'), ...le(width, 2), ...le(height, 2), 0, 0, 0,
    0x21, 0xF9, 4, 0, 0, 0, 0, 0, 0x2C, 0, 0, 0, 0, ...le(frame[0], 2), ...le(frame[1], 2), 0];
const webp = (width, height) => [...ascii('RIFF'), ...le(22, 4), ...ascii('WEBPVP8X'), ...le(10, 4), 0, 0, 0, 0, ...le(width - 1, 3), ...le(height - 1, 3)];
const bmp = (width, height) => [...ascii('BM'), ...le(0, 4), ...le(0, 4), ...le(54, 4), ...le(40, 4), ...le(width, 4), ...le(height, 4)];

const files = new Map();
const stopped = [];
const nxTransfer = {
    picture: (url, origin) => Promise.resolve(url.startsWith(origin) ? [new Uint8Array(files.get(url))] : 'foreign'),
    stop: group => stopped.push(group),
};

const written = [];
const console = Object.fromEntries(['log', 'info', 'warn', 'error', 'debug', 'trace'].map(k => [k, (...args) => written.push(args.join(' '))]));
const window = { IntersectionObserver, MutationObserver, createImageBitmap, nxTransfer };
const document = { getElementById: id => (id === 'table' ? table : null), createElement: () => new Element('canvas') };
const context = vm.createContext({ window, document, console, Blob });
// The reading of the bytes stands beside the script.
for (const script of [require('node:path').join(require('node:path').dirname(scriptPath), 'decode.js'), scriptPath]) {
    vm.runInContext(fs.readFileSync(script, 'utf8'), context);
}
const portraits = window.nxPortraits;

const reported = [];
const listener = { invokeMethodAsync: (_, rows) => reported.push(...rows.map(r => [...r])) };
const settle = () => new Promise(done => setImmediate(done));
const link = (picture, bytes) => { const url = `${ORIGIN}/${picture}?signature=secret`; files.set(url, bytes); return url; };
const load = (key, member, picture, bytes) => portraits.load(key, member, picture, link(picture, bytes), ORIGIN);

// Watches the table with one circle per member and puts them all on screen; returns [element, key] each.
function show(...members) {
    const elements = members.map(member => table.add(circle(member)));
    portraits.watch('table', listener);
    elements.forEach(element => see(element, true));
    return elements.map(element => [element, Number(reported.find(r => r[1] === element.attributes['data-member'] && r[4] === '1')[0])]);
}

const scenarios = {
    async eachAcceptedHeaderIsDecodedAsWhatItsFirstBytesSay() {
        const [[element, key]] = show('m');
        const accepted = { 'image/png': png(96, 96), 'image/jpeg': jpeg(640, 480), 'image/gif': gif(10, 10), 'image/webp': webp(300, 300), 'image/bmp': bmp(20, 20) };
        for (const [type, bytes] of Object.entries(accepted)) {
            const [result] = await load(key, 'm', type, bytes);
            assert.equal(result, 'ok', type);
            assert.equal(decodes.at(-1).type, type);
            assert.equal(decodes.at(-1).orientation, 'from-image');
            assert.equal(canvasOf(element).hidden, false);
            assert.equal(canvasOf(element).width, 96);
        }
    },

    async whatIsNoPictureOrTooLargeIsNeverDecoded() {
        const [[element, key]] = show('m');
        const refused = {
            svg: ascii('<svg width="1" height="1"></svg>'),
            heic: [...be(24, 4), ...ascii('ftypheic'), ...Array(20).fill(0)],
            html: ascii('<!doctype html><title>image</title>'),
            cutShort: png(96, 96).slice(0, 20),
            huge: png(8000, 8000),
            hugeJpeg: jpeg(8000, 8000),
            hugeFrame: gif(10, 10, [8000, 8000]),
        };
        for (const [picture, bytes] of Object.entries(refused)) {
            const [result, size] = await load(key, 'm', picture, bytes);
            assert.equal(result, 'unreadable', picture);
            assert.equal(size, String(bytes.length));
        }
        assert.equal(decodes.length, 0);
        assert.equal(canvasOf(element).hidden, true);
    },

    async onePictureIsDecodedAtATime_AndEveryBitmapIsClosed() {
        const [[, key]] = show('m');
        held = [];
        const loads = [load(key, 'm', 'a', png(9, 9)), load(key, 'm', 'b', [...png(9, 9), 0xEE]), load(key, 'm', 'c', png(9, 9))];
        for (let i = 0; i < 3; i++) {
            await settle();
            assert.equal(decodes.length, i + 1);
            held.shift()();
        }
        assert.deepEqual((await Promise.all(loads)).map(r => r[0]), ['ok', 'unreadable', 'ok']);
        assert.equal(mostAtOnce, 1);
        assert.ok(decodes.filter(d => d.closed).length === 2);
    },

    async aCanvasOutOfViewHoldsNoPixels_AndIsDrawnAgainFromTheCopy() {
        const [[element, key]] = show('m');
        await load(key, 'm', 'p', png(9, 9));
        see(element, false);
        assert.equal(canvasOf(element).hidden, true);
        assert.deepEqual([canvasOf(element).width, canvasOf(element).height], [0, 0]);
        assert.equal(portraits.paint(key, 'm', 'p'), false);
        see(element, true);
        assert.equal(portraits.paint(key, 'm', 'p'), true);
        assert.equal(canvasOf(element).width, 96);
        assert.equal(decodes.length, 1);
    },

    async copyNumber1001DropsTheLongestUnused() {
        const [[, key]] = show('m');
        for (let i = 0; i < 1000; i++) { await load(key, 'm', `p${i}`, png(9, 9)); }
        assert.equal(portraits.paint(key, 'm', 'p0'), true);
        await load(key, 'm', 'p1000', png(9, 9));
        assert.equal(portraits.paint(key, 'm', 'p1'), false);
        assert.equal(portraits.paint(key, 'm', 'p0'), true);
        assert.equal(portraits.paint(key, 'm', 'p2'), true);
    },

    async aCircleThatIsNowSomebodyElseIsNotDrawn() {
        const [[element, key]] = show('m');
        await load(key, 'm', 'p', png(9, 9));
        element.attributes['data-member'] = 'other';
        assert.equal(portraits.paint(key, 'm', 'p'), false);
        element.attributes['data-member'] = 'm';
        element.attributes['data-picture'] = 'newer';
        assert.equal(portraits.paint(key, 'm', 'p'), false);
    },

    async rowsAddedRemovedAndChangedAreTold_AndAHeadIsInViewAtOnce() {
        portraits.watch('table', listener);
        assert.deepEqual(reported, []);
        const later = table.add(circle('later'));
        const head = table.add(circle('head', { 'data-portrait': 'head', 'data-picture': 'x' }));
        const nobody = table.add(circle('gone'));
        delete nobody.attributes['data-member'];
        mutated();
        assert.deepEqual(reported.map(r => r.slice(1)), [['head', 'x', '1', '1']]);
        see(later, true);
        assert.deepEqual(reported.at(-1).slice(1), ['later', '?', '0', '1']);
        const key = reported.at(-1)[0];
        later.remove();
        mutated();
        assert.deepEqual(reported.at(-1), [key, 'later', '?', '0', '0']);
        head.attributes['data-picture'] = 'y';
        reported.length = 0;
        mutated();
        assert.deepEqual(reported.map(r => r.slice(1)), [['head', 'x', '1', '0'], ['head', 'y', '1', '1']]);
        portraits.unwatch('table');
    },

    async aDecodeStartedBeforeClearingIsWaitedFor() {
        const [[, key]] = show('m');
        held = [];
        const before = load(key, 'm', 'a', png(9, 9));
        await settle();
        portraits.clear();
        const after = load(key, 'm', 'b', png(9, 9));
        await settle();
        assert.equal(decodes.length, 1);
        held.shift()();
        await settle();
        assert.equal(decodes.length, 2);
        held.shift()();
        assert.deepEqual((await Promise.all([before, after])).map(r => r[0]), ['stopped', 'ok']);
        assert.equal(mostAtOnce, 1);
    },

    async clearingDropsEveryCopy_StopsThePictures_AndALateDecodeDrawsNothing() {
        const [[element, key]] = show('m');
        await load(key, 'm', 'p', png(9, 9));
        held = [];
        const late = load(key, 'm', 'q', png(9, 9));
        await settle();
        portraits.clear();
        held.shift()();
        assert.equal((await late)[0], 'stopped');
        assert.deepEqual(stopped, ['picture']);
        assert.equal(canvasOf(element).hidden, true);
        assert.equal(portraits.paint(key, 'm', 'p'), false);
        assert.equal(portraits.paint(key, 'm', 'q'), false);
    },
};

if (name === 'list') {
    process.stdout.write(Object.keys(scenarios).join('\n'));
} else {
    scenarios[name]().then(() => {
        // A link is a credential: nothing of it, and nothing else, was written out.
        assert.deepEqual(written, []);
    }).catch(error => {
        process.stderr.write(String(error.stack ?? error));
        process.exit(1);
    });
}
