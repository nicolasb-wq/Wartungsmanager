// ADR-0055 (⑤b) — Wartungs-Dokumentationsfoto BINÄR OFFLINE end-to-end.
// Beweist: ein im Funkloch aufgenommenes Wartungsfoto (mit Teil-Zuordnung) liegt
// DURABEL als Blob in IndexedDB (Store 'photos') + ein 'wphoto'-Outbox-Eintrag, und
// lädt beim Reconnect automatisch zum Server hoch (Liste /protocols/{id}/photos).
import { createRequire } from 'module'

const nodeModules = process.env.WM_NODE_MODULES || '/opt/node22/lib/node_modules/'
const chromiumPath = process.env.WM_CHROMIUM || '/opt/pw-browsers/chromium'
const APP = process.env.APP_URL || 'http://localhost:5173'
const API = `${APP}/api/v1`
const require = createRequire(nodeModules.endsWith('/') ? nodeModules : nodeModules + '/')
const { chromium, request } = require('playwright')

let ok = true
const check = (c, m) => { console.log(`  ${c ? '✓' : '✗'} ${m}`); if (!c) ok = false }
const JPG = Buffer.from('/9j/4AAQSkZJRgABAQEAYABgAAD/2wBDAAgGBgcGBQgHBwcJCQgKDBQNDAsLDBkSEw8UHRofHh0aHBwgJC4nICIsIxwcKDcpLDAxNDQ0Hyc5PTgyPC4zNDL/wAALCAABAAEBAREA/8QAFAABAAAAAAAAAAAAAAAAAAAAAv/EABQQAQAAAAAAAAAAAAAAAAAAAAD/2gAIAQEAAD8AfwD/2Q==', 'base64')

const browser = await chromium.launch({ executablePath: chromiumPath, args: ['--no-sandbox'] })
const R = await request.newContext({ baseURL: APP })
const ctx = await browser.newContext({ baseURL: APP })
const email = `owphoto-${Date.now()}@test.de`, password = 'passwort-123456'
let token = ''
const auth = () => ({ Authorization: `Bearer ${token}`, 'Content-Type': 'application/json' })

const outboxKinds = (page) => page.evaluate(() => new Promise((res) => {
  const r = indexedDB.open('wm-offline')
  r.onsuccess = () => { const db = r.result   // Z-28: Verbindung schliessen
    const fertig = (v) => { try { db.close() } catch { /* egal */ } res(v) }
    const t = db.transaction('outbox', 'readonly').objectStore('outbox').getAll()
    t.onsuccess = () => fertig(t.result.map((x) => x.kind)); t.onerror = () => fertig([]) }
  r.onerror = () => res([])
}))
const photoBlobCount = (page) => page.evaluate(() => new Promise((res) => {
  const r = indexedDB.open('wm-offline')
  r.onsuccess = () => { const db = r.result; if (!db.objectStoreNames.contains('photos')) return res(0)
    const t = db.transaction('photos', 'readonly').objectStore('photos').getAllKeys()
    t.onsuccess = () => res(t.result.length); t.onerror = () => res(-1) }
  r.onerror = () => res(-1)
}))

try {
  token = (await (await R.post(`${API}/auth/register`, { data: { orgName: 'OWPhoto', email, password } })).json()).token
  const cust = await (await R.post(`${API}/customers`, { headers: auth(), data: { displayName: 'K', email: null, phone: null, street: null, postalCode: '20095', city: 'HH', emailConsent: false, notes: null } })).json()
  const prop = await (await R.post(`${API}/customers/${cust.id}/properties`, { headers: auth(), data: { customerId: cust.id, label: 'O', street: null, postalCode: null, city: null, accessNotes: null } })).json()
  const cats = await (await R.get(`${API}/asset-categories`, { headers: auth() })).json()
  const asset = await (await R.post(`${API}/properties/${prop.id}/assets`, { headers: auth(), data: { propertyId: prop.id, roomId: null, categoryId: cats.find((c) => c.name.startsWith('Gastherme')).id, label: 'Therme', manufacturer: null, model: null, serialNumber: null, installedOn: null } })).json()
  const last = new Date(); last.setMonth(last.getMonth() - 13)
  await R.put(`${API}/assets/${asset.id}/plan`, { headers: auth(), data: { assetId: asset.id, intervalMonths: 12, preferredMonth: null, isActive: true, lastCompletedOn: last.toISOString().slice(0, 10) } })
  const task = (await (await R.get(`${API}/tasks`, { headers: auth() })).json()).find((t) => t.assetLabel === 'Therme')
  const cpid = crypto.randomUUID()
  const proto = await (await R.post(`${API}/tasks/${task.id}/protocol`, { headers: { ...auth(), 'Idempotency-Key': cpid }, data: { clientProtocolId: cpid } })).json()
  check(!!proto.id, 'Protokoll gestartet')

  const page = await ctx.newPage()
  await page.goto(APP, { waitUntil: 'domcontentloaded' })
  await page.getByRole('button', { name: 'Anmelden' }).first().click()
  await page.locator('input[type=email]').fill(email)
  await page.locator('input[type=password]').fill(password)
  await page.locator('button[type=submit]').click()
  await page.waitForSelector('nav', { timeout: 15000 })
  await page.evaluate((id) => { window.history.pushState({}, '', `/protokoll/${id}`); window.dispatchEvent(new PopStateEvent('popstate')) }, proto.id)
  await page.waitForSelector('text=Fotos zur Wartung', { timeout: 15000 })

  // OFFLINE ein Wartungsfoto aufnehmen und einem Prüfpunkt (Teil) zuordnen
  await ctx.setOffline(true)
  await page.waitForFunction(() => navigator.onLine === false, null, { timeout: 5000 })
  await page.getByLabel('Teil (Prüfpunkt)').selectOption({ index: 1 })   // erster echter Prüfpunkt
  await page.getByLabel('Foto aufnehmen').setInputFiles({ name: 'w.jpg', mimeType: 'image/jpeg', buffer: JPG })
  await page.waitForSelector('img[alt=Wartungsfoto]', { timeout: 8000 })

  // Durabilität: 'wphoto'-Outbox-Eintrag + Blob im 'photos'-Store
  const kinds = await outboxKinds(page)
  check(kinds.includes('wphoto'), `Outbox hält den Wartungsfoto-Upload (${kinds.join('+') || 'leer'})`)
  check((await photoBlobCount(page)) >= 1, 'Wartungsfoto-Blob durabel in IndexedDB (überlebt App-Schließen)')

  // ONLINE zurück → Auto-Sync → Server hat das Foto (Liste /protocols/{id}/photos)
  await ctx.setOffline(false)
  await page.waitForTimeout(4000)
  const list = await (await R.get(`${API}/protocols/${proto.id}/photos`, { headers: auth() })).json()
  check(Array.isArray(list) && list.length >= 1, `Server hat das offline erfasste Wartungsfoto (${Array.isArray(list) ? list.length : '?'})`)
  check(list[0] && list[0].itemId, 'Teil-Zuordnung ist mitgereist (itemId gesetzt)')
  const img = await R.get(`${API}/protocols/${proto.id}/photos/${list[0].id}`, { headers: auth() })
  check(img.status() === 200 && (await img.body()).length > 0, `Wartungsfoto ist echtes Bild (${(await img.body()).length} Bytes)`)
} catch (e) {
  console.error('FEHLER:', e.message); ok = false
} finally {
  await browser.close()
}
console.log(ok ? '\nOFFLINE-WPHOTO-E2E GRÜN' : '\nOFFLINE-WPHOTO-E2E ROT')
process.exit(ok ? 0 : 1)
