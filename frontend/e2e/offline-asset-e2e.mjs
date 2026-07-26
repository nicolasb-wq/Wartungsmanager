// ADR-0023 — Offline-Schreiben von Anlagen-Stammdaten.
// Beweist den vollen Funkloch-Round-Trip: eine Anlage OFFLINE anlegen → sie liegt
// durabel in der IndexedDB-Outbox ('assetOutbox') und ist sofort sichtbar (Overlay)
// → Reconnect → Auto-Sync legt sie am Server an → GET am Server liefert sie.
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
const email = `asset-${Date.now()}@test.de`, password = 'passwort-123456'
let token = ''
const auth = () => ({ Authorization: `Bearer ${token}`, 'Content-Type': 'application/json' })

// Anzahl Einträge in einem IndexedDB-Store (ohne feste Version öffnen).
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

try {
  // 1) Seed: Kunde + Objekt (die Anlage entsteht offline über die UI).
  token = (await (await R.post(`${API}/auth/register`, { data: { orgName: 'Anlagen', email, password } })).json()).token
  const cust = await (await R.post(`${API}/customers`, { headers: auth(), data: { displayName: 'Firma Keller', email: null, phone: null, street: null, postalCode: null, city: null, emailConsent: false, notes: null } })).json()
  const prop = await (await R.post(`${API}/customers/${cust.id}/properties`, { headers: auth(), data: { customerId: cust.id, label: 'Betriebshof', street: null, postalCode: null, city: null, accessNotes: null } })).json()
  check(!!prop.id, 'Kunde + Objekt geseedet')

  // 2) Online anmelden + Kundenakte öffnen (cacht die (leere) Anlagenliste des Objekts).
  const page = await ctx.newPage()
  await page.goto(APP, { waitUntil: 'domcontentloaded' })
  await page.getByRole('button', { name: 'Anmelden' }).first().click()
  await page.locator('input[type=email]').fill(email)
  await page.locator('input[type=password]').fill(password)
  await page.locator('button[type=submit]').click()
  await page.waitForSelector('nav', { timeout: 15000 })
  await page.evaluate((cid) => { window.history.pushState({}, '', `/kunden/${cid}`); window.dispatchEvent(new PopStateEvent('popstate')) }, cust.id)
  await page.waitForSelector('text=Betriebshof', { timeout: 15000 })
  await page.waitForTimeout(500)   // Anlagenliste online geladen + gecacht

  // 3) OFFLINE: eine Anlage über die UI anlegen.
  await ctx.setOffline(true)
  await page.waitForFunction(() => navigator.onLine === false, null, { timeout: 5000 })
  await page.getByRole('button', { name: '+ Anlage' }).first().click()
  await page.getByRole('button', { name: 'Ohne Katalogtyp fortfahren' }).click()
  await page.getByLabel('Bezeichnung', { exact: false }).fill('Notstromaggregat (Funkloch)')
  await page.getByRole('button', { name: 'Speichern' }).click()
  await page.waitForSelector('text=Notstromaggregat (Funkloch)', { timeout: 10000 })
  check(true, 'Anlage offline in der UI sichtbar (Overlay)')
  check((await storeCount(page, 'assetOutbox')) >= 1, 'Anlage liegt durabel in der Outbox (assetOutbox)')

  // 4) Server hat sie noch NICHT (offline).
  const before = await (await R.get(`${API}/properties/${prop.id}/assets`, { headers: auth() })).json()
  check(before.length === 0, 'Server kennt die Anlage vor dem Sync nicht')

  // 5) RECONNECT → Auto-Sync (online-Event) legt sie am Server an.
  await ctx.setOffline(false)
  await page.waitForFunction(() => navigator.onLine === true, null, { timeout: 5000 })
  let served = []
  for (let i = 0; i < 30; i++) {
    served = await (await R.get(`${API}/properties/${prop.id}/assets`, { headers: auth() })).json()
    if (served.length >= 1) break
    await page.waitForTimeout(500)
  }
  check(served.length === 1 && served[0].label === 'Notstromaggregat (Funkloch)',
    'Server hat die offline angelegte Anlage nach dem Sync')
  await page.waitForTimeout(500)
  check((await storeCount(page, 'assetOutbox')) === 0, 'Outbox nach dem Sync leer')
} catch (e) {
  console.error('FEHLER:', e.message); ok = false
} finally {
  await browser.close()
}
console.log(ok ? '\nOFFLINE-ASSET-E2E GRÜN' : '\nOFFLINE-ASSET-E2E ROT')
process.exit(ok ? 0 : 1)
