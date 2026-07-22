// ADR-0042 — DSGVO-Auskunft als PDF, End-to-End im echten Browser. Beweist den
// Download-Flow: Admin öffnet die Kundenakte, klickt „Auskunft als PDF", der Client
// lädt /customers/{id}/export.pdf → Server rendert über Chromium → Antwort ist ein
// echtes application/pdf. (Backend-Details prüft GdprExportTests; hier der UI-Pfad.)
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
const email = `gdprpdf-${Date.now()}@test.de`, password = 'passwort-123456'
let token = ''
const auth = () => ({ Authorization: `Bearer ${token}`, 'Content-Type': 'application/json' })

try {
  // 1) Seed: Admin + ein Kunde mit PII.
  token = (await (await R.post(`${API}/auth/register`, { data: { orgName: 'GDPR-PDF', email, password } })).json()).token
  const cust = await (await R.post(`${API}/customers`, { headers: auth(), data: { displayName: 'Max Mustermann', email: 'max@example.de', phone: '+49 40 1', street: 'Musterweg 1', postalCode: '20095', city: 'Hamburg', emailConsent: false, notes: 'VIP' } })).json()
  check(!!cust.id, 'Kunde mit PII angelegt')

  // 2) Als Admin anmelden, Kundenakte öffnen.
  const page = await ctx.newPage()
  await page.goto(APP, { waitUntil: 'domcontentloaded' })
  await page.getByRole('button', { name: 'Anmelden' }).first().click()
  await page.locator('input[type=email]').fill(email)
  await page.locator('input[type=password]').fill(password)
  await page.locator('button[type=submit]').click()
  await page.waitForSelector('nav', { timeout: 15000 })
  await page.evaluate((id) => {
    window.history.pushState({}, '', `/kunden/${id}`); window.dispatchEvent(new PopStateEvent('popstate'))
  }, cust.id)

  // 3) „Auskunft als PDF" klicken und die Netzantwort prüfen.
  const btn = page.getByRole('button', { name: 'Auskunft als PDF' })
  await btn.waitFor({ timeout: 15000 })
  check(true, 'DSGVO-Auskunft-Sektion mit PDF-Knopf sichtbar (Admin)')

  const [resp] = await Promise.all([
    page.waitForResponse((r) => r.url().includes(`/customers/${cust.id}/export.pdf`), { timeout: 60000 }),
    btn.click(),
  ])
  check(resp.status() === 200, `export.pdf antwortet 200 (ist: ${resp.status()})`)
  const ctype = resp.headers()['content-type'] || ''
  check(ctype.includes('application/pdf'), `Content-Type application/pdf (ist: ${ctype})`)
  const disp = resp.headers()['content-disposition'] || ''
  check(disp.includes('attachment'), 'als Download ausgeliefert (Content-Disposition: attachment)')

  // Der Browser konsumiert den Blob-Body (resp.body() ist dann leer, Playwright-Eigenheit)
  // — die echten PDF-Bytes separat authentifiziert abrufen und die Magic prüfen.
  const raw = await (await R.get(`${API}/customers/${cust.id}/export.pdf`, { headers: auth() })).body()
  check(raw.length > 1000 && raw.slice(0, 4).toString('ascii') === '%PDF',
    `echtes PDF (Magic %PDF, ${raw.length} Bytes)`)
} catch (e) {
  console.error('FEHLER:', e.message); ok = false
} finally {
  await browser.close()
}
console.log(ok ? '\nGDPR-PDF-E2E GRÜN' : '\nGDPR-PDF-E2E ROT')
process.exit(ok ? 0 : 1)
