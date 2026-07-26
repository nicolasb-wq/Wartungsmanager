// ADR-0022 (Layer 3) — Mangelfoto BINÄR OFFLINE end-to-end.
// Beweist: ein im Funkloch aufgenommenes Mangelfoto liegt DURABEL als Blob in
// IndexedDB (Store 'photos') + ein 'photo'-Outbox-Eintrag, und lädt beim Reconnect
// automatisch zum Server hoch — kein Datenverlust.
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
const email = `ophoto-${Date.now()}@test.de`, password = 'passwort-123456'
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
  r.onsuccess = () => { const db = r.result   // Z-28: Verbindung schliessen
    const fertig = (v) => { try { db.close() } catch { /* egal */ } res(v) }
    if (!db.objectStoreNames.contains('photos')) return fertig(0)
    const t = db.transaction('photos', 'readonly').objectStore('photos').getAllKeys()
    t.onsuccess = () => fertig(t.result.length); t.onerror = () => fertig(-1) }
  r.onerror = () => res(-1)
}))

try {
  token = (await (await R.post(`${API}/auth/register`, { data: { orgName: 'OPhoto', email, password } })).json()).token
  const cust = await (await R.post(`${API}/customers`, { headers: auth(), data: { displayName: 'K', email: null, phone: null, street: null, postalCode: '20095', city: 'HH', emailConsent: false, notes: null } })).json()
  const prop = await (await R.post(`${API}/customers/${cust.id}/properties`, { headers: auth(), data: { customerId: cust.id, label: 'O', street: null, postalCode: null, city: null, accessNotes: null } })).json()
  const cats = await (await R.get(`${API}/asset-categories`, { headers: auth() })).json()
  const asset = await (await R.post(`${API}/properties/${prop.id}/assets`, { headers: auth(), data: { propertyId: prop.id, roomId: null, categoryId: cats.find((c) => c.name.startsWith('Gastherme')).id, label: 'Therme', manufacturer: null, model: null, serialNumber: null, installedOn: null } })).json()
  const last = new Date(); last.setMonth(last.getMonth() - 13)
  await R.put(`${API}/assets/${asset.id}/plan`, { headers: auth(), data: { assetId: asset.id, intervalMonths: 12, preferredMonth: null, isActive: true, lastCompletedOn: last.toISOString().slice(0, 10) } })
  const task = (await (await R.get(`${API}/tasks`, { headers: auth() })).json()).find((t) => t.assetLabel === 'Therme')
  const cpid = crypto.randomUUID()
  const proto = await (await R.post(`${API}/tasks/${task.id}/protocol`, { headers: { ...auth(), 'Idempotency-Key': cpid }, data: { clientProtocolId: cpid } })).json()
  const itemId = proto.items[0].id
  check(!!itemId, 'Protokoll gestartet')

  const page = await ctx.newPage()
  await page.goto(APP, { waitUntil: 'domcontentloaded' })
  await page.getByRole('button', { name: 'Anmelden' }).first().click()
  await page.locator('input[type=email]').fill(email)
  await page.locator('input[type=password]').fill(password)
  await page.locator('button[type=submit]').click()
  await page.waitForSelector('nav', { timeout: 15000 })
  await page.evaluate((id) => { window.history.pushState({}, '', `/protokoll/${id}`); window.dispatchEvent(new PopStateEvent('popstate')) }, proto.id)
  await page.waitForSelector('text=Wartungsprotokoll', { timeout: 15000 })

  // OFFLINE einen Mangel MIT Foto erfassen
  await ctx.setOffline(true)
  await page.waitForFunction(() => navigator.onLine === false, null, { timeout: 5000 })
  await page.getByRole('button', { name: '! Mangel' }).first().click()
  await page.getByPlaceholder('Was wurde festgestellt? *').fill('Riss (offline)')
  // Auf den Datei-Input IM Mangel-Dialog einschränken (die Seite trägt seit ⑤ auch den
  // Wartungsfoto-Input „Foto aufnehmen").
  await page.locator('[role=dialog] input[type=file]').setInputFiles({ name: 'm.jpg', mimeType: 'image/jpeg', buffer: JPG })
  await page.waitForSelector('img[alt=Mangelfoto]', { timeout: 8000 })
  await page.getByRole('button', { name: 'Mangel speichern' }).click()
  await page.waitForTimeout(700)

  // Durabilität: 'photo'-Outbox-Eintrag + Blob im 'photos'-Store
  const kinds = await outboxKinds(page)
  check(kinds.includes('photo'), `Outbox hält den Foto-Upload (${kinds.join('+')})`)
  check((await photoBlobCount(page)) >= 1, 'Foto-Blob durabel in IndexedDB (überlebt App-Schließen)')

  // ONLINE zurück → Auto-Sync → Server hat das Foto (025: über die /photos-Liste)
  await ctx.setOffline(false)
  await page.waitForTimeout(4000)
  const list = await (await R.get(`${API}/protocols/${proto.id}/items/${itemId}/photos`, { headers: auth() })).json()
  check(list.photoIds.length >= 1, `Server hat das offline erfasste Foto (${list.photoIds.length})`)
  const img = await R.get(`${API}/protocols/${proto.id}/items/${itemId}/photos/${list.photoIds[0]}`, { headers: auth() })
  check(img.status() === 200 && (await img.body()).length > 0, `Foto ist echtes Bild (${(await img.body()).length} Bytes)`)
} catch (e) {
  console.error('FEHLER:', e.message); ok = false
} finally {
  await browser.close()
}
console.log(ok ? '\nOFFLINE-PHOTO-E2E GRÜN' : '\nOFFLINE-PHOTO-E2E ROT')
process.exit(ok ? 0 : 1)
