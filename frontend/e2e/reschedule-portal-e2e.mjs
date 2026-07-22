// ADR-0049 — Login-loses Termin-Verschieben (Kunden-Portal). Prüft im ECHTEN
// Browser die öffentliche Seite /termin/:token OHNE Anmeldung: der Termin wird
// angezeigt, ein Werktags-Vorschlag lässt sich wählen und absenden, danach
// erscheint die Bestätigung. Läuft gegen die Mock-Preview :4173 (kein Backend
// nötig — der Reschedule-Mock bildet Fenster/Vorschläge nach).
import { join } from 'node:path'

const NODE_MODULES = process.env.WM_NODE_MODULES ?? '/opt/node22/lib/node_modules'
const { chromium } = await import(join(NODE_MODULES, 'playwright', 'index.mjs'))

const BASE = process.env.E2E_BASE_URL ?? process.env.APP_URL ?? 'http://localhost:4173'
const CHROMIUM = process.env.WM_CHROMIUM ?? '/opt/pw-browsers/chromium'

let ok = true
const check = (c, m) => { console.log(`  ${c ? '✓' : '✗'} ${m}`); if (!c) ok = false }

const browser = await chromium.launch({ executablePath: CHROMIUM, args: ['--no-sandbox'] })
try {
  const page = await (await browser.newContext()).newPage()
  page.setDefaultTimeout(20_000)

  // Öffentlicher Mail-Link — beliebiger Token (Mock akzeptiert ihn, das echte
  // Backend prüft die HMAC-Signatur). KEINE Anmeldung.
  await page.goto(BASE + '/termin/demo-token-123')

  // Der Termin (Demo-Betrieb) wird angezeigt.
  await page.getByRole('heading', { name: 'Muster Heizungsbau GmbH' }).waitFor()
  check(await page.getByText('Gastherme Keller').isVisible(), 'Anlage sichtbar')
  check(await page.getByText('Erika Beispiel').isVisible(), 'Kunde sichtbar')

  // Es darf KEINE Navigations-Shell erscheinen (die Seite liegt vor dem Auth-Gate).
  check(!(await page.getByRole('navigation', { name: 'Hauptnavigation', exact: true }).isVisible()),
    'keine App-Sidebar (login-los)')

  // Einen Werktags-Vorschlag wählen …
  const ersterVorschlag = page.locator('fieldset button').first()
  await ersterVorschlag.waitFor()
  await ersterVorschlag.click()
  check((await ersterVorschlag.getAttribute('aria-pressed')) === 'true', 'Vorschlag ausgewählt')

  // … und absenden.
  await page.getByRole('button', { name: 'Wunschtermin senden' }).click()

  // Bestätigung erscheint (Wunsch ist beim Betrieb eingegangen).
  await page.getByText('Vielen Dank! Ihr Wunschtermin ist eingegangen.').waitFor()
  check(true, 'Bestätigung nach dem Absenden sichtbar')
  // Das Formular ist weg (kein erneutes Absenden nötig).
  check(!(await page.getByRole('button', { name: 'Wunschtermin senden' }).isVisible()),
    'Formular nach Bestätigung ausgeblendet')

  // Ungültiger/fehlender Kontext bleibt robust: eine zweite, frische Sitzung mit
  // leerem Token-Segment zeigt NICHT die Bestätigung (kein Durchsickern von State).
  const page2 = await (await browser.newContext()).newPage()
  await page2.goto(BASE + '/termin/anderer-token')
  await page2.getByRole('heading', { name: 'Muster Heizungsbau GmbH' }).waitFor()
  check(!(await page2.getByText('Vielen Dank! Ihr Wunschtermin ist eingegangen.').isVisible()),
    'frische Sitzung ohne durchgesickerte Bestätigung')
} catch (e) {
  console.error('FEHLER:', e.message); ok = false
} finally {
  await browser.close()
}
console.log(ok ? '\nRESCHEDULE-PORTAL-E2E GRÜN' : '\nRESCHEDULE-PORTAL-E2E ROT')
process.exit(ok ? 0 : 1)
