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
