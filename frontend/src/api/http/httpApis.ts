// A4: HTTP-Implementierungen der vier API-Interfaces, exakt gegen
// docs/api-contract.md. Jede Methode entspricht einem Endpoint dort. Kommentare
// verweisen auf den Vertragsabschnitt. Noch NICHT integrationsgetestet (Phase C).
import { ApiError, apiFetch, apiFetchBlob, apiFetchOrNull, apiPostForm, setAuthToken } from './client'
import { memoryRefreshTokenStore, type RefreshTokenStore } from '../refreshStore'
import { berlinDay } from '../../lib/plan'
import type {
  Asset, AssetCategory, AssetInput, AssetMergeOutcome, AssetsApi, AuditApi, AuditEntry, AuthApi, AuthSession,
  ChecklistItemTemplate,
  BulkItemOutcome, BulkScheduleItem, BulkScheduleOutcome, Customer, CustomerInput, CustomersApi,
  DefectRow, DefectStatus, FeedApi, ImportResult, MaintenancePlan, MaintenancePlanInput,
  JobsApi, MaintenanceTask, Me, MeApi, OrgDeletionState, OrgSettings, OrgSettingsApi, Paged, Property, PropertyInput,
  DigestPreview, Protocol, ProtocolItem, ProtocolsApi, ReminderRun, RescheduleApi, RescheduleView,
  RetentionInfo, Room, TasksApi, Technician, TechnicianMessage, TechnicianOverview, TechniciansApi,
  UserInput, UserRole, UsersApi, UserRow, WartungsPhoto,
  QuotesApi, QuoteDetail, QuoteListRow, CompanyProfile, CompanyProfileApi, LegalApi, LegalTexts,
  SendDocumentEmailResult,
  InvoicesApi, InvoiceDetail, InvoiceListRow, ReminderResult, ReminderRunSummary, OpenItemsSummary,
  CustomerInvoices, ContractsApi, ContractDetail, ContractListRow, ContractRevenueSummary, ContractAssetRow,
  ReportsApi, YearlyReport,
  MaterialsApi, MaterialRow, MaterialDetail,
} from '../types'

// ---- D1 (ADR-0060): Angebote ----
export function createHttpQuotes(): QuotesApi {
  return {
    list: (page, pageSize = 20) =>
      apiFetch<Paged<QuoteListRow>>(`/quotes?page=${page}&pageSize=${pageSize}`),
    get: (id) => apiFetch<QuoteDetail>(`/quotes/${id}`),
    create: (input) => apiFetch<QuoteDetail>('/quotes', { method: 'POST', body: input }),
    update: (id, input) => apiFetch<QuoteDetail>(`/quotes/${id}`, { method: 'PUT', body: input }),
    setStatus: (id, status) =>
      apiFetch<QuoteDetail>(`/quotes/${id}/status`, { method: 'POST', body: { status } }),
    downloadPdf: (id) => apiFetchBlob(`/quotes/${id}/pdf`),
    sendEmail: (id, input) =>
      apiFetch<SendDocumentEmailResult>(`/quotes/${id}/email`, { method: 'POST', body: input }),
  }
}

