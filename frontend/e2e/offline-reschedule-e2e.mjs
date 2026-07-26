// ADR-0033 — Umterminieren OFFLINE end-to-end.
// Beweist: eine bereits terminierte Aufgabe im Funkloch umterminieren → der Vorgang
// liegt durabel in der IndexedDB-Outbox ('taskOutbox') + ist optimistisch sichtbar
// → Reconnect → Auto-Sync spielt ihn an den Server → GET /tasks zeigt den neuen Slot.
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
const email = `resched-${Date.now()}@test.de`, password = 'passwort-123456'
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
  // 1) Seed: Kunde → Objekt → Anlage (Katalogtyp) → Plan (13 Mon. her ⇒ fällige Aufgabe).
  token = (await (await R.post(`${API}/auth/register`, { data: { orgName: 'Reschedule', email, password } })).json()).token
  const cust = await (await R.post(`${API}/customers`, { headers: auth(), data: { displayName: 'K', email: null, phone: null, street: null, postalCode: '20095', city: 'HH', emailConsent: false, notes: null } })).json()
  const prop = await (await R.post(`${API}/customers/${cust.id}/properties`, { headers: auth(), data: { customerId: cust.id, label: 'Objekt', street: null, postalCode: null, city: null, accessNotes: null } })).json()
  const cats = await (await R.get(`${API}/asset-categories`, { headers: auth() })).json()
  const asset = await (await R.post(`${API}/properties/${prop.id}/assets`, { headers: auth(), data: { propertyId: prop.id, roomId: null, categoryId: cats.find((c) => c.name.startsWith('Gastherme')).id, label: 'Therme', manufacturer: null, model: null, serialNumber: null, installedOn: null } })).json()
  const last = new Date(); last.setMonth(last.getMonth() - 13)
  await R.put(`${API}/assets/${asset.id}/plan`, { headers: auth(), data: { assetId: asset.id, intervalMonths: 12, preferredMonth: null, isActive: true, lastCompletedOn: last.toISOString().slice(0, 10) } })
  const tech = await (await R.post(`${API}/users`, { headers: auth(), data: { email: `t-${Date.now()}@test.de`, displayName: 'K. Meyer', role: 'technician', password } })).json()
  const task = (await tasksNow()).find((t) => t.assetLabel === 'Therme')
  check(!!task, 'Fällige Aufgabe erzeugt')

  // 2) Online terminieren (bekommt einen Slot ⇒ 'Umterminieren' erscheint später).
  const sched = await (await R.post(`${API}/tasks/bulk-schedule`, { headers: auth(), data: { items: [{ taskId: task.id, technicianId: tech.id, start: '2027-07-20T08:00:00Z', end: '2027-07-20T09:00:00Z' }], overrideConflicts: false } })).json()
  check(sched.items[0].success, 'Aufgabe online terminiert (Erst-Slot 20.07.)')

  // 3) Online anmelden + Aufgaben öffnen (cacht die Liste).
  const page = await ctx.newPage()
  await page.goto(APP, { waitUntil: 'domcontentloaded' })
  await page.getByRole('button', { name: 'Anmelden' }).first().click()
  await page.locator('input[type=email]').fill(email)
  await page.locator('input[type=password]').fill(password)
  await page.locator('button[type=submit]').click()
  await page.waitForSelector('nav', { timeout: 15000 })
  await page.evaluate(() => { window.history.pushState({}, '', '/aufgaben'); window.dispatchEvent(new PopStateEvent('popstate')) })
  await page.getByRole('button', { name: 'Umterminieren' }).first().waitFor({ timeout: 15000 })
  await page.waitForTimeout(500)   // Liste + Reader gecacht

  // 4) OFFLINE umterminieren auf den 21.07. 10:00.
  await ctx.setOffline(true)
  await page.waitForFunction(() => navigator.onLine === false, null, { timeout: 5000 })
  await page.getByRole('button', { name: 'Umterminieren' }).first().click()
  await page.getByLabel('Neues Datum').fill('2027-07-21')
  await page.getByLabel('Neue Startzeit').fill('10:00')
  await page.getByRole('button', { name: 'Speichern' }).click()

  await page.waitForSelector('text=wird synchronisiert', { timeout: 10000 })
  check(true, 'Umterminierung offline sichtbar (Overlay + „wird synchronisiert")')
  check((await storeCount(page, 'taskOutbox')) >= 1, 'Umterminierung liegt durabel in der Outbox (taskOutbox)')

  // 5) Server hat noch den ALTEN Slot (offline).
  const before = (await tasksNow()).find((t) => t.id === task.id)
  check(before.scheduledStart.startsWith('2027-07-20'), 'Server kennt vor dem Sync noch den alten Slot (20.07.)')

  // 6) RECONNECT → Auto-Sync → Server hat den NEUEN Slot.
  await ctx.setOffline(false)
  await page.waitForFunction(() => navigator.onLine === true, null, { timeout: 5000 })
  let after = before
  for (let i = 0; i < 30; i++) {
    after = (await tasksNow()).find((t) => t.id === task.id)
    if (after.scheduledStart.startsWith('2027-07-21')) break
    await page.waitForTimeout(500)
  }
  check(after.scheduledStart.startsWith('2027-07-21'), 'Server hat nach dem Sync den neuen Slot (21.07.)')
  await page.waitForTimeout(500)
  check((await storeCount(page, 'taskOutbox')) === 0, 'Outbox nach dem Sync leer')
} catch (e) {
  console.error('FEHLER:', e.message); ok = false
} finally {
  await browser.close()
}
console.log(ok ? '\nOFFLINE-RESCHEDULE-E2E GRÜN' : '\nOFFLINE-RESCHEDULE-E2E ROT')
process.exit(ok ? 0 : 1)
