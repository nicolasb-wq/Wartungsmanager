// ADR-0076 — Wartungsvertrag end-to-end im ECHTEN Browser gegen die ECHTE API: Vertrag anlegen
// (Kunde suchen + wählen, Titel/Preis), aktivieren, „jetzt abrechnen" → daraus entsteht eine echte
// gestellte Rechnung. Prüft UI-Fluss + Serverwahrheit (Rechnung mit korrektem Bruttobetrag).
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
const ctx = await browser.newContext({ baseURL: APP })
const email = `vertrag-${Date.now()}@test.de`, password = 'passwort-123456'
let token = ''
const auth = () => ({ Authorization: `Bearer ${token}`, 'Content-Type': 'application/json' })

try {
  token = (await (await R.post(`${API}/auth/register`, { data: { orgName: 'Vertrag GmbH', email, password } })).json()).token
  await R.post(`${API}/customers`, { headers: auth(), data: {
    displayName: 'Vertragskunde', email: null, phone: null, street: null,
    postalCode: '20095', city: 'HH', emailConsent: false, notes: null } })

  const page = await ctx.newPage()
  page.on('pageerror', (e) => console.log('  [pageerror]', e.message))
  await page.goto(APP, { waitUntil: 'domcontentloaded' })
  await page.getByRole('button', { name: 'Anmelden' }).first().click()
  await page.locator('input[type=email]').fill(email)
  await page.locator('input[type=password]').fill(password)
  await page.locator('button[type=submit]').click()
  await page.waitForSelector('nav', { timeout: 15000 })

  // Verkauf → Verträge → anlegen.
  await page.getByRole('link', { name: 'Verkauf' }).first().click()
  await page.getByRole('link', { name: 'Verträge' }).first().click()
  await page.waitForURL(/\/vertraege$/i, { timeout: 15000 })
  await page.getByTestId('vertrag-anlegen').click()

  // Kunde suchen + wählen.
  await page.getByPlaceholder('Kunde suchen …').fill('Vertrag')
  await page.getByRole('button', { name: 'Vertragskunde' }).click()
  // Titel + Preis (Laufzeit bleibt Standard 1 Jahr).
  await page.getByTestId('vertrag-titel').fill('Wartung Heizung')
  await page.getByTestId('vertrag-preis').fill('300,00')
  await page.getByTestId('vertrag-speichern').click()

  // Detailseite des neuen Entwurfs.
  await page.waitForURL(/\/vertraege\/[0-9a-f-]+$/i, { timeout: 15000 })
  const contractId = page.url().split('/').pop()
  await page.getByTestId('vertrag-aktivieren').click()
  await page.getByTestId('vertrag-status').getByText('AKTIV', { exact: false }).waitFor({ timeout: 15000 })
  check(true, 'Vertrag aktiviert')

  await page.getByTestId('vertrag-abrechnen').click()
  await page.getByText('Rechnung erstellt ✓').waitFor({ timeout: 15000 })
  check(true, 'Jetzt abrechnen erzeugt eine Rechnung')

  // Serverwahrheit: aktiver Vertrag mit Nummer + eine gestellte Rechnung über 357,00 € brutto.
  const c = await (await R.get(`${API}/contracts/${contractId}`, { headers: auth() })).json()
  check(c.status === 'active' && c.number >= 1, `Vertrag aktiv mit Nummer (#${c.number})`)
  check(!!c.lastInvoicedOn, `Zuletzt abgerechnet gesetzt (${c.lastInvoicedOn})`)
  const inv = (await (await R.get(`${API}/invoices?page=1&pageSize=20`, { headers: auth() })).json()).items?.[0]
  check(inv?.status === 'issued' && inv?.grossCents === 35700,
    `Vertragsrechnung 357,00 € gestellt (${inv?.grossCents})`)

  // Vertrags-PDF (P5): Button lädt ein echtes, per Chromium gerendertes PDF.
  const pdf = await R.get(`${API}/contracts/${contractId}/pdf`, { headers: { Authorization: `Bearer ${token}` } })
  const head = (await pdf.body()).subarray(0, 4).toString('ascii')
  check(pdf.ok() && pdf.headers()['content-type']?.includes('application/pdf') && head === '%PDF',
    `Vertrags-PDF gerendert (${head})`)

  // Wiederkehrender Umsatz (P6): jährlich 300 € ⇒ ARR 30.000 ct, MRR 2.500 ct.
  const sum = await (await R.get(`${API}/contracts/summary`, { headers: auth() })).json()
  check(sum.activeCount === 1 && sum.arrCents === 30000 && sum.mrrCents === 2500,
    `MRR/ARR aus aktivem Vertrag (ARR ${sum.arrCents}, MRR ${sum.mrrCents})`)

  // Anlagen-Abdeckung (P7): Objekt + Anlage anlegen, dem Vertrag zuordnen, Plan erzeugen.
  const custId = (await (await R.get(`${API}/contracts/${contractId}`, { headers: auth() })).json()).customerId
  const prop = await (await R.post(`${API}/customers/${custId}/properties`, {
    headers: auth(), data: { label: 'Haupthaus', street: null, postalCode: '20095', city: 'HH', accessNotes: null },
  })).json()
  const asset = await (await R.post(`${API}/properties/${prop.id}/assets`, {
    headers: auth(), data: { roomId: null, categoryId: null, label: 'Gastherme', manufacturer: null, model: null, serialNumber: null, installedOn: null },
  })).json()
  await R.put(`${API}/contracts/${contractId}/assets`, { headers: auth(), data: { assetIds: [asset.id] } })
  const cover = await (await R.get(`${API}/contracts/${contractId}/assets`, { headers: auth() })).json()
  check(cover.length === 1 && cover[0].inContract === true, `Anlage dem Vertrag zugeordnet`)
  const gen = await (await R.post(`${API}/contracts/${contractId}/assets/plans`, { headers: auth(), data: {} })).json()
  check(gen.created === 1, `Wartungsplan aus Vertrag erzeugt (${gen.created})`)

  // Vertragsrabatt (P8): 300 € mit 10 % ⇒ effektiv 270 € (270,00 ct = 27000).
  const rab = await (await R.post(`${API}/contracts`, { headers: auth(), data: {
    customerId: custId, title: 'Rabattvertrag', termMonths: 12, priceCents: 30000, discountPercent: 10,
    billingInterval: 'yearly', autoRenew: false, renewTermMonths: null, noticePeriodDays: 90 } })).json()
  check(rab.discountPercent === 10 && rab.effectivePriceCents === 27000,
    `Vertragsrabatt effektiv 270 € (${rab.effectivePriceCents})`)

  // Preisgleitklausel (P10): +3 % je Verlängerung wird gespeichert.
  const idx = await (await R.post(`${API}/contracts`, { headers: auth(), data: {
    customerId: custId, title: 'Indexvertrag', termMonths: 12, priceCents: 30000, discountPercent: 0,
    priceIndexPercent: 3, billingInterval: 'yearly', autoRenew: true, renewTermMonths: 12, noticePeriodDays: 90 } })).json()
  check(idx.priceIndexPercent === 3, `Preisgleitklausel +3 % gespeichert (${idx.priceIndexPercent})`)
} catch (e) {
  console.error('FEHLER:', e.message); ok = false
} finally {
  await browser.close()
}
console.log(ok ? '\nVERTRAG-E2E GRÜN' : '\nVERTRAG-E2E ROT')
process.exit(ok ? 0 : 1)
