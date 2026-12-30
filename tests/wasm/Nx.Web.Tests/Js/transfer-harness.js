// Runs js/transfer.js in Node against a stand-in browser: a fake XMLHttpRequest and fetch the scenario answers, a fake
// clock and a console that records. Usage: node transfer-harness.js <script> <scenario json>; prints one JSON line.
'use strict';

const fs = require('node:fs');
const vm = require('node:vm');

const [, , scriptPath, scenarioJson] = process.argv;
const scenario = JSON.parse(scenarioJson);

let now = 0;
let nextTimer = 1;
const timers = new Map();
const setTimeout = (handler, ms) => { timers.set(nextTimer, { at: now + ms, handler }); return nextTimer++; };
const clearTimeout = id => { timers.delete(id); };
function advance(ms) {
    const end = now + ms;
    for (;;) {
        const due = [...timers].filter(([, t]) => t.at <= end).sort((a, b) => a[1].at - b[1].at)[0];
        if (!due) { break; }
        timers.delete(due[0]);
        now = due[1].at;
        due[1].handler();
    }
    now = end;
}

const requests = [];
class Xhr {
    constructor() { this.upload = {}; this.withCredentials = null; this.status = 0; this.responseURL = ''; }
    open(method, url) { this.record = { method, url, headers: {}, body: null, aborted: false }; }
    setRequestHeader(name, value) { this.record.headers[name] = value; }
    send(body) {
        this.record.body = body.name;
        this.record.withCredentials = this.withCredentials;
        this.record.xhr = this;
        requests.push(this.record);
    }
    abort() { this.record.aborted = true; }
}

let pending = null;
const fetch = (url, options) => new Promise((resolve, reject) => {
    const record = { method: options.method, url, headers: {}, redirect: options.redirect, cache: options.cache, credentials: options.credentials, aborted: false };
    requests.push(record);
    options.signal.addEventListener('abort', () => { record.aborted = true; reject(new Error(`aborted ${url}`)); });
    const queue = [];
    let waiting = null;
    pending = {
        respond(step) {
            resolve({
                ok: step.status >= 200 && step.status < 300,
                headers: { get: name => (name === 'content-type' ? step.contentType ?? null : null) },
                body: { getReader: () => ({ read: () => new Promise(done => { if (queue.length) { done(queue.shift()); } else { waiting = done; } }) }) },
            });
        },
        push(part) { if (waiting) { const done = waiting; waiting = null; done(part); } else { queue.push(part); } },
        fail() { reject(new TypeError(`failed to fetch ${url}`)); },
    };
});

const written = [];
const console = Object.fromEntries(['log', 'info', 'warn', 'error', 'debug', 'trace'].map(name => [name, (...args) => written.push(args.join(' '))]));
const file = scenario.file === null ? null : { name: 'logo.png', type: 'image/png', size: scenario.size ?? 1024 };
const document = { getElementById: id => (id === 'file' ? { files: file ? [file] : [] } : null) };
const window = { setTimeout, clearTimeout, fetch, btoa };
vm.runInNewContext(fs.readFileSync(scriptPath, 'utf8'), { window, document, console, XMLHttpRequest: Xhr, AbortController, URL, Promise, Math, String, Object });

const settle = () => new Promise(done => setImmediate(done));

(async () => {
    const t = window.nxTransfer;
    const results = [];
    for (const step of scenario.steps) {
        const last = () => requests[requests.length - 1].xhr;
        if (step.type === 'upload') {
            t.upload('file', step.url, step.origin, 'image/png', step.headers ?? {}).then(r => results.push(r));
        } else if (step.type === 'image') {
            t.image(step.url, step.origin).then(r => results.push(r));
        } else if (step.type === 'inspect') {
            results.push(t.inspect('file'));
        } else if (step.type === 'progress') {
            last().upload.onprogress();
        } else if (step.type === 'sent') {
            last().upload.onload();
        } else if (step.type === 'answer') {
            const xhr = last();
            xhr.status = step.status;
            xhr.responseURL = step.responseURL ?? requests[requests.length - 1].url;
            xhr.onload();
        } else if (step.type === 'error') {
            last().onerror();
        } else if (step.type === 'respond') {
            pending.respond(step);
        } else if (step.type === 'chunk') {
            pending.push({ done: false, value: new Uint8Array(step.bytes).fill(65) });
        } else if (step.type === 'end') {
            pending.push({ done: true });
        } else if (step.type === 'refuse') {
            pending.fail();
        } else if (step.type === 'advance') {
            advance(step.ms);
        } else if (step.type === 'stop') {
            t.stop();
        }
        await settle();
    }

    process.stdout.write(JSON.stringify({
        results,
        requests: requests.map(({ xhr, ...rest }) => rest),
        console: written,
        timers: timers.size,
    }));
})();
