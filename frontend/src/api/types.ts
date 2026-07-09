// Typen spiegeln die DTOs des Backends (AP 3.1: DTOs strikt von Entities getrennt)
export interface Customer {
  id: string
  displayName: string
  email: string | null
  phone: string | null
  street: string | null
  postalCode: string | null
  city: string | null
  emailConsent: boolean
  notes: string | null
}

export type CustomerInput = Omit<Customer, 'id'>

export interface Paged<T> {
  items: T[]
  page: number
  pageSize: number
  total: number
}

export interface CustomersApi {
  list(search: string, page: number, pageSize?: number): Promise<Paged<Customer>>
  get(id: string): Promise<Customer | null>
  create(input: CustomerInput): Promise<Customer>
  update(id: string, input: CustomerInput): Promise<Customer>
  remove(id: string): Promise<void>   // Soft-Delete (AP 3.1)
}

// ---- Aufgaben (AP 4.4 / 5.2) — spiegelt die künftigen Task-Endpoints ----
import type { TaskStatus } from '../lib/ampel'

export interface Technician {
  id: string
  name: string
}

export interface MaintenanceTask {
  id: string
  assetLabel: string
  customerName: string
  postalCode: string
  city: string
  status: TaskStatus
  dueFrom: string    // ISO-Datum (Monatserster)
  dueUntil: string   // ISO-Datum (Monatsletzter)
  technicianId: string | null
}

export interface BulkItemOutcome {
  taskId: string
  success: boolean
  error: string | null
}

export interface TasksApi {
  list(): Promise<MaintenanceTask[]>
  technicians(): Promise<Technician[]>
  /** Spiegelt BulkScheduler.Apply: Teilfehler brechen den Batch nicht ab. */
  bulkAssign(taskIds: string[], technicianId: string): Promise<BulkItemOutcome[]>
}

// ---- Objekte, Anlagen, Katalog (AP 3.2 / 3.3) ----

export interface AssetCategory {
  id: string
  name: string
  defaultIntervalMonths: number
  isSystem: boolean   // organization_id IS NULL in der DB
}

export interface Property {
  id: string
  customerId: string
  label: string
  street: string | null
  postalCode: string | null
  city: string | null
  accessNotes: string | null
}
export type PropertyInput = Omit<Property, 'id'>

export interface Room {
  id: string
  propertyId: string
  name: string
}

export interface Asset {
  id: string
  propertyId: string
  roomId: string | null
  categoryId: string | null
  label: string
  manufacturer: string | null
  model: string | null
  serialNumber: string | null
  installedOn: string | null   // ISO-Datum
}
export type AssetInput = Omit<Asset, 'id'>

export interface AssetsApi extends PlanOps {
  categories(): Promise<AssetCategory[]>
  /** Case-/Umlaut-insensitive Suche für den Anlage-anlegen-Dialog (AP 3.3 Schritt 2). */
  searchCategories(query: string): Promise<AssetCategory[]>

  propertiesByCustomer(customerId: string): Promise<Property[]>
  createProperty(input: PropertyInput): Promise<Property>
  updateProperty(id: string, input: PropertyInput): Promise<Property>

  roomsByProperty(propertyId: string): Promise<Room[]>
  createRoom(propertyId: string, name: string): Promise<Room>

  assetsByProperty(propertyId: string): Promise<Asset[]>
  createAsset(input: AssetInput): Promise<Asset>
  updateAsset(id: string, input: AssetInput): Promise<Asset>
}

// ---- Protokolle (AP 7.2/7.3) & Verkaufschancen (AP 7.4) ----

export type ItemResult = 'ok' | 'defect' | 'na'
export type ChecklistItemType = 'check' | 'measurement' | 'note'
export type DefectSeverity = 'low' | 'medium' | 'high'
export type DefectStatus = 'open' | 'quoted' | 'done' | 'dismissed'

export interface ProtocolItem {
  id: string
  position: number
  label: string
  itemType: ChecklistItemType
  unit: string | null
  result: ItemResult | null
  /** Kanonische String-Form ("1.8") — Anzeige/Eingabe mit Komma macht die UI. */
  measuredValue: string | null
  note: string | null
  defect: {
    description: string
    severity: DefectSeverity
    repairRecommended: boolean
    photoDataUrl: string | null
  } | null
}

export interface Protocol {
  id: string
  taskId: string
  status: 'draft' | 'completed'
  items: ProtocolItem[]
  contentHash: string | null
  signerName: string | null
  customerAbsent: boolean
  signatureDataUrl: string | null
}

export interface DefectRow {
  id: string
  protocolId: string
  assetLabel: string
  customerName: string
  description: string
  severity: DefectSeverity
  repairRecommended: boolean
  status: DefectStatus
}

export interface ProtocolsApi {
  /** Idempotent per client-generierter UUID (AP 7.2 Schritt 2):
   *  Wiederholung mit derselben clientProtocolId liefert DASSELBE Protokoll. */
  start(taskId: string, clientProtocolId: string): Promise<Protocol>
  get(protocolId: string): Promise<Protocol | null>
  /** Resume-Flow: laufender Entwurf zur Aufgabe (Review-Befund — Client-UUID
   *  schützt nur Retries, nicht Wiedereinstieg nach Navigation). */
  findDraftByTask(taskId: string): Promise<Protocol | null>
  /** Klein & idempotent — Autosave nach jedem Punkt (AP 7.2 Schritt 4).
   *  Nach Abschluss: Fehler "eingefroren" (spiegelt DB-Trigger aus 008/009). */
  patchItem(protocolId: string, itemId: string,
    patch: Partial<Pick<ProtocolItem, 'result' | 'measuredValue' | 'note' | 'defect'>>,
  ): Promise<ProtocolItem>
  /** LESEND idempotent (Designentscheidung aus NEXT.md): erster Aufruf friert ein
   *  und setzt Hash; jeder weitere liefert unverändert denselben Zustand. */
  complete(protocolId: string, abschluss: {
    signerName: string | null
    customerAbsent: boolean
    signatureDataUrl: string | null
  }): Promise<Protocol>

  listDefects(): Promise<DefectRow[]>   // ALLE Status (Name war irreführend)
  setDefectStatus(defectId: string, status: DefectStatus): Promise<DefectRow>
}

// ---- Wartungspläne (AP 4.1) ----
export interface MaintenancePlan {
  id: string
  assetId: string
  intervalMonths: number
  preferredMonth: number | null   // 1-12
  isActive: boolean
  lastCompletedOn: string | null
}
export type MaintenancePlanInput = Omit<MaintenancePlan, 'id'>

// Ergänzung der AssetsApi um Plan-Operationen (an bestehendem Interface):
export interface PlanOps {
  planByAsset(assetId: string): Promise<MaintenancePlan | null>
  savePlan(input: MaintenancePlanInput): Promise<MaintenancePlan>
  deactivatePlan(assetId: string): Promise<void>
}
