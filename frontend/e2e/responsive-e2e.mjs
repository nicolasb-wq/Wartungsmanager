// ADR-0045 — Geräte-Tauglichkeit (Computer / Tablet / Handy). Prüft im ECHTEN Browser
// über drei Viewport-Größen, dass die App-Shell richtig umschaltet und NIRGENDS
// horizontal überläuft. Läuft im Mock-Modus (Shell bootet angemeldet, kein Backend) —
// wie a11y-e2e gegen die Vite-Preview :4173.
import { join } from 'node:path'

const NODE_MODULES = process.env.WM_NODE_MODULES ?? '/opt/node22/lib/node_modules'
const { chromium } = await import(join(NODE_MODULES, 'playwright', 'index.mjs'))

const BASE = process.env.E2E_BASE_URL ?? process.env.APP_URL ?? 'http://localhost:4173'
const CHROMIUM = process.env.WM_CHROMIUM ?? '/opt/pw-browsers/chromium'

let ok = true
const check = (c, m) => { console.log(`  ${c ? '✓' : '✗'} ${m}`); if (!c) ok = false }

// Repräsentative Geräteklassen (CSS-Pixel).
const VIEWPORTS = [
  { name: 'Handy (390×844)',    w: 390,  h: 844,  sidebar: false },
  { name: 'Tablet (820×1180)',  w: 820,  h: 1180, sidebar: true },   // iPad-Hochformat
  { name: 'Desktop (1280×800)', w: 1280, h: 800,  sidebar: true },
]

const browser = await chromium.launch({ executablePath: CHROMIUM, args: ['--no-sandbox'] })
try {
  const page = await (await browser.newContext()).newPage()
  page.setDefaultTimeout(20_000)

  for (const v of VIEWPORTS) {
    await page.setViewportSize({ width: v.w, height: v.h })
    await page.goto(BASE + '/')
    await page.locator('#hauptinhalt').waitFor()
    await page.waitForLoadState('networkidle')

    const seiten = page.getByRole('navigation', { name: 'Hauptnavigation', exact: true })
    const tabs = page.getByRole('navigation', { name: 'Hauptnavigation (mobil)' })

    // Ab md (768px) die Seiten-Sidebar, darunter die Bottom-Tabs — genau EINE davon.
    check(await seiten.isVisible() === v.sidebar,
      `${v.name}: Seiten-Sidebar ${v.sidebar ? 'sichtbar' : 'verborgen'}`)
    check(await tabs.isVisible() === !v.sidebar,
      `${v.name}: Bottom-Tabs ${v.sidebar ? 'verborgen' : 'sichtbar'}`)

    // Kein horizontaler Überlauf: das Dokument darf nie breiter als der Viewport sein
    // (häufigster „auf dem Tablet kaputt"-Fehler). +1px Toleranz gegen Rundung.
    const overflow = await page.evaluate(() => {
      const el = document.documentElement
      return el.scrollWidth - el.clientWidth
    })
    check(overflow <= 1, `${v.name}: kein horizontaler Overflow (Δ=${overflow}px)`)
  }
} catch (e) {
  console.error('FEHLER:', e.message); ok = false
} finally {
  await browser.close()
}
console.log(ok ? '\nRESPONSIVE-E2E GRÜN' : '\nRESPONSIVE-E2E ROT')
process.exit(ok ? 0 : 1)
