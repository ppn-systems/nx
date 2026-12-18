// Development service worker: intentionally a no-op so local runs always use the live files.
// The published worker is service-worker.published.js.
self.addEventListener('fetch', () => { });
