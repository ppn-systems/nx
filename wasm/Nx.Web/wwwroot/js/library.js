// The pictures of the file library. Exposes window.nxLibrary. transfer.js fetches, decode.js reads the bytes into pixels;
// here they become a small copy in memory, or the picture of the open dialog. The bytes never go to .NET, nothing is
// written anywhere and nothing is read back from a canvas.
(function () {
    'use strict';

    var SIDE = 240;
    var MAX_COPIES = 200;
    var SHOWN_SIDE = 2048;
    var SMALL_BYTES = 3 * 1024 * 1024;
    var LARGE_BYTES = 50 * 1024 * 1024;
    var container = null;
    var entries = new Map();
    var byElement = new WeakMap();
    // A small canvas by file; the order is from the longest unused to the last used.
    var copies = new Map();
    var nextKey = 1;
    var epoch = 0;
    var opened = 0;
    var shown = null;

    // Escape on an open menu of a side panel closes the menu alone: marked handled before the dialog script sees it.
    if (typeof document !== 'undefined' && document.addEventListener) {
        document.addEventListener('keydown', function (event) {
            if (event.key !== 'Escape') { return; }
            var menu = document.querySelector('.panel-side .menu:popover-open');
            if (menu) {
                event.preventDefault();
                menu.hidePopover();
            }
        }, true);
    }

    function drop(canvas) {
        canvas.width = 0;
        canvas.height = 0;
    }

    function hide(element) {
        var canvas = element.querySelector('canvas');
        if (canvas) {
            canvas.hidden = true;
            drop(canvas);
        }
    }

    function draw(canvas, source, side) {
        var scale = Math.min(1, side / Math.max(source.width, source.height));
        canvas.width = Math.max(1, Math.round(source.width * scale));
        canvas.height = Math.max(1, Math.round(source.height * scale));
        canvas.getContext('2d').drawImage(source, 0, 0, canvas.width, canvas.height);
    }

    function row(entry) {
        return [String(entry.key), entry.object, entry.shown ? '1' : '0'];
    }

    function report(rows) {
        if (container && rows.length) { container.listener.invokeMethodAsync('OnTiles', rows); }
    }

    function remove(entry, rows) {
        if (container.intersection) { container.intersection.unobserve(entry.element); }
        entries.delete(entry.key);
        byElement.delete(entry.element);
        hide(entry.element);
        if (entry.shown) {
            entry.shown = false;
            rows.push(row(entry));
        }
    }

    // Brings what is watched up to what the page holds now.
    function scan() {
        var rows = [];
        entries.forEach(function (entry) {
            if (!container.element.contains(entry.element) || entry.element.getAttribute('data-object') !== entry.object) {
                remove(entry, rows);
            }
        });
        Array.prototype.forEach.call(container.element.querySelectorAll('[data-library-tile]'), function (element) {
            var object = element.getAttribute('data-object');
            if (!object || byElement.has(element)) { return; }
            var entry = { key: nextKey++, element: element, object: object, shown: false };
            entries.set(entry.key, entry);
            byElement.set(element, entry);
            if (container.intersection) {
                container.intersection.observe(element);
            } else {
                entry.shown = true;
                rows.push(row(entry));
            }
        });
        // The mark after the last card. Observed again when the cards changed, so that it is told once more if it is
        // still on screen: that is how the pages follow each other.
        var more = container.element.querySelector('[data-library-more]');
        var count = container.element.querySelectorAll('[data-card]').length;
        if (container.intersection && (more !== container.more || count !== container.count)) {
            if (container.more) { container.intersection.unobserve(container.more); }
            if (more) { container.intersection.observe(more); }
        }
        container.more = more;
        container.count = count;
        report(rows);
    }

    function intersected(records) {
        var rows = [];
        records.forEach(function (record) {
            if (record.target === container.more) {
                if (record.isIntersecting) { container.listener.invokeMethodAsync('OnMore'); }
                return;
            }
            var entry = byElement.get(record.target);
            if (!entry || entry.shown === record.isIntersecting) { return; }
            entry.shown = record.isIntersecting;
            // Out of view a canvas holds no pixels; the copy draws it again.
            if (!entry.shown) { hide(entry.element); }
            rows.push(row(entry));
        });
        report(rows);
    }

    function stopWatching() {
        if (!container) { return; }
        container.mutation.disconnect();
        if (container.intersection) { container.intersection.disconnect(); }
        entries.forEach(function (entry) {
            hide(entry.element);
            byElement.delete(entry.element);
        });
        entries.clear();
        container = null;
    }

    function keep(object, copy) {
        var old = copies.get(object);
        if (old) { drop(old); }
        copies.delete(object);
        copies.set(object, copy);
        while (copies.size > MAX_COPIES) {
            var oldest = copies.keys().next().value;
            drop(copies.get(oldest));
            copies.delete(oldest);
        }
    }

    function paint(key, object) {
        var entry = entries.get(key);
        // Element and file still match, or nothing is drawn.
        if (!entry || !entry.shown || entry.element.getAttribute('data-object') !== object) { return false; }
        var copy = copies.get(object);
        var canvas = entry.element.querySelector('canvas');
        if (!copy || !canvas) { return false; }
        copies.delete(object);
        copies.set(object, copy);
        draw(canvas, copy, SIDE);
        canvas.hidden = false;
        return true;
    }

    function size(chunks) {
        return chunks.reduce(function (sum, chunk) { return sum + chunk.length; }, 0);
    }

    function close() {
        opened++;
        window.nxTransfer.stop('library-detail');
        if (shown) {
            drop(shown);
            shown = null;
        }
    }

    window.nxLibrary = {
        // listener hears OnTiles with the cards that came into view and left it, and OnMore at the end of the cards.
        watch: function (id, listener) {
            stopWatching();
            var element = document.getElementById(id);
            if (!element) { return; }
            container = { element: element, listener: listener, intersection: null, mutation: null, more: null, count: -1 };
            if (window.IntersectionObserver) { container.intersection = new window.IntersectionObserver(intersected); }
            container.mutation = new window.MutationObserver(scan);
            container.mutation.observe(element, { childList: true, subtree: true, attributes: true, attributeFilter: ['data-object'] });
            scan();
        },

        unwatch: stopWatching,

        // Draws the kept copy. False when there is none.
        paint: paint,

        // [result, bytes read] of one small picture: 'ok', 'unreadable', 'too-large', 'foreign', 'failed' or 'stopped'.
        load: function (key, object, url, origin) {
            var started = epoch;
            var current = function () { return started === epoch; };
            return window.nxTransfer.picture(url, origin, SMALL_BYTES, 'library').then(function (chunks) {
                if (typeof chunks === 'string') { return [chunks, '0']; }
                var bytes = String(size(chunks));
                return window.nxDecode.picture(chunks, current, function (bitmap) {
                    var copy = document.createElement('canvas');
                    draw(copy, bitmap, SIDE);
                    return copy;
                }).then(function (copy) {
                    if (!current()) {
                        if (copy) { drop(copy); }
                        return ['stopped', bytes];
                    }
                    if (!copy) { return ['unreadable', bytes]; }
                    keep(object, copy);
                    paint(key, object);
                    return ['ok', bytes];
                });
            });
        },

        // The picture of the dialog, into the canvas with this id if it still is the canvas of this file.
        open: function (id, object, url, origin) {
            close();
            var asked = opened;
            var current = function () { return asked === opened; };
            return window.nxTransfer.picture(url, origin, LARGE_BYTES, 'library-detail').then(function (chunks) {
                if (typeof chunks === 'string') { return chunks; }
                return window.nxDecode.picture(chunks, current, function (bitmap) {
                    var canvas = document.getElementById(id);
                    if (!current() || !canvas || canvas.getAttribute('data-object') !== object) { return 'stopped'; }
                    draw(canvas, bitmap, SHOWN_SIDE);
                    canvas.hidden = false;
                    shown = canvas;
                    return 'ok';
                }).then(function (result) {
                    return result || (current() ? 'unreadable' : 'stopped');
                });
            });
        },

        close: close,

        save: function (url, origin, name, type, fallback) {
            return window.nxTransfer.save(url, origin, name, type, fallback, LARGE_BYTES, 'library-save');
        },

        // The page is left, or the right or the member is gone: no copy, canvas, transfer or saved byte stays.
        clear: function () {
            epoch++;
            close();
            window.nxTransfer.stop('library');
            window.nxTransfer.stop('library-save');
            window.nxTransfer.release();
            copies.forEach(drop);
            copies.clear();
            entries.forEach(function (entry) { hide(entry.element); });
        }
    };
})();