// ---- D2 (ADR-0063): Rechnungen ----
export function createHttpInvoices(): InvoicesApi {
  return {
    list: (page, pageSize = 20) =>
      apiFetch<Paged<InvoiceListRow>>(`/invoices?page=${page}&pageSize=${pageSize}`),
    get: (id) => apiFetch<InvoiceDetail>(`/invoices/${id}`),
    create: (input) => apiFetch<InvoiceDetail>('/invoices', { method: 'POST', body: input }),
    update: (id, input) => apiFetch<InvoiceDetail>(`/invoices/${id}`, { method: 'PUT', body: input }),
    setStatus: (id, status) =>
      apiFetch<InvoiceDetail>(`/invoices/${id}/status`, { method: 'POST', body: { status } }),
    downloadPdf: (id) => apiFetchBlob(`/invoices/${id}/pdf`),
    sendEmail: (id, input) =>
      apiFetch<SendDocumentEmailResult>(`/invoices/${id}/email`, { method: 'POST', body: input }),
    sendReminder: (id, input) =>
      apiFetch<ReminderResult>(`/invoices/${id}/reminder`, { method: 'POST', body: input }),
    openItems: () => apiFetch<OpenItemsSummary>('/invoices/open'),
    addPayment: (id, input) =>
      apiFetch<InvoiceDetail>(`/invoices/${id}/payments`, { method: 'POST', body: input }),
    deletePayment: (id, paymentId) =>
      apiFetch<InvoiceDetail>(`/invoices/${id}/payments/${paymentId}`, { method: 'DELETE' }),
    exportCsv: (year) =>
      apiFetchBlob(year ? `/invoices/export.csv?year=${year}` : '/invoices/export.csv'),
    byCustomer: (customerId) => apiFetch<CustomerInvoices>(`/invoices/by-customer/${customerId}`),
    runReminders: () => apiFetch<ReminderRunSummary>('/invoices/reminders/run', { method: 'POST' }),
  }
}

// ---- ADR-0076: Wartungsverträge (office-only) ----
export function createHttpContracts(): ContractsApi {
  return {
    list: (page, pageSize = 20) =>
      apiFetch<Paged<ContractListRow>>(`/contracts?page=${page}&pageSize=${pageSize}`),
    get: (id) => apiFetch<ContractDetail>(`/contracts/${id}`),
    create: (input) => apiFetch<ContractDetail>('/contracts', { method: 'POST', body: input }),
    update: (id, input) => apiFetch<ContractDetail>(`/contracts/${id}`, { method: 'PUT', body: input }),
    activate: (id, startOn) =>
      apiFetch<ContractDetail>(`/contracts/${id}/activate`, { method: 'POST', body: { startOn: startOn ?? null } }),
    cancel: (id, note) =>
      apiFetch<ContractDetail>(`/contracts/${id}/cancel`, { method: 'POST', body: { note: note ?? null } }),
    billNow: (id) => apiFetch<ContractDetail>(`/contracts/${id}/invoice`, { method: 'POST', body: {} }),
    downloadPdf: (id) => apiFetchBlob(`/contracts/${id}/pdf`),
    summary: (windowDays) =>
      apiFetch<ContractRevenueSummary>(`/contracts/summary${windowDays ? `?windowDays=${windowDays}` : ''}`),
    assets: (id) => apiFetch<ContractAssetRow[]>(`/contracts/${id}/assets`),
    setAssets: (id, assetIds) =>
      apiFetch<ContractAssetRow[]>(`/contracts/${id}/assets`, { method: 'PUT', body: { assetIds } }),
    generatePlans: (id) =>
      apiFetch<{ created: number }>(`/contracts/${id}/assets/plans`, { method: 'POST', body: {} }),
  }
}

// ---- D4 (ADR-0065): Auswertungen (office-only) ----
export function createHttpReports(): ReportsApi {
  return {
    yearly: (year) => apiFetch<YearlyReport>(`/reports/yearly?year=${year}`),
  }
}

// ---- D3 (ADR-0066): Lager / Material (office-only) ----
export function createHttpMaterials(): MaterialsApi {
  return {
    list: () => apiFetch<MaterialRow[]>('/materials'),
    get: (id) => apiFetch<MaterialDetail>(`/materials/${id}`),
    create: (input) => apiFetch<MaterialDetail>('/materials', { method: 'POST', body: input }),
    update: (id, input) => apiFetch<MaterialDetail>(`/materials/${id}`, { method: 'PUT', body: input }),
    addMovement: (id, m) => apiFetch<MaterialDetail>(`/materials/${id}/movements`, { method: 'POST', body: m }),
  }
}

