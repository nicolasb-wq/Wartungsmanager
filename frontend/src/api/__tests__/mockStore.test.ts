import { describe, expect, it } from 'vitest'
import { createMockStore } from '../mockStore'
import type { Customer } from '../types'

const mk = (name: string, plz = '20095', ort = 'Hamburg'): Customer => ({
  id: crypto.randomUUID(), displayName: name, email: null, phone: null,
  street: null, postalCode: plz, city: ort, emailConsent: false, notes: null,
})

describe('MockStore (Schnittstellen-Vertrag der späteren API)', () => {
  it('Suche findet Name, Ort und PLZ-Präfix, case-insensitiv', async () => {
    const api = createMockStore([mk('Müller'), mk('Schulz', '80331', 'München')])
    expect((await api.list('müLL', 1)).total).toBe(1)
    expect((await api.list('münch', 1)).total).toBe(1)
    expect((await api.list('803', 1)).total).toBe(1)   // PLZ-Präfix wie AP 5.2
    expect((await api.list('gibtsnicht', 1)).total).toBe(0)
  })

  it('Pagination: Seite 2 liefert die restlichen Einträge, total bleibt gleich', async () => {
    const api = createMockStore(Array.from({ length: 13 }, (_, i) => mk(`Kunde ${String(i).padStart(2, '0')}`)))
    const p1 = await api.list('', 1, 10)
    const p2 = await api.list('', 2, 10)
    expect(p1.items).toHaveLength(10)
    expect(p2.items).toHaveLength(3)
    expect(p2.total).toBe(13)
    expect(new Set([...p1.items, ...p2.items].map(c => c.id)).size).toBe(13) // keine Überschneidung
  })

  it('Sortierung ist deutsch-alphabetisch (Ä nicht ans Ende)', async () => {
    const api = createMockStore([mk('Zimmer'), mk('Ärger'), mk('Anfang')])
    const namen = (await api.list('', 1)).items.map(c => c.displayName)
    expect(namen).toEqual(['Anfang', 'Ärger', 'Zimmer'])
  })

  it('Soft-Delete: verschwindet aus der Liste, bleibt aber im Store (wie deleted_at)', async () => {
    const kunde = mk('Weg damit')
    const api = createMockStore([kunde, mk('Bleibt')])
    await api.remove(kunde.id)
    expect((await api.list('', 1)).total).toBe(1)
    expect(api._all().some(c => c.id === kunde.id)).toBe(true)
  })

  it('Anonymisieren (DSGVO): PII weg, Name maskiert, verschwindet aus der Liste', async () => {
    const kunde: Customer = { ...mk('Max Mustermann'), email: 'max@example.de', phone: '+49 40 1' }
    const api = createMockStore([kunde, mk('Bleibt')])
    await api.anonymize(kunde.id)
    // Aus der Liste raus (soft-deleted) …
    expect((await api.list('', 1)).total).toBe(1)
    // … Datensatz bleibt physisch, aber ohne PII (Name maskiert, Kontakt leer).
    const rest = api._all().find(c => c.id === kunde.id)!
    expect(rest.displayName).toBe('Gelöschter Kunde')
    expect(rest.email).toBeNull()
    expect(rest.phone).toBeNull()
  })

  it('Anonymisieren eines unbekannten Kunden schlägt fehl', async () => {
    const api = createMockStore([mk('X')])
    await expect(api.anonymize(crypto.randomUUID())).rejects.toThrow()
  })

  it('DSGVO-Auskunft (Art. 15): JSON-Blob mit den Stammdaten des Kunden', async () => {
    const kunde: Customer = { ...mk('Max Mustermann'), email: 'max@example.de' }
    const api = createMockStore([kunde])
    const blob = await api.exportData(kunde.id)
    expect(blob.type).toBe('application/json')
    const doc = JSON.parse(await blob.text())
    expect(doc.customer.displayName).toBe('Max Mustermann')
    expect(doc.customer.email).toBe('max@example.de')
    expect(doc).toHaveProperty('exportedAt')
  })

  it('Auskunft eines unbekannten Kunden schlägt fehl', async () => {
    const api = createMockStore([mk('X')])
    await expect(api.exportData(crypto.randomUUID())).rejects.toThrow()
  })

  it('DSGVO-Auskunft als PDF (ADR-0042): PDF-Blob des Kunden', async () => {
    const kunde = mk('Max Mustermann')
    const api = createMockStore([kunde])
    const blob = await api.exportPdf(kunde.id)
    expect(blob.type).toBe('application/pdf')
    expect(await blob.text()).toContain('%PDF')
    await expect(api.exportPdf(crypto.randomUUID())).rejects.toThrow()
  })

  it('Retention: nur soft-gelöschte, nicht anonymisierte Kunden sind Kandidaten', async () => {
    const geloescht = mk('Alt Gelöscht')
    const aktiv = mk('Aktiv')
    const api = createMockStore([geloescht, aktiv])
    // vor der Löschung: keine Kandidaten
    expect((await api.retentionCandidates()).customers).toHaveLength(0)
    await api.remove(geloescht.id)
    const info = await api.retentionCandidates()
    expect(info.retentionYears).toBe(10)
    expect(info.customers.map((c) => c.id)).toEqual([geloescht.id])
    // nach dem Anonymisieren fällt der Kunde aus der Liste (Sentinel-Name)
    await api.anonymize(geloescht.id)
    expect((await api.retentionCandidates()).customers).toHaveLength(0)
  })

  it('Update auf gelöschten Kunden schlägt fehl', async () => {
    const kunde = mk('Geist')
    const api = createMockStore([kunde])
    await api.remove(kunde.id)
    await expect(api.update(kunde.id, { ...kunde })).rejects.toThrow()
  })

  it('Create + list-Roundtrip', async () => {
    const api = createMockStore([])
    await api.create({ displayName: 'Neu GmbH', email: null, phone: null,
      street: null, postalCode: '21073', city: 'Hamburg', emailConsent: false, notes: null })
    const r = await api.list('neu', 1)
    expect(r.items[0].displayName).toBe('Neu GmbH')
  })
})
