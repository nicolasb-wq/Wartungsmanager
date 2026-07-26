// Offline-Härtung — ein NEUES Protokoll im Funkloch STARTEN (Ansatz A).
// Beweist den ganzen Weg: Vorlage online vorgeladen → offline lokales Gerüst
// gebaut + Punkt erfasst (durabel in IndexedDB, Client-Protokoll-Id) → bei
// Reconnect adoptiert der Server das Protokoll unter DERSELBEN Id und die offline
// erfassten Werte landen per Positions-Reconciliation am richtigen Prüfpunkt.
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
const email = `ostart-${Date.now()}@test.de`, password = 'passwort-123456'
let token = ''
const auth = () => ({ Authorization: `Bearer ${token}`, 'Content-Type': 'application/json' })

try {
  // 1) Seed: Betrieb + Techniker + Anlage + fälliger, dem Techniker HEUTE terminierter Task
  token = (await (await R.post(`${API}/auth/register`, { data: { orgName: 'OStart', email, password } })).json()).token
  await R.post(`${API}/users`, { headers: auth(), data: { email: `tech-${Date.now()}@test.de`, displayName: 'Monteur', role: 'technician', password } })
  const techId = (await (await R.get(`${API}/technicians`, { headers: auth() })).json())[0].id
  const cust = await (await R.post(`${API}/customers`, { headers: auth(), data: { displayName: 'K', email: null, phone: null, street: null, postalCode: '20095', city: 'HH', emailConsent: false, notes: null } })).json()
  const prop = await (await R.post(`${API}/customers/${cust.id}/properties`, { headers: auth(), data: { customerId: cust.id, label: 'O', street: null, postalCode: null, city: null, accessNotes: null } })).json()
  const cats = await (await R.get(`${API}/asset-categories`, { headers: auth() })).json()
  const asset = await (await R.post(`${API}/properties/${prop.id}/assets`, { headers: auth(), data: { propertyId: prop.id, roomId: null, categoryId: cats.find((c) => c.name.startsWith('Gastherme')).id, label: 'Therme', manufacturer: null, model: null, serialNumber: null, installedOn: null } })).json()
  const last = new Date(); last.setMonth(last.getMonth() - 13)
  await R.put(`${API}/assets/${asset.id}/plan`, { headers: auth(), data: { assetId: asset.id, intervalMonths: 12, preferredMonth: null, isActive: true, lastCompletedOn: last.toISOString().slice(0, 10) } })
  const task = (await (await R.get(`${API}/tasks`, { headers: auth() })).json()).find((t) => t.assetLabel === 'Therme')
  const s = new Date(); s.setHours(9, 0, 0, 0); const e = new Date(s); e.setHours(10)
  await R.post(`${API}/tasks/bulk-schedule`, { headers: auth(), data: { items: [{ taskId: task.id, technicianId: techId, start: s.toISOString(), end: e.toISOString() }], overrideConflicts: true } })
  check(!!task, 'Aufgabe dem Monteur heute terminiert')

  // 2) Online anmelden, /heute, Monteur wählen → Karte sichtbar, Vorlage wird vorgeladen
  const page = await ctx.newPage()
  // Beweisaufnahme (Etappe 6, zweite Runde): Der Fehlschlag ist reproduziert worden, und die
  // Checkliste lag im Moment des Fehlschlags NACHWEISLICH im Cache (12 Positionen). Damit ist
  // „Eintrag weg" ausgeschlossen — der Lesepfad hat ihn nicht verwertet. Offen ist nur noch,
  // WORAN er scheiterte. `createCachedRead` zieht den Cache ausschließlich bei ApiError(0);
  // JEDER andere Fehler wird durchgereicht und in Heute.starten() verschluckt. Deshalb wird ab
  // hier der API-Verkehr und alles mitgeschrieben, was die Seite in die Konsole schreibt.
  const verkehr = []
  const konsole = []
  page.on('response', (r) => {
    if (r.url().includes('/api/v1/')) verkehr.push(`${r.status()} ${r.request().method()} ${r.url().replace(APP, '')}`)
  })
  page.on('requestfailed', (r) => {
    if (r.url().includes('/api/v1/')) verkehr.push(`FAIL(${r.failure()?.errorText}) ${r.method()} ${r.url().replace(APP, '')}`)
  })
  page.on('console', (m) => { if (m.type() === 'error' || m.type() === 'warning') konsole.push(`${m.type()}: ${m.text().slice(0, 200)}`) })
  page.on('pageerror', (e) => konsole.push(`pageerror: ${e.message.slice(0, 200)}`))
  await page.goto(APP, { waitUntil: 'domcontentloaded' })
  await page.getByRole('button', { name: 'Anmelden' }).first().click()
  await page.locator('input[type=email]').fill(email)
  await page.locator('input[type=password]').fill(password)
  await page.locator('button[type=submit]').click()
  await page.waitForSelector('nav', { timeout: 15000 })
  await page.evaluate(() => { window.history.pushState({}, '', '/heute'); window.dispatchEvent(new PopStateEvent('popstate')) })
  await page.getByRole('combobox', { name: 'Techniker' }).selectOption({ label: 'Monteur' })
  await page.waitForSelector('text=Wartung starten', { timeout: 15000 })

  // Vorlage im Cache? (Offline-Start braucht sie) — 'reads' → checklist:<taskId>
  // Z-28: Diese Sonde war der Verursacher. `waitForFunction` pollt standardmässig auf
  // requestAnimationFrame — rund 60 Mal je Sekunde — und JEDER Durchlauf oeffnete eine
  // weitere IndexedDB-Verbindung, die NIE geschlossen wurde. Bis der Vorwaermlauf fertig
  // war, hingen so hunderte offene Verbindungen an derselben Datenbank. Unter Last kippte
  // dann die Verbindung der App selbst — und der Klick auf „Offline starten" bekam den
  // gecachten Eintrag nicht mehr zu fassen, obwohl er nachweislich dalag.
  // Also: Verbindung schliessen UND langsamer pollen.
  await page.waitForFunction((tid) => new Promise((res) => {
    const q = indexedDB.open('wm-offline')
    q.onsuccess = () => { const db = q.result
      const fertig = (v) => { try { db.close() } catch { /* egal */ } res(v) }
      if (!db.objectStoreNames.contains('reads')) return fertig(false)
      const t = db.transaction('reads', 'readonly').objectStore('reads').get('checklist:' + tid)
      t.onsuccess = () => fertig(Array.isArray(t.result) && t.result.length > 0); t.onerror = () => fertig(false) }
    q.onerror = () => res(false)
  }), task.id, { timeout: 8000, polling: 250 })
  check(true, 'Checkliste online vorgeladen (im Cache)')

  // 3) OFFLINE ein NEUES Protokoll starten
  await ctx.setOffline(true)
  await page.waitForFunction(() => navigator.onLine === false, null, { timeout: 5000 })
  const knoepfe = await page.getByRole('button', { name: 'Offline starten' }).count()
  verkehr.push(`--- ab hier offline, ${knoepfe} Start-Knopf/Knöpfe sichtbar, erwartete Task ${task.id} ---`)
  await page.getByRole('button', { name: 'Offline starten' }).click()
  // Zweitprüfung Etappe 2: Dieser Schritt ist im GESAMTLAUF zweimal in einen Timeout gelaufen,
  // isoliert und im reinen E2E-Lauf aber jedes Mal grün — auch unter erzwungener CPU-Last.
  // Die Ursache ist offen. Statt die Wartezeit hochzudrehen oder einen Retry einzubauen (beides
  // würde den Befund verstecken), sammelt der Fehlerfall hier BEWEISE: den sichtbaren Seitentext,
  // die URL und den Zustand der Outbox. Steht dort die Meldung „offline noch nie geöffnet", ist es
  // der Checklisten-Cache; steht dort nichts, hängt der Start selbst.
  try {
    await page.waitForSelector('text=Wartungsprotokoll', { timeout: 15000 })
  } catch (e) {
    const url = page.url()
    const text = ((await page.locator('#hauptinhalt').textContent()) ?? '').replace(/\s+/g, ' ').slice(0, 400)
    const outbox = await page.evaluate(() => new Promise((res) => {
      const q = indexedDB.open('wm-offline')
      q.onsuccess = () => {
        const db = q.result
        const fertig = (v) => { try { db.close() } catch { /* egal */ } res(v) }
        if (!db.objectStoreNames.contains('outbox')) return fertig('kein outbox-Store')
        const t = db.transaction('outbox', 'readonly').objectStore('outbox').getAll()
        t.onsuccess = () => fertig(t.result.map((x) => x.kind).join('+') || '(leer)')
        t.onerror = () => fertig('Lesefehler')
      }
      q.onerror = () => res('open-Fehler')
    })).catch(() => 'nicht lesbar')
    // Entscheidende Zusatzmessung: liegt die Checkliste im Moment des Fehlschlags NOCH im Cache?
    // Ja  ⇒ der Lesepfad hat sie nicht verwertet (Produktfehler im Read-Through-Cache).
    // Nein ⇒ der Eintrag ist zwischen Vorwärmen und Klick verschwunden.
    const cacheStand = await page.evaluate((tid) => new Promise((res) => {
      const q = indexedDB.open('wm-offline')
      q.onsuccess = () => {
        const db = q.result
        const fertig = (v) => { try { db.close() } catch { /* egal */ } res(v) }
        if (!db.objectStoreNames.contains('reads')) return fertig('kein reads-Store')
        const t = db.transaction('reads', 'readonly').objectStore('reads').get('checklist:' + tid)
        t.onsuccess = () => fertig(Array.isArray(t.result) ? `${t.result.length} Positionen` : String(t.result))
        t.onerror = () => fertig('Lesefehler')
      }
      q.onerror = () => res('open-Fehler')
    }), task.id).catch(() => 'nicht lesbar')
    console.log(`  [DIAGNOSE] Checkliste im Cache: ${cacheStand}`)
    console.log(`  [DIAGNOSE] API-Verkehr (letzte 14):`)
    for (const z of verkehr.slice(-14)) console.log(`      ${z}`)
    console.log(`  [DIAGNOSE] Konsole (letzte 10):`)
    for (const z of konsole.slice(-10)) console.log(`      ${z}`)
    console.log(`  [DIAGNOSE] URL=${url}`)
    console.log(`  [DIAGNOSE] Outbox=${outbox}`)
    console.log(`  [DIAGNOSE] Seitentext="${text}"`)
    throw e
  }
  const protocolId = await page.evaluate(() => location.pathname.split('/').pop())
  check(!!protocolId, `Offline-Protokoll lokal gestartet (${protocolId?.slice(0, 8)}…)`)

  // 4) Offline einen Punkt erfassen (n. a.)
  await page.getByRole('button', { name: 'n. a.' }).nth(0).click()
  await page.waitForTimeout(600)
  const outbox = await page.evaluate(() => new Promise((res) => {
    const q = indexedDB.open('wm-offline')
    q.onsuccess = () => { const db = q.result   // Z-28: Verbindung schliessen
      const fertig = (v) => { try { db.close() } catch { /* egal */ } res(v) }
      const t = db.transaction('outbox', 'readonly').objectStore('outbox').getAll()
      t.onsuccess = () => fertig(t.result.map((x) => x.kind)); t.onerror = () => fertig([]) }
    q.onerror = () => res([])
  }))
  check(outbox.includes('start') && outbox.includes('patch'), `Outbox hält Start + Erfassung durabel (${outbox.join('+')})`)

  // 5) ONLINE zurück → Sync → Server hat das Protokoll unter DERSELBEN Id, mit dem Punkt
  await ctx.setOffline(false)
  await page.waitForTimeout(4000)
  const server = await (await R.get(`${API}/protocols/${protocolId}`, { headers: auth() })).json()
  check(server.id === protocolId, 'Server hat das Protokoll unter der Client-Id adoptiert')
  const na = (server.items || []).filter((i) => i.result === 'na').length
  check(na >= 1, `Offline erfasster Punkt am richtigen Prüfpunkt synchronisiert (${na} × n.a.)`)
} catch (e) {
  console.error('FEHLER:', e.message); ok = false
} finally {
  await browser.close()
}
console.log(ok ? '\nOFFLINE-START-E2E GRÜN' : '\nOFFLINE-START-E2E ROT')
process.exit(ok ? 0 : 1)
