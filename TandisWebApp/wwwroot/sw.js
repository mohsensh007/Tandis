/* Minimal same-origin service worker required for reliable PWA installation. */
var TANDIS_CACHE = 'tandis-pwa-v4';
var TANDIS_SHELL = [
    '/manifest.json',
    '/images/app-icon-192.png',
    '/images/app-icon-512.png',
    '/offline.html'
];

/* فقط فایل‌های استاتیکِ نسخه‌دار کش می‌شوند. صفحات، API و تصاویر شخصی
   (مثل عکس چهرهٔ عضو) هرگز کش نمی‌شوند تا کاربر جدید دادهٔ کاربر قبلی را نبیند. */
var TANDIS_STATIC_PREFIXES = ['/css/', '/js/', '/lib/', '/font/', '/images/'];

function isStaticAsset(url) {
    for (var i = 0; i < TANDIS_STATIC_PREFIXES.length; i++) {
        if (url.pathname.indexOf(TANDIS_STATIC_PREFIXES[i]) === 0) return true;
    }
    return false;
}

self.addEventListener('install', function (event) {
    self.skipWaiting();
    event.waitUntil(
        caches.open(TANDIS_CACHE)
            .then(function (cache) { return cache.addAll(TANDIS_SHELL); })
            .catch(function () { })
    );
});

self.addEventListener('activate', function (event) {
    event.waitUntil(
        caches.keys().then(function (keys) {
            return Promise.all(keys.filter(function (key) {
                return key.indexOf('tandis-pwa-') === 0 && key !== TANDIS_CACHE;
            }).map(function (key) { return caches.delete(key); }));
        }).then(function () { return self.clients.claim(); })
    );
});

self.addEventListener('fetch', function (event) {
    var request = event.request;
    if (request.method !== 'GET') return;

    var url = new URL(request.url);
    if (url.origin !== self.location.origin) return;

    // صفحات همیشه از شبکه (با fallback آفلاین) — هیچ HTML کش‌شده‌ای سرو نمی‌شود.
    if (request.mode === 'navigate') {
        event.respondWith(
            fetch(request).catch(function () { return caches.match('/offline.html'); })
        );
        return;
    }

    // API و هر مسیر شخصی‌سازی‌شده کش نمی‌شود (آدرس با نسخهٔ هش‌دار هم کش نمی‌شود).
    if (url.pathname.indexOf('/api/') === 0 || !isStaticAsset(url)) return;

    event.respondWith(
        caches.match(request).then(function (cached) {
            return cached || fetch(request).then(function (response) {
                if (!response || !response.ok) return response;
                var copy = response.clone();
                caches.open(TANDIS_CACHE).then(function (cache) { cache.put(request, copy); });
                return response;
            });
        })
    );
});
