// WM-01 — Content-Security-Policy und Permissions-Policy im ECHTEN Browser.
//
// Zweck: GO-LIVE.md hatte beide Richtlinien nur als Vorschlag notiert, weil
// „eine falsch gesetzte Richtlinie die App unbedienbar macht" und in jener
// Umgebung kein Browser-Durchlauf möglich war. Dieses Skript ersetzt das
// Augenmaß durch einen Beleg: es sammelt JEDEN CSP-Verstoss über alle Ansichten
// und lässt im Scharf-Betrieb keinen einzigen durchgehen.
//
// WM_CSP_MODE=report-only  → Erkundungslauf: Verstösse werden nur AUFGELISTET
//                            (Exit 0), damit man die Richtlinie nachziehen kann.
// (ohne/enforce)           → Beweislauf: jeder Verstoss ist ein Fehlschlag.
//
// Lauf: über e2e/run-e2e.sh bzw. run-all-e2e.sh (Mock-Profil, Port 4173) —
// dort bootet die Shell angemeldet mit Demo-Daten, sodass alle Seiten ohne
// Backend erreichbar sind (gleiche Annahme wie a11y-e2e.mjs).
import { join } from 'node:path'

const NODE_MODULES = process.env.WM_NODE_MODULES ?? '/opt/node22/lib/node_modules'
const { chromium } = await import(join(NODE_MODULES, 'playwright', 'index.mjs'))

const BASE = process.env.E2E_BASE_URL ?? 'http://localhost:4173'
const CHROMIUM = process.env.WM_CHROMIUM ?? '/opt/pw-browsers/chromium'
const HEADLESS = process.env.E2E_HEADFUL !== '1'
const REPORT_ONLY = process.env.WM_CSP_MODE === 'report-only'
const step = (m) => console.log(`  → ${m}`)

// Ansichten, die die CSP-kritischen Zutaten zeigen: dynamische Inline-Styles
// (Auslastungsbalken, Umsatz-Diagramm), Monospace/Schriften, Tabellen, Dialoge.
const VIEWS = [
  '/', '/heute', '/kunden', '/aufgaben', '/plan', '/einsatzplan', '/techniker',
  '/chancen', '/angebote', '/rechnungen', '/offene-posten', '/vertraege',
  '/lager', '/auswertungen', '/nachrichten', '/einstellungen', '/ui-preview',
]

const verstoesse = []
let browser

