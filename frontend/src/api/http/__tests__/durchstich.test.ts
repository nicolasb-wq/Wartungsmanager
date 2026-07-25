// @vitest-environment node
/// <reference types="node" />
//
// C1 — Durchstich Frontend-HTTP-Client ↔ echte API.
// Fährt die ECHTEN httpApis-Module (client.ts + httpApis.ts) gegen eine laufende
// Wm.Api-Instanz. Findet Drift zwischen Frontend-Erwartung und Backend-Realität,
// den weder tsc (nur Typen) noch die Mock-Vitests (nur gegen den Mock) sehen.
//
// Übersprungen, wenn WM_API_URL nicht gesetzt ist (npm test bleibt grün).
// Lauf: WM_API_URL=http://127.0.0.1:5210 VITE_API_BASE=http://127.0.0.1:5210/api/v1 \
//         npx vitest run durchstich
import { beforeAll, describe, expect, it } from 'vitest'
import { setAuthToken } from '../client'
import {
  createHttpAssets, createHttpAudit, createHttpCustomers, createHttpFeed, createHttpJobs,
  createHttpMe, createHttpOrgSettings, createHttpProtocols, createHttpTasks, createHttpUsers,
} from '../httpApis'
import type { CustomerInput } from '../../types'

const HOST = process.env.WM_API_URL

