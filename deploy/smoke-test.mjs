// D4 — Go-Live-Smoke-Test gegen eine LAUFENDE Wm.Api (lokal oder deployt).
// Fährt den Kernpfad rein über HTTP (kein Browser, keine npm-Abhängigkeit) und
// beweist damit, dass die Instanz „arbeitsfähig" ist — inklusive PDF-Rendering
// (der deploy-kritische Chromium-Pfad, C2). Registriert dafür eine EIGENE
// Wegwerf-Org; Fremddaten werden nie berührt (RLS).
//
// Lauf:  node deploy/smoke-test.mjs https://wartung.example.de
//        node deploy/smoke-test.mjs            (Default http://localhost:8080)
//
// Exit 0 = grün, Exit 1 = rot (mit Diagnose). Ideal als letzter Deploy-Schritt
// und als Cron-Health-Probe.

const BASE = (process.argv[2] ?? process.env.SMOKE_BASE_URL ?? 'http://localhost:8080').replace(/\/$/, '')
const stamp = Date.now()
let token = ''
let step = 0
const ok = (m) => console.log(`  ✓ ${m}`)

async function call(method, path, { body, auth = true, raw = false } = {}) {
  step++
  const headers = { Accept: 'application/json' }
  if (body !== undefined) headers['Content-Type'] = 'application/json'
  if (auth && token) headers.Authorization = `Bearer ${token}`
  const res = await fetch(`${BASE}${path}`, {
    method, headers, body: body !== undefined ? JSON.stringify(body) : undefined,
  })
  if (!res.ok) {
    const text = await res.text().catch(() => '')
    throw new Error(`[Schritt ${step}] ${method} ${path} → ${res.status}\n${text.slice(0, 300)}`)
  }
  if (raw) return res
  const text = await res.text()
  return text ? JSON.parse(text) : undefined
}

// 1x1-PNG als Unterschrift (gültiges Bild fürs PDF).
const SIGNATURE =
  'data:image/png;base64,iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNk+M9QDwADhgGAWjR9awAAAABJRU5ErkJggg=='

try {
  console.log(`▶ Smoke-Test gegen ${BASE}`)

  // 1) Health
  const health = await call('GET', '/health', { auth: false })
  if (health?.status !== 'ok') throw new Error(`/health unerwartet: ${JSON.stringify(health)}`)
  ok('Health ok')

  // 2) Wegwerf-Org registrieren
  const reg = await call('POST', '/api/v1/auth/register', {
    auth: false,
    body: { orgName: `Smoke ${stamp}`, email: `smoke_${stamp}@example.test`, password: 'smoke-passwort-123' },
  })
  token = reg.token
  ok('Registrierung + Token')

  // 3) Kunde → Objekt → Anlage (Katalogtyp Gastherme bringt die Checkliste)
  const customer = await call('POST', '/api/v1/customers', {
    body: { displayName: `Smoke-Kunde ${stamp}`, postalCode: '20095', city: 'Hamburg', emailConsent: false },
  })
  const property = await call('POST', `/api/v1/customers/${customer.id}/properties`, {
    body: { customerId: customer.id, label: 'Objekt', postalCode: '20095', city: 'Hamburg' },
  })
  const categories = await call('GET', '/api/v1/asset-categories')
  const gastherme = categories.find((c) => c.name.startsWith('Gastherme')) ?? categories[0]
  const asset = await call('POST', `/api/v1/properties/${property.id}/assets`, {
    body: { propertyId: property.id, categoryId: gastherme.id, label: `Gastherme ${stamp}` },
  })
  ok('Kunde, Objekt, Anlage angelegt')

  // 4) Plan (bevorzugter Monat = aktueller Monat ⇒ Aufgabe im Horizont)
  await call('PUT', `/api/v1/assets/${asset.id}/plan`, {
    body: {
      assetId: asset.id, intervalMonths: 12, preferredMonth: new Date().getMonth() + 1,
      isActive: true, lastCompletedOn: null,
    },
  })
  const tasks = await call('GET', '/api/v1/tasks')
  const task = tasks.find((t) => t.assetLabel === asset.label)
  if (!task) throw new Error('Plan hat keine Aufgabe erzeugt (Horizont/Monat?).')
  ok('Wartungsplan + Aufgabe erzeugt')

  // 5) Protokoll starten, Checkliste ausfüllen
  const clientProtocolId = crypto.randomUUID()
  const protocol = await call('POST', `/api/v1/tasks/${task.id}/protocol`, { body: { clientProtocolId } })
  if (!protocol.items?.length) throw new Error('Protokoll ohne Prüfpunkte (Checkliste fehlt).')
  for (const item of protocol.items)
    if (item.itemType !== 'note')
      await call('PATCH', `/api/v1/protocols/${protocol.id}/items/${item.id}`, { body: { result: 'ok' } })
  ok(`Protokoll gestartet, ${protocol.items.length} Prüfpunkte`)

  // 6) Abschließen MIT Unterschrift
  const done = await call('POST', `/api/v1/protocols/${protocol.id}/complete`, {
    body: {
      signerName: 'Smoke Unterzeichner', customerAbsent: false,
      signatureDataUrl: SIGNATURE, completedOn: new Date().toISOString().slice(0, 10),
    },
  })
  if (done.status !== 'completed') throw new Error(`Abschluss nicht completed: ${done.status}`)
  ok('Protokoll abgeschlossen (signiert, eingefroren)')

  // 7) PDF — der deploy-kritische Chromium-Pfad
  const pdfRes = await call('GET', `/api/v1/protocols/${protocol.id}/pdf`, { raw: true })
  const buf = Buffer.from(await pdfRes.arrayBuffer())
  const magic = buf.subarray(0, 5).toString('ascii')
  if (magic !== '%PDF-') throw new Error(`PDF-Magic fehlt (bekam ${JSON.stringify(magic)}).`)
  if (buf.length < 1000) throw new Error(`PDF verdächtig klein (${buf.length} Bytes).`)
  ok(`PDF gerendert: ${buf.length} Bytes`)

  // 8) Aufräumen: die Wegwerf-Org zur Löschung vormerken, damit wiederholte Smoke-Läufe
  // (z. B. nach jedem Deploy gegen die Produktions-URL) nicht dauerhaft Junk-Mandanten
  // anhäufen. Löst die 30-Tage-Anonymisierung aus (Bestätigung per Betriebsname). Ein
  // Fehlschlag hier macht den Smoke-Test NICHT rot — der Kernpfad war grün.
  try {
    await call('POST', '/api/v1/org/deletion', { body: { confirmName: `Smoke ${stamp}` } })
    ok('Wegwerf-Org zur Löschung vorgemerkt (30-Tage-Anonymisierung)')
  } catch (e) {
    console.warn(`   ⚠ Aufräumen fehlgeschlagen (Org „Smoke ${stamp}" bitte manuell entfernen): ${e?.message ?? e}`)
  }

  console.log('\n✅ SMOKE-TEST GRÜN — die Instanz ist arbeitsfähig (inkl. PDF-Rendering).')
  process.exit(0)
} catch (err) {
  console.error('\n❌ SMOKE-TEST ROT:', err?.message ?? err)
  process.exit(1)
}