try {
  browser = await chromium.launch({ headless: HEADLESS, executablePath: CHROMIUM })
  const context = await browser.newContext()

  // Lauscher VOR allen Seitenskripten setzen. addInitScript läuft über CDP und
  // unterliegt daher selbst nicht der CSP (anders als ein <script>-Element).
  await context.addInitScript(() => {
    globalThis.__cspVerstoesse = []
    document.addEventListener('securitypolicyviolation', (e) => {
      globalThis.__cspVerstoesse.push({
        richtlinie: e.violatedDirective,
        blockiert: String(e.blockedURI ?? '').slice(0, 200),
        quelle: String(e.sourceFile ?? '').slice(0, 200),
        zeile: e.lineNumber,
        auszug: String(e.sample ?? '').slice(0, 120),
      })
    })
  })

  const page = await context.newPage()
  // Konsolenmeldungen des Browsers mitschneiden: Chromium meldet manche
  // CSP-Blockaden (z. B. Subressourcen) nur dort, ohne DOM-Event.
  page.on('console', (m) => {
    const t = m.text()
    if (/Content Security Policy|Permissions[- ]Policy|violates the following/i.test(t)) {
      verstoesse.push({ richtlinie: '(Konsole)', blockiert: t.slice(0, 300) })
    }
  })

  // ---- 1. Die Header sind überhaupt da, und zwar im erwarteten Modus ----
  const antwort = await page.goto(BASE + '/', { waitUntil: 'load' })
  const h = antwort.headers()
  const cspName = REPORT_ONLY ? 'content-security-policy-report-only' : 'content-security-policy'
  if (!h[cspName]) {
    throw new Error(`FEHLT: Header ${cspName} auf der Dokument-Antwort. Vorhanden: ${Object.keys(h).join(', ')}`)
  }
  step(`Header ${cspName} vorhanden`)
  if (!h['permissions-policy']) throw new Error('FEHLT: Header permissions-policy auf der Dokument-Antwort.')
  step('Header permissions-policy vorhanden')

  // Die Richtlinie muss das Wesentliche wirklich enthalten — ein leerer oder
  // zahnloser Wert wäre sonst „vorhanden" und würde hier durchrutschen.
  const csp = h[cspName]
  for (const pflicht of ["default-src 'self'", "script-src 'self'", "object-src 'none'", "frame-ancestors 'none'"]) {
    if (!csp.includes(pflicht)) throw new Error(`CSP ohne "${pflicht}": ${csp}`)
  }
  if (/script-src[^;]*unsafe-(inline|eval)/.test(csp)) {
    throw new Error(`CSP erlaubt Inline-Script oder eval — Schutz aufgehoben: ${csp}`)
  }
  step('Richtlinie enthaelt die Pflicht-Direktiven und kein unsafe-* bei script-src')

  // Mikrofon muss für den eigenen Origin erlaubt bleiben (Diktat, ADR-0054).
  if (!/microphone=\(self\)/.test(h['permissions-policy'])) {
    throw new Error(`Permissions-Policy wuerde das Diktat abschalten: ${h['permissions-policy']}`)
  }
  step('Permissions-Policy laesst microphone=(self) zu')

  // ---- 2. Durch alle Ansichten laufen und Verstösse einsammeln ----
  for (const pfad of VIEWS) {
    await page.goto(BASE + pfad, { waitUntil: 'load' })
    // Kurz arbeiten lassen: Schriften, Service Worker, Nachladen von Chunks.
    await page.waitForTimeout(350)
    const neu = await page.evaluate(() => {
      const v = globalThis.__cspVerstoesse ?? []
      globalThis.__cspVerstoesse = []
      return v
    })
    for (const v of neu) verstoesse.push({ ...v, pfad })
    step(`${pfad} geprueft${neu.length ? ` — ${neu.length} Verstoss/Verstoesse` : ''}`)
  }

  // ---- 3. Die Befehlspalette oeffnen (Dialog + Fokus-Falle, eigener Pfad) ----
  await page.goto(BASE + '/', { waitUntil: 'load' })
  await page.keyboard.press('Control+KeyK')
  await page.waitForTimeout(250)
  const palette = await page.$('[data-testid="command-input"]')
  step(palette ? 'Befehlspalette geoeffnet' : 'Befehlspalette nicht gefunden (nicht CSP-relevant)')

  // ---- 3b. Die riskanten Erlaubnisse direkt belegen ----
  // Hintergrund: die Schreibpfad-Szenarien (Foto, Unterschrift, PDF) laufen auf
  // dem Vite-DEV-Server und damit bewusst NICHT unter der CSP (siehe
  // vite.config.ts). Also werden hier genau die drei Direktiven geprueft, von
  // denen jene Pfade abhaengen — im echten Browser, unter der scharfen Richtlinie.
  const erlaubnisse = await page.evaluate(async () => {
    const ergebnis = {}

    // img-src blob: — so zeigt die App Mangel- und Wartungsfotos aus IndexedDB.
    try {
      const blob = new Blob([Uint8Array.from(atob(
        'iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8DwHwAFAAH/q842iQAAAABJRU5ErkJggg=='
      ), (c) => c.charCodeAt(0))], { type: 'image/png' })
      const url = URL.createObjectURL(blob)
      const img = new Image()
      await new Promise((ok, fehler) => {
        img.onload = ok; img.onerror = () => fehler(new Error('blob: blockiert'))
        img.src = url
      })
      ergebnis.blobBild = img.naturalWidth > 0
      URL.revokeObjectURL(url)
    } catch (e) { ergebnis.blobBild = `FEHLER: ${e.message}` }

    // img-src data: — so zeigt die App die Unterschrift (canvas.toDataURL).
    try {
      const c = document.createElement('canvas')
      c.width = 4; c.height = 4
      c.getContext('2d').fillRect(0, 0, 4, 4)
      const img = new Image()
      await new Promise((ok, fehler) => {
        img.onload = ok; img.onerror = () => fehler(new Error('data: blockiert'))
        img.src = c.toDataURL('image/png')
      })
      ergebnis.dataBild = img.naturalWidth > 0
    } catch (e) { ergebnis.dataBild = `FEHLER: ${e.message}` }

    // connect-src 'self' — jeder API-Aufruf der App laeuft darueber.
    try {
      const r = await fetch('/manifest.webmanifest', { cache: 'no-store' })
      ergebnis.fetchSelf = r.ok
    } catch (e) { ergebnis.fetchSelf = `FEHLER: ${e.message}` }

    return ergebnis
  })
  for (const [name, wert] of Object.entries(erlaubnisse)) {
    if (wert !== true) {
      throw new Error(`Die CSP blockiert einen Pfad, den die App braucht — ${name}: ${wert}`)
    }
  }
  step('blob:-Bild, data:-Bild und fetch(self) funktionieren unter der scharfen CSP')

  // ---- 4. Schriften und Stylesheets sind wirklich geladen ----
  // Haette font-src/style-src zu streng gegriffen, waere hier 0 zu sehen.
  const geladen = await page.evaluate(() => ({
    stylesheets: document.styleSheets.length,
    schriften: document.fonts ? document.fonts.size : -1,
    swRegistriert: 'serviceWorker' in navigator,
  }))
  if (geladen.stylesheets < 1) throw new Error('Kein Stylesheet geladen — style-src zu streng?')
  step(`Stylesheets: ${geladen.stylesheets}, Schriften: ${geladen.schriften}`)

  const letzte = await page.evaluate(() => globalThis.__cspVerstoesse ?? [])
  for (const v of letzte) verstoesse.push({ ...v, pfad: '/(Palette)' })

  // ---- Auswertung ----
  console.log('')
  if (verstoesse.length === 0) {
    console.log('=== CSP-E2E: KEIN EINZIGER VERSTOSS ===')
  } else {
    console.log(`=== CSP-E2E: ${verstoesse.length} VERSTOSS/VERSTOESSE ===`)
    for (const v of verstoesse) {
      console.log(`  [${v.pfad ?? '?'}] ${v.richtlinie} ← ${v.blockiert}` +
        (v.quelle ? ` (${v.quelle}:${v.zeile})` : '') + (v.auszug ? ` «${v.auszug}»` : ''))
    }
    if (REPORT_ONLY) {
      console.log('\n(Erkundungslauf WM_CSP_MODE=report-only — Liste ist das Ergebnis, kein Fehlschlag.)')
    } else {
      throw new Error(`${verstoesse.length} CSP-Verstoss/Verstoesse im Scharf-Betrieb — die Richtlinie bricht die App.`)
    }
  }
  console.log('=== CSP-E2E: BESTANDEN ===')
} finally {
  await browser?.close()
}
