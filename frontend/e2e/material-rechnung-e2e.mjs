// D3b (ADR-0067) — Material auf Rechnung end-to-end im ECHTEN Browser.
// Artikel + Kunde per API seeden; in der UI eine freie Rechnung anlegen, „Material aus Lager"
// übernehmen, speichern, Rechnung stellen. Danach: Bestand ist um die Menge gesunken.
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
const email = `matrech-${Date.now()}@test.de`, password = 'passwort-123456'
let token = ''
const auth = () => ({ Authorization: `Bearer ${token}`, 'Content-Type': 'application/json' })

try {
  token = (await (await R.post(`${API}/auth/register`, { data: { orgName: 'Mat GmbH', email, password } })).json()).token
  await R.post(`${API}/customers`, { headers: auth(), data: { displayName: 'Kunde Käufer', email: null, phone: null, street: null, postalCode: '20095', city: 'HH', emailConsent: false, notes: null } })
  // Artikel mit Bestand 10 (Verkauf 5,00 €).
  const mat = await (await R.post(`${API}/materials`, { headers: auth(), data: { name: 'Schraube M6', unit: 'Stk', minStock: 0, purchasePriceCents: 200, salePriceCents: 500, active: true } })).json()
  await R.post(`${API}/materials/${mat.id}/movements`, { headers: auth(), data: { delta: 10, reason: 'purchase', note: null } })

  const page = await ctx.newPage()
  page.on('pageerror', (e) => console.log('  [pageerror]', e.message))
  await page.goto(APP, { waitUntil: 'domcontentloaded' })
  await page.getByRole('button', { name: 'Anmelden' }).first().click()
  await page.locator('input[type=email]').fill(email)
  await page.locator('input[type=password]').fill(password)
  await page.locator('button[type=submit]').click()
  await page.waitForSelector('nav', { timeout: 15000 })

  // Freie Rechnung anlegen.
  await page.getByRole('link', { name: 'Verkauf' }).first().click()      // Bereich Verkauf …
  await page.getByRole('link', { name: 'Rechnungen' }).first().click()   // … dann Tab „Rechnungen"
  await page.getByRole('button', { name: 'Freie Rechnung' }).click()
  await page.getByPlaceholder('Kunde suchen …').fill('Käufer')
  await page.getByRole('button', { name: 'Rechnung anlegen' }).click()
  await page.waitForURL(/\/rechnungen\/[0-9a-f-]+$/i, { timeout: 15000 })

  // Material übernehmen (Menge default 1), speichern, stellen.
  await page.getByRole('button', { name: '+ Material aus Lager' }).click()
  await page.getByPlaceholder('Artikel suchen …').fill('Schraube')
  await page.getByRole('button', { name: 'Übernehmen' }).first().click()
  await page.getByText('5,95', { exact: false }).first().waitFor({ timeout: 10000 })   // 5,00 + 19 % brutto
  check(true, 'Material als Position übernommen (brutto 5,95 €)')
  await page.getByRole('button', { name: 'Speichern' }).click()
  await page.getByText('Gespeichert ✓').waitFor({ timeout: 10000 })
  await page.getByRole('button', { name: 'Rechnung stellen' }).click()
  await page.getByRole('heading', { name: /Rechnung #\d+/ }).waitFor({ timeout: 10000 })

  // Serverwahrheit: Bestand 10 → 9, Abgang gebucht.
  const after = await (await R.get(`${API}/materials/${mat.id}`, { headers: auth() })).json()
  check(after.stock === 9, `Bestand nach Stellen 9 (${after.stock})`)
  check(after.movements.some((mv) => mv.delta === -1 && mv.reason === 'consumption'),
    'Lager-Abgang −1 (consumption) gebucht')
} catch (e) {
  console.error('FEHLER:', e.message); ok = false
} finally {
  await browser.close()
}
console.log(ok ? '\nMATERIAL-RECHNUNG-E2E GRÜN' : '\nMATERIAL-RECHNUNG-E2E ROT')
process.exit(ok ? 0 : 1)
