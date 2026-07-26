// Stufe-1.3 — Offline-Erfassung end-to-end im echten Chromium.
// Beweist den K.-o.-Fix: im Funkloch erfasste Prüfpunkte liegen DURABEL in
// IndexedDB (überleben App-/Tab-Schließen) und synchronisieren bei Reconnect an
// den Server — kein Datenverlust.
//
// Voraussetzung: laufende API (:5000) + Vite-Dev im real-Modus (:5173, proxyt
// /api → :5000) — z. B. via ./dev-up.sh. Umgebung wie die PDF-Brücke:
//   WM_NODE_MODULES (Default /opt/node22/lib/node_modules/), WM_CHROMIUM
//   (Default /opt/pw-browsers/chromium), APP_URL (Default http://localhost:5173).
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
const R = await request.newContext({ baseURL: APP })   // Seeding, isolierte Cookies
const ctx = await browser.newContext({ baseURL: APP })
const email = `offline-${Date.now()}@test.de`, password = 'passwort-123456'
let token = ''
const auth = () => ({ Authorization: `Bearer ${token}`, 'Content-Type': 'application/json' })

try {
  // 1) Daten seeden: Betrieb → Kunde → Objekt → Anlage(Gastherme) → fälliger Task → Protokoll
  token = (await (await R.post(`${API}/auth/register`, { data: { orgName: 'Offline', email, password } })).json()).token
  const cust = await (await R.post(`${API}/customers`, { headers: auth(), data: { displayName: 'K', email: null, phone: null, street: null, postalCode: '20095', city: 'HH', emailConsent: false, notes: null } })).json()
  const prop = await (await R.post(`${API}/customers/${cust.id}/properties`, { headers: auth(), data: { customerId: cust.id, label: 'O', street: null, postalCode: null, city: null, accessNotes: null } })).json()
  const cats = await (await R.get(`${API}/asset-categories`, { headers: auth() })).json()
  const asset = await (await R.post(`${API}/properties/${prop.id}/assets`, { headers: auth(), data: { propertyId: prop.id, roomId: null, categoryId: cats.find((c) => c.name.startsWith('Gastherme')).id, label: 'Therme', manufacturer: null, model: null, serialNumber: null, installedOn: null } })).json()
  const last = new Date(); last.setMonth(last.getMonth() - 13)
  await R.put(`${API}/assets/${asset.id}/plan`, { headers: auth(), data: { assetId: asset.id, intervalMonths: 12, preferredMonth: null, isActive: true, lastCompletedOn: last.toISOString().slice(0, 10) } })
  const task = (await (await R.get(`${API}/tasks`, { headers: auth() })).json()).find((t) => t.assetLabel === 'Therme')
  const cpid = crypto.randomUUID()
  const proto = await (await R.post(`${API}/tasks/${task.id}/protocol`, { headers: { ...auth(), 'Idempotency-Key': cpid }, data: { clientProtocolId: cpid } })).json()
  check(proto.items.length === 12, `Protokoll gestartet (${proto.items.length} Punkte)`)

  // 2) In der App anmelden (UI), dann client-seitig ins Protokoll (kein Reload)
  const page = await ctx.newPage()
  await page.goto(APP, { waitUntil: 'domcontentloaded' })
  await page.getByRole('button', { name: 'Anmelden' }).first().click()
  await page.locator('input[type=email]').fill(email)
  await page.locator('input[type=password]').fill(password)
  await page.locator('button[type=submit]').click()
  await page.waitForSelector('nav', { timeout: 15000 })
  await page.evaluate((id) => { window.history.pushState({}, '', `/protokoll/${id}`); window.dispatchEvent(new PopStateEvent('popstate')) }, proto.id)
  await page.waitForSelector('text=Wartungsprotokoll', { timeout: 15000 })
  const na = page.getByRole('button', { name: 'n. a.' })
  check((await na.count()) >= 2, `Erfassungs-UI sichtbar (${await na.count()} "n. a."-Knöpfe)`)

  // 3) ONLINE einen Punkt erfassen (synct sofort)
  await na.nth(0).click(); await page.waitForTimeout(600)

  // 4) OFFLINE (Funkloch): zwei weitere Punkte erfassen
  await ctx.setOffline(true)
  await page.waitForFunction(() => navigator.onLine === false, null, { timeout: 5000 })
  await na.nth(1).click(); await page.waitForTimeout(500)
  await na.nth(2).click(); await page.waitForTimeout(800)
  check((await page.locator('text=/Offline/').count()) > 0, 'Offline-Banner erscheint bei der Erfassung')

  // 5) Durabilität: die offline erfassten Änderungen liegen in IndexedDB
  const outbox = await page.evaluate(() => new Promise((res) => {
    // OHNE feste Version öffnen: die Offline-DB wuchs über die Ausbaustufen (idb v5);
    // ein hartkodiertes 'open(name, 1)' löst sonst einen VersionError aus (⇒ -1).
    const r = indexedDB.open('wm-offline')
    r.onsuccess = () => { const db = r.result   // Z-28: Verbindung schliessen, sonst haeuft die Suite sie an
      const fertig = (v) => { try { db.close() } catch { /* egal */ } res(v) }
      const t = db.transaction('outbox', 'readonly').objectStore('outbox').getAll(); t.onsuccess = () => fertig(t.result.length); t.onerror = () => fertig(-1) }
    r.onerror = () => res(-1)
  }))
  check(outbox >= 2, `Outbox in IndexedDB hält ${outbox} Änderung(en) (überlebt App-Schließen)`)

  // 6) ONLINE zurück → Auto-Sync → Server hat die offline erfassten Punkte
  await ctx.setOffline(false)
  await page.waitForTimeout(3000)
  const server = await (await R.get(`${API}/protocols/${proto.id}`, { headers: auth() })).json()
  const synced = server.items.filter((i) => i.result === 'na').length
  check(synced >= 3, `Server hat nach Reconnect ${synced} erfasste Punkte (synchronisiert)`)
} catch (e) {
  console.error('FEHLER:', e.message); ok = false
} finally {
  await browser.close()
}
console.log(ok ? '\nOFFLINE-E2E GRÜN' : '\nOFFLINE-E2E ROT')
process.exit(ok ? 0 : 1)
