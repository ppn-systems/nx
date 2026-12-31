// Draws the pictures members set of themselves into the circles of the page. Exposes window.nxPortraits.
// transfer.js fetches; decode.js reads the bytes into a small copy in memory, and they never go to .NET. Nothing is written anywhere,
// and nothing is read back from a canvas: some privacy settings falsify that.
(function () {
    'use strict';

    var SIDE = 96;
    var MAX_COPIES = 1000;
    var containers = new Map();
    var entries = new Map();
    var byElement = new WeakMap();
    // A small canvas by picture id; the order is from the longest unused to the last used.
    var copies = new Map();
    var nextKey = 1;
    var epoch = 0;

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

    // The middle square of the picture at 96 by 96; null when it is not shown.
    function copyOf(bitmap) {
        var side = Math.min(bitmap.width, bitmap.height);
        var copy = document.createElement('canvas');
        copy.width = SIDE;
        copy.height = SIDE;
        copy.getContext('2d').drawImage(bitmap, (bitmap.width - side) / 2, (bitmap.height - side) / 2, side, side, 0, 0, SIDE, SIDE);
        return copy;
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
                var turn = window.nxDecode.picture(chunks, function () { return started === epoch; }, copyOf);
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
