// Post-Build-Schritt (Seq-3, Web-Offline-Reload): spielt die content-gehashten
// Entry-Assets aus dist/index.html in den Precache von dist/sw.js. Ohne das lädt
// die App-Shell nach einem Offline-Reload nur zufällig (aus dem Runtime-Cache eines
// früheren Online-Besuchs); danach deterministisch. Bewusst OHNE vite-plugin-pwa
// (Projekt-Minimalismus, der SW ist handgeschrieben).
import { readFileSync, writeFileSync } from 'node:fs'
import { createHash } from 'node:crypto'
import { resolve, dirname } from 'node:path'
import { fileURLToPath } from 'node:url'

const dist = resolve(dirname(fileURLToPath(import.meta.url)), '..', 'dist')
const swPath = resolve(dist, 'sw.js')

const html = readFileSync(resolve(dist, 'index.html'), 'utf8')
let sw = readFileSync(swPath, 'utf8')

// Alle vom Entry referenzierten /assets/* (script src + link href) einsammeln.
const assets = [...new Set(
  [...html.matchAll(/(?:src|href)="(\/assets\/[^"]+)"/g)].map((m) => m[1]),
)].sort()

if (assets.length === 0) {
  console.warn('inject-sw-precache: keine /assets/* in dist/index.html gefunden — Precache bleibt leer.')
}

const list = assets.map((a) => `'${a}'`).join(', ')
const build = createHash('sha256').update(assets.join('|')).digest('hex').slice(0, 12)

if (!sw.includes('/* __WM_PRECACHE__ */') || !sw.includes('__WM_BUILD__')) {
  console.error('inject-sw-precache: Platzhalter in dist/sw.js fehlen — bitte public/sw.js prüfen.')
  process.exit(1)
}

sw = sw.replace('/* __WM_PRECACHE__ */', list)
sw = sw.replaceAll('__WM_BUILD__', build)
writeFileSync(swPath, sw)
console.log(`inject-sw-precache: ${assets.length} Assets precached, Cache-Version ${build}.`)
