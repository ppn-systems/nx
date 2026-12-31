// Reads the bytes of a picture from the storage into pixels, for portraits.js and library.js. Exposes window.nxDecode.
// The first bytes decide the type, never what a file claims, and one picture of the whole portal is decoded at a time.
(function () {
    'use strict';

    // About 100 MB once decoded.
    var MAX_PIXELS = 25 * 1000 * 1000;
    var last = Promise.resolve();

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

    // What use(bitmap) makes of the picture, turned as the file says; null when it is not shown or not wanted any more.
    function read(chunks, use) {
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
                return use(bitmap);
            } finally {
                bitmap.close();
            }
        });
    }

    window.nxDecode = {
        picture: function (chunks, wanted, use) {
            var turn = last.then(function () {
                return wanted() ? read(chunks, use) : null;
            }).catch(function () {
                // Whatever goes wrong, the next picture is still decoded.
                return null;
            }).then(function (result) {
                // The bytes go before the next picture is decoded.
                chunks.length = 0;
                return result;
            });
            last = turn;
            return turn;
        }
    };
})();
