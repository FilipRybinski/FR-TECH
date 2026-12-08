// Service worker of the installed app (PWA): the Angular service worker
// (ngsw-worker.js) plus one rule in front of it.
//
// Requests other than GET (photo chunks, forms, sign-in) go straight to the
// network. Angular's worker answers every request itself (respondWith), and a
// body handed to a worker counts as sent at once: uploads would show 100%
// before a byte left the phone, and big bodies would pass through the worker.
self.addEventListener('fetch', (event) => {
  if (event.request.method !== 'GET') event.stopImmediatePropagation();
});

importScripts('./ngsw-worker.js');
