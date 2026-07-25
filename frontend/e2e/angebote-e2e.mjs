// D1 (ADR-0060) — Angebote end-to-end im ECHTEN Browser gegen die ECHTE API.
// Beweist den Verkaufsweg: Mangel (aus Wartung) → „Angebot erstellen" auf der
// Seite Chancen → Detailseite mit Positionen (Menge × Einzelpreis) → Preis setzen,
// speichern (Summen live, MwSt 19 %) → „Als gesendet markieren".
// Danach die Serverwahrheit prüfen: Angebot trägt Nummer/Status, Mangel steht auf
// „angeboten" (quoted).
//
// Kein Test-Runner: eigenständiges Node-Skript mit global installiertem Playwright
// und vorinstalliertem Chromium (wie kernpfad.mjs / photo-e2e.mjs).
import { createRequire } from 'module'

const nodeModules = process.env.WM_NODE_MODULES || '/opt/node22/lib/node_modules/'
const chromiumPath = process.env.WM_CHROMIUM || '/opt/pw-browsers/chromium'
const APP = process.env.APP_URL || 'http://localhost:5173'
const API = `${APP}/api/v1`
const require = createRequire(nodeModules.endsWith('/') ? nodeModules : nodeModules + '/')
const { chromium, request } = require('playwright')

let ok = true
const check = (c, m) => { console.log(`  ${c ? '✓' : '✗'} ${m}`); if (!c) ok = false }

const browser = await chromium.launch({ executablePath: chromiumPath, args: ['--no-sandbox'] })
const R = await request.newContext({ baseURL: APP })
const ctx = await browser.newContext({ baseURL: APP, acceptDownloads: true })
const email = `angebot-${Date.now()}@test.de`, password = 'passwort-123456'
let token = ''
const auth = () => ({ Authorization: `Bearer ${token}`, 'Content-Type': 'application/json' })

