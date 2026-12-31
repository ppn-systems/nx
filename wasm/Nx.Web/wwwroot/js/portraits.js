// Draws the pictures members set of themselves into the circles of the page. Exposes window.nxPortraits.
// transfer.js fetches; here the bytes become a small copy in memory and never go to .NET. Nothing is written anywhere,
// and nothing is read back from a canvas: some privacy settings falsify that.
(function () {
    'use strict';

    var SIDE = 96;
    var MAX_COPIES = 1000;
    // About 100 MB once decoded.
    var MAX_PIXELS = 25 * 1000 * 1000;
    var containers = new Map();
    var entries = new Map();
    var byElement = new WeakMap();
    // A small canvas by picture id; the order is from the longest unused to the last used.
    var copies = new Map();
    var nextKey = 1;
    var epoch = 0;
    // One picture is decoded at a time.
    var decoding = Promise.resolve();

    function hide(element) {
        var canvas = element.querySelector('canvas');
        if (canvas) {
            canvas.hidden = true;
            canvas.width = 0;
            canvas.height = 0;
        }
    }

    function row(entry) {
        return [String(entry.key), entry.member, entry.picture === null ? '?' : entry.picture, entry.head ? '1' : '0', entry.shown ? '1' : '0'];
    }

    function report(container, rows) {
        if (rows.length) { container.listener.invokeMethodAsync('OnPortraits', rows); }
    }

    function remove(container, entry, rows) {
        if (container.intersection) { container.intersection.unobserve(entry.element); }
        container.keys.delete(entry.key);
        entries.delete(entry.key);
        byElement.delete(entry.element);
        hide(entry.element);
        if (entry.shown) {
            entry.shown = false;
            rows.push(row(entry));
        }
    }

    // Brings what is watched up to what the container holds now.
    function scan(container) {
        var rows = [];
        container.keys.forEach(function (key) {
            var entry = entries.get(key);
            var element = entry.element;
            if (!container.element.contains(element) || element.getAttribute('data-member') !== entry.member
                || element.getAttribute('data-picture') !== entry.picture) {
                remove(container, entry, rows);
            }
        });
        Array.prototype.forEach.call(container.element.querySelectorAll('[data-portrait]'), function (element) {
            var member = element.getAttribute('data-member');
            if (!member || byElement.has(element)) { return; }
            var head = element.getAttribute('data-portrait') === 'head';
            // A head is in view as long as it is there.
            var entry = { key: nextKey++, element: element, member: member, picture: element.getAttribute('data-picture'), head: head, shown: head };
            entries.set(entry.key, entry);
            byElement.set(element, entry);
            container.keys.add(entry.key);
            if (head || !container.intersection) {
                entry.shown = true;
                rows.push(row(entry));
            } else {
                container.intersection.observe(element);
            }
        });
        report(container, rows);
    }

    function intersected(container, records) {
        var rows = [];
        records.forEach(function (record) {
            var entry = byElement.get(record.target);
            if (!entry || entry.shown === record.isIntersecting) { return; }
            entry.shown = record.isIntersecting;
            // Out of view a canvas holds no pixels; the copy draws it again.
            if (!entry.shown) { hide(entry.element); }
            rows.push(row(entry));
        });
        report(container, rows);
    }

    function stopWatching(id) {
        var container = containers.get(id);
        if (!container) { return; }
        containers.delete(id);
        container.mutation.disconnect();
        if (container.intersection) { container.intersection.disconnect(); }
        container.keys.forEach(function (key) {
            var entry = entries.get(key);
            byElement.delete(entry.element);
            entries.delete(key);
        });
    }

    function drop(copy) {
        copy.width = 0;
        copy.height = 0;
    }

    function keep(picture, copy) {
        var old = copies.get(picture);
        if (old) { drop(old); }
        copies.delete(picture);
        copies.set(picture, copy);
        while (copies.size > MAX_COPIES) {
            var oldest = copies.keys().next().value;
            drop(copies.get(oldest));
            copies.delete(oldest);
        }
    }

    function paint(key, member, picture) {
        var entry = entries.get(key);
        // Element, member and picture still match, or nothing is drawn.
        if (!entry || !entry.shown || entry.element.getAttribute('data-member') !== member) { return false; }
        var said = entry.element.getAttribute('data-picture');
        if (said !== null && said !== picture) { return false; }
        var copy = copies.get(picture);
        var canvas = entry.element.querySelector('canvas');
        if (!copy || !canvas) {
            hide(entry.element);
            return false;
        }
        copies.delete(picture);
        copies.set(picture, copy);
        canvas.width = SIDE;
        canvas.height = SIDE;
        canvas.getContext('2d').drawImage(copy, 0, 0);
        canvas.hidden = false;
        return true;
    }

    function ascii(bytes, at, text) {
        for (var i = 0; i < text.length; i++) {
            if (bytes[at + i] !== text.charCodeAt(i)) { return false; }
        }
        return true;
    }

    function big(bytes, at, length) {
        var value = 0;
        for (var i = 0; i < length; i++) { value = value * 256 + bytes[at + i]; }
        return value;
    }

    function little(bytes, at, length) {
        var value = 0;
        for (var i = length - 1; i >= 0; i--) { value = value * 256 + bytes[at + i]; }
        return value;
    }

    // The size of the first picture and of the first frame of a GIF: the larger of the two counts.
    function gif(bytes) {
        var width = little(bytes, 6, 2);
        var height = little(bytes, 8, 2);
        var at = 13 + (bytes[10] & 0x80 ? 3 * (2 << (bytes[10] & 7)) : 0);
        while (at + 9 < bytes.length) {
            if (bytes[at] === 0x2C) {
                return [Math.max(width, little(bytes, at + 5, 2)), Math.max(height, little(bytes, at + 7, 2))];
            }
            if (bytes[at] !== 0x21) { return null; }
            at += 2;
            while (at < bytes.length && bytes[at] !== 0) { at += bytes[at] + 1; }
            at += 1;
        }
        return null;
    }

    function jpeg(bytes) {
        var at = 2;
        while (at + 9 < bytes.length) {
            if (bytes[at] !== 0xFF) { return null; }
            var marker = bytes[at + 1];
            if (marker === 0xFF) { at += 1; continue; }
            // A frame header: SOF0 to SOF15 without the three that are something else.
            if (marker >= 0xC0 && marker <= 0xCF && marker !== 0xC4 && marker !== 0xC8 && marker !== 0xCC) {
                return [big(bytes, at + 7, 2), big(bytes, at + 5, 2)];
            }
            if (marker === 0x01 || (marker >= 0xD0 && marker <= 0xD8)) { at += 2; continue; }
            if (marker === 0xD9 || marker === 0xDA) { return null; }
            at += 2 + big(bytes, at + 2, 2);
        }
        return null;
    }

    function webp(bytes) {
        if (bytes.length < 30) { return null; }
        if (ascii(bytes, 12, 'VP8X')) { return [little(bytes, 24, 3) + 1, little(bytes, 27, 3) + 1]; }
        if (ascii(bytes, 12, 'VP8L') && bytes[20] === 0x2F) {
            var bits = little(bytes, 21, 4);
            return [(bits & 0x3FFF) + 1, (Math.floor(bits / 0x4000) & 0x3FFF) + 1];
        }
        if (ascii(bytes, 12, 'VP8 ') && bytes[23] === 0x9D && bytes[24] === 0x01 && bytes[25] === 0x2A) {
            return [little(bytes, 26, 2) & 0x3FFF, little(bytes, 28, 2) & 0x3FFF];
        }
        return null;
    }

    function bmp(bytes) {
        if (bytes.length < 26) { return null; }
        if (little(bytes, 14, 4) === 12) { return [little(bytes, 18, 2), little(bytes, 20, 2)]; }
        // A negative height is a picture stored from the top.
        return [Math.abs(little(bytes, 18, 4) | 0), Math.abs(little(bytes, 22, 4) | 0)];
    }

    // [type, width, height] by the first bytes, or null for anything else: SVG, HEIC, what only claims to be a picture.
    function header(bytes) {
        var type = null;
        var size = null;
        if (bytes.length >= 24 && bytes[0] === 0x89 && ascii(bytes, 1, 'PNG\r\n\u001a\n') && ascii(bytes, 12, 'IHDR')) {
            type = 'image/png';
            size = [big(bytes, 16, 4), big(bytes, 20, 4)];
        } else if (bytes.length >= 4 && bytes[0] === 0xFF && bytes[1] === 0xD8 && bytes[2] === 0xFF) {
            type = 'image/jpeg';
            size = jpeg(bytes);
        } else if (bytes.length >= 13 && (ascii(bytes, 0, 'GIF87a') || ascii(bytes, 0, 'GIF89a'))) {
            type = 'image/gif';
            size = gif(bytes);
        } else if (ascii(bytes, 0, 'RIFF') && ascii(bytes, 8, 'WEBP')) {
            type = 'image/webp';
            size = webp(bytes);
        } else if (ascii(bytes, 0, 'BM')) {
            type = 'image/bmp';
            size = bmp(bytes);
        }
        return size && size[0] > 0 && size[1] > 0 ? [type, size[0], size[1]] : null;
    }

    // The middle square of the picture, turned as the file says, at 96 by 96; null when it is not shown.
    function copyOf(chunks) {
        var length = chunks.reduce(function (sum, chunk) { return sum + chunk.length; }, 0);
        var bytes = new Uint8Array(length);
        var at = 0;
        chunks.forEach(function (chunk) {
            bytes.set(chunk, at);
            at += chunk.length;
        });
        var found = header(bytes);
        if (!found || found[1] * found[2] > MAX_PIXELS) { return Promise.resolve(null); }
        return window.createImageBitmap(new Blob([bytes], { type: found[0] }), { imageOrientation: 'from-image' }).then(function (bitmap) {
            try {
                var side = Math.min(bitmap.width, bitmap.height);
                var copy = document.createElement('canvas');
                copy.width = SIDE;
                copy.height = SIDE;
                copy.getContext('2d').drawImage(bitmap, (bitmap.width - side) / 2, (bitmap.height - side) / 2, side, side, 0, 0, SIDE, SIDE);
                return copy;
            } finally {
                bitmap.close();
            }
        });
    }

    window.nxPortraits = {
        // listener hears OnPortraits with what came into view and what left it.
        watch: function (id, listener) {
            stopWatching(id);
            var element = document.getElementById(id);
            if (!element) { return; }
            var container = { element: element, listener: listener, keys: new Set(), intersection: null, mutation: null };
            if (window.IntersectionObserver) {
                container.intersection = new window.IntersectionObserver(function (records) { intersected(container, records); });
            }
            container.mutation = new window.MutationObserver(function () { scan(container); });
            container.mutation.observe(element, { childList: true, subtree: true, attributes: true, attributeFilter: ['data-member', 'data-picture'] });
            containers.set(id, container);
            scan(container);
        },

        unwatch: stopWatching,

        // Draws the kept copy. False when there is none.
        paint: paint,

        // [result, bytes read]: 'ok', 'unreadable', 'too-large', 'foreign', 'failed' or 'stopped'.
        load: function (key, member, picture, url, origin) {
            var started = epoch;
            return window.nxTransfer.picture(url, origin).then(function (chunks) {
                if (typeof chunks === 'string') { return [chunks, '0']; }
                var size = String(chunks.reduce(function (sum, chunk) { return sum + chunk.length; }, 0));
                var turn = decoding.then(function () {
                    return started === epoch ? copyOf(chunks) : null;
                }).catch(function () {
                    // Whatever goes wrong, the next picture is still decoded.
                    return null;
                }).then(function (copy) {
                    // The bytes go before the next picture is decoded.
                    chunks.length = 0;
                    return copy;
                });
                decoding = turn;
                return turn.then(function (copy) {
                    if (started !== epoch) {
                        if (copy) { drop(copy); }
                        return ['stopped', size];
                    }
                    if (!copy) { return ['unreadable', size]; }
                    keep(picture, copy);
                    paint(key, member, picture);
                    return ['ok', size];
                });
            });
        },

        hide: function (key) {
            var entry = entries.get(key);
            if (entry) { hide(entry.element); }
        },

        // Signed out: nothing of a picture stays.
        clear: function () {
            epoch++;
            copies.forEach(drop);
            copies.clear();
            entries.forEach(function (entry) { hide(entry.element); });
            window.nxTransfer.stop('picture');
        }
    };
})();
