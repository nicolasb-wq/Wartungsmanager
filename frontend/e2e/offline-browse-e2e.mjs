// Offline-Härtung — Aufgaben offline EINSEHBAR (Read-Through-Cache).
// Beweist: Eine online geladene Aufgabenliste liegt DURABEL in IndexedDB
// (Store 'reads') und ist im Funkloch bei client-seitiger Navigation weiterhin
// da — samt sichtbarem Offline-Hinweis. (Voller Reload ist auf dem WEB bewusst
// nicht Teil des Tests: dort loggt der Token-Refresh offline aus — das behebt
// erst die native App, Stufe 2.2. Hier zählt: die Daten sind offline verfügbar.)
//
// Voraussetzung: laufende API (:5000) + Vite-Dev real (:5173). Umgebung wie die
// übrigen e2e: WM_NODE_MODULES, WM_CHROMIUM, APP_URL.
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
const email = `browse-${Date.now()}@test.de`, password = 'passwort-123456'
let token = ''
const auth = () => ({ Authorization: `Bearer ${token}`, 'Content-Type': 'application/json' })

// WICHTIG: OHNE Versionsnummer öffnen — sonst könnte dieser Test-Zugriff die DB
// mit falschem Schema anlegen und die App-Stores zerstören. Die App bestimmt das
// Schema; wir lesen nur, wenn der Store schon existiert.
const readsTasks = (page) => page.evaluate(async () => {
  // Z-31: `indexedDB.open(name)` OHNE Version legt eine NICHT vorhandene Datenbank bei
  // Version 1 an — ganz ohne Stores. Genau das, was der Kommentar oben verhindern wollte.
  // Gewinnt die Sonde das Rennen gegen die App, muss die App anschliessend von 1 auf 6
  // hochziehen, und solange die Sonden-Verbindung noch offen ist, ist dieses Upgrade
  // BLOCKIERT. Deshalb: erst nachsehen, ob es die Datenbank überhaupt gibt.
  const vorhanden = (await indexedDB.databases()).some((d) => d.name === 'wm-offline')
  if (!vorhanden) return -1        // noch nicht bereit — die Schleife draussen wartet
  return new Promise((res) => {
  const r = indexedDB.open('wm-offline')
  r.onsuccess = () => {
    const db = r.result
    // Z-28: Verbindung IMMER schliessen (siehe offline-start-e2e).
    const fertig = (v) => { try { db.close() } catch { /* egal */ } res(v) }
    if (!db.objectStoreNames.contains('reads')) { fertig(-1); return }
    const t = db.transaction('reads', 'readonly').objectStore('reads').get('tasks')
    t.onsuccess = () => fertig(Array.isArray(t.result) ? t.result.length : -1)
    t.onerror = () => fertig(-1)
  }
  r.onerror = () => res(-1)
  })
})

