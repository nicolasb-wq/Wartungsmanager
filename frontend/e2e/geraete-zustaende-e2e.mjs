// ZWEITPRÜFUNG Etappe 2 — Gerätecheck (beide Ausrichtungen, Touch-Ziele) und die vier Zustände
// datenladender Ansichten.
//
// Warum eine EIGENE Datei neben responsive-e2e: dort werden drei Viewports im HOCHFORMAT geprüft
// (Sidebar/Tabs-Umschaltung, kein horizontaler Überlauf). Was fehlte, sind (a) das QUERFORMAT — auf
// dem Handy die niedrige Höhe, auf dem Tablet die breite Fläche —, (b) die Größe der Touch-Ziele,
// und (c) der Nachweis, dass ein Ladefehler NICHT als „nichts zu tun" erscheint.
//
// (c) ist der Kern von Befund Z-18: `Heute`, `Aufgaben`, `Plan` und `Verkaufschancen` lasen nur
// `data` und fielen auf `?? []` zurück. Ein Fehler war damit nicht von „keine Daten" zu
// unterscheiden — auf der Technikerseite stand „Keine zugewiesenen Aufgaben. 🎉". Hier wird der
// Fehler durch Abbruch der API-Antwort ERZWUNGEN und die Anzeige geprüft.
//
// Läuft im REAL-Modus gegen die echte API (Profil A), weil nur dort echte Requests abgefangen
// werden können; der Mock-Build spricht kein HTTP.
import { createRequire } from 'module'

const nodeModules = process.env.WM_NODE_MODULES || '/opt/node22/lib/node_modules/'
const chromiumPath = process.env.WM_CHROMIUM || '/opt/pw-browsers/chromium'
const APP = process.env.APP_URL || 'http://localhost:5173'
const API = `${APP}/api/v1`
const require = createRequire(nodeModules.endsWith('/') ? nodeModules : nodeModules + '/')
const { chromium, request } = require('playwright')

let ok = true
const check = (c, m) => { console.log(`  ${c ? '✓' : '✗'} ${m}`); if (!c) ok = false }

// Repräsentative Geräteklassen — jeweils BEIDE Ausrichtungen.
const GERAETE = [
  { name: 'Handy hoch (390×844)',    w: 390,  h: 844,  sidebar: false },
  { name: 'Handy quer (844×390)',    w: 844,  h: 390,  sidebar: true },
  { name: 'Tablet hoch (820×1180)',  w: 820,  h: 1180, sidebar: true },
  { name: 'Tablet quer (1180×820)',  w: 1180, h: 820,  sidebar: true },
  { name: 'Desktop (1280×800)',      w: 1280, h: 800,  sidebar: true },
]

// Mindestgröße für Touch-Ziele. 44 px ist die Vorgabe der Apple HIG; Android nennt 48 dp.
// Geprüft wird die tatsächlich gerenderte Fläche, nicht die CSS-Klasse.
const MIN_TOUCH = 44

const browser = await chromium.launch({ executablePath: chromiumPath, args: ['--no-sandbox'] })
const R = await request.newContext({ baseURL: APP })
const ctx = await browser.newContext({ baseURL: APP })
const stamp = Date.now()
const email = `geraete-${stamp}@test.de`, password = 'passwort-123456'
let token = ''
const auth = () => ({ Authorization: `Bearer ${token}`, 'Content-Type': 'application/json' })

// Hilfsfunktion mit LAUTEM Fehler: ein leerer Antwortkörper endete sonst in
// „Unexpected end of JSON input" ohne Hinweis, WELCHER Aufruf gescheitert ist.
async function postJson(url, data) {
  const resp = await R.post(url, { headers: auth(), data })
  const text = await resp.text()
  if (!resp.ok() || text === '') {
    throw new Error(`POST ${url} ⇒ ${resp.status()} ${text.slice(0, 300) || '(leerer Körper)'}`)
  }
  return JSON.parse(text)
}
async function getJson(url) {
  const resp = await R.get(url, { headers: auth() })
  const text = await resp.text()
  if (!resp.ok() || text === '') {
    throw new Error(`GET ${url} ⇒ ${resp.status()} ${text.slice(0, 300) || '(leerer Körper)'}`)
  }
  return JSON.parse(text)
}