try {
  // Seed: Betrieb → Kunde → Objekt → Anlage → Plan → Task → Protokoll → Mangel.
  token = (await (await R.post(`${API}/auth/register`, { data: { orgName: 'Angebot GmbH', email, password } })).json()).token
  const cust = await (await R.post(`${API}/customers`, { headers: auth(), data: { displayName: 'Familie Sanft', email: null, phone: null, street: null, postalCode: '20095', city: 'HH', emailConsent: false, notes: null } })).json()
  const prop = await (await R.post(`${API}/customers/${cust.id}/properties`, { headers: auth(), data: { customerId: cust.id, label: 'Objekt', street: null, postalCode: null, city: null, accessNotes: null } })).json()
  const cats = await (await R.get(`${API}/asset-categories`, { headers: auth() })).json()
  const asset = await (await R.post(`${API}/properties/${prop.id}/assets`, { headers: auth(), data: { propertyId: prop.id, roomId: null, categoryId: cats.find((c) => c.name.startsWith('Gastherme')).id, label: 'Gastherme Keller', manufacturer: null, model: null, serialNumber: null, installedOn: null } })).json()
  const last = new Date(); last.setMonth(last.getMonth() - 13)
  await R.put(`${API}/assets/${asset.id}/plan`, { headers: auth(), data: { assetId: asset.id, intervalMonths: 12, preferredMonth: null, isActive: true, lastCompletedOn: last.toISOString().slice(0, 10) } })
  const task = (await (await R.get(`${API}/tasks`, { headers: auth() })).json()).find((t) => t.assetLabel === 'Gastherme Keller')
  const cpid = crypto.randomUUID()
  const proto = await (await R.post(`${API}/tasks/${task.id}/protocol`, { headers: { ...auth(), 'Idempotency-Key': cpid }, data: { clientProtocolId: cpid } })).json()
  const itemId = proto.items[0].id
  // Prüfpunkt als Mangel markieren, dann Protokoll abschließen (Kunde nicht anwesend
  // ⇒ ohne Unterschrift). ERST beim Abschluss materialisieren die Mangel-Entwürfe zu
  // echten Verkaufschancen (ProtocolEfAdapter) — genau wie im echten Wartungsablauf.
  await R.patch(`${API}/protocols/${proto.id}/items/${itemId}`, { headers: auth(), data: {
    result: 'defect',
    defect: { description: 'Wärmetauscher undicht — Austausch nötig', severity: 'high', repairRecommended: true },
  } })
  const today = new Date().toISOString().slice(0, 10)
  const done = await R.post(`${API}/protocols/${proto.id}/complete`, { headers: auth(), data: {
    signerName: null, signatureDataUrl: null, customerAbsent: true, completedOn: today,
  } })
  check(done.status() === 200, `Protokoll abgeschlossen (${done.status()})`)
  // D1c — Absenderangaben setzen, damit das PDF sie im Kopf/Fuß trägt (Render-Pfad).
  await R.put(`${API}/org/company`, { headers: auth(), data: {
    street: 'Handwerkerweg 5', postalCode: '20095', city: 'Hamburg',
    phone: '040 1234567', email: 'info@angebot-gmbh.de',
    vatId: 'DE123456789', taxNumber: '12/345/67890',
  } })

  const defects = await (await R.get(`${API}/defects`, { headers: auth() })).json()
  const defect = defects.find((d) => d.customerName === 'Familie Sanft')
  check(!!defect && defect.status === 'open', `Mangel steht auf „offen" (${defect?.status})`)

  // UI: anmelden ------------------------------------------------------------
  const page = await ctx.newPage()
  page.on('pageerror', (e) => console.log('  [pageerror]', e.message))
  page.on('console', (m) => { if (m.type() === 'error') console.log('  [console.error]', m.text().slice(0, 160)) })
  await page.goto(APP, { waitUntil: 'domcontentloaded' })
  await page.getByRole('button', { name: 'Anmelden' }).first().click()
  await page.locator('input[type=email]').fill(email)
  await page.locator('input[type=password]').fill(password)
  await page.locator('button[type=submit]').click()
  await page.waitForSelector('nav', { timeout: 15000 })

  // Chancen öffnen und „Angebot erstellen" -----------------------------------
  await page.getByRole('link', { name: 'Verkauf' }).first().click()   // Bereich Verkauf → Standard-Tab „Chancen"
  await page.getByText('Wärmetauscher undicht').first().waitFor({ timeout: 15000 })
  await page.getByRole('button', { name: 'Angebot erstellen' }).first().click()

  // Detailseite: URL /angebote/:id, Positionszeile aus der Mangelbeschreibung.
  await page.waitForURL(/\/angebote\/[0-9a-f-]+$/i, { timeout: 15000 })
  await page.getByRole('heading', { name: /Angebot #\d+/ }).waitFor({ timeout: 15000 })
  check(true, 'Nach „Angebot erstellen" auf der Detailseite (#Nummer)')

  // Einzelpreis der ersten Position setzen (150,00 €), speichern.
  const preis = page.getByLabel('Einzelpreis Position 1')
  await preis.waitFor({ timeout: 10000 })
  await preis.fill('150,00')
  // Live-Summe (brutto) = 150,00 + 19 % = 178,50 €.
  await page.getByText('178,50').first().waitFor({ timeout: 10000 })
  check(true, 'Live-Summe brutto 178,50 € (150,00 netto + 19 % MwSt)')
  await page.getByRole('button', { name: 'Speichern' }).click()
  await page.getByText('Gespeichert ✓').waitFor({ timeout: 10000 })

  // D1b — PDF herunterladen (Entwurf, echtes Chromium-Rendering über die API).
  const [pdf] = await Promise.all([
    page.waitForEvent('download', { timeout: 90000 }),
    page.getByRole('button', { name: 'PDF herunterladen' }).click(),
  ])
  const { readFileSync } = await import('node:fs')
  const pdfBytes = readFileSync(await pdf.path())
  const magic = pdfBytes.subarray(0, 5).toString('ascii')
  check(magic === '%PDF-' && pdfBytes.length > 1000,
    `PDF geladen (${pdfBytes.length} Bytes, beginnt mit ${JSON.stringify(magic)})`)

  // Als gesendet markieren ----------------------------------------------------
  await page.getByRole('button', { name: 'Als gesendet markieren' }).click()
  await page.getByText('Gesendet').first().waitFor({ timeout: 10000 })

  // Serverwahrheit: Angebot trägt Nummer/Status „sent"; Mangel jetzt „quoted".
  const quotes = await (await R.get(`${API}/quotes?page=1&pageSize=50`, { headers: auth() })).json()
  const quote = quotes.items?.[0]
  check(!!quote && quote.number >= 1, `Angebot hat fortlaufende Nummer (#${quote?.number})`)
  check(quote?.status === 'sent', `Angebot-Status „gesendet" (${quote?.status})`)
  check(quote?.grossCents === 17850, `Brutto = 17850 Cent (${quote?.grossCents})`)
  const after = await (await R.get(`${API}/quotes/${quote.id}`, { headers: auth() })).json()
  check(after.customerName === 'Familie Sanft', `Kunde aus Mangel abgeleitet (${after.customerName})`)
  const defectsAfter = await (await R.get(`${API}/defects`, { headers: auth() })).json()
  const stillOpen = defectsAfter.find((d) => d.id === defect.id && d.status === 'open')
  check(!stillOpen, 'Mangel nicht mehr „offen" (auf „angeboten" gewechselt)')
} catch (e) {
  console.error('FEHLER:', e.message); ok = false
} finally {
  await browser.close()
}
console.log(ok ? '\nANGEBOTE-E2E GRÜN' : '\nANGEBOTE-E2E ROT')
process.exit(ok ? 0 : 1)
