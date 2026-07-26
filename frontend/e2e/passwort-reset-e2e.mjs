// Prüfbefund P-05/P-14 — Passwort-Reset end-to-end im ECHTEN Browser gegen die ECHTE API.
// Der Endpunkt POST /users/{id}/password existierte samt API-Methode, hatte aber KEINE
// Oberfläche: ein vergessenes Passwort war über die App nicht zurückzusetzen.
// Ablauf: Admin legt einen Techniker an, öffnet Einstellungen → Benutzer → „Zurücksetzen",
// vergibt ein neues Passwort. Danach die Serverwahrheit: altes Passwort 401, neues 200.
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
const stamp = Date.now()
const email = `pwreset-${stamp}@test.de`, password = 'passwort-123456'
const techEmail = `pwtech-${stamp}@test.de`
const techAlt = 'techniker-123456', techNeu = 'ganz-neues-passwort-99'
let token = ''
const auth = () => ({ Authorization: `Bearer ${token}`, 'Content-Type': 'application/json' })

try {
  token = (await (await R.post(`${API}/auth/register`, { data: { orgName: 'Reset GmbH', email, password } })).json()).token
  await R.post(`${API}/users`, {
    headers: auth(),
    data: { email: techEmail, displayName: 'Reset Techniker', role: 'technician', password: techAlt, weeklyCapacity: null },
  })

  const page = await ctx.newPage()
  page.on('pageerror', (e) => console.log('  [pageerror]', e.message))
  await page.goto(APP, { waitUntil: 'domcontentloaded' })
  await page.getByRole('button', { name: 'Anmelden' }).first().click()
  await page.locator('input[type=email]').fill(email)
  await page.locator('input[type=password]').fill(password)
  await page.locator('button[type=submit]').click()
  await page.waitForSelector('nav', { timeout: 15000 })

  // Einstellungen → Benutzer → Passwort zurücksetzen.
  await page.getByRole('link', { name: 'Einstellungen' }).first().click()
  const resetKnopf = page.getByRole('button', { name: 'Passwort von Reset Techniker zurücksetzen' })
  await resetKnopf.waitFor({ timeout: 15000 })
  check(true, 'Reset-Knopf in der Benutzerliste vorhanden')
  await resetKnopf.click()

  const feld = page.getByLabel('Neues Passwort für Reset Techniker')
  await feld.waitFor({ timeout: 10000 })

  // Zu kurzes Passwort ⇒ Knopf bleibt gesperrt (Client-Schranke vor dem Serveraufruf).
  await feld.fill('kurz')
  const speichern = page.getByRole('button', { name: 'Passwort setzen' })
  check(await speichern.isDisabled(), 'Zu kurzes Passwort: Speichern bleibt gesperrt')

  await feld.fill(techNeu)
  check(await speichern.isEnabled(), 'Ab 10 Zeichen ist Speichern freigegeben')
  await speichern.click()
  await page.getByText('Passwort gesetzt.', { exact: false }).waitFor({ timeout: 15000 })
  check(true, 'Bestätigung erscheint in der Oberfläche')

  // Serverwahrheit: altes Passwort tot, neues gültig.
  const alt = await R.post(`${API}/auth/login`, { data: { email: techEmail, password: techAlt } })
  check(alt.status() === 401, `Altes Passwort abgelehnt (${alt.status()})`)
  const neu = await R.post(`${API}/auth/login`, { data: { email: techEmail, password: techNeu } })
  check(neu.status() === 200, `Neues Passwort gültig (${neu.status()})`)
} catch (e) {
  ok = false
  console.log('FEHLER:', e.message)
} finally {
  await ctx.close(); await browser.close(); await R.dispose()
}

console.log(ok ? '\nPASSWORT-RESET-E2E GRÜN' : '\nPASSWORT-RESET-E2E ROT')
process.exit(ok ? 0 : 1)
