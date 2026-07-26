// ADR-0037 — Einzel-Terminieren OFFLINE end-to-end (Erst-Terminierung einer fälligen
// Aufgabe, nicht nur Umterminieren). Beweist: eine FÄLLIGE Aufgabe im Funkloch per
// Klick terminieren → durabel in 'taskOutbox' + optimistisch sichtbar → Reconnect →
// Auto-Sync → GET /tasks zeigt sie als 'scheduled' mit Slot.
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
const email = `sched-${Date.now()}@test.de`, password = 'passwort-123456'
let token = ''
const auth = () => ({ Authorization: `Bearer ${token}`, 'Content-Type': 'application/json' })

const storeCount = (page, store) => page.evaluate((s) => new Promise((res) => {
  const q = indexedDB.open('wm-offline')
  q.onsuccess = () => {
    const db = q.result
    // Z-28: Verbindung IMMER schliessen — ungeschlossene Pruef-Verbindungen haben in der
    // gesammelten Suite die IndexedDB der App lahmgelegt.
    const fertig = (v) => { try { db.close() } catch { /* egal */ } res(v) }
    if (!db.objectStoreNames.contains(s)) return fertig(0)
    const t = db.transaction(s, 'readonly').objectStore(s).getAllKeys()
    t.onsuccess = () => fertig(t.result.length); t.onerror = () => fertig(-1)
  }
  q.onerror = () => res(-1)
}), store)

const tasksNow = async () => (await R.get(`${API}/tasks`, { headers: auth() })).json()

try {
  // 1) Seed: Kunde → Objekt → Anlage → Plan (13 Mon. her ⇒ FÄLLIGE Aufgabe) + Techniker.
  token = (await (await R.post(`${API}/auth/register`, { data: { orgName: 'Schedule', email, password } })).json()).token
  const cust = await (await R.post(`${API}/customers`, { headers: auth(), data: { displayName: 'K', email: null, phone: null, street: null, postalCode: '20095', city: 'HH', emailConsent: false, notes: null } })).json()
  const prop = await (await R.post(`${API}/customers/${cust.id}/properties`, { headers: auth(), data: { customerId: cust.id, label: 'Objekt', street: null, postalCode: null, city: null, accessNotes: null } })).json()
  const cats = await (await R.get(`${API}/asset-categories`, { headers: auth() })).json()
  const asset = await (await R.post(`${API}/properties/${prop.id}/assets`, { headers: auth(), data: { propertyId: prop.id, roomId: null, categoryId: cats.find((c) => c.name.startsWith('Gastherme')).id, label: 'Therme', manufacturer: null, model: null, serialNumber: null, installedOn: null } })).json()
  const last = new Date(); last.setMonth(last.getMonth() - 13)
  await R.put(`${API}/assets/${asset.id}/plan`, { headers: auth(), data: { assetId: asset.id, intervalMonths: 12, preferredMonth: null, isActive: true, lastCompletedOn: last.toISOString().slice(0, 10) } })
  await (await R.post(`${API}/users`, { headers: auth(), data: { email: `t-${Date.now()}@test.de`, displayName: 'K. Meyer', role: 'technician', password } })).json()
  const task = (await tasksNow()).find((t) => t.assetLabel === 'Therme')
  check(task && task.status === 'due' && !task.scheduledStart, 'Fällige, noch NICHT terminierte Aufgabe erzeugt')

  // 2) Online anmelden + Aufgaben öffnen (cacht Liste + Techniker); die fällige
  //    Aufgabe zeigt „Terminieren".
  const page = await ctx.newPage()
  await page.goto(APP, { waitUntil: 'domcontentloaded' })
  await page.getByRole('button', { name: 'Anmelden' }).first().click()
  await page.locator('input[type=email]').fill(email)
  await page.locator('input[type=password]').fill(password)
  await page.locator('button[type=submit]').click()
  await page.waitForSelector('nav', { timeout: 15000 })
  await page.evaluate(() => { window.history.pushState({}, '', '/aufgaben'); window.dispatchEvent(new PopStateEvent('popstate')) })
  await page.getByRole('button', { name: 'Terminieren' }).first().waitFor({ timeout: 15000 })
  await page.waitForTimeout(500)   // Liste + Techniker gecacht

  // 3) OFFLINE terminieren: Datum + Techniker wählen, speichern.
  await ctx.setOffline(true)
  await page.waitForFunction(() => navigator.onLine === false, null, { timeout: 5000 })
  await page.getByRole('button', { name: 'Terminieren' }).first().click()
  await page.getByLabel('Neues Datum').fill('2027-09-15')
  await page.getByLabel('Neue Startzeit').fill('09:00')
  await page.getByLabel('Techniker', { exact: true }).selectOption({ label: 'K. Meyer' })
  await page.getByRole('button', { name: 'Speichern' }).click()

  await page.waitForSelector('text=wird synchronisiert', { timeout: 10000 })
  check(true, 'Terminierung offline sichtbar (Overlay + „wird synchronisiert")')
  check((await storeCount(page, 'taskOutbox')) >= 1, 'Terminierung liegt durabel in der Outbox (taskOutbox)')

  // 4) Server: Aufgabe noch fällig (offline).
  const before = (await tasksNow()).find((t) => t.id === task.id)
  check(before.status === 'due' && !before.scheduledStart, 'Server kennt vor dem Sync noch keinen Slot (fällig)')

  // 5) RECONNECT → Auto-Sync → Server hat die Aufgabe terminiert.
  await ctx.setOffline(false)
  await page.waitForFunction(() => navigator.onLine === true, null, { timeout: 5000 })
  let after = before
  for (let i = 0; i < 30; i++) {
    after = (await tasksNow()).find((t) => t.id === task.id)
    if (after.scheduledStart && after.scheduledStart.startsWith('2027-09-15')) break
    await page.waitForTimeout(500)
  }
  check(after.status === 'scheduled' && after.scheduledStart.startsWith('2027-09-15'),
    'Server hat die offline terminierte Aufgabe nach dem Sync (scheduled, 15.09.)')
  await page.waitForTimeout(500)
  check((await storeCount(page, 'taskOutbox')) === 0, 'Outbox nach dem Sync leer')
} catch (e) {
  console.error('FEHLER:', e.message); ok = false
} finally {
  await browser.close()
}
console.log(ok ? '\nOFFLINE-SCHEDULE-E2E GRÜN' : '\nOFFLINE-SCHEDULE-E2E ROT')
process.exit(ok ? 0 : 1)
