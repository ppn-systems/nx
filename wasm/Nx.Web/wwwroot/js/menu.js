// The line of pages of the frame (.strip) scrolls by itself where it is narrow. The page one is on is brought into view
// by moving the line alone, never the document; so is a link that gets the focus, which a browser leaves half out.
(function () {
    'use strict';

    // A document that cannot be watched (the script tests run one) has no line to scroll either.
    if (typeof MutationObserver === 'undefined') { return; }

    // The link last brought into view and the widths it was brought in at, so that a person who scrolls the line is left
    // alone. A number that arrives later or a font that loads changes the widths.
    var shown = '';
    var shownLink = null;
    var queued = false;

    function reveal() {
        queued = false;
        var strip = document.querySelector('.strip');
        var link = strip && strip.querySelector('a[aria-current]');
        if (!link || strip.clientWidth === 0) { return; }
        var widths = strip.clientWidth + ' ' + strip.scrollWidth + ' ' + link.offsetLeft;
        if (link === shownLink && widths === shown) { return; }
        shownLink = link;
        shown = widths;
        bring(strip, link);
    }

    function bring(strip, link) {
        var line = strip.getBoundingClientRect();
        var box = link.getBoundingClientRect();
        var gutter = parseFloat(window.getComputedStyle(strip).paddingLeft) || 0;
        if (box.left < line.left + gutter) {
            strip.scrollLeft += box.left - line.left - gutter;
        } else if (box.right > line.right - gutter) {
            strip.scrollLeft += box.right - line.right + gutter;
        }
    }

    function queue() {
        if (!queued) {
            queued = true;
            window.requestAnimationFrame(reveal);
        }
    }

    document.addEventListener('focusin', function (event) {
        var strip = event.target.closest ? event.target.closest('.strip') : null;
        if (strip) { bring(strip, event.target); }
    });

    new MutationObserver(queue).observe(document.documentElement, { childList: true, subtree: true, characterData: true, attributes: true, attributeFilter: ['aria-current'] });
    window.addEventListener('resize', queue);
    if (document.fonts) { document.fonts.ready.then(queue); }
})();

