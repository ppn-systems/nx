// Keyboard behaviour of every modal dialog: any element with aria-modal="true". Focus moves in when it opens, Tab stays
// inside, Escape presses its [data-dialog-cancel] button and focus goes back to the opener when it closes. A dialog is
// busy while something in it has aria-busy="true"; Escape then does nothing.
(function () {
    'use strict';

    var DIALOG = '[aria-modal="true"]';
    var CANCEL = '[data-dialog-cancel]';
    var FIELD = 'input:not([type="hidden"]), select, textarea';
    var CONTROL = 'a[href], button, input, select, textarea, [tabindex]';

    var open = [];          // { dialog, opener }, in the order they opened
    var lastUsed = null;    // the control last focused or activated
    var returned = null;    // where focus went back to, until the user moves on
    var composing = false;

    function top() {
        return open.length ? open[open.length - 1].dialog : null;
    }

    function usable(element) {
        return !!element && element.isConnected && !element.matches(':disabled') && element.getClientRects().length > 0;
    }

    function controls(dialog, selector) {
        return Array.prototype.filter.call(dialog.querySelectorAll(selector), usable);
    }

    // A radio group is one Tab stop: its checked button.
    function tabStops(dialog) {
        var all = controls(dialog, CONTROL);
        return all.filter(function (element) {
            if (element.tabIndex < 0) { return false; }
            if (element.type !== 'radio' || element.checked) { return true; }
            return !all.some(function (other) { return other.type === 'radio' && other.name === element.name && other.checked; });
        });
    }

    // A body that scrolls and holds no control is a Tab stop, so that the keyboard can scroll it.
    function markScrollers(dialog) {
        Array.prototype.forEach.call(dialog.querySelectorAll('.dialog__body'), function (body) {
            if (body.scrollHeight > body.clientHeight && !body.querySelector(CONTROL)) { body.setAttribute('tabindex', '0'); }
            else { body.removeAttribute('tabindex'); }
        });
    }

    function focusContainer(element) {
        if (!element.hasAttribute('tabindex')) { element.setAttribute('tabindex', '-1'); }
        element.focus();
    }

    // A confirmation starts on Cancel, a form on its first field.
    function focusFirst(dialog) {
        var field = dialog.classList.contains('dialog--confirm') ? null : controls(dialog, FIELD)[0];
        var target = field || controls(dialog, CANCEL)[0];
        if (target) { target.focus(); } else { focusContainer(dialog); }
    }

    // The entry of a row menu is hidden once the menu closes: the menu's button stands in for it.
    function standIn(element) {
        var menu = element && element.closest('.menu[popover]');
        if (!menu || !('popover' in HTMLElement.prototype)) { return element; }
        return document.querySelector('[popovertarget="' + menu.id + '"]') || element;
    }

    function fallBack() {
        var target = document.querySelector('main h1') || document.querySelector('h1') || document.querySelector('main');
        if (target) { focusContainer(target); }
        returned = target;
    }

    function giveBack(opener) {
        var target = usable(opener) ? opener : opener && opener.id ? document.getElementById(opener.id) : null;
        var dialog = top();
        if (dialog) {
            if (usable(target) && dialog.contains(target)) { target.focus(); } else { focusFirst(dialog); }
        } else if (usable(target)) {
            returned = target;
            target.focus();
        } else {
            fallBack();
        }
    }

    function sync() {
        var present = Array.prototype.slice.call(document.querySelectorAll(DIALOG));
        var closed = false;
        var closedOpener = null;
        for (var i = open.length - 1; i >= 0; i -= 1) {
            if (present.indexOf(open[i].dialog) < 0) {
                closed = true;
                closedOpener = open[i].opener;
                open.splice(i, 1);
            }
        }

        var added = present.filter(function (dialog) {
            return !open.some(function (entry) { return entry.dialog === dialog; });
        });
        added.forEach(function (dialog) {
            var opener = standIn(lastUsed);
            // A dialog that replaces another takes over its opener.
            if (!opener || !opener.isConnected || dialog.contains(opener)) { opener = closedOpener; }
            open.push({ dialog: dialog, opener: opener });
        });

        var dialog = top();
        var active = document.activeElement;
        if (added.length) {
            returned = null;
            focusFirst(dialog);
        } else if (closed) {
            giveBack(closedOpener);
        } else if (dialog) {
            // The focused control was removed or disabled (a submit that turned busy).
            if (!dialog.contains(active) || active.matches(':disabled')) { focusContainer(dialog); }
        } else if (returned && !usable(returned) && (!active || active === document.body || active === returned)) {
            // The opener went away after the dialog closed: its row was removed or the list reloaded.
            fallBack();
        }
    }

    function onTab(event, dialog) {
        markScrollers(dialog);
        var stops = tabStops(dialog);
        var active = document.activeElement;
        var side = event.shiftKey ? Node.DOCUMENT_POSITION_PRECEDING : Node.DOCUMENT_POSITION_FOLLOWING;
        var inside = dialog.contains(active);
        if (inside && stops.some(function (stop) { return stop !== active && (active.compareDocumentPosition(stop) & side); })) { return; }
        event.preventDefault();
        if (stops.length) { stops[event.shiftKey ? stops.length - 1 : 0].focus(); } else { focusContainer(dialog); }
    }

    // An Escape that belongs to an input method or to an open native picker is not for the dialog.
    function belongsToField(event) {
        if (composing || event.isComposing || event.keyCode === 229) { return true; }
        try {
            return event.target.matches('select:open, input:open');
        } catch (error) {
            return false; // The browser does not know :open.
        }
    }

    function onEscape(event, dialog) {
        if (event.defaultPrevented || belongsToField(event)) { return; }
        event.preventDefault();
        var cancel = dialog.querySelector(CANCEL);
        if (!event.repeat && cancel && !cancel.disabled && !dialog.querySelector('[aria-busy="true"]')) { cancel.click(); }
    }

    // Escape on a search box with an open list closes the list only: marked handled before the box or a dialog sees it.
    document.addEventListener('keydown', function (event) {
        if (event.key === 'Escape' && event.target.closest && event.target.closest('[data-list-open="true"]')) { event.preventDefault(); }
    }, true);

    document.addEventListener('keydown', function (event) {
        var dialog = top();
        if (!dialog) { return; }
        if (event.key === 'Tab' && !event.ctrlKey && !event.altKey && !event.metaKey) { onTab(event, dialog); }
        else if (event.key === 'Escape') { onEscape(event, dialog); }
    });

    document.addEventListener('compositionstart', function () { composing = true; }, true);
    document.addEventListener('compositionend', function () { composing = false; }, true);

    document.addEventListener('focusin', function (event) {
        lastUsed = event.target;
        if (returned && event.target !== returned) { returned = null; }
        var dialog = top();
        if (dialog && dialog.isConnected && !dialog.contains(event.target)) { focusFirst(dialog); }
    }, true);

    // Not every browser focuses a button that is clicked.
    document.addEventListener('click', function (event) {
        var control = event.target.closest ? event.target.closest(CONTROL) : null;
        if (control) { lastUsed = control; }
    }, true);

    document.addEventListener('pointerdown', function () { returned = null; }, true);

    new MutationObserver(sync).observe(document.body,
        { childList: true, subtree: true, attributes: true, attributeFilter: ['disabled', 'aria-busy', 'aria-modal'] });
})();

// Called by FieldError.razor when the words of a wrong field appear: the first wrong field takes the focus.
window.nxField = {
    focusInvalid: function () {
        var field = document.querySelector('[aria-invalid="true"]');
        if (field) { field.focus(); }
    }
};