describe.runIf(HOST)('C1 Durchstich Frontend ↔ Backend', () => {
  const customers = createHttpCustomers()
  const assets = createHttpAssets()
  const tasks = createHttpTasks()
  const protocols = createHttpProtocols()
  const feed = createHttpFeed()
  const me = createHttpMe()
  const users = createHttpUsers()
  const orgSettings = createHttpOrgSettings()
  const audit = createHttpAudit()
  const jobs = createHttpJobs()

  let token = ''
  beforeAll(async () => {
    const email = `durchstich-${Date.now()}@test.de`
    const resp = await fetch(`${HOST}/api/v1/auth/register`, {
      method: 'POST',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify({ orgName: 'Durchstich-Betrieb', email, password: 'passwort-123456' }),
    })
    if (!resp.ok) throw new Error(`Registrierung fehlgeschlagen: ${resp.status}`)
    const body = await resp.json() as { token: string }
    token = body.token
    setAuthToken(token)
  })

  const mkCustomer = (over: Partial<CustomerInput> = {}): CustomerInput => ({
    displayName: 'Bäckerei Petersen', email: 'info@petersen.de', phone: null,
    street: null, postalCode: '20095', city: 'Hamburg', emailConsent: true, notes: null,
    ...over,
  })

  it('Kunden-CRUD über den echten Client', async () => {
    const created = await customers.create(mkCustomer())
    expect(created.id).toBeTruthy()
    expect(created.emailConsent).toBe(true)

    const fetched = await customers.get(created.id)
    expect(fetched?.displayName).toBe('Bäckerei Petersen')

    const updated = await customers.update(created.id, mkCustomer({ displayName: 'Bäckerei Petersen KG' }))
    expect(updated.displayName).toBe('Bäckerei Petersen KG')

    const page = await customers.list('Petersen', 1)
    expect(page.total).toBeGreaterThanOrEqual(1)
    expect(page.items.some((c) => c.id === created.id)).toBe(true)

    await customers.remove(created.id)
    expect(await customers.get(created.id)).toBeNull()   // Soft-Delete ⇒ 404 ⇒ null
  })

  it('Objekt → Anlage → Plan über den echten Client', async () => {
    const customer = await customers.create(mkCustomer({ displayName: 'Objektkunde' }))

    const property = await assets.createProperty({
      customerId: customer.id, label: 'Hauptgebäude',
      street: 'Weg 1', postalCode: '20095', city: 'Hamburg', accessNotes: null,
    })
    expect(property.id).toBeTruthy()
    expect((await assets.propertiesByCustomer(customer.id)).length).toBe(1)

    const room = await assets.createRoom(property.id, 'Heizungskeller')
    expect(room.name).toBe('Heizungskeller')

    const asset = await assets.createAsset({
      propertyId: property.id, roomId: room.id, categoryId: null, label: 'Gastherme',
      manufacturer: 'Vaillant', model: null, serialNumber: null, installedOn: null,
    })
    expect(asset.roomId).toBe(room.id)

    const plan = await assets.savePlan({
      assetId: asset.id, intervalMonths: 12, preferredMonth: 5,
      isActive: true, lastCompletedOn: null,
    })
    expect(plan.intervalMonths).toBe(12)
    expect((await assets.planByAsset(asset.id))?.preferredMonth).toBe(5)
  })

  it('Katalog-Suche liefert Systemkategorien', async () => {
    const cats = await assets.categories()
    expect(cats.length).toBeGreaterThan(5)
    expect(cats.every((c) => c.isSystem)).toBe(true)
    const wp = await assets.searchCategories('warmepumpe')
    expect(wp.every((c) => c.name.includes('Wärmepumpe'))).toBe(true)
  })

  it('Aufgaben + Techniker + Verkaufschancen (leer) laden', async () => {
    expect(Array.isArray(await tasks.list())).toBe(true)
    expect(Array.isArray(await tasks.technicians())).toBe(true)
    expect(Array.isArray(await protocols.listDefects())).toBe(true)
  })

  it('Protokoll-Kernpfad: generieren → starten → prüfen → abschließen → Verkaufschance', async () => {
    // Gastherme-Anlage anlegen (Kategorie liefert die Checklisten-Vorlage)
    const cats = await assets.categories()
    const gastherme = cats.find((c) => c.name.startsWith('Gastherme'))!
    const customer = await customers.create(mkCustomer({ displayName: 'Protokoll-Kunde' }))
    const property = await assets.createProperty({
      customerId: customer.id, label: 'Objekt', street: null,
      postalCode: '20095', city: 'Hamburg', accessNotes: null,
    })
    const asset = await assets.createAsset({
      propertyId: property.id, roomId: null, categoryId: gastherme.id, label: 'Gastherme-Protokoll',
      manufacturer: null, model: null, serialNumber: null, installedOn: null,
    })
    // Plan mit weit zurückliegendem Abschluss ⇒ savePlan (PUT) recalculiert bereits
    // und legt die fällige Aufgabe an (kein separater generate-Aufruf nötig).
    const lastYear = new Date()
    lastYear.setMonth(lastYear.getMonth() - 13)
    await assets.savePlan({
      assetId: asset.id, intervalMonths: 12, preferredMonth: null,
      isActive: true, lastCompletedOn: lastYear.toISOString().slice(0, 10),
    })

    // Aufgabe dieser Anlage finden und Protokoll starten
    const list = await tasks.list()
    const task = list.find((t) => t.assetLabel === 'Gastherme-Protokoll')!
    expect(task).toBeTruthy()
    const clientProtocolId = crypto.randomUUID()
    const protocol = await protocols.start(task.id, clientProtocolId)
    expect(protocol.status).toBe('draft')
    expect(protocol.items.length).toBe(12)

    // Idempotenz: gleiche Client-UUID ⇒ dasselbe Protokoll
    expect((await protocols.start(task.id, clientProtocolId)).id).toBe(protocol.id)

    // Einen Prüfpunkt mit Mangel patchen
    const item = protocol.items[0]
    const patched = await protocols.patchItem(protocol.id, item.id, {
      result: 'defect',
      defect: { description: 'Wärmetauscher verrußt', severity: 'high', repairRecommended: true },
    })
    expect(patched.result).toBe('defect')

    // Abschließen (mit Unterschrift) → completed + Hash
    const done = await protocols.complete(protocol.id, {
      signerName: 'Herr Petersen', customerAbsent: false, signatureDataUrl: null,
    })
    expect(done.status).toBe('completed')
    expect(done.contentHash).toBeTruthy()

    // Verkaufschance ist entstanden
    const defects = await protocols.listDefects()
    expect(defects.some((d) => d.assetLabel === 'Gastherme-Protokoll' && d.severity === 'high')).toBe(true)
  })

  it('C3 ICS-Feed: URL ausgeben, gültiges Kalender-Dokument, Rotieren macht alt ungültig', async () => {
    const url = await feed.getUrl()
    expect(url).toContain('/feed/')
    expect(url.endsWith('.ics')).toBe(true)

    // Anonymer Abruf (OHNE Bearer — Kalender-Apps können sich nicht einloggen).
    const ics = await (await fetch(url)).text()
    expect(ics.startsWith('BEGIN:VCALENDAR')).toBe(true)
    expect(ics).toContain('VERSION:2.0')
    expect(ics).toContain('PRODID:')
    expect(ics).toContain('\r\n')                    // RFC 5545: CRLF-Zeilenenden
    expect(ics.trimEnd().endsWith('END:VCALENDAR')).toBe(true)

    // Rotieren ⇒ neue URL; die ALTE Adresse ist danach ungültig (404).
    const neu = await feed.rotate()
    expect(neu).not.toBe(url)
    expect((await fetch(url)).status).toBe(404)
    expect((await fetch(neu)).status).toBe(200)
  })

  it('AP 2.x Benutzer: /me ist Admin, angelegter Techniker ist zuweisbar', async () => {
    // Der Registrierende ist Admin.
    expect((await me.get()).role).toBe('admin')

    // Admin legt einen Techniker an → erscheint in der Techniker-Liste.
    const email = `tech-${Date.now()}@test.de`
    const tech = await users.create({
      email, displayName: 'Max Techniker', role: 'technician', password: 'techniker-123456',
    })
    expect(tech.role).toBe('technician')
    const list = await users.list()
    expect(list.some((u) => u.id === tech.id)).toBe(true)
    expect((await tasks.technicians()).some((t) => t.id === tech.id)).toBe(true)

    // Eine Aufgabe erzeugen und dem Techniker zuweisen (bulkAssign klappt jetzt).
    const customer = await customers.create(mkCustomer({ displayName: 'Zuweis-Kunde' }))
    const property = await assets.createProperty({
      customerId: customer.id, label: 'Objekt', street: null,
      postalCode: '20095', city: 'Hamburg', accessNotes: null,
    })
    const asset = await assets.createAsset({
      propertyId: property.id, roomId: null, categoryId: null, label: `Anlage ${Date.now()}`,
      manufacturer: null, model: null, serialNumber: null, installedOn: null,
    })
    await assets.savePlan({
      assetId: asset.id, intervalMonths: 12, preferredMonth: new Date().getMonth() + 1,
      isActive: true, lastCompletedOn: null,
    })
    const task = (await tasks.list()).find((t) => t.assetLabel === asset.label)!
    expect(task).toBeTruthy()
    const outcomes = await tasks.bulkAssign([task.id], tech.id)
    expect(outcomes.every((o) => o.success)).toBe(true)
    expect((await tasks.list()).find((t) => t.id === task.id)?.technicianId).toBe(tech.id)
  })

  it('AP 5.3 Terminierung: Anschlusstermine ok, Überlappung blockt hart, Umterminieren auf freien Slot', async () => {
    // Techniker + zwei fällige Aufgaben desselben Betriebs anlegen.
    const tech = await users.create({
      email: `sched-${Date.now()}@test.de`, displayName: 'Termin-Techniker',
      role: 'technician', password: 'techniker-123456',
    })
    const customer = await customers.create(mkCustomer({ displayName: 'Termin-Kunde' }))
    const property = await assets.createProperty({
      customerId: customer.id, label: 'Objekt', street: null,
      postalCode: '20095', city: 'Hamburg', accessNotes: null,
    })
    const mkTask = async (label: string) => {
      const asset = await assets.createAsset({
        propertyId: property.id, roomId: null, categoryId: null, label,
        manufacturer: null, model: null, serialNumber: null, installedOn: null,
      })
      await assets.savePlan({
        assetId: asset.id, intervalMonths: 12, preferredMonth: new Date().getMonth() + 1,
        isActive: true, lastCompletedOn: null,
      })
      return (await tasks.list()).find((t) => t.assetLabel === label)!
    }
    const stamp = Date.now()
    const a = await mkTask(`Termin-A ${stamp}`)
    const b = await mkTask(`Termin-B ${stamp}`)

    // Anschlusstermine 8–9 / 9–10 beim selben Techniker ⇒ KEIN Konflikt (halboffen).
    const day = '2099-03-02'   // fern in der Zukunft, kollidiert mit nichts Bestehendem
    const r1 = await tasks.bulkSchedule([
      { taskId: a.id, technicianId: tech.id, start: `${day}T08:00:00Z`, end: `${day}T09:00:00Z` },
      { taskId: b.id, technicianId: tech.id, start: `${day}T09:00:00Z`, end: `${day}T10:00:00Z` },
    ])
    expect(r1.every((o) => o.success)).toBe(true)

    // Der Slot ist jetzt im TaskDto sichtbar (neu exponiert) und Status = scheduled.
    const aAfter = (await tasks.list()).find((t) => t.id === a.id)!
    expect(aAfter.status).toBe('scheduled')
    expect(aAfter.technicianId).toBe(tech.id)
    expect(aAfter.scheduledStart).toBeTruthy()

    // Dritte Aufgabe überlappt A (8:30–9:30) ⇒ harter Konflikt (Migration 017
    // verbietet Doppelbuchung physisch, kein Override); die Aufgabe bleibt unbelegt.
    const c = await mkTask(`Termin-C ${stamp}`)
    const konflikt = await tasks.bulkSchedule([
      { taskId: c.id, technicianId: tech.id, start: `${day}T08:30:00Z`, end: `${day}T09:30:00Z` },
    ])
    expect(konflikt[0].success).toBe(false)
    expect(konflikt[0].conflicts.some((k) => k.existingTaskId === a.id)).toBe(true)
    expect((await tasks.list()).find((t) => t.id === c.id)?.scheduledStart).toBeNull()

    // Ein freier Anschluss-Slot (10–11) beim selben Techniker geht dagegen durch.
    const frei = await tasks.bulkSchedule([
      { taskId: c.id, technicianId: tech.id, start: `${day}T10:00:00Z`, end: `${day}T11:00:00Z` },
    ])
    expect(frei[0].success).toBe(true)

    // Umterminieren (Plan-Seite): eine bereits terminierte Aufgabe A auf einen
    // neuen freien Slot schieben ⇒ Scheduled→Scheduled ist ein Attribut-Update,
    // kein verbotener Selbstübergang; der Slot wandert mit.
    const move = await tasks.bulkSchedule([
      { taskId: a.id, technicianId: tech.id, start: `${day}T13:00:00Z`, end: `${day}T14:00:00Z` },
    ])
    expect(move[0].success).toBe(true)
    const aMoved = (await tasks.list()).find((t) => t.id === a.id)!
    expect(new Date(aMoved.scheduledStart!).toISOString()).toBe(new Date(`${day}T13:00:00Z`).toISOString())
  })

  it('D4 Org-Einstellungen: Testmodus-Default AN, Scharfschalten wirkt auch in /me', async () => {
    const s = await orgSettings.get()
    expect(s.externalMailTestMode).toBe(true)          // Sicherheits-Default
    expect((await me.get()).externalMailTestMode).toBe(true)

    const updated = await orgSettings.update({
      externalMailTestMode: false, externalRemindersEnabled: true, reminderLeadDaysList: [14, 3],
      defaultWeeklyCapacity: 15, quoteTaxRatePercent: 19, smallBusiness: false,
    })
    expect(updated.externalMailTestMode).toBe(false)
    expect(updated.reminderLeadDaysList).toEqual([14, 3])   // normalisiert (absteigend)
    // /me spiegelt den neuen Testmodus (daran hängt das App-Banner).
    expect((await me.get()).externalMailTestMode).toBe(false)

    // Zurücksetzen, damit die Reihenfolge anderer Fälle keine Rolle spielt.
    await orgSettings.update({ externalMailTestMode: true, externalRemindersEnabled: true, reminderLeadDaysList: [7, 2, 1], defaultWeeklyCapacity: 15, quoteTaxRatePercent: 19, smallBusiness: false })

    // Die Änderung ist im Aktivitätsprotokoll nachvollziehbar (append-only).
    const log = await audit.list(1, 20)
    expect(log.total).toBeGreaterThanOrEqual(1)
    expect(log.items.some((e) => e.action === 'org.settings_changed'
      && e.summary.includes('Testmodus'))).toBe(true)
    expect(log.items[0].actorName).toBeTruthy()   // Actor aufgelöst
  })

  it('Block-3 Erinnerungen: Admin löst den Lauf aus, Report kommt zurück', async () => {
    // Ohne Kandidaten ist der Lauf ein sauberer No-op — entscheidend ist, dass
    // der echte Endpunkt antwortet und die vier Zählwerte liefert (Contract-Form).
    const r = await jobs.runReminders()
    expect(r).toMatchObject({
      planned: expect.any(Number), sent: expect.any(Number),
      redirected: expect.any(Number), blocked: expect.any(Number),
    })
    // Der Lauf ist im Aktivitätsprotokoll nachvollziehbar.
    const log = await audit.list(1, 20)
    expect(log.items.some((e) => e.action === 'reminders.run_manually')).toBe(true)
  })

  it('ADR-0043 Digest-Vorschau: Admin bekommt Kennzahlen + Text, ohne Versand', async () => {
    const p = await jobs.previewDigest()
    expect(p).toMatchObject({
      overdue: expect.any(Number), dueThisMonth: expect.any(Number),
      unconfirmedNext7Days: expect.any(Number), retentionDue: expect.any(Number),
    })
    // Empfänger = Org-Adresse (bei Registrierung gesetzt) ⇒ kein Skip, Text vorhanden.
    expect(p.skippedReason).toBeNull()
    expect(typeof p.body).toBe('string')
  })

  it('C4 CSV: Import zählt korrekt, Export enthält BOM und die importierte Zeile', async () => {
    const marker = `CSV-Import ${Date.now()}`
    // Eine valide Zeile, eine namenlose (Fehler ⇒ skipped).
    const csv = `Name;PLZ;Ort\n${marker};20095;Hamburg\n;22763;Hamburg\n`
    const report = await customers.importCsv(
      new File([csv], 'kunden.csv', { type: 'text/csv' }))
    expect(report.imported).toBe(1)
    expect(report.skipped).toBe(1)
    expect(report.errors.length).toBeGreaterThanOrEqual(1)

    // Export: UTF-8-BOM + die eben importierte Zeile.
    const blob = await customers.exportCsv()
    const buf = new Uint8Array(await blob.arrayBuffer())
    expect([buf[0], buf[1], buf[2]]).toEqual([0xef, 0xbb, 0xbf])   // UTF-8-BOM
    expect(new TextDecoder().decode(buf)).toContain(marker)
  })
})
