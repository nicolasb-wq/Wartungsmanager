// Z-25 — Konto- und Betriebslöschung im ECHTEN Browser gegen die ECHTE API.
//
// Warum dieser Test existiert: Apple (Review Guideline 5.1.1(v)) und Google (User Data
// policy) verlangen beide, dass eine App mit Kontoerstellung die Löschung IN DER APP
// anbietet. „Deaktivieren" genügt ausdrücklich nicht. Ein Prüfer bei Apple oder Google
// macht genau das, was hier steht: Einstellungen öffnen, den Löschweg suchen, ihn gehen.
// Wenn dieser Test grün ist, existiert der Weg wirklich — nicht nur der Endpunkt.
//
// Geprüft wird zusätzlich die Hürde: eine falsche Eingabe darf NICHTS auslösen.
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
const email = `loeschen-${Date.now()}@test.de`, password = 'passwort-123456'
const ORG = `Löschbetrieb ${Date.now()}`

try {
  // 1) Betrieb registrieren (das erste Konto ist Admin — nur der darf löschen).
  const reg = await R.post(`${API}/auth/register`, { data: { orgName: ORG, email, password } })
  check(reg.ok(), `Betrieb „${ORG}" registriert`)

  const page = await ctx.newPage()
  await page.goto(APP, { waitUntil: 'domcontentloaded' })
  await page.getByRole('button', { name: 'Anmelden' }).first().click()
  await page.locator('input[type=email]').fill(email)
  await page.locator('input[type=password]').fill(password)
  await page.locator('button[type=submit]').click()
  await page.waitForSelector('nav', { timeout: 15000 })

  // 2) Einstellungen öffnen — genau der Weg, den ein Store-Prüfer geht.
  await page.evaluate(() => {
    window.history.pushState({}, '', '/einstellungen')
    window.dispatchEvent(new PopStateEvent('popstate'))
  })
  await page.getByTestId('loeschung-oeffnen').waitFor({ timeout: 15000 })
  check(true, 'Löschweg in den Einstellungen auffindbar')

  await page.getByTestId('loeschung-oeffnen').click()

  // 3) Falscher Name ⇒ der Knopf bleibt gesperrt. Kein Ja/Nein-Klick, echte Hürde.
  await page.getByTestId('loeschung-name').fill('irgendwas')
  const gesperrt = await page.getByTestId('loeschung-bestaetigen').isDisabled()
  check(gesperrt, 'Falscher Betriebsname ⇒ Bestätigen bleibt gesperrt')

  // 4) Richtiger Name ⇒ Antrag, Frist sichtbar.
  await page.getByTestId('loeschung-name').fill(ORG)
  await page.getByTestId('loeschung-bestaetigen').click()
  await page.getByTestId('loeschung-laeuft').waitFor({ timeout: 15000 })
  const text = (await page.getByTestId('loeschung-laeuft').textContent()) ?? ''
  check(/wirksam am \d{2}\.\d{2}\.\d{4}/.test(text), `Frist wird genannt (${text.slice(0, 60).trim()}…)`)

  // Serverwahrheit statt Bildschirm-Glaube: steht der Antrag wirklich in der Datenbank?
  const token = (await reg.json()).token
  const auth = { Authorization: `Bearer ${token}` }
  const stand = await (await R.get(`${API}/org/deletion`, { headers: auth })).json()
  check(stand.pending === true && !!stand.effectiveOn, 'Server bestätigt den Löschantrag')

  // 5) Widerruf innerhalb der Frist — der Weg zurück muss genauso funktionieren.
  await page.getByTestId('loeschung-widerrufen').click()
  await page.getByTestId('loeschung-oeffnen').waitFor({ timeout: 15000 })
  const nachher = await (await R.get(`${API}/org/deletion`, { headers: auth })).json()
  check(nachher.pending === false, 'Widerruf wirkt auch auf dem Server')
} catch (e) {
  console.error('FEHLER:', e.message); ok = false
} finally {
  await browser.close()
}
console.log(ok ? '\nKONTO-LOESCHEN-E2E GRÜN' : '\nKONTO-LOESCHEN-E2E ROT')
process.exit(ok ? 0 : 1)
