// AP 3.2/3.3: Objekte, Räume, Anlagen, Katalog. Gleiches Muster wie mockStore.ts —
// die Schnittstelle entspricht den künftigen Backend-Endpoints 1:1.
import type { Asset, AssetCategory, AssetsApi, MaintenancePlan, Property, Room } from './types'

/**
 * ⚠️ TECHNISCHE SCHULD (bewusst dokumentiert, nicht verschwiegen):
 * Diese Liste ist eine Kopie der Seed-Daten aus db/migrations/004_maintenance.sql.
 * Backend (SQL) und Frontend (hier) können auseinanderlaufen, solange kein
 * GET /asset-categories-Endpoint existiert. Sobald das Backend läuft, ENTFÄLLT
 * diese Konstante ersatzlos — categories() ruft dann die DB ab. Bis dahin: bei
 * jeder Änderung an 004_maintenance.sql diese Liste manuell nachziehen.
 */
const SYSTEM_CATEGORIES: Omit<AssetCategory, 'id'>[] = [
  { name: 'Gastherme / Gas-Brennwertgerät', defaultIntervalMonths: 12, isSystem: true },
  { name: 'Ölkessel / Öl-Brennwertgerät', defaultIntervalMonths: 12, isSystem: true },
  { name: 'Pelletkessel', defaultIntervalMonths: 12, isSystem: true },
  { name: 'Scheitholzkessel', defaultIntervalMonths: 12, isSystem: true },
  { name: 'Wärmepumpe Luft/Wasser', defaultIntervalMonths: 12, isSystem: true },
  { name: 'Wärmepumpe Sole/Wasser', defaultIntervalMonths: 12, isSystem: true },
  { name: 'Solarthermie-Anlage', defaultIntervalMonths: 24, isSystem: true },
  { name: 'Klimasplitgerät', defaultIntervalMonths: 12, isSystem: true },
  { name: 'Lüftungsanlage (KWL)', defaultIntervalMonths: 12, isSystem: true },
  { name: 'Warmwasserspeicher / Boiler', defaultIntervalMonths: 24, isSystem: true },
  { name: 'Enthärtungsanlage', defaultIntervalMonths: 6, isSystem: true },
  { name: 'Hebeanlage', defaultIntervalMonths: 6, isSystem: true },
  { name: 'Druckerhöhungsanlage', defaultIntervalMonths: 12, isSystem: true },
  { name: 'Trinkwasser-Filter (rückspülbar)', defaultIntervalMonths: 6, isSystem: true },
  { name: 'Feuerstätte / Kaminofen', defaultIntervalMonths: 12, isSystem: true },
]

/** Normalisiert für Suche: lowercase + deutsche Umlaute dekomponiert (ä→a usw.),
 * damit "waermepumpe" und "Wärmepumpe" beide treffen (Handytastatur-Realität). */
export function normalizeForSearch(s: string): string {
  return s
    .toLowerCase()
    .replace(/ä/g, 'a').replace(/ö/g, 'o').replace(/ü/g, 'u').replace(/ß/g, 'ss')
}

export function createMockAssets(seedProperties: Property[] = []): AssetsApi {
  const categories: AssetCategory[] = SYSTEM_CATEGORIES.map((c) => ({ id: crypto.randomUUID(), ...c }))
  const properties: Property[] = [...seedProperties]
  const rooms: Room[] = []
  const assets: Asset[] = []
  const plans: MaintenancePlan[] = []

  return {
    async categories() { return [...categories] },

    async searchCategories(query) {
      const q = normalizeForSearch(query.trim())
      if (q === '') return [...categories]
      return categories.filter((c) => normalizeForSearch(c.name).includes(q))
    },

    async propertiesByCustomer(customerId) {
      return properties.filter((p) => p.customerId === customerId)
    },
    async createProperty(input) {
      const p: Property = { id: crypto.randomUUID(), ...input }
      properties.push(p)
      return p
    },
    async updateProperty(id, input) {
      const idx = properties.findIndex((p) => p.id === id)
      if (idx < 0) throw new Error('Objekt nicht gefunden.')
      properties[idx] = { id, ...input }
      return properties[idx]
    },

    async roomsByProperty(propertyId) {
      return rooms.filter((r) => r.propertyId === propertyId)
    },
    async createRoom(propertyId, name) {
      if (name.trim() === '') throw new Error('Raumname darf nicht leer sein.')
      const r: Room = { id: crypto.randomUUID(), propertyId, name: name.trim() }
      rooms.push(r)
      return r
    },

    async assetsByProperty(propertyId) {
      return assets.filter((a) => a.propertyId === propertyId)
    },
    async createAsset(input) {
      const a: Asset = { id: crypto.randomUUID(), ...input }
      assets.push(a)
      return a
    },
    async updateAsset(id, input) {
      const idx = assets.findIndex((a) => a.id === id)
      if (idx < 0) throw new Error('Anlage nicht gefunden.')
      assets[idx] = { id, ...input }
      return assets[idx]
    },

    // ---- Wartungspläne (AP 4.1): höchstens EIN aktiver Plan je Anlage ----
    async planByAsset(assetId) {
      return plans.find((p) => p.assetId === assetId && p.isActive) ?? null
    },
    async savePlan(input) {
      if (input.intervalMonths < 1 || input.intervalMonths > 120)
        throw new Error('Intervall muss zwischen 1 und 120 Monaten liegen.')
      if (input.preferredMonth !== null && (input.preferredMonth < 1 || input.preferredMonth > 12))
        throw new Error('Bevorzugter Monat muss zwischen 1 und 12 liegen.')
      const idx = plans.findIndex((p) => p.assetId === input.assetId)
      if (idx >= 0) { plans[idx] = { ...plans[idx], ...input }; return plans[idx] }
      const p: MaintenancePlan = { id: crypto.randomUUID(), ...input }
      plans.push(p)
      return p
    },
    async deactivatePlan(assetId) {
      const p = plans.find((x) => x.assetId === assetId)
      if (p) p.isActive = false
    },
  }
}
