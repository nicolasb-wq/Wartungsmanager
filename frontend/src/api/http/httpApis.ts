// A4: HTTP-Implementierungen der vier API-Interfaces, exakt gegen
// docs/api-contract.md. Jede Methode entspricht einem Endpoint dort. Kommentare
// verweisen auf den Vertragsabschnitt. Noch NICHT integrationsgetestet (Phase C).
import { apiFetch, apiFetchBlob, apiFetchOrNull, apiPostForm, setAuthToken } from './client'
import type {
  Asset, AssetCategory, AssetInput, AssetsApi, AuditApi, AuditEntry, AuthApi, AuthSession,
  BulkItemOutcome, BulkScheduleItem, BulkScheduleOutcome, Customer, CustomerInput, CustomersApi,
  DefectRow, DefectStatus, FeedApi, ImportResult, MaintenancePlan, MaintenancePlanInput,
  JobsApi, MaintenanceTask, Me, MeApi, OrgSettings, OrgSettingsApi, Paged, Property, PropertyInput,
  Protocol, ProtocolItem, ProtocolsApi, ReminderRun, Room, TasksApi, Technician,
  UserInput, UserRole, UsersApi, UserRow,
} from '../types'

// ---- D4: Org-Versand-/Testmodus-Einstellungen (admin-only) ----
export function createHttpOrgSettings(): OrgSettingsApi {
  return {
    get: () => apiFetch<OrgSettings>('/org/settings'),
    update: (settings: OrgSettings) => apiFetch<OrgSettings>('/org/settings', { method: 'PUT', body: settings }),
  }
}

// ---- Erinnerungslauf auf Knopfdruck (admin-only) ----
export function createHttpJobs(): JobsApi {
  return {
    runReminders: () => apiFetch<ReminderRun>('/jobs/run-reminders', { method: 'POST' }),
  }
}

// ---- Aktivitätsprotokoll (admin-only, read-only) ----
export function createHttpAudit(): AuditApi {
  return {
    list: (page, pageSize = 20) =>
      apiFetch<Paged<AuditEntry>>('/audit', { query: { page, pageSize } }),
  }
}

// ---- AP 2.x: eigenes Profil + Benutzerverwaltung ----
export function createHttpMe(): MeApi {
  return { get: () => apiFetch<Me>('/me') }
}

export function createHttpUsers(): UsersApi {
  return {
    list: () => apiFetch<UserRow[]>('/users'),
    create: (input: UserInput) => apiFetch<UserRow>('/users', { method: 'POST', body: input }),
    update: (id, patch: { displayName: string; role: UserRole; isActive: boolean }) =>
      apiFetch<UserRow>(`/users/${id}`, { method: 'PUT', body: patch }),
    setPassword: (id, password) =>
      apiFetch<void>(`/users/${id}/password`, { method: 'POST', body: { password } }),
  }
}

// ---- §8 ICS-Feed-URL (Kalender-Abo) ----
export function createHttpFeed(): FeedApi {
  return {
    getUrl: () => apiFetch<{ url: string }>('/me/feed-url').then((r) => r.url),
    rotate: () => apiFetch<{ url: string }>('/me/feed-url/rotate', { method: 'POST' }).then((r) => r.url),
  }
}

// ---- §1 Auth (Register/Login/Refresh/Logout) ----
export function createHttpAuth(): AuthApi {
  // Der Access-Token wird nach jedem Erfolg in den Client gesetzt (Bearer für alle
  // weiteren Calls); der Refresh-Token lebt im HttpOnly-Cookie (Path /api/v1/auth).
  const adopt = (s: AuthSession) => { setAuthToken(s.token); return s }
  return {
    register: (orgName, email, password) =>
      apiFetch<AuthSession>('/auth/register',
        { method: 'POST', body: { orgName, email, password } }).then(adopt),
    login: (email, password) =>
      apiFetch<AuthSession>('/auth/login',
        { method: 'POST', body: { email, password } }).then(adopt),
    restore: () =>
      // Stiller Wiedereinstieg: kein Cookie ⇒ 401 ⇒ ApiError ⇒ null (keine Sitzung).
      apiFetch<AuthSession>('/auth/refresh', { method: 'POST' }).then(adopt)
        .catch(() => { setAuthToken(null); return null }),
    logout: () =>
      apiFetch<void>('/auth/logout', { method: 'POST' })
        .catch(() => undefined)   // Netzfehler beim Logout darf die UI nicht blockieren
        .then(() => { setAuthToken(null) }),
  }
}

// ---- §2 Kunden ----
export function createHttpCustomers(): CustomersApi {
  return {
    list: (search, page, pageSize = 20) =>
      apiFetch<Paged<Customer>>('/customers', { query: { search, page, pageSize } }),
    get: (id) => apiFetchOrNull<Customer>(`/customers/${id}`),
    create: (input: CustomerInput) =>
      apiFetch<Customer>('/customers', { method: 'POST', body: input }),
    update: (id, input: CustomerInput) =>
      apiFetch<Customer>(`/customers/${id}`, { method: 'PUT', body: input }),
    remove: (id) => apiFetch<void>(`/customers/${id}`, { method: 'DELETE' }),
    exportCsv: () => apiFetchBlob('/customers/export.csv'),
    importCsv: (file: File) => {
      const form = new FormData()
      form.append('file', file, file.name)
      return apiPostForm<ImportResult>('/customers/import', form)
    },
  }
}

