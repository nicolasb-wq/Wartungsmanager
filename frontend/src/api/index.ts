// Umschaltpunkt Mock ⇄ echtes Backend (A4).
//   VITE_API_MODE=real  → HTTP-Client gegen docs/api-contract.md
//   sonst (default)     → In-Memory-Mock (Entwicklung/Tests/Demo)
// Der Wechsel ist eine ENV-Variable; kein Code-Umbau. Die HTTP-Schicht ist
// typkonform zu denselben Interfaces wie der Mock — Divergenzen fängt tsc.
import { createMockStore } from './mockStore'
import { createMockTasks } from './mockTasks'
import { createMockAssets } from './mockAssets'
import { createMockProtocols } from './mockProtocols'
import { createMockAuth } from './mockAuth'
import { createMockFeed } from './mockFeed'
import { createMockCompanyProfile, createMockLegal, createMockMe, createMockOrgSettings, createMockUsers } from './mockUsers'
import { createMockAudit } from './mockAudit'
import { createMockJobs } from './mockJobs'
import { createMockReschedule } from './mockReschedule'
import { createMockTechnicians } from './mockTechnicians'
import { createMockQuotes } from './mockQuotes'
import { createMockInvoices } from './mockInvoices'
import { createMockContracts } from './mockContracts'
import { createMockReports } from './mockReports'
import { createMockMaterials } from './mockMaterials'
import { createMockPortal } from './mockPortal'
import {
  createHttpAuth, createHttpCustomers, createHttpTasks, createHttpAssets, createHttpProtocols,
  createHttpFeed, createHttpMe, createHttpUsers, createHttpOrgSettings, createHttpAudit,
  createHttpJobs, createHttpReschedule, createHttpTechnicians, createHttpQuotes,
  createHttpCompanyProfile, createHttpLegal, createHttpInvoices, createHttpContracts, createHttpReports, createHttpMaterials,
  createHttpPortal,
} from './http/httpApis'
import { isNativePlatform } from './platform'
import { capacitorSecureStore, webSessionStore } from './refreshStore'
import type {
  AssetsApi, AuditApi, AuthApi, CustomersApi, FeedApi, JobsApi, MeApi, OrgSettingsApi, ProtocolsApi,
  RescheduleApi, TasksApi, TechniciansApi, UsersApi, QuotesApi, CompanyProfileApi, LegalApi, InvoicesApi,
  ContractsApi, ReportsApi, MaterialsApi, PortalApi,
} from './types'

const useReal = import.meta.env.VITE_API_MODE === 'real'

// Fail-safe-Hinweis: ein PRODUKTIONS-Build ohne VITE_API_MODE=real liefert die
// In-Memory-Mock-APIs mit Demo-Daten aus (createMockAuth.restore() bootet eine
// gültige Demo-Sitzung). Für den echten Betrieb setzt deploy/Dockerfile.frontend
// die Variable; fehlt sie, macht diese Warnung den Fehlgriff sichtbar, statt still
// eine Schein-App auszuliefern. (Der reine Vorschau-Build läuft absichtlich im Mock.)
if (!useReal && import.meta.env.PROD) {
  console.warn(
    '[Wartungsmanager] Produktions-Build im MOCK-Modus (VITE_API_MODE≠real) — '
    + 'Demo-Daten statt echtem Backend. Für den Betrieb VITE_API_MODE=real setzen.',
  )
}

let authApi: AuthApi
let customersApi: CustomersApi
let tasksApi: TasksApi
let assetsApi: AssetsApi
let protocolsApi: ProtocolsApi
let feedApi: FeedApi
let meApi: MeApi
let usersApi: UsersApi
let orgSettingsApi: OrgSettingsApi
let auditApi: AuditApi
let jobsApi: JobsApi
let rescheduleApi: RescheduleApi
let techniciansApi: TechniciansApi
let quotesApi: QuotesApi
let companyProfileApi: CompanyProfileApi
let legalApi: LegalApi
let invoicesApi: InvoicesApi
let contractsApi: ContractsApi
let reportsApi: ReportsApi
let materialsApi: MaterialsApi
let portalApi: PortalApi

