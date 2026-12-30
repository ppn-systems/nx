// Action menus (.menu popovers). The popover API gives the top layer (nothing clips it), Escape and click-outside;
// this file places the menu under its button, adds arrow keys and closes it once an item is chosen.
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

    function place(menu) {
        var button = invoker(menu);
        if (!button) { return; }
        var anchor = button.getBoundingClientRect();
        placedAt = anchor;
        var width = menu.offsetWidth;
        var height = menu.offsetHeight;
        var left = Math.max(EDGE, Math.min(anchor.right - width, window.innerWidth - width - EDGE));
        var below = anchor.bottom + GAP;
        var top = below + height <= window.innerHeight - EDGE ? below : Math.max(EDGE, anchor.top - GAP - height);
        menu.style.setProperty('--menu-left', left + 'px');
        menu.style.setProperty('--menu-top', top + 'px');
    }

    // toggle does not bubble: listen in the capture phase.
    document.addEventListener('toggle', function (event) {
        var menu = event.target;
        if (!menu.classList || !menu.classList.contains('menu')) { return; }
        if (event.newState === 'open') {
            place(menu);
            menu.classList.add('is-placed');
        } else {
            menu.classList.remove('is-placed');
        }
    }, true);

    document.addEventListener('click', function (event) {
        var item = event.target.closest ? event.target.closest('.menu__item') : null;
        var menu = item ? item.closest('.menu') : null;
        if (menu) { menu.hidePopover(); }
    });

    // Focus that has moved elsewhere (Tab past the last item) closes the menu; left open it would cover the page.
    document.addEventListener('focusin', function (event) {
        var menu = openMenu();
        if (menu && !belongsTo(menu, event.target)) { menu.hidePopover(); }
    });

    document.addEventListener('keydown', function (event) {
        var menu = openMenu();
        // A group of radio buttons in a menu keeps its own arrow keys.
        if (event.target.type === 'radio') { return; }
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
        if (!now || Math.abs(now.top - placedAt.top) > 1 || Math.abs(now.left - placedAt.left) > 1) { menu.hidePopover(); }
    }

    window.addEventListener('resize', closeOnMove);
    document.addEventListener('scroll', closeOnMove, true);
})();
