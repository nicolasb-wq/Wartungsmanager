// Mahnwesen (ADR-0070) — Mahnung end-to-end im ECHTEN Browser gegen die ECHTE API.
// Kunde + Rechnung seeden, Rechnung stellen, dann die Fälligkeit per DB in die Vergangenheit
// setzen (nur so wird sie „überfällig" — es gibt bewusst keinen API-Weg zum Rückdatieren).
// In der UI: Rechnung öffnen → „Zahlungserinnerung senden" erscheint → Betrags-Aufstellung
// prüfen → senden. Frisch registrierte Org ist im Testmodus ⇒ Mail an die Betriebsadresse.
// Danach ist die Stufe „Zahlungserinnerung" vermerkt und die 2. Stufe „1. Mahnung" heißt.
import { createRequire } from 'module'
import { execSync } from 'child_process'

const nodeModules = process.env.WM_NODE_MODULES || '/opt/node22/lib/node_modules/'
const chromiumPath = process.env.WM_CHROMIUM || '/opt/pw-browsers/chromium'
const APP = process.env.APP_URL || 'http://localhost:5173'
const API = `${APP}/api/v1`
const require = createRequire(nodeModules.endsWith('/') ? nodeModules : nodeModules + '/')
const { chromium, request } = require('playwright')

const PGHOST = process.env.PGHOST || 'localhost'
const PGPORT = process.env.PGPORT || '5432'
const PGUSER = process.env.PGUSER || 'postgres'
const PGPASSWORD = process.env.PGPASSWORD || 'postgres'
const backdate = (invoiceId, days) => execSync(
  `psql -h ${PGHOST} -p ${PGPORT} -U ${PGUSER} -d wartungsmanager -tAc ` +
  `"UPDATE invoice SET due_on = current_date - ${days} WHERE id = '${invoiceId}'"`,
  { env: { ...process.env, PGPASSWORD }, stdio: 'pipe' })

let ok = true
const check = (c, m) => { console.log(`  ${c ? '✓' : '✗'} ${m}`); if (!c) ok = false }

const browser = await chromium.launch({ executablePath: chromiumPath, args: ['--no-sandbox'] })
const R = await request.newContext({ baseURL: APP })
const ctx = await browser.newContext({ baseURL: APP })
const email = `mahn-${Date.now()}@test.de`, password = 'passwort-123456'
let token = ''
const auth = () => ({ Authorization: `Bearer ${token}`, 'Content-Type': 'application/json' })