try {
  // --- Betrieb mit einer terminierten Aufgabe anlegen (damit „Heute" echte Daten hat) ---
  token = (await postJson(`${API}/auth/register`, { orgName: 'Geräte GmbH', email, password })).token
  const techEmail = `geraete-tech-${stamp}@test.de`
  const tech = await postJson(`${API}/users`,
    { email: techEmail, displayName: 'Monteur', role: 'technician', password, weeklyCapacity: null })
  const kunde = await postJson(`${API}/customers`, { displayName: 'Gerätekunde', emailConsent: false })
  const objekt = await postJson(`${API}/customers/${kunde.id}/properties`,
    { label: 'Objekt', postalCode: '12345' })
  const anlage = await postJson(`${API}/properties/${objekt.id}/assets`, { label: 'Gastherme' })
  // Letzte Wartung 13 Monate her ⇒ der Plan erzeugt sofort eine FÄLLIGE Aufgabe.
  const letzte = new Date(); letzte.setMonth(letzte.getMonth() - 13)
  await R.put(`${API}/assets/${anlage.id}/plan`, {
    headers: auth(),
    data: { intervalMonths: 12, preferredMonth: null, lastCompletedOn: letzte.toISOString().slice(0, 10) },
  })
  // Der Aufgabe HEUTE einen Slot beim Monteur geben — sonst hat „Heute" nichts anzuzeigen
  // und der Start-Knopf existiert nicht.
  const aufgabe = (await getJson(`${API}/tasks`)).find((t) => t.assetLabel === 'Gastherme')
  if (!aufgabe) throw new Error('Keine Aufgabe zur Anlage „Gastherme" erzeugt — Plan-Anlage fehlgeschlagen?')
  const von = new Date(); von.setHours(9, 0, 0, 0)
  const bis = new Date(von); bis.setHours(10)
  await postJson(`${API}/tasks/bulk-schedule`, {
    items: [{ taskId: aufgabe.id, technicianId: tech.id, start: von.toISOString(), end: bis.toISOString() }],
    overrideConflicts: true,
  })

  const page = await ctx.newPage()
  page.on('pageerror', (e) => console.log('  [pageerror]', e.message))
  await page.goto(APP, { waitUntil: 'domcontentloaded' })
  await page.getByRole('button', { name: 'Anmelden' }).first().click()
  await page.locator('input[type=email]').fill(email)
  await page.locator('input[type=password]').fill(password)
  await page.locator('button[type=submit]').click()
  await page.waitForSelector('nav', { timeout: 15000 })

  // ================= 1) Beide Ausrichtungen: Navigation + kein Überlauf =================
  for (const g of GERAETE) {
    await page.setViewportSize({ width: g.w, height: g.h })
    await page.evaluate(() => {
      window.history.pushState({}, '', '/aufgaben')
      window.dispatchEvent(new PopStateEvent('popstate'))
    })
    await page.waitForSelector('#hauptinhalt', { timeout: 15000 })

    const seiten = page.getByRole('navigation', { name: 'Hauptnavigation', exact: true })
    const tabs = page.getByRole('navigation', { name: 'Hauptnavigation (mobil)' })
    check(await seiten.isVisible() === g.sidebar,
      `${g.name}: Seiten-Navigation ${g.sidebar ? 'sichtbar' : 'verborgen'}`)
    check(await tabs.isVisible() === !g.sidebar,
      `${g.name}: Tab-Leiste ${g.sidebar ? 'verborgen' : 'sichtbar'}`)

    const overflow = await page.evaluate(() =>
      document.documentElement.scrollWidth - document.documentElement.clientWidth)
    check(overflow <= 1, `${g.name}: kein horizontaler Überlauf (Δ=${overflow}px)`)

    // Im Querformat ist die Höhe knapp — die Hauptnavigation darf den Inhalt nicht verdrängen.
    const inhaltSichtbar = await page.locator('#hauptinhalt').isVisible()
    check(inhaltSichtbar, `${g.name}: Hauptinhalt sichtbar`)
  }

  // ================= 2) Touch-Ziele auf dem Handy =================
  await page.setViewportSize({ width: 390, height: 844 })
  await page.evaluate(() => {
    window.history.pushState({}, '', '/heute')
    window.dispatchEvent(new PopStateEvent('popstate'))
  })
  await page.waitForSelector('#hauptinhalt', { timeout: 15000 })

  // Die Tab-Leiste ist das wichtigste Touch-Element: sie wird mit dem Daumen im Handschuh bedient.
  const tabZiele = await page.getByRole('navigation', { name: 'Hauptnavigation (mobil)' })
    .getByRole('link').all()
  check(tabZiele.length > 0, `Tab-Leiste hat Einträge (${tabZiele.length})`)
  let zuKlein = []
  for (const t of tabZiele) {
    const box = await t.boundingBox()
    if (box && (box.height < MIN_TOUCH || box.width < MIN_TOUCH)) {
      zuKlein.push(`${(await t.textContent())?.trim()} ${Math.round(box.width)}×${Math.round(box.height)}`)
    }
  }
  check(zuKlein.length === 0,
    `Alle Tab-Ziele mindestens ${MIN_TOUCH}×${MIN_TOUCH} px${zuKlein.length ? ' — zu klein: ' + zuKlein.join(', ') : ''}`)

  // Der Techniker-Auswahl und der Start-Knopf auf „Heute" sind die Arbeitsflächen im Feld.
  const kombi = page.getByRole('combobox', { name: 'Techniker' })
  const kombiBox = await kombi.boundingBox()
  check((kombiBox?.height ?? 0) >= MIN_TOUCH,
    `Techniker-Auswahl hoch genug (${Math.round(kombiBox?.height ?? 0)}px)`)

  await kombi.selectOption({ label: 'Monteur' })
  const startKnopf = page.getByRole('button', { name: /Wartung starten|Offline starten/ }).first()
  await startKnopf.waitFor({ timeout: 15000 })
  const startBox = await startKnopf.boundingBox()
  check((startBox?.height ?? 0) >= MIN_TOUCH,
    `„Wartung starten" hoch genug (${Math.round(startBox?.height ?? 0)}px)`)

  // ================= 3) Vier Zustände: Ladefehler ist KEIN Leerzustand (Z-18) =================
  // Kern des Befunds: vorher stand bei einem Fehler „Keine zugewiesenen Aufgaben. 🎉".
  //
  // WICHTIG (beim Schreiben dieses Tests gelernt): Der Fehlerzustand greift nur beim ERSTEN Laden.
  // React Query behält bei einem gescheiterten Refetch die vorhandenen Daten und bleibt auf
  // `status: 'success'` — die Liste zeigt dann den letzten Stand statt eines Fehlers. Deshalb
  // braucht dieser Abschnitt einen FRISCHEN Browser-Kontext, in dem die Abfrage von Anfang an
  // scheitert. Im vorherigen Kontext war `['tasks']` durch Abschnitt 1 längst gefüllt.
  const fehlerCtx = await browser.newContext({ baseURL: APP })
  const fp = await fehlerCtx.newPage()
  await fp.route('**/api/v1/tasks**', (route) => route.abort('failed'))
  await fp.goto(APP, { waitUntil: 'domcontentloaded' })
  await fp.getByRole('button', { name: 'Anmelden' }).first().click()
  await fp.locator('input[type=email]').fill(email)
  await fp.locator('input[type=password]').fill(password)
  await fp.locator('button[type=submit]').click()
  await fp.waitForSelector('nav', { timeout: 15000 })

  const geheZu = async (pfad) => {
    await fp.evaluate((p) => {
      window.history.pushState({}, '', p)
      window.dispatchEvent(new PopStateEvent('popstate'))
    }, pfad)
    await fp.waitForSelector('#hauptinhalt', { timeout: 15000 })
  }

  // 3a) Technikerseite „Heute" — die schädlichste Verwechslung des Befunds
  await fp.setViewportSize({ width: 390, height: 844 })
  await geheZu('/heute')
  const heuteAlert = fp.locator('[role=alert]').filter({ hasText: /nicht geladen|noch nie geladen/ }).first()
  await heuteAlert.waitFor({ timeout: 15000 })
  check(true, '„Heute": Ladefehler erscheint als Fehlerzustand')
  const heuteText = (await fp.locator('#hauptinhalt').textContent()) ?? ''
  check(!heuteText.includes('Keine zugewiesenen Aufgaben'),
    '„Heute": Fehler wird NICHT als „keine Aufgaben 🎉" ausgegeben')
  check(heuteText.includes('Erneut versuchen'), '„Heute": „Erneut versuchen" angeboten')

  // 3b) Büroseite „Aufgaben"
  await fp.setViewportSize({ width: 1280, height: 800 })
  await geheZu('/aufgaben')
  const aufgabenAlert = fp.locator('[role=alert]').filter({ hasText: /nicht geladen|unvollständig/ }).first()
  await aufgabenAlert.waitFor({ timeout: 15000 })
  const aufgabenText = (await fp.locator('#hauptinhalt').textContent()) ?? ''
  check(!aufgabenText.includes('Keine Aufgabe passt zu diesen Filtern'),
    '„Aufgaben": Fehler wird NICHT als Filter-Leerzustand ausgegeben')
  check(aufgabenText.includes('Erneut versuchen'), '„Aufgaben": „Erneut versuchen" angeboten')

  // 3c) Einsatzplan
  await geheZu('/plan')
  const planAlert = fp.locator('[role=alert]').filter({ hasText: /nicht geladen/ }).first()
  await planAlert.waitFor({ timeout: 15000 })
  const planText = (await fp.locator('#hauptinhalt').textContent()) ?? ''
  check(!planText.includes('Keine Termine in'),
    '„Plan": Fehler wird NICHT als „keine Termine" ausgegeben')

  await fehlerCtx.close()
} catch (e) {
  ok = false
  console.log('FEHLER:', e.message)
} finally {
  await ctx.close(); await browser.close(); await R.dispose()
}

console.log(ok ? '\nGERAETE-ZUSTAENDE-E2E GRÜN' : '\nGERAETE-ZUSTAENDE-E2E ROT')
process.exit(ok ? 0 : 1)
