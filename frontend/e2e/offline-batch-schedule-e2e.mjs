// ADR-0040 — Sammel-/Batch-Terminierung OFFLINE end-to-end. Beweist: mehrere FÄLLIGE
// Aufgaben im Funkloch in EINEM Rutsch terminieren (Auswahl + „Terminieren") →
// jede Position durabel in 'taskOutbox' + optimistisch als terminiert sichtbar →
// Reconnect → Auto-Sync spielt jede Position nach → GET /tasks zeigt alle als
// 'scheduled' mit den lückenlos gelegten Anschluss-Slots.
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
const email = `batch-${Date.now()}@test.de`, password = 'passwort-123456'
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
  // 1) Seed: Kunde → Objekt → DREI Anlagen mit je fälligem Plan (13 Mon. her) + Techniker.
  token = (await (await R.post(`${API}/auth/register`, { data: { orgName: 'Batch', email, password } })).json()).token
  const cust = await (await R.post(`${API}/customers`, { headers: auth(), data: { displayName: 'K', email: null, phone: null, street: null, postalCode: '20095', city: 'HH', emailConsent: false, notes: null } })).json()
  const prop = await (await R.post(`${API}/customers/${cust.id}/properties`, { headers: auth(), data: { customerId: cust.id, label: 'Objekt', street: null, postalCode: null, city: null, accessNotes: null } })).json()
  const cats = await (await R.get(`${API}/asset-categories`, { headers: auth() })).json()
  const catId = cats.find((c) => c.name.startsWith('Gastherme')).id
  const last = new Date(); last.setMonth(last.getMonth() - 13)
  const labels = ['Therme A', 'Therme B', 'Therme C']
  for (const label of labels) {
    const asset = await (await R.post(`${API}/properties/${prop.id}/assets`, { headers: auth(), data: { propertyId: prop.id, roomId: null, categoryId: catId, label, manufacturer: null, model: null, serialNumber: null, installedOn: null } })).json()
    await R.put(`${API}/assets/${asset.id}/plan`, { headers: auth(), data: { assetId: asset.id, intervalMonths: 12, preferredMonth: null, isActive: true, lastCompletedOn: last.toISOString().slice(0, 10) } })
  }
  await (await R.post(`${API}/users`, { headers: auth(), data: { email: `t-${Date.now()}@test.de`, displayName: 'K. Meyer', role: 'technician', password } })).json()
  const seeded = (await tasksNow()).filter((t) => labels.includes(t.assetLabel))
  check(seeded.length === 3 && seeded.every((t) => t.status === 'due' && !t.scheduledStart),
    'Drei fällige, noch NICHT terminierte Aufgaben erzeugt')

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
  await page.waitForTimeout(500)   // Liste + Techniker gecacht

  // 3) OFFLINE: alle sichtbaren auswählen → Techniker + Datum wählen → Terminieren (Batch).
  await ctx.setOffline(true)
  await page.waitForFunction(() => navigator.onLine === false, null, { timeout: 5000 })
  await page.getByLabel('Alle sichtbaren auswählen').check()
  await page.getByLabel('Techniker für die Auswahl').selectOption({ label: 'K. Meyer' })
  await page.getByLabel('Datum', { exact: true }).fill('2027-09-15')
  await page.getByLabel('Startzeit', { exact: true }).fill('08:00')
  // Der Batch-„Terminieren"-Knopf sitzt in der Termin-Zeile (mit „Dauer je Wartung"),
  // NICHT die per-Zeile-Knöpfe gleichen Namens.
  const terminZeile = page.locator('div').filter({ has: page.getByLabel('Dauer je Wartung') }).last()
  await terminZeile.getByRole('button', { name: 'Terminieren' }).click()

  await page.waitForSelector('text=3 terminiert', { timeout: 10000 })
  check(true, 'Batch offline: „3 terminiert, 0 fehlgeschlagen" (optimistischer Report)')
  check((await storeCount(page, 'taskOutbox')) === 3, 'Alle drei Positionen liegen durabel in der Outbox (taskOutbox)')

  // 4) Server: alle noch fällig (offline).
  const before = (await tasksNow()).filter((t) => labels.includes(t.assetLabel))
  check(before.every((t) => t.status === 'due' && !t.scheduledStart), 'Server kennt vor dem Sync noch keine Slots (alle fällig)')

  // 5) RECONNECT → Auto-Sync → alle drei terminiert, lückenlose Anschluss-Slots (08:00/09:00/10:00).
  await ctx.setOffline(false)
  await page.waitForFunction(() => navigator.onLine === true, null, { timeout: 5000 })
  let after = before
  for (let i = 0; i < 40; i++) {
    after = (await tasksNow()).filter((t) => labels.includes(t.assetLabel))
    if (after.every((t) => t.status === 'scheduled' && t.scheduledStart)) break
    await page.waitForTimeout(500)
  }
  check(after.length === 3 && after.every((t) => t.status === 'scheduled' && t.scheduledStart.startsWith('2027-09-15')),
    'Server hat alle drei offline terminierten Aufgaben nach dem Sync (scheduled, 15.09.)')
  const starts = after.map((t) => t.scheduledStart.slice(11, 16)).sort()
  check(JSON.stringify(starts) === JSON.stringify(['08:00', '09:00', '10:00']),
    `Lückenlose Anschluss-Slots (08:00/09:00/10:00) — ist: ${starts.join('/')}`)
  await page.waitForTimeout(500)
  check((await storeCount(page, 'taskOutbox')) === 0, 'Outbox nach dem Sync leer')
} catch (e) {
  console.error('FEHLER:', e.message); ok = false
} finally {
  await browser.close()
}
console.log(ok ? '\nOFFLINE-BATCH-SCHEDULE-E2E GRÜN' : '\nOFFLINE-BATCH-SCHEDULE-E2E ROT')
process.exit(ok ? 0 : 1)
