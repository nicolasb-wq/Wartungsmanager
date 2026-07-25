// D4 (ADR-0065) — Auswertungen end-to-end im ECHTEN Browser gegen die ECHTE API.
// Seedet über die API eine bezahlte Rechnung, öffnet die Auswertungs-Seite und prüft,
// dass der Jahresumsatz (119,00 €) und die Kacheln erscheinen.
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
const email = `auswertung-${Date.now()}@test.de`, password = 'passwort-123456'
let token = ''
const auth = () => ({ Authorization: `Bearer ${token}`, 'Content-Type': 'application/json' })

try {
  token = (await (await R.post(`${API}/auth/register`, { data: { orgName: 'Zahlen GmbH', email, password } })).json()).token
  const cust = await (await R.post(`${API}/customers`, { headers: auth(), data: { displayName: 'Kunde', email: null, phone: null, street: null, postalCode: '20095', city: 'HH', emailConsent: false, notes: null } })).json()
  // Freie Rechnung → Position 100,00 € → stellen → bezahlen (Umsatz 119,00 € brutto).
  const inv = await (await R.post(`${API}/invoices`, { headers: auth(), data: { customerId: cust.id } })).json()
  await R.put(`${API}/invoices/${inv.id}`, { headers: auth(), data: { lines: [{ description: 'Leistung', quantity: 1, unitPriceCents: 10000 }] } })
  await R.post(`${API}/invoices/${inv.id}/status`, { headers: auth(), data: { status: 'issued' } })
  // Umsatz = Zahlungseingang (ADR-0071): volle Zahlung buchen ⇒ Rechnung automatisch bezahlt.
  await R.post(`${API}/invoices/${inv.id}/payments`, { headers: auth(), data: { amountCents: 11900 } })

  const year = new Date().getFullYear()
  const report = await (await R.get(`${API}/reports/yearly?year=${year}`, { headers: auth() })).json()
  check(report.revenuePaidCents === 11900, `API-Umsatz 11900 Cent (${report.revenuePaidCents})`)

  // UI: anmelden, Auswertungen öffnen.
  const page = await ctx.newPage()
  page.on('pageerror', (e) => console.log('  [pageerror]', e.message))
  await page.goto(APP, { waitUntil: 'domcontentloaded' })
  await page.getByRole('button', { name: 'Anmelden' }).first().click()
  await page.locator('input[type=email]').fill(email)
  await page.locator('input[type=password]').fill(password)
  await page.locator('button[type=submit]').click()
  await page.waitForSelector('nav', { timeout: 15000 })
  await page.getByRole('link', { name: 'Auswertungen' }).first().click()

  await page.getByRole('heading', { name: 'Auswertungen' }).waitFor({ timeout: 15000 })
  await page.getByText('Umsatz (bezahlt)').first().waitFor({ timeout: 10000 })
  await page.getByText('119,00', { exact: false }).first().waitFor({ timeout: 10000 })
  check(true, 'Auswertungs-Seite zeigt Jahresumsatz 119,00 €')
  // Kacheln „Offene Posten" und „Offene Mängel" sind da.
  check(await page.getByText('Offene Posten').count() > 0, 'Kachel „Offene Posten" vorhanden')
  check(await page.getByText('Offene Mängel').count() > 0, 'Kachel „Offene Mängel" vorhanden')

  // Buchhaltungs-Export: CSV des laufenden Jahres herunterladen und Inhalt prüfen.
  const [csv] = await Promise.all([
    page.waitForEvent('download', { timeout: 30000 }),
    page.getByTestId('rechnungen-export-csv').click(),
  ])
  const { readFileSync } = await import('node:fs')
  const csvText = readFileSync(await csv.path(), 'utf8')
  check(csvText.includes('Rechnungsnr.') && csvText.includes('Kunde') && csvText.includes('119,00')
    && csvText.includes('Bezahlt'), 'CSV-Export enthält Kopf, Kunde, Betrag und Status')

  // Jahr zurückblättern ⇒ kein Umsatz im Vorjahr.
  await page.getByRole('button', { name: 'Vorjahr' }).click()
  await page.getByText('noch kein bezahlter Umsatz', { exact: false }).first().waitFor({ timeout: 10000 })
  check(true, 'Vorjahr zeigt keinen Umsatz (Jahr umschaltbar)')
} catch (e) {
  console.error('FEHLER:', e.message); ok = false
} finally {
  await browser.close()
}
console.log(ok ? '\nAUSWERTUNG-E2E GRÜN' : '\nAUSWERTUNG-E2E ROT')
process.exit(ok ? 0 : 1)
