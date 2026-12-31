// Moves a file between this browser and the one storage address of the portal's deployment, and nowhere else.
// Exposes window.nxTransfer. A link is a credential: nothing here writes it anywhere, and a file name is written only
// into the download the user asked for.
(function () {
    'use strict';

    var MAX_BYTES = 10 * 1024 * 1024;
    var TYPES = ['image/png', 'image/jpeg', 'image/gif', 'image/webp'];
    var STALL_MS = 60 * 1000;
    var UPLOAD_MS = 5 * 60 * 1000;
    // A picture holds one of the few places of the loader, so a store that only trickles is given up.
    var PICTURE_MS = 2 * 60 * 1000;
    var SLOWEST_BYTES_PER_SECOND = 20 * 1024;
    // Long enough for a phone to ask where to save before the bytes are dropped.
    var SAVE_MS = 60 * 1000;
    var EXTENSIONS = {
        'application/pdf': ['pdf'],
        'image/jpeg': ['jpg', 'jpeg'],
        'image/png': ['png'],
        'image/webp': ['webp'],
        'application/vnd.openxmlformats-officedocument.wordprocessingml.document': ['docx']
    };
    var running = [];
    var taken = {};
    var nextKey = 1;
    var saved = [];

    // Checked before any request: the origin of the link is the configured one. Plain http is for localhost only.
    function allowed(url, origin) {
        var link;
        try { link = new URL(url); } catch (e) { return false; }
        if (link.protocol !== 'https:' && !(link.protocol === 'http:' && link.hostname === 'localhost')) { return false; }
        return link.origin === origin;
    }

    // A file taken earlier by its key, or the first file of an input.
    function chosen(inputId) {
        if (Object.prototype.hasOwnProperty.call(taken, inputId)) { return taken[inputId]; }
        var input = document.getElementById(inputId);
        return input && input.files && input.files.length > 0 ? input.files[0] : null;
    }

    // One transfer: its result is given once, its timers end with it and stop() ends it from outside.
    function transfer(group, start) {
        return new Promise(function (resolve) {
            var timers = {};
            var job = {
                group: group,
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

    function send(job, file, url, contentType, headers, mayRepeat, progress) {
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
        var percent = -1;
        request.upload.onprogress = function (event) {
            job.timer('stall', STALL_MS);
            if (!progress || !event || !event.lengthComputable || !event.total || job.done) { return; }
            var now = Math.floor(event.loaded * 100 / event.total);
            if (now !== percent) {
                percent = now;
                progress.invokeMethodAsync('OnProgress', now);
            }
        };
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
                send(job, file, url, contentType, headers, false, progress);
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

    // The bytes behind a link, handed to done(type, chunks) once all are there. Never read from a cache.
    function read(job, url, maxBytes, types, done) {
        var abort = new AbortController();
        job.cancel = function () { abort.abort(); };
        job.timer('stall', STALL_MS);
        window.fetch(url, { method: 'GET', redirect: 'error', cache: 'no-store', credentials: 'omit', signal: abort.signal })
            .then(function (response) {
                if (!response.ok) { job.end('failed'); return null; }
                var type = (response.headers.get('content-type') || '').split(';')[0].trim().toLowerCase();
                if (types && types.indexOf(type) < 0) { job.end('wrong-type'); return null; }
                var reader = response.body.getReader();
                var chunks = [];
                var size = 0;
                var next = function () {
                    return reader.read().then(function (part) {
                        if (job.done) { return null; }
                        if (part.done) { done(type, chunks); return null; }
                        size += part.value.length;
                        if (size > maxBytes) { job.end('too-large'); return null; }
                        chunks.push(part.value);
                        job.timer('stall', STALL_MS);
                        return next();
                    });
                };
                return next();
            })
            .catch(function () { job.end('failed'); });
    }

    // Vietnamese letters stay. Control and direction characters, and what a file system refuses, go. The name ends in an
    // extension of the stored type whatever it claimed, because nobody checked the content.
    function saveName(name, type, fallback) {
        var clean = function (text) {
            return String(text || '')
                .replace(/[\u0000-\u001f\u007f-\u009f\u061c\u200e\u200f\u2028-\u202e\u2066-\u2069]/g, '')
                .replace(/[\\/:*?"<>|]/g, '-')
                .replace(/^[.\s]+|[.\s]+$/g, '');
        };
        var result = clean(name) || clean(fallback) || 'file';
        var extensions = EXTENSIONS[type] || [];
        var dot = result.lastIndexOf('.');
        var extension = dot < 0 ? '' : result.slice(dot + 1).toLowerCase();
        return extensions.length && extensions.indexOf(extension) < 0 ? result + '.' + extensions[0] : result;
    }

    function release(entry) {
        var index = saved.indexOf(entry);
        if (index < 0) { return; }
        saved.splice(index, 1);
        window.clearTimeout(entry.timer);
        URL.revokeObjectURL(entry.url);
    }

    window.nxTransfer = {
        // [name, type, size] of the chosen file, or null.
        inspect: function (inputId) {
            var file = chosen(inputId);
            return file ? [file.name, file.type, String(file.size)] : null;
        },

        // Keeps every chosen file here, so that they outlive the input, and empties the input, so that choosing the same
        // file again is a change again. [key, name, type, size] for each.
        take: function (inputId) {
            var input = document.getElementById(inputId);
            if (!input || !input.files) { return []; }
            var list = Array.prototype.map.call(input.files, function (file) {
                var key = 'picked-' + nextKey++;
                taken[key] = file;
                return [key, file.name, file.type, String(file.size)];
            });
            input.value = '';
            return list;
        },

        drop: function (keys) {
            keys.forEach(function (key) { delete taken[key]; });
        },

        // 'ok', 'foreign', 'failed' or 'stopped'. progress, when given, hears OnProgress with whole percents.
        upload: function (inputId, url, origin, contentType, headers, progress) {
            if (!origin || !allowed(url, origin)) { return Promise.resolve('foreign'); }
            var file = chosen(inputId);
            if (!file) { return Promise.resolve('failed'); }
            return transfer('upload', function (job) {
                job.timer('whole', UPLOAD_MS + Math.ceil(file.size / SLOWEST_BYTES_PER_SECOND) * 1000);
                send(job, file, url, contentType, headers, true, progress);
            });
        },

        // A data: URL of the picture, or 'foreign', 'too-large', 'wrong-type', 'failed' or 'stopped'.
        image: function (url, origin, maxBytes) {
            if (!origin || !allowed(url, origin)) { return Promise.resolve('foreign'); }
            return transfer('image', function (job) {
                read(job, url, maxBytes || MAX_BYTES, TYPES, function (type, chunks) { job.end(dataUrl(type, chunks)); });
            });
        },

        // The bytes of a picture as chunks, or 'foreign', 'too-large', 'failed' or 'stopped'. What type it says it is
        // is not believed: the caller reads its first bytes. The file library names a larger size and a group of its own.
        picture: function (url, origin, maxBytes, group) {
            if (!origin || !allowed(url, origin)) { return Promise.resolve('foreign'); }
            var limit = maxBytes || MAX_BYTES;
            return transfer(group || 'picture', function (job) {
                // A larger file is given the time a slow line needs for it.
                job.timer('whole', limit > MAX_BYTES ? PICTURE_MS + Math.ceil(limit / SLOWEST_BYTES_PER_SECOND) * 1000 : PICTURE_MS);
                read(job, url, limit, null, function (ignored, chunks) { job.end(chunks); });
            });
        },

        // Puts the picture into the image element itself. 'ok', 'foreign', 'too-large', 'wrong-type', 'failed' or 'stopped'.
        show: function (url, origin, elementId, maxBytes) {
            if (!origin || !allowed(url, origin)) { return Promise.resolve('foreign'); }
            return transfer('show', function (job) {
                read(job, url, maxBytes, TYPES, function (type, chunks) {
                    var image = document.getElementById(elementId);
                    if (!image) { job.end('failed'); return; }
                    image.src = dataUrl(type, chunks);
                    job.end('ok');
                });
            });
        },

        clear: function (elementId) {
            var image = document.getElementById(elementId);
            if (image) { image.removeAttribute('src'); }
        },

        // Fetches the bytes and saves them under a safe name, without ever going to the link.
        save: function (url, origin, name, type, fallback, maxBytes, group) {
            if (!origin || !allowed(url, origin)) { return Promise.resolve('foreign'); }
            return transfer(group || 'save', function (job) {
                read(job, url, maxBytes, null, function (ignored, chunks) {
                    var entry = { url: URL.createObjectURL(new Blob(chunks, { type: type })) };
                    var link = document.createElement('a');
                    link.href = entry.url;
                    link.download = saveName(name, type, fallback);
                    link.click();
                    entry.timer = window.setTimeout(function () { release(entry); }, SAVE_MS);
                    saved.push(entry);
                    job.end('ok');
                });
            });
        },

        // Drops what was saved: the page is left or a right is gone.
        release: function () {
            saved.slice().forEach(release);
        },

        // Ends the transfers of one group ('upload', 'image', 'show', 'save', 'picture', or one that a caller named), or
        // all of them.
        stop: function (group) {
            running.slice().forEach(function (job) {
                if (!group || job.group === group) { job.end('stopped'); }
            });
        }
    };
})();