// ---- D4: Org-Versand-/Testmodus-Einstellungen (admin-only) ----
export function createHttpOrgSettings(): OrgSettingsApi {
  return {
    get: () => apiFetch<OrgSettings>('/org/settings'),
    update: (settings: OrgSettings) => apiFetch<OrgSettings>('/org/settings', { method: 'PUT', body: settings }),
    // Z-25: Konto-/Betriebslöschung (Pflicht für App Store und Play Store).
    deletionState: () => apiFetch<OrgDeletionState>('/org/deletion'),
    requestDeletion: (confirmName: string) =>
      apiFetch<{ effectiveOn: string; graceDays: number }>('/org/deletion',
        { method: 'POST', body: { confirmName } }),
    cancelDeletion: () => apiFetch<void>('/org/deletion', { method: 'DELETE' }),
  }
}

// ---- D1c: Absenderangaben des Betriebs (admin-only) ----
export function createHttpCompanyProfile(): CompanyProfileApi {
  return {
    get: () => apiFetch<CompanyProfile>('/org/company'),
    update: (profile: CompanyProfile) => apiFetch<CompanyProfile>('/org/company', { method: 'PUT', body: profile }),
  }
}

// ---- A3: Rechtstexte des Betriebs (admin-only) ----
export function createHttpLegal(): LegalApi {
  return {
    get: () => apiFetch<LegalTexts>('/org/legal'),
    update: (texts: LegalTexts) => apiFetch<LegalTexts>('/org/legal', { method: 'PUT', body: texts }),
  }
}

