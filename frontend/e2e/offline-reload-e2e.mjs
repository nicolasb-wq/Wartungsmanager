// ADR-0024 — Web-Offline-Reload. Beweist gegen den PROD-Preview (Service Worker
// aktiv), dass ein VOLLER Reload OHNE Netz (a) die App-Shell aus dem SW-Cache lädt
// und (b) die Sitzung erhalten bleibt (persistierter Access-Token) — statt auf den
// Login zu fallen. Läuft gegen `vite preview` (dist) + API, NICHT gegen den Dev-Server.
import { createRequire } from 'module'

const nodeModules = process.env.WM_NODE_MODULES || '/opt/node22/lib/node_modules/'
const chromiumPath = process.env.WM_CHROMIUM || '/opt/pw-browsers/chromium'
const APP = process.env.APP_URL || 'http://localhost:4173'
const API = `${APP}/api/v1`
const require = createRequire(nodeModules.endsWith('/') ? nodeModules : nodeModules + '/')
const { chromium, request } = require('playwright')

let ok = true
const check = (c, m) => { console.log(`  ${c ? '✓' : '✗'} ${m}`); if (!c) ok = false }

const browser = await chromium.launch({ executablePath: chromiumPath, args: ['--no-sandbox'] })
const R = await request.newContext({ baseURL: APP })
const ctx = await browser.newContext({ baseURL: APP })
const email = `reload-${Date.now()}@test.de`, password = 'passwort-123456'

try {
  // 1) Konto anlegen (API), damit sich der Browser gleich anmelden kann.
  const reg = await R.post(`${API}/auth/register`, { data: { orgName: 'Reload', email, password } })
  check(reg.ok(), 'Konto via API angelegt')

  // 2) Im Browser anmelden (setzt Cookie + persistiert den Access-Token in IndexedDB).
  const page = await ctx.newPage()
  await page.goto(APP, { waitUntil: 'domcontentloaded' })
  await page.getByRole('button', { name: 'Anmelden' }).first().click()
  await page.locator('input[type=email]').fill(email)
  await page.locator('input[type=password]').fill(password)
  await page.locator('button[type=submit]').click()
  await page.waitForSelector('nav', { timeout: 15000 })
  check(true, 'Angemeldet (Shell sichtbar)')

  // 3) Online EINMAL neu laden ⇒ der Service Worker übernimmt die Seite und hat die
  //    gehashten Assets im Precache. Danach ist der Offline-Reload deterministisch.
  await page.reload({ waitUntil: 'domcontentloaded' })
  await page.waitForSelector('nav', { timeout: 15000 })
  await page.waitForFunction(() => !!navigator.serviceWorker && !!navigator.serviceWorker.controller, null, { timeout: 15000 })
  check(true, 'Service Worker kontrolliert die Seite')
  // Access-Token liegt persistiert in IndexedDB?
  const persisted = await page.evaluate(() => new Promise((res) => {
    const q = indexedDB.open('wm-offline')
    q.onsuccess = () => { const db = q.result   // Z-28: Verbindung schliessen
      const fertig = (v) => { try { db.close() } catch { /* egal */ } res(v) }
      if (!db.objectStoreNames.contains('session')) return fertig(false)
      const t = db.transaction('session', 'readonly').objectStore('session').get('wm.session.web')
      t.onsuccess = () => fertig(!!(t.result && t.result.access)); t.onerror = () => fertig(false) }
    q.onerror = () => res(false)
  }))
  check(persisted, 'Access-Token persistiert (IndexedDB session)')

  // 4) OFFLINE + VOLLER Reload.
  await ctx.setOffline(true)
  await page.reload({ waitUntil: 'domcontentloaded' }).catch(() => {})   // Navigation offline

  // 5) Shell lädt (SW-Cache) UND Sitzung bleibt: nav sichtbar, KEIN Login-Formular.
  const navVisible = await page.waitForSelector('nav', { timeout: 15000 }).then(() => true).catch(() => false)
  check(navVisible, 'App-Shell lädt nach Offline-Reload (aus SW-Cache)')
  const loginInputs = await page.locator('input[type=password]').count()
  check(navVisible && loginInputs === 0, 'Sitzung überlebt den Offline-Reload (kein Login-Screen)')
} catch (e) {
  console.error('FEHLER:', e.message); ok = false
} finally {
  await browser.close()
}
console.log(ok ? '\nOFFLINE-RELOAD-E2E GRÜN' : '\nOFFLINE-RELOAD-E2E ROT')
process.exit(ok ? 0 : 1)
