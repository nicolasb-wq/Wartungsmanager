// ADR-0044 — Sammel-ZUWEISUNG („Nur zuweisen") OFFLINE end-to-end. Beweist: mehrere
// fällige Aufgaben im Funkloch einem Techniker zuweisen (ohne Slot) → jede Zuweisung
// durabel in 'taskOutbox' + optimistisch sichtbar → Reconnect → Auto-Sync spielt jede
// Zuweisung nach → GET /tasks zeigt den Techniker + Status 'scheduled' OHNE Slot
// (BulkAssign hebt due→scheduled, aber ohne Termin — grobe Disposition).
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
const email = `assign-${Date.now()}@test.de`, password = 'passwort-123456'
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
  // 1) Seed: Kunde → Objekt → ZWEI fällige Anlagen + Techniker.
  token = (await (await R.post(`${API}/auth/register`, { data: { orgName: 'Assign', email, password } })).json()).token
  const cust = await (await R.post(`${API}/customers`, { headers: auth(), data: { displayName: 'K', email: null, phone: null, street: null, postalCode: '20095', city: 'HH', emailConsent: false, notes: null } })).json()
  const prop = await (await R.post(`${API}/customers/${cust.id}/properties`, { headers: auth(), data: { customerId: cust.id, label: 'Objekt', street: null, postalCode: null, city: null, accessNotes: null } })).json()
  const cats = await (await R.get(`${API}/asset-categories`, { headers: auth() })).json()
  const catId = cats.find((c) => c.name.startsWith('Gastherme')).id
  const last = new Date(); last.setMonth(last.getMonth() - 13)
  const labels = ['Therme A', 'Therme B']
  for (const label of labels) {
    const asset = await (await R.post(`${API}/properties/${prop.id}/assets`, { headers: auth(), data: { propertyId: prop.id, roomId: null, categoryId: catId, label, manufacturer: null, model: null, serialNumber: null, installedOn: null } })).json()
    await R.put(`${API}/assets/${asset.id}/plan`, { headers: auth(), data: { assetId: asset.id, intervalMonths: 12, preferredMonth: null, isActive: true, lastCompletedOn: last.toISOString().slice(0, 10) } })
  }
  const tech = await (await R.post(`${API}/users`, { headers: auth(), data: { email: `t-${Date.now()}@test.de`, displayName: 'K. Meyer', role: 'technician', password } })).json()
  const seeded = (await tasksNow()).filter((t) => labels.includes(t.assetLabel))
  check(seeded.length === 2 && seeded.every((t) => t.status === 'due' && !t.technicianId),
    'Zwei fällige, noch NICHT zugewiesene Aufgaben erzeugt')

  // 2) Online anmelden + Aufgaben öffnen (cacht Liste + Techniker).
  const page = await ctx.newPage()
  await page.goto(APP, { waitUntil: 'domcontentloaded' })
  await page.getByRole('button', { name: 'Anmelden' }).first().click()
  await page.locator('input[type=email]').fill(email)
  await page.locator('input[type=password]').fill(password)
  await page.locator('button[type=submit]').click()
  await page.waitForSelector('nav', { timeout: 15000 })
  await page.evaluate(() => { window.history.pushState({}, '', '/aufgaben'); window.dispatchEvent(new PopStateEvent('popstate')) })
  await page.getByLabel('Alle sichtbaren auswählen').waitFor({ timeout: 15000 })
  await page.waitForTimeout(500)

  // 3) OFFLINE: alle auswählen → Techniker wählen → „Nur zuweisen".
  await ctx.setOffline(true)
  await page.waitForFunction(() => navigator.onLine === false, null, { timeout: 5000 })
  await page.getByLabel('Alle sichtbaren auswählen').check()
  await page.getByLabel('Techniker für die Auswahl').selectOption({ label: 'K. Meyer' })
  await page.getByRole('button', { name: 'Nur zuweisen' }).click()

  await page.waitForSelector('text=2 zugewiesen', { timeout: 10000 })
  check(true, 'Zuweisung offline sichtbar (Report „2 zugewiesen")')
  check((await storeCount(page, 'taskOutbox')) === 2, 'Beide Zuweisungen liegen durabel in der Outbox (taskOutbox)')

  // 4) Server: noch nicht zugewiesen (offline).
  const before = (await tasksNow()).filter((t) => labels.includes(t.assetLabel))
  check(before.every((t) => !t.technicianId), 'Server kennt vor dem Sync noch keinen Techniker')

  // 5) RECONNECT → Auto-Sync → Server hat den Techniker gesetzt; due→scheduled OHNE Slot.
  await ctx.setOffline(false)
  await page.waitForFunction(() => navigator.onLine === true, null, { timeout: 5000 })
  let after = before
  for (let i = 0; i < 40; i++) {
    after = (await tasksNow()).filter((t) => labels.includes(t.assetLabel))
    if (after.every((t) => t.technicianId === tech.id)) break
    await page.waitForTimeout(500)
  }
  check(after.length === 2 && after.every((t) => t.technicianId === tech.id
    && t.status === 'scheduled' && !t.scheduledStart),
    'Server hat beide Aufgaben zugewiesen (Techniker gesetzt, due→scheduled, kein Slot)')
  await page.waitForTimeout(500)
  check((await storeCount(page, 'taskOutbox')) === 0, 'Outbox nach dem Sync leer')
} catch (e) {
  console.error('FEHLER:', e.message); ok = false
} finally {
  await browser.close()
}
console.log(ok ? '\nOFFLINE-ASSIGN-E2E GRÜN' : '\nOFFLINE-ASSIGN-E2E ROT')
process.exit(ok ? 0 : 1)