// ---- Erinnerungslauf auf Knopfdruck (admin-only) ----
export function createHttpJobs(): JobsApi {
  return {
    runReminders: () => apiFetch<ReminderRun>('/jobs/run-reminders', { method: 'POST' }),
    previewDigest: () => apiFetch<DigestPreview>('/jobs/weekly-digest/preview', { method: 'POST' }),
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
    update: (id, patch: { displayName: string; role: UserRole; isActive: boolean; weeklyCapacity?: number | null }) =>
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
//
// Zwei Transporte (Stufe-2.2, ADR-0018), gleiche Endpoints, gleiches Auth-Modell:
//   'cookie' (Browser, Default): Refresh-Token im HttpOnly-Cookie — UNVERÄNDERT.
//   'body'   (native App): Refresh-Token reist im Body, verwahrt in Keychain/
//            Keystore; erlaubt zusätzlich den Offline-Boot aus sicherer Ablage.
export interface AuthTransportOptions {
  transport?: 'cookie' | 'body'
  /** Nur für 'body': wohin der Refresh-/Access-Token sicher abgelegt wird. */
  store?: RefreshTokenStore
}

export function createHttpAuth(opts: AuthTransportOptions = {}): AuthApi {
  return (opts.transport ?? 'cookie') === 'body'
    ? createBodyAuth(opts.store ?? memoryRefreshTokenStore())
    : createCookieAuth(opts.store)
}

/** Access-Token-Ablaufzeit aus dem JWT (nur informativ); kaputt ⇒ leer. */
function jwtExp(token: string): string {
  try {
    const p = JSON.parse(atob(token.split('.')[1])) as { exp?: number }
    return p.exp ? new Date(p.exp * 1000).toISOString() : ''
  } catch { return '' }
}

/**
 * Browser-Weg: Access-Token im RAM, Refresh-Token im HttpOnly-Cookie (Path /api/v1/auth).
 * ADR-0024 (Web-Offline-Reload): Ist ein Web-`store` gesetzt, wird der Access-Token
 * ZUSÄTZLICH persistiert (nur er — der Refresh bleibt im Cookie). Beim Boot OHNE Netz
 * bootet `restore()` aus dieser Ablage, statt auszuloggen. Ohne store = altes
 * RAM-only-Verhalten (z. B. Tests).
 */
function createCookieAuth(store?: RefreshTokenStore): AuthApi {
  const adopt = async (s: AuthSession): Promise<AuthSession> => {
    setAuthToken(s.token)
    if (store) await store.save({ access: s.token, refresh: '', expiresAt: jwtExp(s.token) })
    return s
  }
  const forget = async () => { setAuthToken(null); if (store) await store.clear() }
  return {
    register: (orgName, email, password) =>
      apiFetch<AuthSession>('/auth/register',
        { method: 'POST', body: { orgName, email, password } }).then(adopt),
    login: (email, password) =>
      apiFetch<AuthSession>('/auth/login',
        { method: 'POST', body: { email, password } }).then(adopt),
    restore: async () => {
      try {
        return await adopt(await apiFetch<AuthSession>('/auth/refresh', { method: 'POST' }))
      } catch (e) {
        if (isNetworkError(e) && store) {
          // Offline-Reload: aus der persistierten Ablage in die Shell booten. Der
          // Access-Token ist evtl. abgelaufen — offline zählt er nur lokal; bei
          // Reconnect erneuert der Timer/401-Pfad. So bleibt die App eingeloggt.
          const s = await store.load()
          if (s?.access) { setAuthToken(s.access); return { token: s.access } }
        }
        await forget()   // 401 (kein/abgelaufenes Cookie) ODER offline ohne Ablage
        return null
      }
    },
    logout: () =>
      apiFetch<void>('/auth/logout', { method: 'POST' })
        .catch(() => undefined)   // Netzfehler beim Logout darf die UI nicht blockieren
        .then(forget),
  }
}

/** App-Weg: Refresh-Token im Body (Header X-Auth-Transport: body), sicher abgelegt. */
interface AppTokenResponse { token: string; refreshToken: string; refreshExpiresAt: string }
const APP_HEADERS = { 'X-Auth-Transport': 'body' }
const isNetworkError = (e: unknown) => e instanceof ApiError && e.status === 0

function createBodyAuth(store: RefreshTokenStore): AuthApi {
  const adopt = async (r: AppTokenResponse): Promise<AuthSession> => {
    setAuthToken(r.token)
    await store.save({ access: r.token, refresh: r.refreshToken, expiresAt: r.refreshExpiresAt })
    return { token: r.token }
  }
  return {
    register: (orgName, email, password) =>
      apiFetch<AppTokenResponse>('/auth/register',
        { method: 'POST', headers: APP_HEADERS, body: { orgName, email, password } }).then(adopt),
    login: (email, password) =>
      apiFetch<AppTokenResponse>('/auth/login',
        { method: 'POST', headers: APP_HEADERS, body: { email, password } }).then(adopt),
    restore: async () => {
      const s = await store.load()
      if (!s) return null   // keine Sitzung abgelegt ⇒ Anmeldeseite (kein Netz-Call)
      try {
        return await adopt(await apiFetch<AppTokenResponse>('/auth/refresh',
          { method: 'POST', headers: APP_HEADERS, body: { refreshToken: s.refresh } }))
      } catch (e) {
        if (isNetworkError(e)) {
          // Offline: aus sicherer Ablage in die Shell booten (der Access-Token ist
          // evtl. abgelaufen — die Offline-Schicht arbeitet lokal, bei Reconnect
          // erneuert der Timer/401-Pfad). So bleibt die App offline eingeloggt.
          setAuthToken(s.access)
          return { token: s.access }
        }
        await store.clear(); setAuthToken(null); return null   // 401 rotiert/widerrufen
      }
    },
    logout: async () => {
      const s = await store.load()
      try {
        if (s) await apiFetch<void>('/auth/logout',
          { method: 'POST', headers: APP_HEADERS, body: { refreshToken: s.refresh } })
      } catch { /* Netzfehler beim Logout darf die UI nicht blockieren */ }
      await store.clear(); setAuthToken(null)
    },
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
    anonymize: (id) => apiFetch<void>(`/customers/${id}/anonymize`, { method: 'POST' }),
    exportData: (id) => apiFetchBlob(`/customers/${id}/export`),
    exportPdf: (id) => apiFetchBlob(`/customers/${id}/export.pdf`),
    retentionCandidates: () => apiFetch<RetentionInfo>('/customers/retention-candidates'),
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
    updateAssetMerge: (id, spec) =>
      apiFetch<AssetMergeOutcome>(`/assets/${id}`, { method: 'PATCH', body: spec }),
    deleteAsset: (id, baseUpdatedAt) =>
      apiFetch<void>(`/assets/${id}`, { method: 'DELETE', query: { baseUpdatedAt } }),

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
    // Umterminieren per Klick (ADR-0026): EIN Slot pro Aufruf; der Server liefert
    // einen einzelnen Outcome (Erfolg oder Konflikt + Kollisionen), kein Report-Array.
    revokeRescheduleLink: (taskId: string) =>
      apiFetch<void>(`/tasks/${taskId}/reschedule-link/revoke`, { method: 'POST' }),
    reschedule: ({ taskId, technicianId, start, end }: BulkScheduleItem) =>
      apiFetch<BulkScheduleOutcome>(`/tasks/${taskId}/reschedule`,
        { method: 'POST', body: { technicianId, start, end } }),
  }
}

// ---- §6/§7 Protokolle & Verkaufschancen ----
export function createHttpProtocols(): ProtocolsApi {
  return {
    start: (taskId, clientProtocolId) =>
      apiFetch<Protocol>(`/tasks/${taskId}/protocol`,
        { method: 'POST', body: { clientProtocolId }, idempotencyKey: clientProtocolId }),
    getChecklist: (taskId) =>
      apiFetch<ChecklistItemTemplate[]>(`/tasks/${taskId}/checklist`),
    get: (protocolId) => apiFetchOrNull<Protocol>(`/protocols/${protocolId}`),
    findDraftByTask: (taskId) =>
      apiFetchOrNull<Protocol>(`/tasks/${taskId}/protocol-draft`),
    patchItem: (protocolId, itemId, patch) =>
      apiFetch<ProtocolItem>(`/protocols/${protocolId}/items/${itemId}`,
        { method: 'PATCH', body: patch }),
    uploadPhoto: async (protocolId, itemId, photo) => {
      const form = new FormData()
      form.append('file', photo, 'mangel.jpg')   // 025: EIN weiteres Mangelfoto (multipart)
      const r = await apiPostForm<{ photoId: string }>(`/protocols/${protocolId}/items/${itemId}/photos`, form)
      return r.photoId
    },
    listPhotos: (protocolId, itemId) =>
      apiFetch<{ photoIds: string[] }>(`/protocols/${protocolId}/items/${itemId}/photos`).then((r) => r.photoIds),
    getPhoto: (protocolId, itemId, photoId) =>
      apiFetchBlob(`/protocols/${protocolId}/items/${itemId}/photos/${photoId}`)
        .catch((e) => { if (e instanceof ApiError && (e.status === 404 || e.status === 0)) return null; throw e }),
    deletePhoto: (protocolId, itemId, photoId) =>
      apiFetch<void>(`/protocols/${protocolId}/items/${itemId}/photos/${photoId}`, { method: 'DELETE' }),

    // ADR-0053 (⑤): Wartungs-Dokumentationsfotos (optionaler Teil-Bezug).
    listWartungsPhotos: (protocolId) =>
      apiFetch<WartungsPhoto[]>(`/protocols/${protocolId}/photos`),
    uploadWartungsPhoto: async (protocolId, photo, opts) => {
      const form = new FormData()
      form.append('file', photo, 'foto.jpg')
      if (opts?.itemId) form.append('itemId', opts.itemId)
      if (opts?.partLabel) form.append('partLabel', opts.partLabel)
      const r = await apiPostForm<{ photoId: string }>(`/protocols/${protocolId}/photos`, form)
      return r.photoId
    },
    getWartungsPhoto: (protocolId, photoId) =>
      apiFetchBlob(`/protocols/${protocolId}/photos/${photoId}`)
        .catch((e) => { if (e instanceof ApiError && (e.status === 404 || e.status === 0)) return null; throw e }),
    deleteWartungsPhoto: (protocolId, photoId) =>
      apiFetch<void>(`/protocols/${protocolId}/photos/${photoId}`, { method: 'DELETE' }),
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
          // Kalendertag FEST in Europe/Berlin (nicht Gerätezeit, nicht UTC): das
          // Abschlussdatum ist die Basis der Folge-Fälligkeit und muss unabhängig
          // von der Zeitzone des Technikergeräts der deutsche Geschäftstag sein.
          completedOn: berlinDay(),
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

// ---- ADR-0049: Login-loses Verschieben (öffentlich — OHNE /api/v1, OHNE Bearer) ----
// Die Endpunkte liegen am API-Ursprung unter /reschedule/* (Caddy proxyt sie
// getrennt vom SPA-Pfad /termin/*). Die gesamte Sicherheit trägt der signierte
// Token; darum hier ein nackter fetch statt apiFetch (kein Token, keine Version).
function rescheduleUrl(token: string): string {
  const base = (import.meta.env.VITE_API_BASE as string | undefined) ?? '/api/v1'
  // API-Ursprung = Basis OHNE das '/api/v1'-Suffix (funktioniert relativ UND absolut).
  const root = base.replace(/\/api\/v1\/?$/, '')
  return `${root}/reschedule/${encodeURIComponent(token)}`
}

export function createHttpReschedule(): RescheduleApi {
  return {
    get: async (token) => {
      const res = await fetch(rescheduleUrl(token), { headers: { Accept: 'application/json' } })
      if (!res.ok) throw new ApiError(res.status, 'Termin nicht gefunden oder Link abgelaufen.')
      return (await res.json()) as RescheduleView
    },
    submit: async (token, isoDate) => {
      const res = await fetch(rescheduleUrl(token), {
        method: 'POST',
        headers: { Accept: 'application/json', 'Content-Type': 'application/json' },
        body: JSON.stringify({ date: isoDate }),
      })
      if (res.status === 422) {
        const p = (await res.json().catch(() => null)) as { detail?: string } | null
        throw new ApiError(422, p?.detail ?? 'Dieses Datum ist nicht möglich.', p?.detail)
      }
      if (!res.ok) throw new ApiError(res.status, 'Termin nicht gefunden oder Link abgelaufen.')
      return (await res.json()) as { requestedDate: string }
    },
  }
}

// ---- ADR-0051/0052 (④a/④b): Büro-Sicht „Techniker" + Nachrichten ----
export function createHttpTechnicians(): TechniciansApi {
  return {
    overview: () => apiFetch<TechnicianOverview[]>('/technicians/overview'),
    thread: (id) => apiFetch<TechnicianMessage[]>(`/technicians/${id}/messages`),
    send: (id, body, relatedTaskId) =>
      apiFetch<TechnicianMessage>(`/technicians/${id}/messages`, { method: 'POST', body: { body, relatedTaskId } }),
    myThread: () => apiFetch<TechnicianMessage[]>('/me/messages'),
    reply: (body) => apiFetch<TechnicianMessage>('/me/messages', { method: 'POST', body: { body } }),
    myUnreadCount: () => apiFetch<{ count: number }>('/me/messages/unread-count').then((r) => r.count),
  }
}

// Rollen-Etappe B: Kundenportal (nur Rolle „kunde", rein lesend, nur eigene Daten).
export function createHttpPortal(): import('../types').PortalApi {
  return {
    me: () => apiFetch<import('../types').PortalMe>('/portal/me'),
    invoices: () => apiFetch<import('../types').CustomerInvoices>('/portal/invoices'),
  }
}
