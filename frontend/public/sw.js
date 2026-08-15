/*
 * Wartungsmanager — Service Worker (Stufe-1 PWA-Fundament, hand-gerollt).
 *
 * Ziele dieses Inkrements:
 *   - Installierbar (zusammen mit manifest.webmanifest).
 *   - App-Shell lädt OFFLINE (nach mindestens einem Online-Besuch).
 *   - KEINE stale-App-Falle: HTML network-first (online immer frisch), statische
 *     Assets cache-first (Vite gibt ihnen content-gehashte Namen ⇒ unveränderlich).
 *
 * BEWUSST (noch) NICHT: /api-, /health-, /feed-Antworten werden NICHT gecacht.
 * Offline-Daten (Anlagen einsehen, Protokoll erfassen, Sync) sind Inkrement 3 mit
 * einer eigenen, mandanten-/auth-bewussten IndexedDB-Schicht — ein naives
 * SW-Cachen authentifizierter, mandantengebundener Antworten wäre ein Leak-Risiko.
 */
// VERSION wird beim Build von scripts/inject-sw-precache.mjs durch einen Hash der
// Precache-Liste ersetzt ⇒ jeder Deploy bekommt frische Caches (activate räumt alte).
// Dev (unbebaut) behält den Platzhalter — der SW wird ohnehin nur in PROD registriert.
const VERSION = '__WM_BUILD__';
const SHELL_CACHE = `wm-shell-${VERSION}`;
const ASSET_CACHE = `wm-assets-${VERSION}`;

// PRECACHE: die content-gehashten Entry-Assets (index-XXXX.js/.css). inject-sw-
// precache.mjs füllt die Liste beim Build aus dist/index.html — SO lädt die App-Shell
// nach einem OFFLINE-Reload zuverlässig (nicht nur zufällig aus dem Runtime-Cache).
const PRECACHE = [/* __WM_PRECACHE__ */];

// Kern der App-Shell — reicht, um die SPA offline zu starten.
const SHELL = ['/', '/index.html', '/manifest.webmanifest', '/favicon.svg',
  '/icon-192.png', '/icon-512.png', ...PRECACHE];

self.addEventListener('install', (event) => {
  event.waitUntil(
    caches.open(SHELL_CACHE).then((c) => c.addAll(SHELL)).then(() => self.skipWaiting()),
  );
});

self.addEventListener('activate', (event) => {
  event.waitUntil(
    caches.keys()
      .then((keys) => Promise.all(
        keys.filter((k) => k !== SHELL_CACHE && k !== ASSET_CACHE).map((k) => caches.delete(k)),
      ))
      .then(() => self.clients.claim()),
  );
});

// Nur eigener Origin + GET. Alles andere (POST, /api, cross-origin) läuft am SW vorbei.
function isCacheableAsset(url) {
  return url.pathname.startsWith('/assets/')
    || /\.(?:js|css|woff2?|ttf|svg|png|jpg|jpeg|webp|ico)$/.test(url.pathname);
}

self.addEventListener('fetch', (event) => {
  const { request } = event;
  if (request.method !== 'GET') return;

  const url = new URL(request.url);
  if (url.origin !== self.location.origin) return;

  // Daten-/Health-/Feed-Endpunkte NIE cachen (siehe Kopf).
  if (url.pathname.startsWith('/api') || url.pathname.startsWith('/health')
      || url.pathname.startsWith('/feed')) return;

  // Navigationen (SPA-Seitenaufrufe): network-first, offline → gecachte Shell.
  if (request.mode === 'navigate') {
    event.respondWith(
      fetch(request)
        .then((res) => {
          // frische index.html für den nächsten Offline-Fall mitnehmen — ABER nur eine
          // echte, erfolgreiche Shell. Ohne diese Wache landete auch eine 5xx-Fehlerseite
          // oder eine (Login-)Weiterleitung als '/index.html' im Cache und vergiftete den
          // Offline-Start dauerhaft (bis zum nächsten geglückten Online-Aufruf). Analog
          // zur Asset-Wache unten. res.redirected schließt umgeleitete Auth-Antworten aus.
          if (res.ok && !res.redirected) {
            const copy = res.clone();
            caches.open(SHELL_CACHE).then((c) => c.put('/index.html', copy)).catch(() => {});
          }
          return res;
        })
        .catch(() => caches.match('/index.html').then((r) => r || caches.match('/'))),
    );
    return;
  }

  // Statische, gehashte Assets: cache-first (unveränderlich), sonst nachladen + ablegen.
  if (isCacheableAsset(url)) {
    event.respondWith(
      caches.match(request).then((hit) => hit || fetch(request).then((res) => {
        if (res.ok) {
          const copy = res.clone();
          caches.open(ASSET_CACHE).then((c) => c.put(request, copy)).catch(() => {});
        }
        return res;
      })),
    );
  }
});
