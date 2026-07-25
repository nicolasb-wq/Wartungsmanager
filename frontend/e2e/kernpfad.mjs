// C5 — E2E-Kernpfad über den ECHTEN Browser gegen die ECHTE API (real-Modus).
// Registrieren → Kunde → Objekt → Anlage (Katalogtyp mit Checkliste) → Plan →
// Aufgabe → Wartung starten → Checkliste + Unterschrift → abschließen → PDF-Download.
// Dieser eine Test IST die Definition von „arbeitsfähig" (NEXT.md, Phase C).
//
// Kein Test-Runner: bewusst ein eigenständiges Node-Skript, das das global
// installierte Playwright (NODE_PATH) mit dem vorinstallierten Chromium fährt —
// so hängt der Kernpfad an keinem npm-Install im Frontend.
//
// Lauf: über e2e/run-e2e.sh (startet DB-Migration, API :5000, Vite :5173).
import { mkdtempSync, readFileSync, rmSync } from 'node:fs'
import { tmpdir } from 'node:os'
import { join } from 'node:path'

// Playwright ist GLOBAL installiert (nicht in frontend/node_modules). Bare ESM-
// Imports sehen NODE_PATH nicht — daher den absoluten Pfad importieren.
const NODE_MODULES = process.env.WM_NODE_MODULES ?? '/opt/node22/lib/node_modules'
const { chromium } = await import(join(NODE_MODULES, 'playwright', 'index.mjs'))

const BASE = process.env.E2E_BASE_URL ?? 'http://localhost:5173'
const CHROMIUM = process.env.WM_CHROMIUM ?? '/opt/pw-browsers/chromium'
const HEADLESS = process.env.E2E_HEADFUL !== '1'
const step = (m) => console.log(`  → ${m}`)

// Eindeutige Registrierungsdaten pro Lauf (kein Dubletten-409 bei Wiederholung).
const stamp = Date.now()
const ORG = `E2E Betrieb ${stamp}`
const EMAIL = `e2e_${stamp}@betrieb.test`
const PASSWORT = 'sehr-sicher-123'
const KUNDE = `E2E Kunde ${stamp}`
const OBJEKT = `Hauptgebäude ${stamp}`
const ANLAGE = `Gastherme Keller ${stamp}`

const outDir = mkdtempSync(join(tmpdir(), 'wm-e2e-'))
let browser