if (useReal) {
  // Stufe-2.2: In der nativen App (Capacitor) reist der Refresh-Token im Body und
  // liegt in Keychain/Keystore; im Browser bleibt es beim HttpOnly-Cookie.
  authApi = isNativePlatform()
    ? createHttpAuth({ transport: 'body', store: capacitorSecureStore() })
    // ADR-0024: Web mit persistiertem Access-Token (IndexedDB) ⇒ Offline-Reload
    // hält die Sitzung. Refresh bleibt im HttpOnly-Cookie.
    : createHttpAuth({ store: webSessionStore() })
  customersApi = createHttpCustomers()
  tasksApi = createHttpTasks()
  assetsApi = createHttpAssets()
  protocolsApi = createHttpProtocols()
  feedApi = createHttpFeed()
  meApi = createHttpMe()
  usersApi = createHttpUsers()
  orgSettingsApi = createHttpOrgSettings()
  auditApi = createHttpAudit()
  jobsApi = createHttpJobs()
  rescheduleApi = createHttpReschedule()
  techniciansApi = createHttpTechnicians()
  quotesApi = createHttpQuotes()
  companyProfileApi = createHttpCompanyProfile()
  legalApi = createHttpLegal()
  invoicesApi = createHttpInvoices()
  contractsApi = createHttpContracts()
  reportsApi = createHttpReports()
  materialsApi = createHttpMaterials()
  portalApi = createHttpPortal()
} else {
  authApi = createMockAuth()
  feedApi = createMockFeed()
  meApi = createMockMe()
  usersApi = createMockUsers()
  orgSettingsApi = createMockOrgSettings()
  companyProfileApi = createMockCompanyProfile()
  legalApi = createMockLegal()
  auditApi = createMockAudit()
  jobsApi = createMockJobs()
  rescheduleApi = createMockReschedule()
  techniciansApi = createMockTechnicians()
  customersApi = createMockStore()
  const mockTasks = createMockTasks()
  tasksApi = mockTasks
  assetsApi = createMockAssets()
  // Mock-only: Protokoll-Mock braucht Glue zum Task-Mock (Backend macht das
  // transaktional server-seitig; im Real-Modus entfällt die Brücke komplett).
  protocolsApi = createMockProtocols(
    (taskId) => mockTasks._info(taskId),
    (taskId, status) => mockTasks._setStatus(taskId, status),
  )
  // D1: Angebote-Mock nutzt den Mangel-Mock (Kunde ableiten, Mangel → „angeboten")
  // und den Org-Mock (MwSt-Schnappschuss).
  quotesApi = createMockQuotes({
    listDefects: () => protocolsApi.listDefects(),
    setDefectStatus: async (id, status) => { await protocolsApi.setDefectStatus(id, status) },
    taxSettings: () => orgSettingsApi.get().then((s) => ({
      taxRatePercent: s.quoteTaxRatePercent, smallBusiness: s.smallBusiness,
    })),
  })
  // D3: Lager-Mock; „consume" bucht den Abgang beim Stellen einer Rechnung (D3b).
  const mats = createMockMaterials()
  materialsApi = mats.api
  // D2: Rechnungen-Mock nutzt den Angebots-Mock (Positionen/MwSt übernehmen), den
  // Kunden-Mock (Name für freie Rechnungen), die Org-Vorgaben und das Lager (D3b).
  invoicesApi = createMockInvoices({
    getQuote: (id) => quotesApi.get(id),
    customerName: (id) => customersApi.get(id).then((c) => c?.displayName ?? 'Kunde'),
    orgDefaults: async () => {
      const [s, c] = await Promise.all([orgSettingsApi.get(), companyProfileApi.get()])
      return { taxRatePercent: s.quoteTaxRatePercent, smallBusiness: s.smallBusiness, paymentTermDays: c.defaultPaymentTermDays }
    },
    consumeMaterial: (materialId, qty) => mats.consume(materialId, qty),
  })
  // ADR-0076: Wartungsverträge-Mock (Kundenname + MwSt-Schnappschuss aus den Org-Vorgaben).
  contractsApi = createMockContracts({
    customerName: (id) => customersApi.get(id).then((c) => c?.displayName ?? 'Kunde'),
    taxSettings: () => orgSettingsApi.get().then((s) => ({
      taxRatePercent: s.quoteTaxRatePercent, smallBusiness: s.smallBusiness,
    })),
    // P7: Anlagen des Kunden über Objekte einsammeln (Demo — Intervall pauschal 12 Monate).
    customerAssets: async (customerId) => {
      const props = await assetsApi.propertiesByCustomer(customerId)
      const perProp = await Promise.all(props.map(async (p) => {
        const assets = await assetsApi.assetsByProperty(p.id)
        return assets.map((a) => ({
          assetId: a.id, label: a.label, propertyLabel: p.label, defaultIntervalMonths: 12,
        }))
      }))
      return perProp.flat()
    },
  })
  // D4: Auswertungs-Mock aggregiert aus den Mock-Listen (Rechnungen/Angebote/Mängel).
  reportsApi = createMockReports({
    listInvoices: () => invoicesApi.list(1, 500).then((p) => p.items),
    listQuotes: () => quotesApi.list(1, 500).then((p) => p.items),
    listDefects: () => protocolsApi.listDefects(),
  })
  // Etappe B: Kundenportal-Mock (Demo-Kontakt + Demo-Rechnungen).
  portalApi = createMockPortal()
}

export {
  authApi, customersApi, tasksApi, assetsApi, protocolsApi, feedApi, meApi, usersApi,
  orgSettingsApi, auditApi, jobsApi, rescheduleApi, techniciansApi, quotesApi, companyProfileApi,
  legalApi, invoicesApi, contractsApi, reportsApi, materialsApi, portalApi,
}
