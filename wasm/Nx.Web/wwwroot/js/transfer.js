// Moves a file between this browser and the one storage address of the portal's deployment, and nowhere else.
// Exposes window.nxTransfer. A link is a credential: nothing here writes it anywhere.
(function () {
    'use strict';

    var MAX_BYTES = 10 * 1024 * 1024;
    var TYPES = ['image/png', 'image/jpeg', 'image/gif', 'image/webp'];
    var STALL_MS = 60 * 1000;
    var UPLOAD_MS = 5 * 60 * 1000;
    var SLOWEST_BYTES_PER_SECOND = 20 * 1024;
    var running = [];

    // Checked before any request: the origin of the link is the configured one. Plain http is for localhost only.
    function allowed(url, origin) {
        var link;
        try { link = new URL(url); } catch (e) { return false; }
        if (link.protocol !== 'https:' && !(link.protocol === 'http:' && link.hostname === 'localhost')) { return false; }
        return link.origin === origin;
    }

    function chosen(inputId) {
        var input = document.getElementById(inputId);
        return input && input.files && input.files.length > 0 ? input.files[0] : null;
    }

    // One transfer: its result is given once, its timers end with it and stop() ends it from outside.
    function transfer(start) {
        return new Promise(function (resolve) {
            var timers = {};
            var job = {
                done: false,
                cancel: function () {},
                timer: function (name, ms) {
                    window.clearTimeout(timers[name]);
                    if (ms !== null) { timers[name] = window.setTimeout(function () { job.end('failed'); }, ms); }
                },
                end: function (result) {
                    if (job.done) { return; }
                    job.done = true;
                    window.clearTimeout(timers.stall);
                    window.clearTimeout(timers.whole);
                    running.splice(running.indexOf(job), 1);
                    job.cancel();
                    resolve(result);
                }
            };
            running.push(job);
            start(job);
        });
    }

    function send(job, file, url, contentType, headers, mayRepeat) {
        var request = new XMLHttpRequest();
        var allSent = false;
        job.cancel = function () { request.abort(); };
        request.open('PUT', url);
        request.withCredentials = false;
        request.setRequestHeader('Content-Type', contentType);
        Object.keys(headers).forEach(function (name) {
            // The browser sets the length itself, from the file.
            var lower = name.toLowerCase();
            if (lower !== 'content-type' && lower !== 'content-length' && lower !== 'host') {
                request.setRequestHeader(name, headers[name]);
            }
        });
        request.upload.onprogress = function () { job.timer('stall', STALL_MS); };
        // After the last byte only the limit of the whole upload is left.
        request.upload.onload = function () {
            allSent = true;
            job.timer('stall', null);
        };
        request.onload = function () {
            var elsewhere = !!request.responseURL && new URL(request.responseURL).origin !== new URL(url).origin;
            // 412: the key exists, so these bytes arrived before. The server checks the stored object either way.
            var stored = (request.status >= 200 && request.status < 300) || request.status === 412;
            job.end(!elsewhere && stored ? 'ok' : 'failed');
        };
        request.onerror = function () {
            // Once more, and only when the whole body had gone out and no answer came.
            if (allSent && mayRepeat && !job.done) {
                send(job, file, url, contentType, headers, false);
            } else {
                job.end('failed');
            }
        };
        job.timer('stall', STALL_MS);
        request.send(file);
    }

    function dataUrl(type, chunks) {
        var binary = '';
        chunks.forEach(function (chunk) {
            for (var i = 0; i < chunk.length; i += 0x8000) {
                binary += String.fromCharCode.apply(null, chunk.subarray(i, i + 0x8000));
            }
        });
        return 'data:' + type + ';base64,' + window.btoa(binary);
    }

    window.nxTransfer = {
        // [name, type, size] of the chosen file, or null.
        inspect: function (inputId) {
            var file = chosen(inputId);
            return file ? [file.name, file.type, String(file.size)] : null;
        },

        // 'ok', 'foreign', 'failed' or 'stopped'.
        upload: function (inputId, url, origin, contentType, headers) {
            if (!origin || !allowed(url, origin)) { return Promise.resolve('foreign'); }
            var file = chosen(inputId);
            if (!file) { return Promise.resolve('failed'); }
            return transfer(function (job) {
                job.timer('whole', UPLOAD_MS + Math.ceil(file.size / SLOWEST_BYTES_PER_SECOND) * 1000);
                send(job, file, url, contentType, headers, true);
            });
        },

        // A data: URL of the picture, or 'foreign', 'too-large', 'wrong-type', 'failed' or 'stopped'.
        image: function (url, origin) {
            if (!origin || !allowed(url, origin)) { return Promise.resolve('foreign'); }
            return transfer(function (job) {
                var abort = new AbortController();
                job.cancel = function () { abort.abort(); };
                job.timer('stall', STALL_MS);
                window.fetch(url, { method: 'GET', redirect: 'error', cache: 'no-store', credentials: 'omit', signal: abort.signal })
                    .then(function (response) {
                        if (!response.ok) { job.end('failed'); return null; }
                        var type = (response.headers.get('content-type') || '').split(';')[0].trim().toLowerCase();
                        if (TYPES.indexOf(type) < 0) { job.end('wrong-type'); return null; }
                        var reader = response.body.getReader();
                        var chunks = [];
                        var size = 0;
                        var next = function () {
                            return reader.read().then(function (part) {
                                if (job.done) { return null; }
                                if (part.done) { job.end(dataUrl(type, chunks)); return null; }
                                size += part.value.length;
                                if (size > MAX_BYTES) { job.end('too-large'); return null; }
                                chunks.push(part.value);
                                job.timer('stall', STALL_MS);
                                return next();
                            });
                        };
                        return next();
                    })
                    .catch(function () { job.end('failed'); });
            });
        },

        stop: function () {
            running.slice().forEach(function (job) { job.end('stopped'); });
        }
    };
})();
