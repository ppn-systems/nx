// Saves a text the page made as a file of the user's computer. Nothing is sent anywhere. Exposes window.nxFile.
(function () {
    'use strict';

    window.nxFile = {
        save: function (name, text) {
            var url = URL.createObjectURL(new Blob([text], { type: 'text/csv;charset=utf-8' }));
            var link = document.createElement('a');
            link.href = url;
            link.download = name;
            document.body.appendChild(link);
            link.click();
            link.remove();
            // Some browsers read the address after the click returns.
            window.setTimeout(function () { URL.revokeObjectURL(url); }, 1000);
        }
    };
})();