// ---- §3/§4 Objekte, Räume, Anlagen, Pläne ----
export function createHttpAssets(): AssetsApi {
  return {
    categories: () => apiFetch<AssetCategory[]>('/asset-categories'),
    searchCategories: (query) =>
      apiFetch<AssetCategory[]>('/asset-categories', { query: { search: query } }),

    propertiesByCustomer: (customerId) =>
      apiFetch<Property[]>(`/customers/${customerId}/properties`),
    createProperty: (input: PropertyInput) =>
      apiFetch<Property>(`/customers/${input.customerId}/properties`, { method: 'POST', body: input }),
    updateProperty: (id, input: PropertyInput) =>
      apiFetch<Property>(`/properties/${id}`, { method: 'PUT', body: input }),

    roomsByProperty: (propertyId) => apiFetch<Room[]>(`/properties/${propertyId}/rooms`),
    createRoom: (propertyId, name) =>
      apiFetch<Room>(`/properties/${propertyId}/rooms`, { method: 'POST', body: { name } }),

    assetsByProperty: (propertyId) => apiFetch<Asset[]>(`/properties/${propertyId}/assets`),
    createAsset: (input: AssetInput) =>
      apiFetch<Asset>(`/properties/${input.propertyId}/assets`, { method: 'POST', body: input }),
    updateAsset: (id, input: AssetInput) =>
      apiFetch<Asset>(`/assets/${id}`, { method: 'PUT', body: input }),

    // §4 PlanOps
    planByAsset: (assetId) =>
      apiFetchOrNull<MaintenancePlan>(`/assets/${assetId}/plan`),
    savePlan: (input: MaintenancePlanInput) =>
      // Vertrag §4: PUT liefert {plan, deleted, created}; UI braucht nur den Plan.
      apiFetch<{ plan: MaintenancePlan; deleted: number; created: number }>(
        `/assets/${input.assetId}/plan`, { method: 'PUT', body: input },
      ).then((r) => r.plan),
    deactivatePlan: (assetId) =>
      apiFetch<void>(`/assets/${assetId}/plan`, { method: 'DELETE' }),
  }
}

// ---- §5 Aufgaben & Terminierung ----
export function createHttpTasks(): TasksApi {
  return {
    list: () => apiFetch<MaintenanceTask[]>('/tasks'),
    technicians: () => apiFetch<Technician[]>('/technicians'),
    // Vertrag §5 offener Punkt: Mock nutzt bulkAssign (nur Techniker). Bis der
    // eine Vertrag steht, mappt der Client auf einen schlanken bulk-assign-Endpoint,
    // der serverseitig due/postponed→scheduled setzt (= BulkScheduler-Semantik).
    bulkAssign: (taskIds, technicianId) =>
      apiFetch<BulkItemOutcome[]>('/tasks/bulk-assign',
        { method: 'POST', body: { taskIds, technicianId } }),
    // Vertrag §5 bulk-schedule: Datum/Uhrzeit + Techniker je Position; der Server
    // liefert einen Teilfehler-Report (BulkReportDto { items }) mit Konfliktdetails.
    // overrideConflicts bleibt bewusst false: Migration 017 verbietet überlappende
    // Techniker-Slots physisch, ein Override würde von der DB ohnehin abgelehnt.
    bulkSchedule: (items: BulkScheduleItem[]) =>
      apiFetch<{ items: BulkScheduleOutcome[] }>('/tasks/bulk-schedule',
        { method: 'POST', body: { items, overrideConflicts: false } })
        .then((r) => r.items),
  }
}

// ---- §6/§7 Protokolle & Verkaufschancen ----
export function createHttpProtocols(): ProtocolsApi {
  return {
    start: (taskId, clientProtocolId) =>
      apiFetch<Protocol>(`/tasks/${taskId}/protocol`,
        { method: 'POST', body: { clientProtocolId }, idempotencyKey: clientProtocolId }),
    get: (protocolId) => apiFetchOrNull<Protocol>(`/protocols/${protocolId}`),
    findDraftByTask: (taskId) =>
      apiFetchOrNull<Protocol>(`/tasks/${taskId}/protocol-draft`),
    patchItem: (protocolId, itemId, patch) =>
      apiFetch<ProtocolItem>(`/protocols/${protocolId}/items/${itemId}`,
        { method: 'PATCH', body: patch }),
    complete: (protocolId, abschluss) =>
      // Vertrag §6: Body ist {signerName?, customerAbsent, completedOn}. Das
      // Unterschriftsbild reist separat (Upload), der completedOn-Wert kommt vom
      // Client (Techniker-Gerät). signatureDataUrl wird vor dem Complete via
      // patch/Upload gesetzt; hier nur die Abschluss-Metadaten.
      apiFetch<Protocol>(`/protocols/${protocolId}/complete`, {
        method: 'POST',
        body: {
          signerName: abschluss.signerName,
          customerAbsent: abschluss.customerAbsent,
          signatureDataUrl: abschluss.signatureDataUrl,
          // Lokaler Kalendertag (sv-SE ⇒ YYYY-MM-DD), NICHT UTC — sonst liegt der
          // Abschluss spätabends (lokal) auf dem UTC-Vortag (Basis der Folge-Fälligkeit).
          completedOn: new Date().toLocaleDateString('sv-SE'),
        },
      }),

    listDefects: () => apiFetch<DefectRow[]>('/defects'),
    setDefectStatus: (defectId, status: DefectStatus) =>
      apiFetch<DefectRow>(`/defects/${defectId}/status`,
        { method: 'POST', body: { target: status } }),

    // C5 (AP 8): PDF als Blob laden (Bearer nötig ⇒ apiFetchBlob, kein <a href>).
    downloadPdf: (protocolId) => apiFetchBlob(`/protocols/${protocolId}/pdf`),
  }
}