// Action menus (.menu popovers). The popover API gives the top layer (nothing clips it), Escape and click-outside;
// this file places the menu under its button, adds arrow keys and closes it once an item is chosen.
// A .menu with role="dialog" is a panel of fields (the filters of a list), not a menu of acts: focus goes into it, a press
// inside does not close it, the arrow keys belong to its fields, and it follows its button instead of closing.
(function () {
    'use strict';

    // Without the popover API the style sheets show every menu's items in place, so there is nothing to do here.
    if (!('popover' in HTMLElement.prototype)) { return; }

    var GAP = 6;
    var EDGE = 8;
    // Where the button was when its menu was placed.
    var placedAt = null;

    function invoker(menu) {
        return document.querySelector('[popovertarget="' + menu.id + '"]');
    }

    function openMenu() {
        return document.querySelector('.menu:popover-open');
    }

    function belongsTo(menu, element) {
        return menu.contains(element) || element === invoker(menu);
    }

    function isPanel(menu) {
        return menu.getAttribute('role') === 'dialog';
    }

    function place(menu) {
        var button = invoker(menu);
        if (!button) { return; }
        var anchor = button.getBoundingClientRect();
        placedAt = anchor;
        var below = anchor.bottom + GAP;
        // A panel stays under its button and scrolls, so that the list beside it stays in view.
        if (isPanel(menu)) { menu.style.setProperty('--menu-max-height', Math.max(240, window.innerHeight - below - EDGE) + 'px'); }
        var width = menu.offsetWidth;
        var height = menu.offsetHeight;
        // Under the right edge of its button; near the left edge of the window it turns to the button's left edge.
        var left = anchor.right - width < EDGE ? anchor.left : anchor.right - width;
        left = Math.max(EDGE, Math.min(left, window.innerWidth - width - EDGE));
        var top = below + height <= window.innerHeight - EDGE ? below : Math.max(EDGE, anchor.top - GAP - height);
        menu.style.setProperty('--menu-left', left + 'px');
        menu.style.setProperty('--menu-top', top + 'px');
    }

    // toggle does not bubble: listen in the capture phase.
    document.addEventListener('toggle', function (event) {
        var menu = event.target;
        if (!menu.classList || !menu.classList.contains('menu')) { return; }
        var open = event.newState === 'open';
        if (isPanel(menu)) {
            var button = invoker(menu);
            if (button) { button.setAttribute('aria-expanded', open ? 'true' : 'false'); }
        }
        if (open) {
            place(menu);
            menu.classList.add('is-placed');
            if (isPanel(menu)) { focusFirst(menu); }
        } else {
            menu.classList.remove('is-placed');
        }
    }, true);

    // The first field or button that is drawn; what only a phone shows is not drawn elsewhere.
    function focusFirst(menu) {
        if (menu.contains(document.activeElement)) { return; }
        var fields = menu.querySelectorAll('select, input, button');
        for (var i = 0; i < fields.length; i++) {
            if (!fields[i].disabled && fields[i].getClientRects().length > 0) { fields[i].focus({ preventScroll: true }); return; }
        }
    }

    // A choice or a button that names a panel opens it: a date of one's own needs the fields that are in it.
    function opens(element) {
        var id = element && element.getAttribute ? element.getAttribute('data-opens') : null;
        var menu = id ? document.getElementById(id) : null;
        if (menu && !menu.matches(':popover-open')) { menu.showPopover(); }
    }

    document.addEventListener('change', function (event) {
        if (event.target.selectedOptions) { opens(event.target.selectedOptions[0]); }
    });

    document.addEventListener('click', function (event) {
        if (!event.target.closest) { return; }
        opens(event.target.closest('button[data-opens]'));
        var item = event.target.closest('.menu__item');
        var menu = item ? item.closest('.menu') : null;
        if (menu && !isPanel(menu)) { menu.hidePopover(); }
    });

    // Focus that has moved elsewhere (Tab past the last item) closes the menu; left open it would cover the page.
    document.addEventListener('focusin', function (event) {
        var menu = openMenu();
        if (menu && !belongsTo(menu, event.target)) { menu.hidePopover(); }
    });

    document.addEventListener('keydown', function (event) {
        var menu = openMenu();
        // A list open under a field in a panel takes Escape for itself.
        if (event.key === 'Escape' && event.target.closest && event.target.closest('[data-list-open="true"]')) {
            event.preventDefault();
            return;
        }
        // A panel of fields, and a group of radio buttons in a menu, keep their own arrow keys.
        if (event.target.type === 'radio' || (menu && isPanel(menu))) { return; }
        if (!menu || !belongsTo(menu, event.target) || ['ArrowDown', 'ArrowUp', 'Home', 'End'].indexOf(event.key) < 0) { return; }
        var items = Array.prototype.slice.call(menu.querySelectorAll('.menu__item:not(:disabled)'));
        if (items.length === 0) { return; }
        var index = items.indexOf(document.activeElement);
        var next;
        if (event.key === 'Home') { next = 0; }
        else if (event.key === 'End') { next = items.length - 1; }
        else if (event.key === 'ArrowDown') { next = (index + 1) % items.length; }
        else { next = index <= 0 ? items.length - 1 : index - 1; }
        event.preventDefault();
        items[next].focus();
    });

    // A menu placed beside its button is stale once the button moves. A scroll event alone does not say so: the one
    // from bringing the button into view can arrive after the menu has opened, even before the menu is placed.
    function closeOnMove() {
        var menu = openMenu();
        if (!menu || !menu.classList.contains('is-placed') || !window.matchMedia('(min-width: 900px)').matches) { return; }
        var button = invoker(menu);
        var now = button ? button.getBoundingClientRect() : null;
        if (now && Math.abs(now.top - placedAt.top) <= 1 && Math.abs(now.left - placedAt.left) <= 1) { return; }
        if (now && isPanel(menu)) { place(menu); } else { menu.hidePopover(); }
    }

    window.addEventListener('resize', closeOnMove);
    document.addEventListener('scroll', closeOnMove, true);
})();

// The foot of a list, after its page changed: the head of that list takes the focus and its top is brought into view.
(function () {
    'use strict';

    if (typeof window === 'undefined') { return; }

    window.nxPager = {
        show: function (id) {
            var list = document.getElementById(id);
            if (!list) { return; }
            // Who is typing or choosing elsewhere is left alone: a search that led back to page 1 keeps its field.
            var active = document.activeElement;
            if (active && active.matches('input, select, textarea') && !active.closest('.pager')) { return; }
            var head = list.querySelector('thead');
            // On a narrow screen the head is out of sight, and the list itself takes the focus.
            var target = head && window.matchMedia('(min-width: 900px)').matches ? head : list;
            target.setAttribute('tabindex', '-1');
            target.focus({ preventScroll: true });
            var top = list.getBoundingClientRect().top;
            var clear = parseFloat(window.getComputedStyle(list).scrollMarginTop) || 0;
            if (top < clear || top > window.innerHeight / 2) { list.scrollIntoView({ block: 'start' }); }
        }
    };
})();

// A box that stands for several is half set where only some are chosen; markup cannot say that.
window.nxMixed = function (box, mixed) { if (box) { box.indeterminate = mixed; } };
