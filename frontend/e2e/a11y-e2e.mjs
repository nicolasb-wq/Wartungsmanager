// Seq-7 — Accessibility-Pass (ADR-0027): scannt die App im ECHTEN Browser mit
// axe-core (WCAG 2.1 A/AA) und lässt KEINE Verstöße der Schwere „serious"/„critical"
// durchgehen. Läuft im Mock-Modus (VITE_API_MODE≠real) — dort bootet die Shell
// angemeldet mit Demo-Daten, sodass alle Seiten ohne Backend erreichbar sind.
//
// Kein Test-Runner: eigenständiges Node-Skript wie kernpfad.mjs — global
// installiertes Playwright + vorinstalliertes Chromium, axe-core aus node_modules.
import { readFileSync } from 'node:fs'
import { join } from 'node:path'

const NODE_MODULES = process.env.WM_NODE_MODULES ?? '/opt/node22/lib/node_modules'
const { chromium } = await import(join(NODE_MODULES, 'playwright', 'index.mjs'))

const BASE = process.env.E2E_BASE_URL ?? 'http://localhost:4173'
const CHROMIUM = process.env.WM_CHROMIUM ?? '/opt/pw-browsers/chromium'
const HEADLESS = process.env.E2E_HEADFUL !== '1'
// axe-core liegt in frontend/node_modules (devDependency); als UMD-Quelle injizierbar.
const AXE_SOURCE = readFileSync(new URL('../node_modules/axe-core/axe.min.js', import.meta.url), 'utf8')

const BLOCKING = new Set(['serious', 'critical'])
const step = (m) => console.log(`  → ${m}`)

// Die zu prüfenden Ansichten. Manche brauchen einen Klick, um den relevanten
// Zustand zu zeigen (Kundenakte, geöffnete Formulare) — daart als optionaler prep.
const VIEWS = [
  { name: 'Übersicht', path: '/' },
  { name: 'Heute', path: '/heute' },
  { name: 'Kunden', path: '/kunden' },
  { name: 'Aufgaben', path: '/aufgaben' },
  { name: 'Plan', path: '/plan' },
  { name: 'Chancen', path: '/chancen' },
  { name: 'Einstellungen', path: '/einstellungen' },
]

async function scan(page, label) {
  // axe wird per addInitScript in JEDES Dokument injiziert (siehe scanScheme):
  // ein <script>-Element via addScriptTag waere ein Inline-Script und damit von
  // der CSP `script-src 'self'` blockiert (WM-01). addInitScript laeuft ueber
  // CDP und unterliegt der CSP nicht — die Pruefung selbst bleibt unveraendert.
  if (!(await page.evaluate(() => typeof window.axe !== 'undefined'))) {
    throw new Error('axe-core wurde nicht injiziert — addInitScript hat nicht gegriffen.')
  }
  // WCAG 2.1 A/AA-Regelsatz; Ergebnis kommt als serialisierbares Objekt zurück.
  const results = await page.evaluate(async () => {
    // eslint-disable-next-line no-undef
    return await window.axe.run(document, {
      runOnly: { type: 'tag', values: ['wcag2a', 'wcag2aa', 'wcag21a', 'wcag21aa'] },
    })
  })
  const blocking = results.violations.filter((v) => BLOCKING.has(v.impact))
  const minor = results.violations.filter((v) => !BLOCKING.has(v.impact))
  for (const v of blocking)
    console.log(`     ✗ [${v.impact}] ${v.id}: ${v.help} (${v.nodes.length}×)\n       ${v.nodes[0]?.target?.join(' ')}`)
  for (const v of minor)
    console.log(`     · [${v.impact}] ${v.id}: ${v.help} (${v.nodes.length}×) — nicht blockierend`)
  console.log(`  ${blocking.length === 0 ? '✓' : '✗'} ${label}: ${results.passes.length} Regeln ok, `
    + `${blocking.length} blockierend, ${minor.length} geringfügig`)
  return blocking.length
}

// Beide Farbschemata prüfen: der Dunkelmodus schaltet sich per prefers-color-scheme
// selbst zu (App liest matchMedia) — mit eigener Token-Palette, die getrennt gegen
// die WCAG-Kontrastschwellen laufen muss.
async function scanScheme(browser, colorScheme) {
  const context = await browser.newContext({ colorScheme })
  // axe-core vor allen Seitenskripten bereitstellen (CSP-fest, siehe scan()).
  await context.addInitScript({ content: AXE_SOURCE })
  const page = await context.newPage()
  page.setDefaultTimeout(20_000)
  let blocking = 0
  console.log(`\n— Farbschema: ${colorScheme} —`)

  for (const view of VIEWS) {
    step(`Scanne ${view.name} (${view.path})`)
    await page.goto(BASE + view.path)
    await page.locator('#hauptinhalt').waitFor()
    await page.waitForLoadState('networkidle')
    blocking += await scan(page, view.name)
  }

  // Kundenakte (Detailseite) — über die Liste öffnen.
  step('Scanne Kundenakte (Detail)')
  await page.goto(BASE + '/kunden')
  await page.locator('#hauptinhalt').waitFor()
  await page.locator('a[href^="/kunden/"]').first().click()
  await page.getByRole('heading', { level: 1 }).waitFor()
  blocking += await scan(page, 'Kundenakte')

  // Protokoll-Seite (Checkliste) — über „Aufgaben → Wartung starten".
  step('Scanne Protokoll (Checkliste)')
  await page.goto(BASE + '/aufgaben')
  await page.locator('#hauptinhalt').waitFor()
  await page.getByRole('button', { name: 'Wartung starten' }).first().click()
  await page.getByRole('heading', { name: 'Wartungsprotokoll' }).waitFor()
  await page.waitForLoadState('networkidle')
  blocking += await scan(page, 'Protokoll')

  // Mangel-Dialog (modaler Fokus-Dialog) — „! Mangel" am ersten Prüfpunkt öffnet ihn.
  step('Scanne Mangel-Dialog (Modal)')
  await page.getByRole('button', { name: '! Mangel' }).first().click()
  await page.getByRole('dialog').waitFor()
  blocking += await scan(page, 'Mangel-Dialog')

  // Anmeldeseite — nach Abmelden.
  step('Scanne Anmeldeseite')
  await page.goto(BASE + '/einstellungen')
  await page.getByRole('button', { name: 'Abmelden' }).click()
  await page.getByRole('button', { name: 'Anmelden', exact: true }).waitFor()
  blocking += await scan(page, 'Anmelden')

  await page.context().close()
  return blocking
}

let browser
let blockingTotal = 0
try {
  browser = await chromium.launch({ headless: HEADLESS, executablePath: CHROMIUM })
  for (const scheme of ['light', 'dark'])
    blockingTotal += await scanScheme(browser, scheme)

  if (blockingTotal > 0) throw new Error(`${blockingTotal} blockierende A11y-Verstöße (serious/critical).`)
  console.log('\n✅ A11y-Pass grün: keine serious/critical WCAG-Verstöße (hell + dunkel) auf den geprüften Ansichten.')
} catch (err) {
  console.error('\n❌ A11y-Pass FEHLGESCHLAGEN:', err?.message ?? err)
  process.exitCode = 1
} finally {
  if (browser) await browser.close()
}
