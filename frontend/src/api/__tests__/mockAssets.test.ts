import { describe, expect, it } from 'vitest'
import { createMockAssets, normalizeForSearch } from '../mockAssets'

describe('Katalog-Suche (AP 3.3): Umlaute und Groß-/Kleinschreibung', () => {
  it('normalizeForSearch macht Umlaute tastatur-tolerant', () => {
    expect(normalizeForSearch('Wärmepumpe')).toBe('warmepumpe')
    expect(normalizeForSearch('WAERMEPUMPE')).toBe('waermepumpe')   // ae bleibt ae, nur ä->a
    expect(normalizeForSearch('Enthärtungsanlage')).toBe('enthartungsanlage')
  })

  it('normalizeForSearch behandelt ß (Mutationstest-Lücke geschlossen: kein Katalogname enthält ß)', () => {
    expect(normalizeForSearch('Straße')).toBe('strasse')
    expect(normalizeForSearch('Fußbodenheizung')).toBe('fussbodenheizung')
  })

  it('Suche ohne Umlaut-Eingabe findet Kategorie MIT Umlaut', async () => {
    const api = createMockAssets()
    const r = await api.searchCategories('warmepumpe')
    expect(r.length).toBe(2)   // Luft/Wasser + Sole/Wasser
  })

  it('leere Suche liefert den vollständigen Katalog (alle 15 Systemtypen)', async () => {
    const api = createMockAssets()
    expect((await api.categories()).length).toBe(15)
    expect((await api.searchCategories('')).length).toBe(15)
  })

  it('Katalog-Intervalle stimmen mit Migration 004 überein (Stichprobe)', async () => {
    const api = createMockAssets()
    const cats = await api.categories()
    const find = (n: string) => cats.find((c) => c.name === n)
    expect(find('Enthärtungsanlage')?.defaultIntervalMonths).toBe(6)
    expect(find('Solarthermie-Anlage')?.defaultIntervalMonths).toBe(24)
    expect(find('Gastherme / Gas-Brennwertgerät')?.defaultIntervalMonths).toBe(12)
  })

  it('unbekannter Suchbegriff liefert leeres Ergebnis, keine Exception', async () => {
    const api = createMockAssets()
    expect(await api.searchCategories('xyz-gibts-nicht')).toEqual([])
  })
})

describe('Objekte & Räume (AP 3.2)', () => {
  it('Objekte sind nach Kunde gefiltert — fremde Objekte tauchen nicht auf', async () => {
    const api = createMockAssets()
    await api.createProperty({ customerId: 'k1', label: 'Haus A', street: null,
      postalCode: null, city: null, accessNotes: null })
    await api.createProperty({ customerId: 'k2', label: 'Haus B', street: null,
      postalCode: null, city: null, accessNotes: null })
    expect((await api.propertiesByCustomer('k1')).map((p) => p.label)).toEqual(['Haus A'])
  })

  it('Raum ohne Namen wird abgelehnt (leere Eingabe)', async () => {
    const api = createMockAssets()
    const prop = await api.createProperty({ customerId: 'k1', label: 'Haus', street: null,
      postalCode: null, city: null, accessNotes: null })
    await expect(api.createRoom(prop.id, '   ')).rejects.toThrow()
  })

  it('Update eines nicht existierenden Objekts schlägt fehl', async () => {
    const api = createMockAssets()
    await expect(api.updateProperty('gibt-es-nicht',
      { customerId: 'k1', label: 'X', street: null, postalCode: null, city: null, accessNotes: null }
    )).rejects.toThrow()
  })

  it('updateProperty ändert Adresse und Zugangshinweis, behält Kundenzuordnung', async () => {
    const api = createMockAssets()
    const p = await api.createProperty({ customerId: 'k1', label: 'Haus', street: null,
      postalCode: null, city: null, accessNotes: null })
    const geaendert = await api.updateProperty(p.id, { customerId: 'k1', label: 'Haus Nord',
      street: 'Musterweg 1', postalCode: '20095', city: 'Hamburg', accessNotes: 'Schlüssel beim Nachbarn' })
    expect(geaendert.label).toBe('Haus Nord')
    expect(geaendert.accessNotes).toBe('Schlüssel beim Nachbarn')
    // taucht mit neuen Werten in der Kundenliste auf:
    const liste = await api.propertiesByCustomer('k1')
    expect(liste[0].city).toBe('Hamburg')
  })
})

