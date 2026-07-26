// Prüfbefund (Ausbaubedarf Nr. 6) — Rollen wirkten bisher NUR auf die Menü-Sichtbarkeit.
// Ein Techniker, der eine Büro-Route direkt aufrief, bekam die Seite gerendert und lief in
// einen API-403 — technische Fehlermeldung statt klarer Auskunft. Ebenso fehlte jede
// Auffangroute: ein Tippfehler in der URL zeigte eine leere Shell.
// Dieser Durchstich meldet sich ALS TECHNIKER an (nicht als Admin) und prüft beides.
import { createRequire } from 'module'

const nodeModules = process.env.WM_NODE_MODULES || '/opt/node22/lib/node_modules/'
const chromiumPath = process.env.WM_CHROMIUM || '/opt/pw-browsers/chromium'
const APP = process.env.APP_URL || 'http://localhost:5173'
const API = `${APP}/api/v1`
const require = createRequire(nodeModules.endsWith('/') ? nodeModules : nodeModules + '/')
const { chromium, request } = require('playwright')

let ok = true
const check = (c, m) => { console.log(`  ${c ? '✓' : '✗'} ${m}`); if (!c) ok = false }

// Direktaufruf per URL = harter Seitenladevorgang. Erst wenn das Netz ruhig ist, steht die
// angemeldete Shell (Sitzung aus IndexedDB, /me geladen) — vorher misst der Test den Anlauf.
// Routenwechsel client-seitig, wie beim Klick in der App. Bewusst KEIN harter Reload je
// Pruefung: der laedt die Shell samt Sitzungswiederherstellung jedes Mal neu und macht den
// Test langsam und wackelig. Geprueft wird der Routen-Waechter — und der haengt am selben
// <Routes>-Baum, unabhaengig davon, wie die Adresse zustande kam.
const wechselnZu = async (page, pfad) => {
  await page.evaluate((z) => {
    window.history.pushState({}, '', z)
    window.dispatchEvent(new PopStateEvent('popstate'))
  }, pfad)
}

const browser = await chromium.launch({ executablePath: chromiumPath, args: ['--no-sandbox'] })
const R = await request.newContext({ baseURL: APP })
const ctx = await browser.newContext({ baseURL: APP })
const stamp = Date.now()
const adminMail = `rollen-${stamp}@test.de`, adminPw = 'passwort-123456'
const techMail = `rollentech-${stamp}@test.de`, techPw = 'techniker-123456'

try {
  const token = (await (await R.post(`${API}/auth/register`,
    { data: { orgName: 'Rollen GmbH', email: adminMail, password: adminPw } })).json()).token
  await R.post(`${API}/users`, {
    headers: { Authorization: `Bearer ${token}`, 'Content-Type': 'application/json' },
    data: { email: techMail, displayName: 'Rollen Techniker', role: 'technician', password: techPw, weeklyCapacity: null },
  })

  const page = await ctx.newPage()
  page.on('pageerror', (e) => console.log('  [pageerror]', e.message))
  await page.goto(APP, { waitUntil: 'domcontentloaded' })
  await page.getByRole('button', { name: 'Anmelden' }).first().click()
  await page.locator('input[type=email]').fill(techMail)
  await page.locator('input[type=password]').fill(techPw)
  await page.locator('button[type=submit]').click()
  await page.waitForSelector('nav', { timeout: 30000 })
  check(true, 'Als Techniker angemeldet')

  // Büro-Route per DIREKTER URL — der Menüpunkt ist für Techniker gar nicht sichtbar.
  await wechselnZu(page, '/lager')
  await page.getByRole('heading', { name: 'Kein Zugriff auf diesen Bereich' }).waitFor({ timeout: 30000 })
  check(true, 'Route /lager zeigt fuer Techniker die Zugriffssperre statt der Seite')

  await wechselnZu(page, '/auswertungen')
  await page.getByRole('heading', { name: 'Kein Zugriff auf diesen Bereich' }).waitFor({ timeout: 30000 })
  check(true, 'Route /auswertungen ebenso gesperrt')

  // Erlaubter Bereich bleibt erreichbar — die Sperre darf die Feldarbeit nicht treffen.
  await wechselnZu(page, '/aufgaben')
  // Gezielt darauf warten, dass die Sperre VERSCHWINDET — ein blosses count() liefe sonst,
  // bevor React neu gerendert hat, und wuerde noch die vorige Seite messen.
  await page.getByRole('heading', { name: 'Kein Zugriff auf diesen Bereich' })
    .waitFor({ state: 'detached', timeout: 30000 })
  check(true, 'Aufgaben bleiben für Techniker offen (keine Übersperrung)')

  // Auffangroute.
  await wechselnZu(page, '/gibt-es-nicht')
  await page.getByRole('heading', { name: 'Diese Seite gibt es nicht' }).waitFor({ timeout: 30000 })
  check(true, 'Unbekannte URL zeigt die 404-Seite')
} catch (e) {
  ok = false
  console.log('FEHLER:', e.message)
} finally {
  await ctx.close(); await browser.close(); await R.dispose()
}

console.log(ok ? '\nROLLEN-ROUTEN-E2E GRÜN' : '\nROLLEN-ROUTEN-E2E ROT')
process.exit(ok ? 0 : 1)
