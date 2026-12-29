// Firefox starts no drag without data; the card itself is remembered by the page, so none is given.
document.addEventListener('dragstart', event => {
    if (event.dataTransfer && event.target instanceof Element && event.target.closest('.crm-card')) {
        event.dataTransfer.setData('text/plain', '');
    }
});
