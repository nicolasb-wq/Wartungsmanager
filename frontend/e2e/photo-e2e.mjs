// ADR-0022 (Layer 2) — Mangelfoto BINÄR online end-to-end.
// Beweist den echten Weg im Browser: Datei wählen → compressPhoto (Canvas→JPEG-
// Blob) → Upload (multipart) → Server hält die Bytes → hasPhoto am Mangel. Kein
// data-URL mehr im Patch.
import { createRequire } from 'module'

const nodeModules = process.env.WM_NODE_MODULES || '/opt/node22/lib/node_modules/'
const chromiumPath = process.env.WM_CHROMIUM || '/opt/pw-browsers/chromium'
const APP = process.env.APP_URL || 'http://localhost:5173'
const API = `${APP}/api/v1`
const require = createRequire(nodeModules.endsWith('/') ? nodeModules : nodeModules + '/')
const { chromium, request } = require('playwright')

let ok = true
const check = (c, m) => { console.log(`  ${c ? '✓' : '✗'} ${m}`); if (!c) ok = false }

// Minimales, valides 1×1-JPEG (von createImageBitmap dekodierbar).
const JPG = Buffer.from('/9j/4AAQSkZJRgABAQEAYABgAAD/2wBDAAgGBgcGBQgHBwcJCQgKDBQNDAsLDBkSEw8UHRofHh0aHBwgJC4nICIsIxwcKDcpLDAxNDQ0Hyc5PTgyPC4zNDL/wAALCAABAAEBAREA/8QAFAABAAAAAAAAAAAAAAAAAAAAAv/EABQQAQAAAAAAAAAAAAAAAAAAAAD/2gAIAQEAAD8AfwD/2Q==', 'base64')

const browser = await chromium.launch({ executablePath: chromiumPath, args: ['--no-sandbox'] })
const R = await request.newContext({ baseURL: APP })
const ctx = await browser.newContext({ baseURL: APP })
const email = `photo-${Date.now()}@test.de`, password = 'passwort-123456'
let token = ''
const auth = () => ({ Authorization: `Bearer ${token}`, 'Content-Type': 'application/json' })

try {
  // Seed: Betrieb → Kunde → Objekt → Anlage → Task → Protokoll
  token = (await (await R.post(`${API}/auth/register`, { data: { orgName: 'Photo', email, password } })).json()).token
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

  // Anmelden + ins Protokoll
  const page = await ctx.newPage()
  page.on('pageerror', (e) => console.log('  [pageerror]', e.message))
  page.on('console', (m) => { if (m.type() === 'error') console.log('  [console.error]', m.text().slice(0,160)) })
  await page.goto(APP, { waitUntil: 'domcontentloaded' })
  await page.getByRole('button', { name: 'Anmelden' }).first().click()
  await page.locator('input[type=email]').fill(email)
  await page.locator('input[type=password]').fill(password)
  await page.locator('button[type=submit]').click()
  await page.waitForSelector('nav', { timeout: 15000 })
  await page.evaluate((id) => { window.history.pushState({}, '', `/protokoll/${id}`); window.dispatchEvent(new PopStateEvent('popstate')) }, proto.id)
  await page.waitForSelector('text=Wartungsprotokoll', { timeout: 15000 })

  // Ersten Punkt auf „Mangel" → Dialog, Beschreibung + ZWEI Fotos wählen (025).
  // Fotos werden LIVE hochgeladen (nicht erst bei „Mangel speichern").
  await page.getByRole('button', { name: '! Mangel' }).first().click()
  await page.getByPlaceholder('Was wurde festgestellt? *').fill('Riss im Wärmetauscher')
  // Auf den Datei-Input IM Mangel-Dialog einschränken (die Seite trägt seit ⑤ auch den
  // Wartungsfoto-Input „Foto aufnehmen").
  await page.locator('[role=dialog] input[type=file]').setInputFiles({ name: 'm1.jpg', mimeType: 'image/jpeg', buffer: JPG })
  await page.waitForSelector('img[alt=Mangelfoto]', { timeout: 8000 })
  await page.locator('[role=dialog] input[type=file]').setInputFiles({ name: 'm2.jpg', mimeType: 'image/jpeg', buffer: JPG })
  await page.waitForFunction(() => document.querySelectorAll('img[alt=Mangelfoto]').length >= 2, null, { timeout: 8000 })
  check(true, 'Zwei Fotos gewählt + komprimiert (Live-Upload, Thumbnails)')
  await page.getByRole('button', { name: 'Mangel speichern' }).click()
  await page.waitForTimeout(1000)

  // Server: zwei Foto-Ids am Prüfpunkt, Bytes abrufbar, defect.photoIds trägt beide.
  const list = await (await R.get(`${API}/protocols/${proto.id}/items/${itemId}/photos`, { headers: auth() })).json()
  check(list.photoIds.length === 2, `Server hält 2 Fotos (${list.photoIds.length})`)
  const img = await R.get(`${API}/protocols/${proto.id}/items/${itemId}/photos/${list.photoIds[0]}`, { headers: auth() })
  const bytes = await img.body()
  check(img.status() === 200 && bytes.length > 0 && (img.headers()['content-type'] || '').startsWith('image/'),
    `Foto ist echtes Bild (${bytes.length} Bytes, ${img.headers()['content-type']})`)
  const server = await (await R.get(`${API}/protocols/${proto.id}`, { headers: auth() })).json()
  check(server.items.find((i) => i.id === itemId)?.defect?.photoIds?.length === 2, 'defect.photoIds trägt beide')
} catch (e) {
  console.error('FEHLER:', e.message); ok = false
} finally {
  await browser.close()
}
console.log(ok ? '\nPHOTO-E2E GRÜN' : '\nPHOTO-E2E ROT')
process.exit(ok ? 0 : 1)
