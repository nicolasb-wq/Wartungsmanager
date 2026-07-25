// D2 (ADR-0063) — Rechnungen end-to-end im ECHTEN Browser gegen die ECHTE API.
// Beweist den Weg: angenommenes Angebot → „Rechnung erstellen" (Positionen übernommen)
// → Detailseite → „Rechnung stellen" (fortlaufende Nummer + Fälligkeit) → „Als bezahlt
// markieren". Danach die Serverwahrheit prüfen (Status/Nummer/Datumsangaben/Summe).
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
const email = `rechnung-${Date.now()}@test.de`, password = 'passwort-123456'
let token = ''
const auth = () => ({ Authorization: `Bearer ${token}`, 'Content-Type': 'application/json' })

try {
  // Seed: Betrieb → Kunde → Objekt → Anlage → Plan → Task → Protokoll → Mangel → abschließen.
  token = (await (await R.post(`${API}/auth/register`, { data: { orgName: 'Rechnung GmbH', email, password } })).json()).token
  const cust = await (await R.post(`${API}/customers`, { headers: auth(), data: { displayName: 'Familie Zahler', email: null, phone: null, street: 'Zahlweg 3', postalCode: '20095', city: 'HH', emailConsent: false, notes: null } })).json()
  const prop = await (await R.post(`${API}/customers/${cust.id}/properties`, { headers: auth(), data: { customerId: cust.id, label: 'Objekt', street: null, postalCode: null, city: null, accessNotes: null } })).json()
  const cats = await (await R.get(`${API}/asset-categories`, { headers: auth() })).json()
  const asset = await (await R.post(`${API}/properties/${prop.id}/assets`, { headers: auth(), data: { propertyId: prop.id, roomId: null, categoryId: cats.find((c) => c.name.startsWith('Gastherme')).id, label: 'Gastherme', manufacturer: null, model: null, serialNumber: null, installedOn: null } })).json()
  const last = new Date(); last.setMonth(last.getMonth() - 13)
  await R.put(`${API}/assets/${asset.id}/plan`, { headers: auth(), data: { assetId: asset.id, intervalMonths: 12, preferredMonth: null, isActive: true, lastCompletedOn: last.toISOString().slice(0, 10) } })
  const task = (await (await R.get(`${API}/tasks`, { headers: auth() })).json()).find((t) => t.assetLabel === 'Gastherme')
  const cpid = crypto.randomUUID()
  const proto = await (await R.post(`${API}/tasks/${task.id}/protocol`, { headers: { ...auth(), 'Idempotency-Key': cpid }, data: { clientProtocolId: cpid } })).json()
  await R.patch(`${API}/protocols/${proto.id}/items/${proto.items[0].id}`, { headers: auth(), data: {
    result: 'defect', defect: { description: 'Pumpe erneuern', severity: 'high', repairRecommended: true },
  } })
  const today = new Date().toISOString().slice(0, 10)
  await R.post(`${API}/protocols/${proto.id}/complete`, { headers: auth(), data: { signerName: null, signatureDataUrl: null, customerAbsent: true, completedOn: today } })

  // Angebot aus Mangel, Preis setzen, gesendet → angenommen (per API).
  const defect = (await (await R.get(`${API}/defects`, { headers: auth() })).json()).find((d) => d.customerName === 'Familie Zahler')
  const quote = await (await R.post(`${API}/quotes`, { headers: auth(), data: { defectIds: [defect.id] } })).json()
  await R.put(`${API}/quotes/${quote.id}`, { headers: auth(), data: { lines: [{ description: 'Pumpe + Einbau', quantity: 1, unitPriceCents: 40000 }] } })
  await R.post(`${API}/quotes/${quote.id}/status`, { headers: auth(), data: { status: 'sent' } })
  await R.post(`${API}/quotes/${quote.id}/status`, { headers: auth(), data: { status: 'accepted' } })

  // UI: anmelden, zum angenommenen Angebot, „Rechnung erstellen".
  const page = await ctx.newPage()
  page.on('pageerror', (e) => console.log('  [pageerror]', e.message))
  await page.goto(APP, { waitUntil: 'domcontentloaded' })
  await page.getByRole('button', { name: 'Anmelden' }).first().click()
  await page.locator('input[type=email]').fill(email)
  await page.locator('input[type=password]').fill(password)
  await page.locator('button[type=submit]').click()
  await page.waitForSelector('nav', { timeout: 15000 })
  await page.evaluate((id) => { window.history.pushState({}, '', `/angebote/${id}`); window.dispatchEvent(new PopStateEvent('popstate')) }, quote.id)
  await page.getByRole('button', { name: 'Rechnung erstellen' }).click()

  // Detailseite der Rechnung (Entwurf, Positionen übernommen).
  await page.waitForURL(/\/rechnungen\/[0-9a-f-]+$/i, { timeout: 15000 })
  await page.getByRole('heading', { name: /Rechnung \(Entwurf\)/ }).waitFor({ timeout: 15000 })
  await page.getByText('476,00').first().waitFor({ timeout: 10000 })   // 400,00 + 19 % = 476,00 € brutto
  check(true, 'Rechnung (Entwurf) mit übernommenen Positionen (brutto 476,00 €)')

  // Stellen ⇒ Nummer + Fälligkeit; dann als bezahlt markieren.
  await page.getByRole('button', { name: 'Rechnung stellen' }).click()
  await page.getByRole('heading', { name: /Rechnung #\d+/ }).waitFor({ timeout: 10000 })
  check(true, 'Nach „Rechnung stellen" trägt sie eine Nummer')
  // D2b — PDF der gestellten Rechnung herunterladen (echtes Chromium-Rendering).
  const [pdf] = await Promise.all([
    page.waitForEvent('download', { timeout: 90000 }),
    page.getByRole('button', { name: 'PDF herunterladen' }).click(),
  ])
  const { readFileSync } = await import('node:fs')
  const pdfBytes = readFileSync(await pdf.path())
  check(pdfBytes.subarray(0, 5).toString('ascii') === '%PDF-' && pdfBytes.length > 1000,
    `Rechnungs-PDF geladen (${pdfBytes.length} Bytes)`)

  // Als bezahlt markieren läuft jetzt über die Zahlungs-Sektion: offenen Betrag buchen ⇒ „bezahlt".
  await page.getByRole('button', { name: 'Offenen Betrag' }).click()
  await page.getByTestId('zahlung-buchen').click()
  await page.getByText('Vollständig bezahlt ✓').waitFor({ timeout: 10000 })

  // Serverwahrheit.
  const list = await (await R.get(`${API}/invoices?page=1&pageSize=20`, { headers: auth() })).json()
  const inv = list.items?.[0]
  check(inv?.status === 'paid', `Rechnung-Status „bezahlt" (${inv?.status})`)
  check(inv?.number >= 1, `Fortlaufende Nummer (#${inv?.number})`)
  check(inv?.grossCents === 47600, `Brutto 47600 Cent (${inv?.grossCents})`)
  const full = await (await R.get(`${API}/invoices/${inv.id}`, { headers: auth() })).json()
  check(!!full.issuedOn && !!full.dueOn && !!full.paidOn,
    `Datumsangaben gesetzt (Rechnung ${full.issuedOn}, fällig ${full.dueOn}, bezahlt ${full.paidOn})`)
  check(full.customerName === 'Familie Zahler', `Kunde übernommen (${full.customerName})`)
} catch (e) {
  console.error('FEHLER:', e.message); ok = false
} finally {
  await browser.close()
}
console.log(ok ? '\nRECHNUNG-E2E GRÜN' : '\nRECHNUNG-E2E ROT')
process.exit(ok ? 0 : 1)