try {
  // 1) Seed: Betrieb → Kunde → Objekt → Anlage → fälliger Task
  token = (await (await R.post(`${API}/auth/register`, { data: { orgName: 'Browse', email, password } })).json()).token
  const cust = await (await R.post(`${API}/customers`, { headers: auth(), data: { displayName: 'K', email: null, phone: null, street: null, postalCode: '20095', city: 'HH', emailConsent: false, notes: null } })).json()
  const prop = await (await R.post(`${API}/customers/${cust.id}/properties`, { headers: auth(), data: { customerId: cust.id, label: 'O', street: null, postalCode: null, city: null, accessNotes: null } })).json()
  const cats = await (await R.get(`${API}/asset-categories`, { headers: auth() })).json()
  const asset = await (await R.post(`${API}/properties/${prop.id}/assets`, { headers: auth(), data: { propertyId: prop.id, roomId: null, categoryId: cats.find((c) => c.name.startsWith('Gastherme')).id, label: 'Therme', manufacturer: null, model: null, serialNumber: null, installedOn: null } })).json()
  const last = new Date(); last.setMonth(last.getMonth() - 13)
  await R.put(`${API}/assets/${asset.id}/plan`, { headers: auth(), data: { assetId: asset.id, intervalMonths: 12, preferredMonth: null, isActive: true, lastCompletedOn: last.toISOString().slice(0, 10) } })
  const tasks = await (await R.get(`${API}/tasks`, { headers: auth() })).json()
  check(tasks.some((t) => t.assetLabel === 'Therme'), `Task erzeugt (${tasks.length} in der Liste)`)

  // 2) In der App anmelden, client-seitig nach /heute (lädt + cacht die Task-Liste)
  const page = await ctx.newPage()
  const verkehr = []
  const konsole = []
  page.on('response', (r) => { if (r.url().includes('/api/v1/')) verkehr.push(`${r.status()} ${r.request().method()} ${r.url().replace(APP, '')}`) })
  page.on('requestfailed', (r) => { if (r.url().includes('/api/v1/')) verkehr.push(`FAIL(${r.failure()?.errorText}) ${r.method()} ${r.url().replace(APP, '')}`) })
  page.on('console', (m2) => { if (m2.type() === 'error' || m2.type() === 'warning') konsole.push(`${m2.type()}: ${m2.text().slice(0, 200)}`) })
  page.on('pageerror', (e) => konsole.push(`pageerror: ${e.message.slice(0, 200)}`))
  await page.goto(APP, { waitUntil: 'domcontentloaded' })
  await page.getByRole('button', { name: 'Anmelden' }).first().click()
  await page.locator('input[type=email]').fill(email)
  await page.locator('input[type=password]').fill(password)
  await page.locator('button[type=submit]').click()
  await page.waitForSelector('nav', { timeout: 15000 })
  await page.evaluate(() => { window.history.pushState({}, '', '/heute'); window.dispatchEvent(new PopStateEvent('popstate')) })
  await page.waitForSelector('text=Heute', { timeout: 15000 })
  // Robust pollen statt Einzel-Schnappschuss: der Read-Through-Cache schreibt
  // ASYNCHRON (fire-and-forget nach dem Fetch) — ein einzelner Read direkt nach der
  // Navigation kann das Schreibfenster verpassen (⇒ 'tasks' noch nicht da ⇒ -1).
  let cachedOnline = -1
  for (let i = 0; i < 40 && cachedOnline < 1; i++) {
    cachedOnline = await readsTasks(page)
    if (cachedOnline < 1) await page.waitForTimeout(250)
  }
  check(cachedOnline >= 1, `Aufgabenliste online in IndexedDB gecacht (${cachedOnline} Einträge, überlebt App-Schließen)`)
  if (cachedOnline < 1) {
    // Beweisaufnahme statt Raten: -1 heißt nur „nicht lesbar". WARUM, sagen erst diese Zeilen.
    const lage = await page.evaluate(async () => {
      const dbs = await indexedDB.databases()
      const wm = dbs.find((d) => d.name === 'wm-offline')
      if (!wm) return { dbs: dbs.map((d) => `${d.name}@${d.version}`).join(',') || '(keine)' }
      return await new Promise((res) => {
        const r = indexedDB.open('wm-offline')
        r.onsuccess = () => {
          const db = r.result
          const stores = [...db.objectStoreNames].join(',')
          db.close()
          res({ version: wm.version, stores: stores || '(keine)' })
        }
        r.onerror = () => res({ version: wm.version, stores: 'open-Fehler' })
        r.onblocked = () => res({ version: wm.version, stores: 'BLOCKIERT' })
      })
    })
    console.log(`  [DIAGNOSE] IndexedDB: ${JSON.stringify(lage)}`)
    console.log(`  [DIAGNOSE] API-Verkehr (letzte 12):`)
    for (const z of verkehr.slice(-12)) console.log(`      ${z}`)
    console.log(`  [DIAGNOSE] Konsole (letzte 8):`)
    for (const z of konsole.slice(-8)) console.log(`      ${z}`)
  }

  // 3) OFFLINE + client-seitig wegnavigieren und zurück → Liste kommt aus dem Cache
  await ctx.setOffline(true)
  await page.waitForFunction(() => navigator.onLine === false, null, { timeout: 5000 })
  await page.evaluate(() => { window.history.pushState({}, '', '/kunden'); window.dispatchEvent(new PopStateEvent('popstate')) })
  await page.evaluate(() => { window.history.pushState({}, '', '/heute'); window.dispatchEvent(new PopStateEvent('popstate')) })
  await page.waitForSelector('text=Heute', { timeout: 15000 })
  await page.waitForTimeout(800)   // Query refetch (networkMode always) → Read-Cache

  check((await page.locator('text=/Offline — zwischengespeicherter Stand/').count()) > 0, 'Offline-Hinweis sichtbar (Seite lädt offline, kein Logout bei Client-Nav)')
  const cachedOffline = await readsTasks(page)
  check(cachedOffline >= 1, `Aufgaben offline weiterhin verfügbar (${cachedOffline} aus dem Cache)`)
} catch (e) {
  console.error('FEHLER:', e.message); ok = false
} finally {
  await browser.close()
}
console.log(ok ? '\nOFFLINE-BROWSE-E2E GRÜN' : '\nOFFLINE-BROWSE-E2E ROT')
process.exit(ok ? 0 : 1)
