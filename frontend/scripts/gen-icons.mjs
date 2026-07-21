/*
 * PWA-Icons aus public/favicon.svg rendern (192, 512, maskable-512).
 * Manuell auszuführen, wenn sich das Logo ändert — NICHT Teil des Vite-Builds
 * (braucht Playwright/Chromium, die das Frontend sonst nicht kennt).
 *
 * Aufruf:  node scripts/gen-icons.mjs
 * Umgebung (Defaults passen zur Projekt-PDF-Brücke backend/tools/render-pdf.mjs):
 *   WM_NODE_MODULES  Ort des playwright-Pakets (Default: /opt/node22/lib/node_modules/)
 *   WM_CHROMIUM      Browser-Binary (Default: /opt/pw-browsers/chromium)
 */
import { createRequire } from 'module'
import { readFileSync } from 'fs'
import { fileURLToPath } from 'url'
import { dirname, join } from 'path'

const nodeModules = process.env.WM_NODE_MODULES || '/opt/node22/lib/node_modules/'
const chromiumPath = process.env.WM_CHROMIUM || '/opt/pw-browsers/chromium'
const require = createRequire(nodeModules.endsWith('/') ? nodeModules : nodeModules + '/')
const { chromium } = require('playwright')

const publicDir = join(dirname(fileURLToPath(import.meta.url)), '..', 'public')
const svg = readFileSync(join(publicDir, 'favicon.svg'), 'utf8')
const dataUri = `data:image/svg+xml;base64,${Buffer.from(svg).toString('base64')}`

// [Dateiname, Kantenlänge px, Logo-Anteil, Hintergrund]
const specs = [
  ['icon-192.png', 192, 0.72, '#ffffff'],
  ['icon-512.png', 512, 0.72, '#ffffff'],
  ['icon-maskable-512.png', 512, 0.56, '#ffffff'],   // kleiner ⇒ 80%-Safe-Zone
]

const browser = await chromium.launch({ executablePath: chromiumPath, args: ['--no-sandbox'] })
try {
  for (const [name, px, scale, bg] of specs) {
    const page = await browser.newPage({ viewport: { width: px, height: px } })
    const logo = Math.round(px * scale)
    await page.setContent(`<!doctype html><html><body style="margin:0">
      <div style="width:${px}px;height:${px}px;background:${bg};display:flex;align-items:center;justify-content:center">
        <img src="${dataUri}" style="width:${logo}px;height:${logo}px" />
      </div></body></html>`, { waitUntil: 'load' })
    await page.locator('div').screenshot({ path: join(publicDir, name) })
    await page.close()
    console.log('geschrieben:', name, `${px}x${px}`)
  }
} finally {
  await browser.close()
}