try {
  token = (await (await R.post(`${API}/auth/register`, { data: { orgName: 'Mahn GmbH', email, password } })).json()).token
  const cust = await (await R.post(`${API}/customers`, { headers: auth(), data: {
    displayName: 'Kunde Käufer', email: 'kunde@test.de', phone: null, street: null,
    postalCode: '20095', city: 'HH', emailConsent: false, notes: null } })).json()
  const inv = await (await R.post(`${API}/invoices`, { headers: auth(), data: { customerId: cust.id } })).json()
  // Eine Position + stellen (dadurch entsteht die Fälligkeit), danach überfällig machen.
  await R.put(`${API}/invoices/${inv.id}`, { headers: auth(), data: {
    title: 'Reparatur', lines: [{ description: 'Arbeit', quantity: 1, unitPriceCents: 40000 }] } })
  await R.post(`${API}/invoices/${inv.id}/status`, { headers: auth(), data: { status: 'issued' } })
  backdate(inv.id, 10)

  const page = await ctx.newPage()
  page.on('pageerror', (e) => console.log('  [pageerror]', e.message))
  await page.goto(APP, { waitUntil: 'domcontentloaded' })
  await page.getByRole('button', { name: 'Anmelden' }).first().click()
  await page.locator('input[type=email]').fill(email)
  await page.locator('input[type=password]').fill(password)
  await page.locator('button[type=submit]').click()
  await page.waitForSelector('nav', { timeout: 15000 })

  // Über die Liste zur (gestellten) Rechnung navigieren (SPA-Nav ⇒ Sitzung bleibt erhalten).
  await page.getByRole('link', { name: 'Verkauf' }).first().click()
  await page.getByRole('link', { name: 'Rechnungen' }).first().click()
  await page.getByRole('link', { name: '#1', exact: true }).first().click()
  await page.waitForURL(/\/rechnungen\/[0-9a-f-]+$/i, { timeout: 15000 })

  // Überfällig ⇒ Mahn-Knopf „Zahlungserinnerung senden" ist da.
  const mahnBtn = page.getByTestId('rechnung-mahnen')
  await mahnBtn.waitFor({ timeout: 15000 })
  check((await mahnBtn.textContent())?.includes('Zahlungserinnerung') === true,
    'Erste Stufe ist „Zahlungserinnerung senden"')
  await mahnBtn.click()

  // Dialog: Zahlungserinnerung gebührenfrei ⇒ Gesamtforderung = Rechnungsbetrag (476,00 €).
  await page.getByTestId('mahnung-dialog').waitFor({ timeout: 10000 })
  const gesamt = await page.getByTestId('mahnung-gesamt').textContent()
  check(!!gesamt && gesamt.includes('476,00'), `Gesamtforderung ohne Gebühr (${gesamt?.trim()})`)

  await page.getByTestId('mahnung-senden').click()
  await page.getByText('Zahlungserinnerung versendet ✓').waitFor({ timeout: 15000 })
  const info = await page.getByText(/gesendet an die Betriebsadresse/).textContent()
  check(!!info && info.includes(email), `Testmodus-Umleitung an die Betriebsadresse (${email})`)

  // Stand fortgeführt: „Gemahnt: Zahlungserinnerung", nächste Stufe ist die 1. Mahnung.
  await page.getByText('Gemahnt').waitFor({ timeout: 10000 })
  const naechste = await page.getByTestId('rechnung-mahnen').textContent()
  check(naechste?.includes('1. Mahnung') === true, `Nächste Stufe eskaliert auf „1. Mahnung" (${naechste?.trim()})`)

  // Offene Posten: die überfällige, gemahnte Rechnung erscheint dort mit Mahnstand + offenem Betrag.
  await page.getByRole('link', { name: 'Verkauf' }).first().click()
  await page.getByRole('link', { name: 'Offene Posten' }).first().click()
  await page.waitForURL(/\/offene-posten$/i, { timeout: 15000 })
  const zeile = page.locator('tr', { has: page.getByRole('link', { name: '#1', exact: true }) })
  // Auf den Mahnstand warten (die Liste revalidiert nach dem Mahnen im Hintergrund).
  await zeile.getByText('Zahlungserinnerung').waitFor({ timeout: 15000 })
  const zeileText = await zeile.textContent()
  check(!!zeileText && zeileText.includes('Zahlungserinnerung') && zeileText.includes('476,00'),
    `Offener Posten mit Mahnstand + Betrag gelistet (${zeileText?.replace(/\s+/g, ' ').trim()})`)
  check((await page.getByText('Davon überfällig').isVisible()), 'Kennzahl „Davon überfällig" sichtbar')

  // Übersicht (Start-Dashboard): Finanzkacheln zeigen die offene/überfällige Rechnung.
  await page.getByRole('link', { name: 'Übersicht' }).first().click()
  await page.waitForURL(/\/$/, { timeout: 15000 })
  const fin = page.getByTestId('dashboard-finanzen')
  await fin.waitFor({ timeout: 15000 })
  const finText = await fin.textContent()
  check(!!finText && finText.includes('Offene Rechnungen') && finText.includes('1 überfällig'),
    `Dashboard-Finanzkacheln (${finText?.replace(/\s+/g, ' ').trim()})`)

  // Kundenakte: die offene Rechnung erscheint beim Kunden mit offenem Saldo.
  await page.getByRole('link', { name: 'Kunden' }).first().click()
  await page.getByRole('link', { name: 'Kunde Käufer' }).first().click()
  await page.waitForURL(/\/kunden\/[0-9a-f-]+$/i, { timeout: 15000 })
  const akte = page.getByTestId('kunde-rechnungen')
  await akte.waitFor({ timeout: 15000 })
  const saldo = await page.getByTestId('kunde-saldo').textContent()
  check(!!saldo && saldo.includes('476,00'), `Offener Saldo in der Kundenakte (${saldo?.trim()})`)
} catch (e) {
  console.error('FEHLER:', e.message); ok = false
} finally {
  await browser.close()
}
console.log(ok ? '\nMAHNWESEN-E2E GRÜN' : '\nMAHNWESEN-E2E ROT')
process.exit(ok ? 0 : 1)
