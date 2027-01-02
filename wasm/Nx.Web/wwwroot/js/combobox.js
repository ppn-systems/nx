// The people found under the search of the audit log: walked with the arrow keys, chosen with Enter and announced as the
// list of a combobox. The focus stays in the box; Escape closes the list and leaves the focus there.
(function () {
    'use strict';

    var BOX = '#au-person';
    var LIST = 'au-person-list';
    var active = -1;

    function field(input) {
        return input.closest('.person-filter');
    }

    function options(input) {
        var root = field(input);
        return root ? Array.prototype.slice.call(root.querySelectorAll('.person-results button')) : [];
    }

    function set(element, name, value) {
        if (element.getAttribute(name) !== value) { element.setAttribute(name, value); }
    }

    function sync() {
        var input = document.querySelector(BOX);
        if (!input) {
            active = -1;
            return;
        }

        var found = options(input);
        if (active >= found.length) { active = -1; }
        set(input, 'role', 'combobox');
        set(input, 'aria-autocomplete', 'list');
        set(input, 'aria-expanded', found.length ? 'true' : 'false');
        if (found.length) {
            var list = found[0].closest('.person-results');
            set(list, 'id', LIST);
            set(list, 'role', 'listbox');
            set(list, 'aria-label', input.getAttribute('aria-label') || input.labels[0].textContent);
            set(input, 'aria-controls', LIST);
        } else {
            input.removeAttribute('aria-controls');
        }

        found.forEach(function (option, index) {
            set(option.parentElement, 'role', 'presentation');
            set(option, 'role', 'option');
            set(option, 'id', LIST + '-' + index);
            set(option, 'tabindex', '-1');
            set(option, 'aria-selected', index === active ? 'true' : 'false');
        });

        if (active >= 0) { set(input, 'aria-activedescendant', LIST + '-' + active); }
        else { input.removeAttribute('aria-activedescendant'); }
    }

    function move(input, step) {
        var found = options(input);
        if (!found.length) { return; }
        active = active < 0 ? (step > 0 ? 0 : found.length - 1) : (active + step + found.length) % found.length;
        sync();
        found[active].scrollIntoView({ block: 'nearest' });
    }

    document.addEventListener('keydown', function (event) {
        var input = event.target;
        if (!input.matches || !input.matches(BOX) || event.isComposing) { return; }
        if (event.key === 'ArrowDown' || event.key === 'ArrowUp') {
            event.preventDefault();
            move(input, event.key === 'ArrowDown' ? 1 : -1);
        } else if (event.key === 'Enter') {
            var chosen = options(input)[active];
            if (chosen) {
                event.preventDefault();
                active = -1;
                chosen.click();
            }
        } else if (event.key === 'Escape') {
            active = -1;
            // A box that asks the server closes its own list; one over a list held here has only its words to take away.
            if (!field(input).hasAttribute('data-list-open') && input.value) {
                event.preventDefault();
                input.value = '';
                input.dispatchEvent(new Event('input', { bubbles: true }));
            }

            sync();
        }
    });

    document.addEventListener('input', function (event) {
        if (event.target.matches && event.target.matches(BOX)) { active = -1; }
    }, true);

    new MutationObserver(sync).observe(document.body, { childList: true, subtree: true });
})();
