// The way back to a list: going back from the page of a person, a customer or a room puts the focus on the row that was
// opened and brings it into view. The row is often drawn only after the list is read again, so it is waited for. Only its
// link or id is held, in memory, and never put anywhere.
(function () {
    'use strict';

    // A link to the page of a person or a customer; a row that is no link says what it opens in data-return.
    var RECORD = /^(records|members|accounts|customers)\/[0-9a-f-]{32,36}(\?|$)/i;
    var WAIT = 20000;

    var opened = null;   // { list: the path of the list, selector: what finds the row again }
    var wanted = null;
    var observer = null;
    var timer = 0;

    function isRecord(path) {
        return RECORD.test(path.replace(/^\//, ''));
    }

    function selectorOf(row) {
        var id = row.getAttribute('data-return');
        if (id) { return '[data-return="' + CSS.escape(id) + '"]'; }
        var href = row.getAttribute('href') || '';
        return RECORD.test(href) ? 'a[href="' + CSS.escape(href) + '"]' : null;
    }

    function stop() {
        wanted = null;
        window.clearTimeout(timer);
        if (observer) { observer.disconnect(); observer = null; }
    }

    // After the frame is drawn: the router puts the focus on the title and scrolls to the top first.
    function later() {
        window.requestAnimationFrame(function () {
            if (!wanted || window.location.pathname !== wanted.list) { return; }
            var row = Array.prototype.find.call(document.querySelectorAll('.content ' + wanted.selector), function (one) {
                return one.getClientRects().length > 0;
            });
            if (!row) {
                giveUpOnDrawnList();
                return;
            }
            stop();
            row.scrollIntoView({ block: 'center' });
            row.focus({ preventScroll: true });
        });
    }

    // A way back inside one page (a room) leaves the focus on nothing. Once the list is drawn again without the row, its
    // head takes the focus, or the title where no list is drawn. A way back that is a navigation has a focus already.
    function giveUpOnDrawnList() {
        var content = document.querySelector('.content');
        if (!content || (document.activeElement && document.activeElement !== document.body)
            || content.querySelector('.back-link, .state--loading, .pager[aria-busy="true"]')) { return; }
        var list = content.querySelector('table.grid[id]');
        var title = content.querySelector('h1');
        if (list && window.nxPager) {
            stop();
            window.nxPager.show(list.id);
        } else if (title && content.querySelector('.state')) {
            stop();
            title.setAttribute('tabindex', '-1');
            title.focus();
        }
    }

    function goBack() {
        stop();
        if (!opened) { return; }
        wanted = opened;
        observer = new MutationObserver(later);
        observer.observe(document.body, { childList: true, subtree: true });
        timer = window.setTimeout(stop, WAIT);
        later();
    }

    // Whoever presses or types after the way back has gone on: the focus is theirs.
    document.addEventListener('pointerdown', stop, true);
    document.addEventListener('keydown', stop, true);

    document.addEventListener('click', function (event) {
        if (!event.target.closest) { return; }
        if (event.target.closest('.content .back-link')) {
            goBack();
            return;
        }

        var row = event.target.closest('.content [data-return], .content a[href]');
        var selector = row && !isRecord(window.location.pathname) ? selectorOf(row) : null;
        if (selector) { opened = { list: window.location.pathname, selector: selector }; }
    }, true);

    // The browser's own Back.
    window.addEventListener('popstate', function () {
        if (opened && window.location.pathname === opened.list) { goBack(); }
    });
})();