describe('Anlagen (AP 3.3)', () => {
  it('Anlagen sind nach Objekt gefiltert', async () => {
    const api = createMockAssets()
    const p1 = await api.createProperty({ customerId: 'k1', label: 'A', street: null,
      postalCode: null, city: null, accessNotes: null })
    const p2 = await api.createProperty({ customerId: 'k1', label: 'B', street: null,
      postalCode: null, city: null, accessNotes: null })
    await api.createAsset({ propertyId: p1.id, roomId: null, categoryId: null,
      label: 'Gastherme', manufacturer: null, model: null, serialNumber: null, installedOn: null })
    await api.createAsset({ propertyId: p2.id, roomId: null, categoryId: null,
      label: 'Wärmepumpe', manufacturer: null, model: null, serialNumber: null, installedOn: null })
    expect((await api.assetsByProperty(p1.id)).map((a) => a.label)).toEqual(['Gastherme'])
  })

  it('Anlage ohne Kategorie ist erlaubt (categoryId optional, schema-konform)', async () => {
    const api = createMockAssets()
    const p = await api.createProperty({ customerId: 'k1', label: 'A', street: null,
      postalCode: null, city: null, accessNotes: null })
    const a = await api.createAsset({ propertyId: p.id, roomId: null, categoryId: null,
      label: 'Ohne Kategorie', manufacturer: null, model: null, serialNumber: null, installedOn: null })
    expect(a.categoryId).toBeNull()
  })

  it('updateAsset ändert Bezeichnung und Hersteller, behält Objektzuordnung', async () => {
    const api = createMockAssets()
    const p = await api.createProperty({ customerId: 'k1', label: 'A', street: null,
      postalCode: null, city: null, accessNotes: null })
    const a = await api.createAsset({ propertyId: p.id, roomId: null, categoryId: null,
      label: 'Therme', manufacturer: null, model: null, serialNumber: null, installedOn: null })
    const g = await api.updateAsset(a.id, { propertyId: p.id, roomId: null, categoryId: null,
      label: 'Gastherme EG', manufacturer: 'Vaillant', model: 'ecoTEC', serialNumber: null, installedOn: null })
    expect(g.label).toBe('Gastherme EG')
    expect(g.manufacturer).toBe('Vaillant')
    expect((await api.assetsByProperty(p.id))[0].model).toBe('ecoTEC')
  })

  it('updateAsset auf nicht existierende Anlage schlägt fehl', async () => {
    const api = createMockAssets()
    await expect(api.updateAsset('nope', { propertyId: 'p', roomId: null, categoryId: null,
      label: 'X', manufacturer: null, model: null, serialNumber: null, installedOn: null })).rejects.toThrow()
  })
})

describe('Anlagen — feldweiser Merge + Tombstone (ADR-0023)', () => {
  async function seedAsset() {
    const api = createMockAssets()
    const p = await api.createProperty({ customerId: 'k1', label: 'A', street: null,
      postalCode: null, city: null, accessNotes: null })
    const a = await api.createAsset({ propertyId: p.id, roomId: null, categoryId: null,
      label: 'Therme', manufacturer: null, model: null, serialNumber: 'S0', installedOn: null })
    return { api, p, a }
  }

  it('disjunkte Feld-Edits mergen konfliktfrei', async () => {
    const { api, a } = await seedAsset()
    // Server ändert serial S0 → S1
    await api.updateAssetMerge(a.id, { changedFields: ['serialNumber'],
      base: { serialNumber: 'S0' }, patch: { serialNumber: 'S1' }, editedAt: new Date().toISOString() })
    // Client ändert ANDERES Feld (label), Base = alt
    const r = await api.updateAssetMerge(a.id, { changedFields: ['label'],
      base: { label: 'Therme' }, patch: { label: 'Therme Keller' }, editedAt: new Date().toISOString() })
    expect(r.conflicts).toEqual([])
    expect(r.asset.label).toBe('Therme Keller')
    expect(r.asset.serialNumber).toBe('S1')   // überlebt
  })

  it('gleiches Feld: älterer Client verliert per LWW, Konflikt gemeldet', async () => {
    const { api, a } = await seedAsset()
    await api.updateAssetMerge(a.id, { changedFields: ['serialNumber'],
      base: { serialNumber: 'S0' }, patch: { serialNumber: 'S1' }, editedAt: new Date().toISOString() })
    const stale = await api.updateAssetMerge(a.id, { changedFields: ['serialNumber'],
      base: { serialNumber: 'S0' }, patch: { serialNumber: 'S2' },
      editedAt: new Date(Date.now() - 600_000).toISOString() })
    expect(stale.conflicts).toContain('serialNumber')
    expect(stale.asset.serialNumber).toBe('S1')   // Server (neuer) gewinnt
  })

  it('deleteAsset tombstoned (aus Liste weg); Löschkonflikt bei altem Stand', async () => {
    const { api, p, a } = await seedAsset()
    // Server ändert die Anlage → updatedAt wandert nach vorn
    const upd = await api.updateAssetMerge(a.id, { changedFields: ['label'],
      base: { label: 'Therme' }, patch: { label: 'Neu' }, editedAt: new Date().toISOString() })
    // Löschen auf ALTEM Stand ⇒ Konflikt
    await expect(api.deleteAsset(a.id, a.updatedAt)).rejects.toThrow(/Löschkonflikt/)
    // Löschen auf aktuellem Stand ⇒ ok, danach weg
    await api.deleteAsset(a.id, upd.asset.updatedAt)
    expect(await api.assetsByProperty(p.id)).toEqual([])
    await expect(api.deleteAsset(a.id, upd.asset.updatedAt)).rejects.toThrow()
  })
})
