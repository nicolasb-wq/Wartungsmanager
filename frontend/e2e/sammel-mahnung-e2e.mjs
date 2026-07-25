// Sammel-Mahnung (ADR-0075) — von den Offenen Posten aus alle überfälligen Rechnungen auf einmal
// mahnen. Eine überfällige Rechnung seeden (Fälligkeit per DB rückdatieren), einloggen, Offene Posten
// öffnen, „Überfällige mahnen" klicken (Bestätigung annehmen), Ergebnis-Banner prüfen. Frisch
// registrierte Org ist im Testmodus ⇒ die Mahnung geht an die Betriebsadresse.
import { createRequire } from 'module'
import { execSync } from 'child_process'

const nodeModules = process.env.WM_NODE_MODULES || '/opt/node22/lib/node_modules/'
const chromiumPath = process.env.WM_CHROMIUM || '/opt/pw-browsers/chromium'
const APP = process.env.APP_URL || 'http://localhost:5173'
const API = `${APP}/api/v1`
const require = createRequire(nodeModules.endsWith('/') ? nodeModules : nodeModules + '/')
const { chromium, request } = require('playwright')

const PGHOST = process.env.PGHOST || 'localhost'
const PGPORT = process.env.PGPORT || '5432'
const PGUSER = process.env.PGUSER || 'postgres'
const PGPASSWORD = process.env.PGPASSWORD || 'postgres'
const backdate = (invoiceId, days) => execSync(
  `psql -h ${PGHOST} -p ${PGPORT} -U ${PGUSER} -d wartungsmanager -tAc ` +
  `"UPDATE invoice SET due_on = current_date - ${days} WHERE id = '${invoiceId}'"`,
  { env: { ...process.env, PGPASSWORD }, stdio: 'pipe' })

let ok = true
const check = (c, m) => { console.log(`  ${c ? '✓' : '✗'} ${m}`); if (!c) ok = false }

const browser = await chromium.launch({ executablePath: chromiumPath, args: ['--no-sandbox'] })
const R = await request.newContext({ baseURL: APP })
const ctx = await browser.newContext({ baseURL: APP })
const email = `sammel-${Date.now()}@test.de`, password = 'passwort-123456'
let token = ''
const auth = () => ({ Authorization: `Bearer ${token}`, 'Content-Type': 'application/json' })

try {
  token = (await (await R.post(`${API}/auth/register`, { data: { orgName: 'Sammel GmbH', email, password } })).json()).token
  const cust = await (await R.post(`${API}/customers`, { headers: auth(), data: {
    displayName: 'Kunde Käufer', email: 'kunde@test.de', phone: null, street: null,
    postalCode: '20095', city: 'HH', emailConsent: false, notes: null } })).json()
  const inv = await (await R.post(`${API}/invoices`, { headers: auth(), data: { customerId: cust.id } })).json()
  await R.put(`${API}/invoices/${inv.id}`, { headers: auth(), data: {
    title: 'Reparatur', lines: [{ description: 'Arbeit', quantity: 1, unitPriceCents: 40000 }] } })
  await R.post(`${API}/invoices/${inv.id}/status`, { headers: auth(), data: { status: 'issued' } })
  backdate(inv.id, 8)

  const page = await ctx.newPage()
  page.on('pageerror', (e) => console.log('  [pageerror]', e.message))
  page.on('dialog', (d) => d.accept())   // window.confirm annehmen
  await page.goto(APP, { waitUntil: 'domcontentloaded' })
  await page.getByRole('button', { name: 'Anmelden' }).first().click()
  await page.locator('input[type=email]').fill(email)
  await page.locator('input[type=password]').fill(password)
  await page.locator('button[type=submit]').click()
  await page.waitForSelector('nav', { timeout: 15000 })

  await page.getByRole('link', { name: 'Verkauf' }).first().click()
  await page.getByRole('link', { name: 'Offene Posten' }).first().click()
  await page.waitForURL(/\/offene-posten$/i, { timeout: 15000 })

  const knopf = page.getByTestId('sammel-mahnung')
  await knopf.waitFor({ timeout: 15000 })
  check((await knopf.textContent())?.includes('(1)') === true, 'Knopf zeigt die Anzahl überfälliger Rechnungen (1)')
  await knopf.click()

  const banner = page.getByTestId('sammel-mahnung-ergebnis')
  await banner.waitFor({ timeout: 15000 })
  const text = await banner.textContent()
  check(!!text && text.includes('1 von 1 verschickt') && text.includes('Testmodus'),
    `Ergebnis-Banner der Sammel-Mahnung (${text?.replace(/\s+/g, ' ').trim()})`)

  // Serverwahrheit: die Rechnung ist jetzt gemahnt (Stufe 1).
  const full = await (await R.get(`${API}/invoices/${inv.id}`, { headers: auth() })).json()
  check(full.reminderLevel === 1, `Rechnung nach Sammel-Mahnung auf Stufe 1 (${full.reminderLevel})`)
} catch (e) {
  console.error('FEHLER:', e.message); ok = false
} finally {
  await browser.close()
}
console.log(ok ? '\nSAMMEL-MAHNUNG-E2E GRÜN' : '\nSAMMEL-MAHNUNG-E2E ROT')
process.exit(ok ? 0 : 1)
