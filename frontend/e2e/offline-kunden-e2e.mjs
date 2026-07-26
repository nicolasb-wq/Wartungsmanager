// Offline-Härtung — Kunden/Objekte offline EINSEHBAR (Read-Cache).
// Beweist: eine online geöffnete Kundenakte (Kunde + Objekt) liegt durabel in
// IndexedDB ('reads') und bleibt im Funkloch bei client-seitiger Navigation
// sichtbar — samt Offline-Hinweis. (Voller Reload loggt auf dem WEB offline aus —
// s. Stufe 2.2; hier zählt: die Daten sind offline verfügbar.)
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
const email = `kunden-${Date.now()}@test.de`, password = 'passwort-123456'
let token = ''
const auth = () => ({ Authorization: `Bearer ${token}`, 'Content-Type': 'application/json' })

const readsHas = (page, key) => page.evaluate((k) => new Promise((res) => {
  const q = indexedDB.open('wm-offline')
  q.onsuccess = () => { const db = q.result   // Z-28: Verbindung schliessen
    const fertig = (v) => { try { db.close() } catch { /* egal */ } res(v) }
    if (!db.objectStoreNames.contains('reads')) return fertig(false)
    const t = db.transaction('reads', 'readonly').objectStore('reads').get(k)
    t.onsuccess = () => fertig(t.result != null); t.onerror = () => fertig(false) }
  q.onerror = () => res(false)
}), key)

try {
  // 1) Seed: Kunde + Objekt (+ Anlage, damit die Akte etwas zeigt)
  token = (await (await R.post(`${API}/auth/register`, { data: { orgName: 'Kunden', email, password } })).json()).token
  const cust = await (await R.post(`${API}/customers`, { headers: auth(), data: { displayName: 'Familie Muster', email: null, phone: null, street: 'Weg 1', postalCode: '20095', city: 'HH', emailConsent: false, notes: null } })).json()
  const prop = await (await R.post(`${API}/customers/${cust.id}/properties`, { headers: auth(), data: { customerId: cust.id, label: 'Haus Nord', street: null, postalCode: null, city: null, accessNotes: null } })).json()
  const cats = await (await R.get(`${API}/asset-categories`, { headers: auth() })).json()
  await R.post(`${API}/properties/${prop.id}/assets`, { headers: auth(), data: { propertyId: prop.id, roomId: null, categoryId: cats.find((c) => c.name.startsWith('Gastherme')).id, label: 'Therme', manufacturer: null, model: null, serialNumber: null, installedOn: null } })
  check(!!cust.id, 'Kunde + Objekt + Anlage geseedet')

  // 2) Online in die Kundenakte (cacht Kunde, Objekte, Räume/Anlagen/Kategorien)
  const page = await ctx.newPage()
  await page.goto(APP, { waitUntil: 'domcontentloaded' })
  await page.getByRole('button', { name: 'Anmelden' }).first().click()
  await page.locator('input[type=email]').fill(email)
  await page.locator('input[type=password]').fill(password)
  await page.locator('button[type=submit]').click()
  await page.waitForSelector('nav', { timeout: 15000 })
  await page.evaluate((cid) => { window.history.pushState({}, '', `/kunden/${cid}`); window.dispatchEvent(new PopStateEvent('popstate')) }, cust.id)
  await page.waitForSelector('text=Familie Muster', { timeout: 15000 })
  await page.waitForSelector('text=Haus Nord', { timeout: 15000 })
  await page.waitForFunction(async () => {
    const q = await new Promise((res) => { const r = indexedDB.open('wm-offline'); r.onsuccess = () => { const db = r.result; const fertig = (v) => { try { db.close() } catch { /* egal */ } res(v) }; if (!db.objectStoreNames.contains('reads')) return fertig(false); const t = db.transaction('reads', 'readonly').objectStore('reads').getAllKeys(); t.onsuccess = () => fertig(t.result.some((k) => String(k).startsWith('customer:'))); t.onerror = () => fertig(false) }; r.onerror = () => res(false) })
    return q
  }, null, { timeout: 8000 })
  check(await readsHas(page, `customer:${cust.id}`), 'Kundenakte online im Cache (customer:*)')
  check(await readsHas(page, `properties:${cust.id}`), 'Objekte online im Cache (properties:*)')

  // 3) OFFLINE + client-seitig weg und zurück → Akte kommt aus dem Cache
  await ctx.setOffline(true)
  await page.waitForFunction(() => navigator.onLine === false, null, { timeout: 5000 })
  await page.evaluate(() => { window.history.pushState({}, '', '/heute'); window.dispatchEvent(new PopStateEvent('popstate')) })
  await page.evaluate((cid) => { window.history.pushState({}, '', `/kunden/${cid}`); window.dispatchEvent(new PopStateEvent('popstate')) }, cust.id)
  await page.waitForSelector('text=Familie Muster', { timeout: 15000 })
  await page.waitForTimeout(600)

  check((await page.locator('text=Familie Muster').count()) > 0, 'Kunde offline weiterhin sichtbar')
  check((await page.locator('text=Haus Nord').count()) > 0, 'Objekt offline weiterhin sichtbar')
  check((await page.locator('text=/📴 Offline/').count()) > 0, 'Offline-Hinweis sichtbar')
} catch (e) {
  console.error('FEHLER:', e.message); ok = false
} finally {
  await browser.close()
}
console.log(ok ? '\nOFFLINE-KUNDEN-E2E GRÜN' : '\nOFFLINE-KUNDEN-E2E ROT')
process.exit(ok ? 0 : 1)
