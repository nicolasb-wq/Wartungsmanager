// D3 (ADR-0066) — Lager end-to-end im ECHTEN Browser gegen die ECHTE API.
// Artikel anlegen (Mindestbestand 5 → „nachbestellen"), Zugang buchen (Bestand 10 →
// Warnung weg). Serverwahrheit über die API prüfen.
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
const email = `lager-${Date.now()}@test.de`, password = 'passwort-123456'
let token = ''
const auth = () => ({ Authorization: `Bearer ${token}`, 'Content-Type': 'application/json' })

try {
  token = (await (await R.post(`${API}/auth/register`, { data: { orgName: 'Lager GmbH', email, password } })).json()).token

  const page = await ctx.newPage()
  page.on('pageerror', (e) => console.log('  [pageerror]', e.message))
  await page.goto(APP, { waitUntil: 'domcontentloaded' })
  await page.getByRole('button', { name: 'Anmelden' }).first().click()
  await page.locator('input[type=email]').fill(email)
  await page.locator('input[type=password]').fill(password)
  await page.locator('button[type=submit]').click()
  await page.waitForSelector('nav', { timeout: 15000 })

  // Lager öffnen, Artikel anlegen (Mindestbestand 5).
  await page.getByRole('link', { name: 'Lager' }).first().click()
  // Z-30: über die testid statt über die Beschriftung. `getByRole(name)` sucht per
  // TEILSTRING — „Artikel anlegen" hätte auch den Leerzustands-Knopf „Ersten Artikel
  // anlegen" getroffen, und ob der gerade da ist, hängt am Ladezeitpunkt.
  await page.getByTestId('lager-artikel-anlegen').click()
  await page.getByLabel('Name *').fill('Dichtung')
  await page.getByLabel('Mindestbestand').fill('5')
  await page.getByLabel('Verkaufspreis (netto)').fill('2,50')
  await page.getByRole('button', { name: 'Anlegen', exact: true }).click()

  // Liste zeigt den Artikel mit „nachbestellen" (Bestand 0 < 5).
  await page.getByRole('link', { name: 'Dichtung' }).waitFor({ timeout: 15000 })
  check(await page.getByText('nachbestellen').count() > 0, 'Neuer Artikel steht auf „nachbestellen" (Bestand 0 < 5)')

  // Ins Detail, Zugang 10 buchen.
  await page.getByRole('link', { name: 'Dichtung' }).click()
  await page.getByRole('heading', { name: 'Dichtung' }).waitFor({ timeout: 15000 })
  await page.getByLabel(/Menge/).fill('10')
  await page.getByRole('button', { name: 'Buchen' }).click()
  await page.getByText('10 Stk', { exact: false }).first().waitFor({ timeout: 10000 })
  check(true, 'Zugang gebucht — Bestand 10 Stk')

  // Serverwahrheit.
  const list = await (await R.get(`${API}/materials`, { headers: auth() })).json()
  const art = list.find((m) => m.name === 'Dichtung')
  check(art?.stock === 10, `API-Bestand 10 (${art?.stock})`)
  check(art?.isLow === false, 'Nicht mehr unter Mindestbestand')
  check(art?.salePriceCents === 250, `Verkaufspreis 250 Cent (${art?.salePriceCents})`)
  const detail = await (await R.get(`${API}/materials/${art.id}`, { headers: auth() })).json()
  check(detail.movements.length === 1 && detail.movements[0].delta === 10, 'Bewegungshistorie: 1 Zugang +10')
} catch (e) {
  console.error('FEHLER:', e.message); ok = false
} finally {
  await browser.close()
}
console.log(ok ? '\nLAGER-E2E GRÜN' : '\nLAGER-E2E ROT')
process.exit(ok ? 0 : 1)
