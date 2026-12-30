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