try {
  browser = await chromium.launch({ headless: HEADLESS, executablePath: CHROMIUM })
  const context = await browser.newContext({ acceptDownloads: true })
  const page = await context.newPage()
  page.setDefaultTimeout(20_000)
  page.on('console', (msg) => {
    if (msg.type() === 'error') console.log(`  [browser-error] ${msg.text()}`)
  })

  // 1) Registrieren -----------------------------------------------------------
  step('Registrieren')
  await page.goto(BASE)
  // „Registrieren" ist der Default-Modus; den Reiter explizit (exakt) wählen.
  await page.getByRole('button', { name: 'Registrieren', exact: true }).click()
  await page.getByLabel('Betrieb').fill(ORG)
  await page.getByLabel('E-Mail').fill(EMAIL)
  await page.getByLabel('Passwort').fill(PASSWORT)
  await page.getByRole('button', { name: 'Betrieb registrieren' }).click()
  // Shell erscheint (Sidebar-Navigation „Kunden" ist da).
  await page.getByRole('link', { name: 'Kunden' }).first().click()

  // 2) Kunde anlegen ----------------------------------------------------------
  step('Kunde anlegen')
  await page.getByRole('button', { name: 'Kunde anlegen' }).click()
  await page.getByLabel('Name *').fill(KUNDE)
  await page.getByRole('button', { name: 'Speichern' }).click()
  await page.getByRole('link', { name: KUNDE }).click()

  // 3) Objekt anlegen ---------------------------------------------------------
  step('Objekt anlegen')
  await page.getByRole('button', { name: 'Objekt anlegen' }).click()
  await page.getByPlaceholder('z. B. Hauptgebäude, Musterweg 1').fill(OBJEKT)
  await page.getByRole('button', { name: 'Speichern' }).click()
  await page.getByRole('heading', { name: OBJEKT }).waitFor()

  // 4) Anlage mit Katalogtyp (bringt die Wartungs-Checkliste mit) --------------
  step('Anlage anlegen (Katalogtyp Gastherme)')
  await page.getByRole('button', { name: '+ Anlage' }).click()
  await page.getByPlaceholder(/Anlagentyp suchen/).fill('Gastherme')
  await page.getByRole('button', { name: /Gastherme/ }).first().click()
  await page.getByLabel('Bezeichnung *').fill(ANLAGE)
  await page.getByRole('button', { name: 'Speichern' }).click()
  await page.getByText(ANLAGE).first().waitFor()

  // 5) Wartungsplan aktivieren (erzeugt die erste Aufgabe) ---------------------
  // Bevorzugten Monat = aktueller Monat wählen: sonst liegt die erste Fälligkeit
  // (Anlagemonat + Intervall = 12 Mon.) knapp HINTER dem 12-Monats-Horizont und
  // es entstünde noch keine Aufgabe (korrektes Domänenverhalten, TaskGeneration 3c).
  step('Wartungsplan aktivieren (bevorzugter Monat = aktueller Monat)')
  await page.getByRole('button', { name: 'Wartungsplan +' }).click()
  const aktuellerMonat = new Date().getMonth() + 1
  await page.getByLabel('Bevorzugter Monat').selectOption(String(aktuellerMonat))
  await page.getByRole('button', { name: 'Plan aktivieren' }).click()
  await page.getByRole('button', { name: /Wartung alle \d+ Mon\./ }).waitFor()

  // 6) Aufgabe → Wartung starten ----------------------------------------------
  step('Aufgabe öffnen und Wartung starten')
  await page.getByRole('link', { name: 'Planung' }).first().click()   // Bereich Planung → Standard-Tab „Aufgaben"
  const startBtn = page.getByRole('button', { name: 'Wartung starten' }).first()
  await startBtn.waitFor()
  await startBtn.click()
  await page.getByRole('heading', { name: 'Wartungsprotokoll' }).waitFor()

  // 7) Checkliste ausfüllen (jeden prüfbaren Punkt auf OK) ---------------------
  // Mess-Punkte zuerst: „✓ OK" ist dort GESPERRT, bis ein gültiger Messwert steht
  // (Protokoll-UX: kein grüner Haken ohne Beleg). Also erst alle Messwert-Felder
  // füllen (+ blur ⇒ Autosave), dann die Haken setzen.
  step('Checkliste ausfüllen')
  const messFelder = page.getByPlaceholder('Messwert')
  const messAnzahl = await messFelder.count()
  for (let i = 0; i < messAnzahl; i++) {
    await messFelder.nth(i).fill('1,8')
    await messFelder.nth(i).blur()
    await page.waitForLoadState('networkidle')
  }
  const okButtons = page.getByRole('button', { name: '✓ OK' })
  const anzahl = await okButtons.count()
  if (anzahl === 0) throw new Error('Protokoll hat keine prüfbaren Punkte — Checkliste fehlt.')
  for (let i = 0; i < anzahl; i++) {
    await okButtons.nth(i).click()
    await page.waitForLoadState('networkidle')
  }
  const abschliessen = page.getByRole('button', { name: 'Wartung abschließen' })
  await abschliessen.waitFor()

  // 8) Abschluss mit Unterschrift ---------------------------------------------
  step('Unterschrift und Abschluss')
  await abschliessen.click()
  await page.getByPlaceholder('Name des Unterzeichners *').fill('Herr E2E Petersen')
  // Unterschrift auf das Canvas malen (Pointer-Events → onChange liefert Data-URL).
  const canvas = page.locator('canvas')
  const box = await canvas.boundingBox()
  await page.mouse.move(box.x + 20, box.y + box.height / 2)
  await page.mouse.down()
  await page.mouse.move(box.x + box.width * 0.4, box.y + box.height * 0.3)
  await page.mouse.move(box.x + box.width * 0.7, box.y + box.height * 0.7)
  await page.mouse.move(box.x + box.width * 0.9, box.y + box.height * 0.4)
  await page.mouse.up()
  await page.getByText('Unterschrift erfasst').waitFor()
  await page.getByRole('button', { name: 'Abschließen & einfrieren' }).click()

  // 9) PDF herunterladen -------------------------------------------------------
  step('PDF herunterladen')
  await page.getByText('Protokoll abgeschlossen und eingefroren').waitFor()
  const [download] = await Promise.all([
    page.waitForEvent('download', { timeout: 90_000 }),
    page.getByRole('button', { name: 'PDF herunterladen' }).click(),
  ])
  const pdfPath = join(outDir, 'protokoll.pdf')
  await download.saveAs(pdfPath)

  // 10) PDF verifizieren -------------------------------------------------------
  const bytes = readFileSync(pdfPath)
  const magic = bytes.subarray(0, 5).toString('ascii')
  if (magic !== '%PDF-') throw new Error(`Datei ist kein PDF (Magic: ${JSON.stringify(magic)}).`)
  if (bytes.length < 1000) throw new Error(`PDF ist verdächtig klein (${bytes.length} Bytes).`)
  step(`PDF ok: ${bytes.length} Bytes, beginnt mit ${JSON.stringify(magic)}`)

  console.log('\n✅ C5-Kernpfad grün: Registrieren → … → Protokoll (signiert) → PDF-Download.')
  await context.close()
} catch (err) {
  console.error('\n❌ C5-Kernpfad FEHLGESCHLAGEN:', err?.message ?? err)
  process.exitCode = 1
} finally {
  if (browser) await browser.close()
  rmSync(outDir, { recursive: true, force: true })
}
