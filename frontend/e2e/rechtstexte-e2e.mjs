// A3 (ADR-0068) — Rechtstexte end-to-end im ECHTEN Browser gegen die ECHTE API.
// Admin hinterlegt Betriebsangaben, öffnet Einstellungen → Rechtstexte, fügt die
// Impressum-Vorlage ein (vorbefüllt aus den Betriebsangaben) und speichert. Danach:
// Serverwahrheit über GET /org/legal (Vorlage + Betriebsdaten übernommen).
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
const email = `recht-${Date.now()}@test.de`, password = 'passwort-123456'
let token = ''
const auth = () => ({ Authorization: `Bearer ${token}`, 'Content-Type': 'application/json' })

try {
  token = (await (await R.post(`${API}/auth/register`, { data: { orgName: 'Recht GmbH', email, password } })).json()).token
  // Betriebsangaben setzen — die Impressum-Vorlage befüllt sich daraus.
  await R.put(`${API}/org/company`, { headers: auth(), data: {
    street: 'Handwerkerweg 5', postalCode: '20095', city: 'Hamburg',
    phone: '040 1234567', email: 'info@recht.de', vatId: 'DE123456789',
    taxNumber: null, iban: null, bic: null, bankName: null, defaultPaymentTermDays: 14,
  } })

  const page = await ctx.newPage()
  page.on('pageerror', (e) => console.log('  [pageerror]', e.message))
  await page.goto(APP, { waitUntil: 'domcontentloaded' })
  await page.getByRole('button', { name: 'Anmelden' }).first().click()
  await page.locator('input[type=email]').fill(email)
  await page.locator('input[type=password]').fill(password)
  await page.locator('button[type=submit]').click()
  await page.waitForSelector('nav', { timeout: 15000 })

  // Einstellungen → Rechtstexte-Karte.
  await page.getByRole('link', { name: 'Einstellungen' }).first().click()
  const card = page.locator('div.rounded-lg', { has: page.getByRole('heading', { name: 'Rechtstexte' }) }).first()
  await card.waitFor({ timeout: 15000 })

  // Impressum-Vorlage einfügen (erster „Vorlage einfügen"-Knopf in der Karte).
  await card.getByRole('button', { name: 'Vorlage einfügen' }).first().click()
  const impressum = card.locator('#legal-impressum')
  await impressum.waitFor({ timeout: 10000 })
  const eingefuegt = await impressum.inputValue()
  check(eingefuegt.includes('Recht GmbH') && eingefuegt.includes('Handwerkerweg 5'),
    'Vorlage übernimmt Betriebsangaben (Firmenname + Anschrift)')

  await card.getByRole('button', { name: 'Speichern' }).click()
  await card.getByText('Gespeichert ✓').waitFor({ timeout: 10000 })

  // Serverwahrheit: GET /org/legal enthält die gespeicherte Vorlage.
  const saved = await (await R.get(`${API}/org/legal`, { headers: auth() })).json()
  check(typeof saved.impressum === 'string' && saved.impressum.includes('§ 5 DDG'),
    'Impressum serverseitig gespeichert (§ 5 DDG)')
  check(saved.impressum.includes('20095 Hamburg'), 'Anschrift im gespeicherten Impressum (20095 Hamburg)')
  check(saved.agb === null, 'AGB leer gelassen ⇒ null')
} catch (e) {
  console.error('FEHLER:', e.message); ok = false
} finally {
  await browser.close()
}
console.log(ok ? '\nRECHTSTEXTE-E2E GRÜN' : '\nRECHTSTEXTE-E2E ROT')
process.exit(ok ? 0 : 1)
