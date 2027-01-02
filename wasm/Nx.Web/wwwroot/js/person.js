// The page of a person: a press may take away the very button that was pressed ("Hiện", "Ẩn", "Khóa lại", "còn … mục").
// The focus then goes to the nearest thing that is still there, never to the top of the page.
(() => {
    let trail = [];
    const focusable = 'button:not([disabled]), a[href], input:not([disabled]), select:not([disabled]), textarea:not([disabled]), [tabindex="0"]';
    document.addEventListener('focusin', event => {
        trail = [];
        for (let node = event.target; node && node !== document.body; node = node.parentElement) {
            trail.push(node);
        }
    });
    window.nxPersonFocus = {
        keep() {
            const lost = document.activeElement === null || document.activeElement === document.body;
            if (!lost || trail.length === 0 || (trail[0].isConnected && !trail[0].disabled) || !document.querySelector('.person-page')) {
                return;
            }

            for (const node of trail.slice(1)) {
                const next = node.isConnected ? [...node.querySelectorAll(focusable)].find(one => one.offsetParent !== null) : null;
                if (next) {
                    next.focus({ preventScroll: true });
                    return;
                }
            }
        }
    };
})();

// The way back from a person to the list of people opens it on the row that was opened, whether by the link or by the
// browser's Back. Only the id in the address is held, in memory, and it is dropped as soon as another page is opened.
(() => {
    const person = /^members\/(records\/)?[0-9a-f]{8}(-[0-9a-f]{4}){3}-[0-9a-f]{12}/;
    let opened = null;
    const here = () => location.href.slice(document.baseURI.length).split(/[?#]/)[0];
    new MutationObserver(() => {
        const path = here();
        const match = person.exec(path);
        if (match) {
            opened = match[0];
            return;
        }

        if (opened === null) {
            return;
        }

        if (path !== 'members') {
            opened = null;
            return;
        }

        const link = document.querySelector(`#people-table a[href="${opened}"], #people-table a[href^="${opened}?"]`);
        if (link) {
            opened = null;
            // A frame later: the frame of the portal first moves the focus to the heading of the new page.
            requestAnimationFrame(() => {
                const active = document.activeElement;
                if (!active || active === document.body || active.tagName === 'H1') {
                    link.scrollIntoView({ block: 'center' });
                    link.focus({ preventScroll: true });
                }
            });
        }
    }).observe(document.documentElement, { childList: true, subtree: true });
})();
