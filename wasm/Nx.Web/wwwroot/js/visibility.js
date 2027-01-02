// Tells a page when the browser tab is hidden, so that an opened protected value goes at once.
(function () {
    'use strict';

    var listener = null;

    function unsubscribe() {
        if (listener) {
            document.removeEventListener('visibilitychange', listener);
            window.removeEventListener('pagehide', listener);
            listener = null;
        }
    }

    window.nxVisibility = {
        subscribe: function (ref) {
            unsubscribe();
            listener = function (event) {
                if (document.visibilityState === 'hidden' || event.type === 'pagehide') {
                    ref.invokeMethodAsync('OnHidden');
                }
            };
            document.addEventListener('visibilitychange', listener);
            window.addEventListener('pagehide', listener);
        },

        unsubscribe: unsubscribe
    };
})();

// boot.js says on the splash what did not load. This is the one case it cannot say itself: boot.js did not.
(function () {
    'use strict';

    if (!window.nxBoot) {
        var boot = document.getElementById('boot');
        var retry = document.getElementById('boot-retry');
        if (boot && retry) {
            boot.classList.add('boot-failed');
            document.documentElement.classList.add('boot-visible');
            retry.hidden = false;
            retry.addEventListener('click', function () { window.location.reload(); });
        }
    }
})();
