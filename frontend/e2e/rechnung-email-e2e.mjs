// A2 (ADR-0069) — Rechnung per E-Mail end-to-end im ECHTEN Browser gegen die ECHTE API.
// Kunde + Rechnung per API seeden; in der UI die Rechnung öffnen, „Per E-Mail senden",
// senden. Frisch registrierte Org ist im Testmodus ⇒ die Mail geht an die Betriebsadresse
// (= Registrierungs-E-Mail), nicht an den Kunden. Serverwahrheit steht in der Erfolgsmeldung.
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
const email = `mail-${Date.now()}@test.de`, password = 'passwort-123456'
let token = ''
const auth = () => ({ Authorization: `Bearer ${token}`, 'Content-Type': 'application/json' })

try {
  token = (await (await R.post(`${API}/auth/register`, { data: { orgName: 'Mail GmbH', email, password } })).json()).token
  const cust = await (await R.post(`${API}/customers`, { headers: auth(), data: {
    displayName: 'Kunde Käufer', email: 'kunde@test.de', phone: null, street: null,
    postalCode: '20095', city: 'HH', emailConsent: false, notes: null } })).json()
  const inv = await (await R.post(`${API}/invoices`, { headers: auth(), data: { customerId: cust.id } })).json()

  const page = await ctx.newPage()
  page.on('pageerror', (e) => console.log('  [pageerror]', e.message))
  await page.goto(APP, { waitUntil: 'domcontentloaded' })
  await page.getByRole('button', { name: 'Anmelden' }).first().click()
  await page.locator('input[type=email]').fill(email)
  await page.locator('input[type=password]').fill(password)
  await page.locator('button[type=submit]').click()
  await page.waitForSelector('nav', { timeout: 15000 })

  // Über die Liste zur (Entwurfs-)Rechnung navigieren (Sitzung bleibt erhalten).
  await page.getByRole('link', { name: 'Verkauf' }).first().click()      // Bereich Verkauf …
  await page.getByRole('link', { name: 'Rechnungen' }).first().click()   // … dann Tab „Rechnungen"
  await page.getByRole('link', { name: '(Entwurf)' }).first().click()
  await page.waitForURL(/\/rechnungen\/[0-9a-f-]+$/i, { timeout: 15000 })
  await page.getByRole('button', { name: 'Per E-Mail senden' }).click()

  // Empfänger ist mit der Kunden-E-Mail vorbelegt.
  const to = await page.locator('input[type=email]').inputValue()
  check(to === 'kunde@test.de', `Empfänger vorbelegt mit Kunden-E-Mail (${to})`)

  await page.getByRole('button', { name: 'Senden', exact: true }).click()
  await page.getByText('E-Mail versendet ✓').waitFor({ timeout: 15000 })
  const info = await page.getByText(/gesendet an die Betriebsadresse/).textContent()
  check(!!info && info.includes(email),
    `Testmodus-Umleitung an die Betriebsadresse (${email})`)
} catch (e) {
  console.error('FEHLER:', e.message); ok = false
} finally {
  await browser.close()
}
console.log(ok ? '\nRECHNUNG-EMAIL-E2E GRÜN' : '\nRECHNUNG-EMAIL-E2E ROT')
process.exit(ok ? 0 : 1)
