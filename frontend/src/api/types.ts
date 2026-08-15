// Typen spiegeln die DTOs des Backends (AP 3.1: DTOs strikt von Entities getrennt)

// ---- Auth (Vertrag §1 / B5) — C5: die UI-Anbindung an register/login/refresh ----
export interface AuthSession {
  /** Access-Token (JWT HS256). Lebt NUR im RAM (setAuthToken); der Refresh-Token
   *  liegt im HttpOnly-Cookie und ist für JS unsichtbar. */
  token: string
}

export interface AuthApi {
  /** Legt Betrieb + Admin an, meldet direkt an (Vertrag §1). 409 ⇒ ApiError. */
  register(orgName: string, email: string, password: string): Promise<AuthSession>
  /** 401 ⇒ ApiError (keine Nutzer-Enumeration im Backend). */
  login(email: string, password: string): Promise<AuthSession>
  /** Stiller Wiedereinstieg beim Laden über das Refresh-Cookie; null = keine Sitzung. */
  restore(): Promise<AuthSession | null>
  logout(): Promise<void>
}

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

/** Datenaufbewahrungs-Bericht (ADR-0035): Frist + Stichtag + fällige Kandidaten. */
export interface RetentionInfo {
  retentionYears: number
  cutoff: string
  customers: { id: string; displayName: string; deletedAt: string | null }[]
}

export type CustomerInput = Omit<Customer, 'id'>

export interface Paged<T> {
  items: T[]
  page: number
  pageSize: number
  total: number
}

/** Ergebnis des CSV-Imports (Vertrag §9): {imported, skipped, errors[]}. */
export interface ImportResult {
  imported: number
  skipped: number
  errors: string[]
}

export interface CustomersApi {
  list(search: string, page: number, pageSize?: number): Promise<Paged<Customer>>
  get(id: string): Promise<Customer | null>
  create(input: CustomerInput): Promise<Customer>
  update(id: string, input: CustomerInput): Promise<Customer>
  remove(id: string): Promise<void>   // Soft-Delete (AP 3.1)
  /** DSGVO-Anonymisierung (ADR-0025): entfernt ALLE PII unwiederbringlich (auch in
   *  eingefrorenen Protokollen). Admin-only, auditiert; nicht rückgängig zu machen. */
  anonymize(id: string): Promise<void>
  /** DSGVO-Auskunft (Art. 15, ADR-0029): lädt den vollständigen personenbezogenen
   *  Datenbestand des Kunden als JSON-Blob (Download). Admin-only, auditiert. */
  exportData(id: string): Promise<Blob>
  /** DSGVO-Auskunft als PDF (ADR-0042): dieselbe Datenbasis wie exportData, aber als
   *  menschenlesbares, ausdruckbares Dokument. Admin-only, auditiert. */
  exportPdf(id: string): Promise<Blob>
  /** Datenaufbewahrung (ADR-0035): soft-gelöschte Kunden, deren Löschung länger als
   *  die Frist zurückliegt (Bericht — Admin bestätigt die Anonymisierung). Admin-only. */
  retentionCandidates(): Promise<RetentionInfo>
  /** §9 CSV-Export (Streaming, UTF-8-BOM, deutsches Excel) — Bearer nötig ⇒ Blob. */
  exportCsv(): Promise<Blob>
  /** §9 CSV-Import (multipart); Backend zählt importiert/übersprungen/Fehler. */
  importCsv(file: File): Promise<ImportResult>
}

/** §8 ICS-Feed pro Benutzer (Kalender-Abo). URL trägt einen HMAC-Token; Rotieren
 *  zählt die tokenVersion hoch und macht alle alten URLs ungültig. */
export interface FeedApi {
  getUrl(): Promise<string>
  rotate(): Promise<string>
}

// ---- ADR-0051 (④a): Büro-Sicht „Techniker" (Auslastung + Termine) ----
export interface TechnicianAppointment {
  taskId: string
  start: string   // ISO-Zeitstempel mit Offset
  customerName: string
  assetLabel: string
  city: string
  status: TaskStatus
}

export interface TechnicianOverview {
  id: string
  name: string
  upcomingCount: number
  next7Count: number
  openCount: number
  customers: string[]
  upcoming: TechnicianAppointment[]
  recentPast: TechnicianAppointment[]
  unreadCount: number   // ADR-0052 (④b): ungelesene Nachrichten VOM Techniker
  /** C2 (ADR-0057): Soll-Kapazität (Termine/Woche). Auslastung „diese Woche" = next7Count/capacityPerWeek. */
  capacityPerWeek: number
}

// ---- ADR-0052 (④b): Büro↔Techniker-Nachrichten ----
export interface TechnicianMessage {
  id: string
  technicianId: string
  fromTechnician: boolean
  senderName: string
  body: string
  relatedTaskId: string | null
  relatedTaskLabel: string | null
  createdAt: string
  read: boolean
}

export interface TechniciansApi {
  /** Büro/Admin: Übersicht aller aktiven Techniker (office-only). */
  overview(): Promise<TechnicianOverview[]>
  /** Büro: Verlauf eines Technikers laden (quittiert dessen Nachrichten als gelesen). */
  thread(technicianId: string): Promise<TechnicianMessage[]>
  /** Büro: Nachricht an einen Techniker senden (optional an einen Termin gekoppelt). */
  send(technicianId: string, body: string, relatedTaskId?: string): Promise<TechnicianMessage>
  /** Techniker: eigener Verlauf (quittiert Büro-Nachrichten als gelesen). */
  myThread(): Promise<TechnicianMessage[]>
  /** Techniker: antworten. */
  reply(body: string): Promise<TechnicianMessage>
  /** Techniker: ungelesene Anzahl (fürs Badge, ohne zu quittieren). */
  myUnreadCount(): Promise<number>
}

// ---- ADR-0049: Login-loses Verschieben (Kunde öffnet einen Mail-Link) ----
/** Was der Kunde auf der öffentlichen Verschiebe-Seite sieht — nur eigene Daten. */
export interface RescheduleView {
  customerName: string
  assetLabel: string
  status: TaskStatus
  dueFrom: string     // ISO-Datum
  dueUntil: string    // ISO-Datum
  scheduledStart: string | null
  orgName: string
  alreadyRequestedDate: string | null   // ISO-Datum, falls schon ein Wunsch vorliegt
  suggestions: string[]                  // ISO-Daten (Werktage im Fenster)
  minDate: string                        // frühestes wählbares ISO-Datum
  maxDate: string                        // spätestes wählbares ISO-Datum (= dueUntil)
  impressum: string | null               // A3 (ADR-0068): Rechtstexte des Betriebs (falls gepflegt)
  datenschutz: string | null
}

export interface RescheduleApi {
  /** Termin ansehen. Ungültiger/abgelaufener Token ⇒ Fehler (404). */
  get(token: string): Promise<RescheduleView>
  /** Wunschtermin eintragen. Datum außerhalb des Fensters ⇒ Fehler (422 mit Grund). */
  submit(token: string, isoDate: string): Promise<{ requestedDate: string }>
}

// ---- Benutzerverwaltung (AP 2.x) ----
// Sechs Rollen (Konzept). Die ersten drei sind die bisherigen Wire-Strings (unverändert,
// keine Datenmigration). Anzeige-Namen: admin=Administrator, office=Büro, technician=Monteur.
// „kunde" existiert im Modell, ist aber noch nicht vergebbar (Etappe B).
export type UserRole = 'admin' | 'office' | 'technician' | 'geschaeftsfuehrer' | 'disponent' | 'kunde'

/** Profil des eingeloggten Nutzers (GET /me) — die UI liest u. a. die Rolle. */
export interface Me {
  id: string
  email: string
  displayName: string
  role: UserRole
  organizationId: string
  orgName: string
  externalMailTestMode: boolean
}

export interface UserRow {
  id: string
  email: string
  displayName: string
  role: UserRole
  isActive: boolean
  /** C2 (ADR-0057): Soll-Kapazität dieses Technikers (Termine/Woche); null ⇒ org-weiter Standard. */
  weeklyCapacity: number | null
}

export interface UserInput {
  email: string
  displayName: string
  role: UserRole
  password: string
  /** C2 (ADR-0057): optionale Kapazität (Termine/Woche); null/leer ⇒ org-weiter Standard. */
  weeklyCapacity?: number | null
  /** Etappe B: nur für Rolle „kunde" — der verknüpfte Kunden-Datensatz. */
  customerId?: string
}

export interface MeApi {
  get(): Promise<Me>
}

/** Benutzerverwaltung der eigenen Org (nur Admins erreichen die Endpoints). */
export interface UsersApi {
  list(): Promise<UserRow[]>
  create(input: UserInput): Promise<UserRow>
  update(id: string, patch: {
    displayName: string; role: UserRole; isActive: boolean; weeklyCapacity?: number | null
  }): Promise<UserRow>
  setPassword(id: string, password: string): Promise<void>
}

// ---- D4: Versand-/Testmodus-Einstellungen der Org (admin-only) ----
export interface OrgSettings {
  /** Testmodus: solange AN, gehen externe Erinnerungen an die Betriebsadresse, nicht an Kunden. */
  externalMailTestMode: boolean
  externalRemindersEnabled: boolean
  /** Staffel-Vorlauf (ADR-0048): je Wert eine Erinnerungsmail vor dem Termin (z. B. [7,2,1]). */
  reminderLeadDaysList: number[]
  /** C2 (ADR-0057): org-weite Soll-Kapazität je Techniker (Termine/Woche), 1..200. */
  defaultWeeklyCapacity: number
  /** D1 (ADR-0060): MwSt-Satz für neue Angebote in Prozent (0..100). */
  quoteTaxRatePercent: number
  /** D1 (ADR-0060): Kleinunternehmer (§19 UStG) ⇒ neue Angebote ohne MwSt. */
  smallBusiness: boolean
}

/** D1c (ADR-0062) / D2a (ADR-0063): Absender-, Bank- und Zahlungsangaben (admin-only). */
export interface CompanyProfile {
  street: string | null
  postalCode: string | null
  city: string | null
  phone: string | null
  email: string | null
  vatId: string | null
  taxNumber: string | null
  iban: string | null
  bic: string | null
  bankName: string | null
  defaultPaymentTermDays: number
  /** Mahnwesen (ADR-0070): Mahngebühr je Mahnstufe in Cent (ab 1. Mahnung fällig). */
  reminderFeeCents: number
}

export interface CompanyProfileApi {
  get(): Promise<CompanyProfile>
  update(profile: CompanyProfile): Promise<CompanyProfile>
}

/** A3 (ADR-0068): Rechtstexte des Betriebs (admin-only) — frei bearbeitbare Langtexte. */
export interface LegalTexts {
  impressum: string | null
  datenschutz: string | null
  agb: string | null
}

export interface LegalApi {
  get(): Promise<LegalTexts>
  update(texts: LegalTexts): Promise<LegalTexts>
}

/** Z-25: Stand des Löschantrags für den Betrieb (Store-Pflicht bei Apple und Google). */
export interface OrgDeletionState {
  orgName: string
  requestedAt: string | null
  effectiveOn: string | null
  pending: boolean
  graceDays: number
}

export interface OrgSettingsApi {
  get(): Promise<OrgSettings>
  update(settings: OrgSettings): Promise<OrgSettings>
  /** Z-25: aktueller Stand des Löschantrags. */
  deletionState(): Promise<OrgDeletionState>
  /** Z-25: Löschung beantragen. Der Betriebsname muss zeichengenau stimmen. */
  requestDeletion(confirmName: string): Promise<{ effectiveOn: string; graceDays: number }>
  /** Z-25: laufenden Antrag widerrufen. */
  cancelDeletion(): Promise<void>
}

// ---- Erinnerungslauf auf Knopfdruck (admin-only, POST /jobs/run-reminders) ----
export interface ReminderRun {
  planned: number       // neu eingereihte Erinnerungen
  sent: number          // echt an Kunden versandt (Testmodus AUS)
  redirected: number    // im Testmodus an die Betriebsadresse umgeleitet
  blocked: number       // vom SendGate TERMINAL blockiert (Consent weg / Org aus / Kill-Switch)
  failed: number        // Transportfehler — bleibt in der Warteschlange, nächster Lauf versucht erneut
  deferred: number      // Tageslimit erreicht — bleibt in der Warteschlange, geht im Folgelauf raus
}

/** Vorschau des Wochen-Digests (ADR-0043): Kennzahlen + Betreff + Text, nichts gesendet. */
export interface DigestPreview {
  overdue: number
  dueThisMonth: number
  unconfirmedNext7Days: number
  retentionDue: number
  subject: string | null
  body: string | null
  skippedReason: string | null
}

export interface JobsApi {
  runReminders(): Promise<ReminderRun>
  /** Wochen-Digest der eigenen Org rendern OHNE zu senden (Admin-Vorschau, ADR-0043). */
  previewDigest(): Promise<DigestPreview>
}

// ---- Aktivitätsprotokoll (append-only, admin-only) ----
export interface AuditEntry {
  id: number
  createdAt: string          // ISO
  userId: string | null
  actorName: string | null   // aufgelöst; null bei System-/Job-Aktionen
  action: string             // semantischer Code, z. B. 'org.settings_changed'
  entity: string
  entityId: string
  summary: string            // deutscher Klartext
}

export interface AuditApi {
  list(page: number, pageSize?: number): Promise<Paged<AuditEntry>>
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
  scheduledStart: string | null   // ISO-Zeitstempel mit Offset, sobald terminiert
  scheduledEnd: string | null
  // ADR-0049: Wunschtermin des Kunden (login-los per Mail-Link) — das Büro
  // bestätigt ihn mit den bestehenden Terminierungs-Werkzeugen. null = keiner.
  customerRequestedDate?: string | null   // ISO-Datum
}

export interface BulkItemOutcome {
  taskId: string
  success: boolean
  error: string | null
}

/** Spiegelt ScheduleConflicts.Conflict: der bereits belegte Slot des Technikers. */
export interface ScheduleConflict {
  existingTaskId: string
  overlapStart: string
  overlapEnd: string
}

/** Eine Position der Batch-Terminierung (Vertrag §5 bulk-schedule). */
export interface BulkScheduleItem {
  taskId: string
  technicianId: string
  start: string   // ISO-Zeitstempel mit Offset
  end: string
}

/** Spiegelt BulkScheduler.ItemOutcome: Teilfehler + Konfliktdetails je Position. */
export interface BulkScheduleOutcome {
  taskId: string
  success: boolean
  error: string | null
  conflicts: ScheduleConflict[]
}

export interface TasksApi {
  list(): Promise<MaintenanceTask[]>
  technicians(): Promise<Technician[]>
  /** Spiegelt BulkScheduler.Apply: Teilfehler brechen den Batch nicht ab. */
  bulkAssign(taskIds: string[], technicianId: string): Promise<BulkItemOutcome[]>
  /**
   * Batch-Terminierung mit Datum/Uhrzeit + Techniker (Vertrag §5 bulk-schedule).
   * Teilfehler brechen den Batch nicht ab. Terminkonflikte beim Techniker
   * BLOCKIEREN hart — Migration 017 verbietet Doppelbuchungen physisch, ein
   * Override kann sie also nicht erzwingen (die DB lehnt ihn ab). Konvention wie
   * das Backend: halboffene Slots [Start, Ende) — Anschlusstermine sind erlaubt.
   */
  bulkSchedule(items: BulkScheduleItem[]): Promise<BulkScheduleOutcome[]>
  /**
   * Umterminieren per Klick (ADR-0026): EINE bereits terminierte Aufgabe auf einen
   * neuen Slot legen — Techniker wählbar (Wechsel möglich). Nutzt denselben
   * Scheduler wie bulkSchedule; ein Terminkonflikt beim Techniker blockiert hart
   * (success=false + conflicts), der alte Slot bleibt dann erhalten.
   */
  reschedule(item: BulkScheduleItem): Promise<BulkScheduleOutcome>
  /** Z-5: alle bereits verschickten Verschiebe-Links dieser Aufgabe ungültig machen. */
  revokeRescheduleLink(taskId: string): Promise<void>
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
  updatedAt: string            // ISO; ADR-0023: Base-Referenz für feldweisen Merge/Delete
}
export type AssetInput = Omit<Asset, 'id' | 'updatedAt'>

/** Feldwerte für den Merge (ADR-0023). Bei base/patch zählen nur die in
 *  changedFields genannten Schlüssel. */
export interface AssetFieldValues {
  roomId?: string | null
  categoryId?: string | null
  label?: string
  manufacturer?: string | null
  model?: string | null
  serialNumber?: string | null
  installedOn?: string | null
}
/** Merge-Patch: nur geänderte Felder, je Feld Ausgangswert (base) + neuer Wert
 *  (patch), plus editedAt (LWW-Tiebreak). */
export interface AssetMergeSpec {
  changedFields: string[]
  base: AssetFieldValues
  patch: AssetFieldValues
  editedAt: string
}
/** Antwort des Merge: zusammengeführte Anlage + Felder mit aufgelöstem Konflikt. */
export interface AssetMergeOutcome { asset: Asset; conflicts: string[] }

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
  /** ADR-0023: offline-/mergefähiger Schreibweg — nur geänderte Felder, feldweiser
   *  Merge mit LWW; die Antwort meldet aufgelöste Konflikte. */
  updateAssetMerge(id: string, spec: AssetMergeSpec): Promise<AssetMergeOutcome>
  /** ADR-0023: Tombstone-Löschung; baseUpdatedAt = zuletzt gesehener Stand
   *  (409 bei zwischenzeitlicher Server-Änderung). */
  deleteAsset(id: string, baseUpdatedAt: string): Promise<void>
}

/** Diff zweier Anlagen-Stände zu einem Merge-Patch (ADR-0023): welche Stammfelder
 *  hat der Nutzer geändert, mit Ausgangs- und Neuwert. editedAt = jetzt. */
export function diffAssetToMerge(current: Asset, next: AssetInput, editedAt: string): AssetMergeSpec {
  const keys = ['label', 'roomId', 'categoryId', 'manufacturer', 'model', 'serialNumber', 'installedOn'] as const
  const changedFields: string[] = []
  const base: AssetFieldValues = {}
  const patch: AssetFieldValues = {}
  for (const k of keys) {
    if (current[k] !== next[k]) {
      changedFields.push(k)
      ;(base as unknown as Record<string, unknown>)[k] = current[k]
      ;(patch as unknown as Record<string, unknown>)[k] = next[k]
    }
  }
  return { changedFields, base, patch, editedAt }
}

// ---- Protokolle (AP 7.2/7.3) & Verkaufschancen (AP 7.4) ----

export type ItemResult = 'ok' | 'defect' | 'na'
/** ADR-0053 (⑤): ein Wartungs-Dokumentationsfoto mit optionaler Teil-Zuordnung. */
export interface WartungsPhoto {
  id: string
  itemId: string | null       // Prüfpunkt (Teil aus der Liste), falls zugeordnet
  itemLabel: string | null
  partLabel: string | null    // freies Teil, falls angegeben
  createdAt: string
}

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
  defect: DefectView | null
}

/** Mangel-Sicht (lesend). `photoIds` = 025 (ADR-0022, 1→N): Ids der Binärfotos
 *  (Aufnahmereihenfolge), je über `getPhoto(…, photoId)` geladen (die Bilder selbst
 *  sind nicht Teil der Sicht). */
export interface DefectView {
  description: string
  severity: DefectSeverity
  repairRecommended: boolean
  photoIds: string[]
}

/** Mangel-Entwurf (schreibend): das Foto reist NICHT im Patch, sondern separat
 *  über den Upload-Endpoint (ADR-0022). */
export interface DefectDraft {
  description: string
  severity: DefectSeverity
  repairRecommended: boolean
}

/** Patch-Eingabe für einen Prüfpunkt (nur present-markierte Felder werden gesetzt). */
export interface ItemPatchInput {
  result?: ItemResult | null
  measuredValue?: string | null
  note?: string | null
  defect?: DefectDraft | null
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
  hasPhoto: boolean   // Foto vorhanden (Data-URL steht im Protokoll/PDF, nicht in der Liste)
}

// ---- D1 (ADR-0060): Angebote aus Mängeln ----
export type QuoteStatus = 'draft' | 'sent' | 'accepted' | 'rejected'

export interface QuoteListRow {
  id: string
  number: number
  customerName: string
  status: QuoteStatus
  grossCents: number
  createdAt: string
}

export interface QuoteLineView {
  id: string
  position: number
  description: string
  quantity: number
  unitPriceCents: number
  lineCents: number
  sourceDefectId: string | null
}

/** A2 (ADR-0069): Beleg per E-Mail — Eingabe (Empfänger optional ⇒ Kunden-E-Mail). */
export interface SendDocumentEmailInput {
  to?: string | null
  subject: string
  body: string
}
/** Ergebnis: wohin tatsächlich gesendet wurde; testMode ⇒ an die Betriebsadresse umgeleitet. */
export interface SendDocumentEmailResult {
  sentTo: string
  testMode: boolean
}

export interface QuoteDetail {
  id: string
  number: number
  customerId: string
  customerName: string
  customerEmail: string | null
  status: QuoteStatus
  taxRatePercent: number
  smallBusiness: boolean
  title: string | null
  notes: string | null
  createdAt: string
  lines: QuoteLineView[]
  subtotalCents: number
  taxCents: number
  grossCents: number
}

/** Eingabe-Position beim Bearbeiten eines Entwurfs. */
export interface QuoteLineInput {
  description: string
  quantity: number
  unitPriceCents: number
}

export interface QuotesApi {
  list(page: number, pageSize?: number): Promise<Paged<QuoteListRow>>
  get(id: string): Promise<QuoteDetail>
  /** Erstellen: aus Mängeln (defectIds ⇒ Kunde abgeleitet, Mängel → „angeboten") ODER leer für customerId. */
  create(input: { customerId?: string; defectIds?: string[]; title?: string }): Promise<QuoteDetail>
  /** Entwurf bearbeiten (Betreff/Notiz + Positionen ersetzen). */
  update(id: string, input: { title?: string; notes?: string; lines: QuoteLineInput[] }): Promise<QuoteDetail>
  setStatus(id: string, status: QuoteStatus): Promise<QuoteDetail>
  /** D1b — Angebot als PDF (Blob zum Download). Entwürfe tragen den Vermerk ENTWURF. */
  downloadPdf(id: string): Promise<Blob>
  /** A2 — Angebot als PDF per E-Mail (Testmodus ⇒ an die Betriebsadresse). */
  sendEmail(id: string, input: SendDocumentEmailInput): Promise<SendDocumentEmailResult>
}

// ---- D2 (ADR-0063): Rechnungen ----
export type InvoiceStatus = 'draft' | 'issued' | 'paid' | 'cancelled'

export interface InvoiceListRow {
  id: string
  number: number | null
  customerName: string
  status: InvoiceStatus
  grossCents: number
  issuedOn: string | null
  dueOn: string | null
  paidOn: string | null
  createdAt: string
}

export interface InvoiceLineView {
  id: string
  position: number
  description: string
  quantity: number
  unitPriceCents: number
  lineCents: number
  /** D3b: aus einem Lagerartikel erzeugt ⇒ Abgang beim Stellen. */
  sourceMaterialId: string | null
}

export interface InvoiceDetail {
  id: string
  number: number | null
  customerId: string
  customerName: string
  customerEmail: string | null
  status: InvoiceStatus
  taxRatePercent: number
  smallBusiness: boolean
  paymentTermDays: number
  title: string | null
  notes: string | null
  sourceQuoteId: string | null
  issuedOn: string | null
  dueOn: string | null
  paidOn: string | null
  createdAt: string
  lines: InvoiceLineView[]
  subtotalCents: number
  taxCents: number
  grossCents: number
  /** Mahnwesen (ADR-0070): erreichte Mahnstufe (0..3), Datum + aktuell fällige Mahngebühr;
   * orgReminderFeeCents = die am Betrieb hinterlegte Gebühr je Stufe (für die Vorschau). */
  reminderLevel: number
  lastRemindedOn: string | null
  reminderFeeCents: number
  orgReminderFeeCents: number
  /** Zahlungen (ADR-0071): bezahlt = Summe der Zahlungen; offen = Betrag + Mahngebühr − bezahlt. */
  paidCents: number
  openCents: number
  payments: InvoicePaymentView[]
}

/** Zahlungen (ADR-0071): ein Zahlungseingang zur Rechnung (auch Teilzahlung). */
export interface InvoicePaymentView {
  id: string
  amountCents: number
  paidOn: string
  note: string | null
}

/** Eingabe zum Erfassen einer Zahlung (Datum optional ⇒ heute). */
export interface AddPaymentInput {
  amountCents: number
  paidOn?: string | null
  note?: string | null
}

/** Sammel-Mahnung (ADR-0075): Ergebnis eines Mahnlaufs über alle überfälligen Rechnungen. */
export interface ReminderRunSummary {
  total: number
  sent: number
  redirectedTestMode: number
  noRecipient: number
  failed: number
}

/** Mahnwesen (ADR-0070): Ergebnis eines Mahn-Versands (Stufe, Gebühr, Gesamtforderung). */
export interface ReminderResult {
  sentTo: string
  testMode: boolean
  level: number
  stageLabel: string
  feeCents: number
  totalCents: number
}

export interface InvoiceLineInput {
  description: string
  quantity: number
  unitPriceCents: number
  sourceMaterialId?: string | null
}

/** Offene-Posten-Zeile: gestellte, noch offene Rechnung mit Mahnstand. openCents = Betrag + Mahngebühr. */
export interface OpenInvoiceRow {
  id: string
  number: number | null
  customerName: string
  grossCents: number
  reminderFeeCents: number
  openCents: number
  issuedOn: string | null
  dueOn: string | null
  reminderLevel: number
  lastRemindedOn: string | null
}

/** Summe der Offenen Posten (Anzahl + offener Gesamtbetrag, davon überfällig). */
export interface OpenItemsSummary {
  items: OpenInvoiceRow[]
  count: number
  openTotalCents: number
  overdueCount: number
  overdueOpenCents: number
}

// ---- ADR-0076: Wartungsverträge ----
export type ContractStatus = 'draft' | 'active' | 'cancelled' | 'expired'
export type BillingInterval = 'monthly' | 'quarterly' | 'yearly'

export interface ContractListRow {
  id: string
  number: number | null
  customerName: string
  status: ContractStatus
  title: string
  priceCents: number
  billingInterval: BillingInterval
  startOn: string | null
  endOn: string | null
  nextInvoiceOn: string | null
  createdAt: string
}

export interface ContractDetail {
  id: string
  number: number | null
  customerId: string
  customerName: string
  status: ContractStatus
  title: string
  notes: string | null
  termMonths: number
  startOn: string | null
  endOn: string | null
  priceCents: number
  discountPercent: number
  effectivePriceCents: number
  priceIndexPercent: number
  billingInterval: BillingInterval
  taxRatePercent: number
  smallBusiness: boolean
  autoRenew: boolean
  renewTermMonths: number | null
  noticePeriodDays: number
  nextInvoiceOn: string | null
  lastInvoicedOn: string | null
  cancelledOn: string | null
  cancelNote: string | null
  createdAt: string
}

/** Eingabe zum Anlegen/Bearbeiten eines Vertrags (Entwurf). */
export interface ContractInput {
  customerId?: string
  title: string
  notes?: string | null
  termMonths: number
  priceCents: number
  discountPercent: number
  priceIndexPercent: number
  billingInterval: BillingInterval
  autoRenew: boolean
  renewTermMonths?: number | null
  noticePeriodDays: number
}

export interface ContractsApi {
  list(page: number, pageSize?: number): Promise<Paged<ContractListRow>>
  get(id: string): Promise<ContractDetail>
  create(input: ContractInput): Promise<ContractDetail>
  update(id: string, input: ContractInput): Promise<ContractDetail>
  /** Aktivieren: Nummer + Laufzeit + erste Abrechnung (Startdatum optional ⇒ heute). */
  activate(id: string, startOn?: string | null): Promise<ContractDetail>
  cancel(id: string, note?: string | null): Promise<ContractDetail>
  /** „Jetzt abrechnen": anstehende Periode sofort in Rechnung stellen. */
  billNow(id: string): Promise<ContractDetail>
  /** Vertrag als PDF (Bearer nötig ⇒ Blob, kein <a href>). Entwürfe tragen den Vermerk ENTWURF. */
  downloadPdf(id: string): Promise<Blob>
  /** Wiederkehrender Umsatz (MRR/ARR) + bald auslaufende Verträge (Standard-Fenster 90 Tage). */
  summary(windowDays?: number): Promise<ContractRevenueSummary>
  /** Anlagen-Abdeckung (P7): alle Anlagen des Kunden mit Abdeckungs-/Plan-Status. */
  assets(id: string): Promise<ContractAssetRow[]>
  /** Abgedeckte Anlagen setzen (Ersetzen). Nur Anlagen des Vertragskunden. */
  setAssets(id: string, assetIds: string[]): Promise<ContractAssetRow[]>
  /** Aus dem Vertrag Wartungspläne erzeugen (für abgedeckte Anlagen ohne aktiven Plan). */
  generatePlans(id: string): Promise<{ created: number }>
}

/** Eine Anlage des Vertragskunden mit Abdeckungs-Info (P7). */
export interface ContractAssetRow {
  assetId: string
  label: string
  propertyLabel: string
  inContract: boolean
  hasActivePlan: boolean
  defaultIntervalMonths: number
}

/** Ein bald auslaufender Vertrag (aktiv, Ende im Fenster). */
export interface ExpiringContractRow {
  id: string
  number: number | null
  customerName: string
  title: string
  endOn: string
  autoRenew: boolean
  noticePeriodDays: number
}

/** Wiederkehrender Umsatz: MRR/ARR (netto, Cent) über alle aktiven Verträge + auslaufende Verträge. */
export interface ContractRevenueSummary {
  activeCount: number
  mrrCents: number
  arrCents: number
  expiring: ExpiringContractRow[]
}

/** Eine Rechnung in der Kundenakte (Historie + offener Betrag; 0 bei Entwurf/bezahlt/Storno). */
export interface CustomerInvoiceRow {
  id: string
  number: number | null
  status: InvoiceStatus
  grossCents: number
  openCents: number
  issuedOn: string | null
  dueOn: string | null
  paidOn: string | null
  createdAt: string
}

/** Rechnungen eines Kunden (neueste zuerst) + offener Saldo (davon überfällig). */
export interface CustomerInvoices {
  items: CustomerInvoiceRow[]
  openTotalCents: number
  overdueOpenCents: number
}

// Rollen-Etappe B: Kundenportal (Rolle „kunde", rein lesend, nur eigene Daten).
export interface PortalMe {
  customerId: string
  displayName: string
  email: string | null
  phone: string | null
  street: string | null
  postalCode: string | null
  city: string | null
  orgName: string
}

export interface PortalApi {
  /** Eigener Kontakt (Kunden-Datensatz des Logins) + Betriebsname. */
  me(): Promise<PortalMe>
  /** Eigene Rechnungen (nur gestellte) + offener Saldo. */
  invoices(): Promise<CustomerInvoices>
}

export interface InvoicesApi {
  list(page: number, pageSize?: number): Promise<Paged<InvoiceListRow>>
  get(id: string): Promise<InvoiceDetail>
  /** Erstellen: aus angenommenem Angebot (sourceQuoteId) ODER frei für einen Kunden (customerId). */
  create(input: { customerId?: string; sourceQuoteId?: string; title?: string }): Promise<InvoiceDetail>
  update(id: string, input: { title?: string; notes?: string; lines: InvoiceLineInput[] }): Promise<InvoiceDetail>
  setStatus(id: string, status: InvoiceStatus): Promise<InvoiceDetail>
  /** D2b — Rechnung als PDF (Blob zum Download). Entwürfe tragen ENTWURF, Stornos STORNIERT. */
  downloadPdf(id: string): Promise<Blob>
  /** A2 — Rechnung als PDF per E-Mail (Testmodus ⇒ an die Betriebsadresse). */
  sendEmail(id: string, input: SendDocumentEmailInput): Promise<SendDocumentEmailResult>
  /** Mahnwesen (ADR-0070) — Mahnung zur überfälligen Rechnung senden (eskaliert die Stufe). */
  sendReminder(id: string, input: SendDocumentEmailInput): Promise<ReminderResult>
  /** Offene Posten: gestellte, noch nicht bezahlte Rechnungen (überfällige zuerst) + Summen. */
  openItems(): Promise<OpenItemsSummary>
  /** Zahlungen (ADR-0071) — Zahlungseingang (Teil/voll) erfassen; volle Deckung ⇒ „bezahlt". */
  addPayment(id: string, input: AddPaymentInput): Promise<InvoiceDetail>
  /** Zahlungen (ADR-0071) — eine Zahlung wieder entfernen (Korrektur). */
  deletePayment(id: string, paymentId: string): Promise<InvoiceDetail>
  /** Buchhaltungs-Export: alle echten Belege (optional je Jahr) als CSV-Blob zum Download. */
  exportCsv(year?: number): Promise<Blob>
  /** Kundenakte: Rechnungen eines Kunden (Historie) + offener Saldo. */
  byCustomer(customerId: string): Promise<CustomerInvoices>
  /** Sammel-Mahnung (ADR-0075): alle überfälligen Rechnungen auf einmal mahnen. */
  runReminders(): Promise<ReminderRunSummary>
}

// ---- D4 (ADR-0065): Auswertungen ----
export interface YearlyReport {
  year: number
  /** Umsatz = bezahlte Rechnungen (Zahldatum im Jahr); Monatsaufschlüsselung (12 Werte). */
  revenuePaidCents: number
  revenueByMonthCents: number[]
  /** Offene Posten = gestellte, unbezahlte Rechnungen (aktueller Momentanwert). */
  openInvoicesCents: number
  openInvoicesCount: number
  overdueInvoicesCents: number
  overdueInvoicesCount: number
  /** Angebote im Jahr erstellt + aktuelles offenes Volumen (versendet, unentschieden). */
  quotesTotal: number
  quotesAccepted: number
  quotesRejected: number
  quotesOpen: number
  openQuoteVolumeCents: number
  /** Erledigte Wartungen (im Jahr) + aktuell offene Mängel. */
  protocolsCompleted: number
  openDefects: number
}

export interface ReportsApi {
  yearly(year: number): Promise<YearlyReport>
}

// ---- D3 (ADR-0066): Lager / Material ----
export type MovementReason = 'purchase' | 'consumption' | 'correction'

export interface MaterialRow {
  id: string
  name: string
  unit: string
  stock: number
  minStock: number
  purchasePriceCents: number
  salePriceCents: number
  active: boolean
  isLow: boolean
}

export interface MovementView {
  id: string
  delta: number
  reason: MovementReason
  note: string | null
  createdAt: string
}

export interface MaterialDetail extends MaterialRow {
  movements: MovementView[]
}

export interface MaterialInput {
  name: string
  unit: string
  minStock: number
  purchasePriceCents: number
  salePriceCents: number
  active: boolean
}

export interface MaterialsApi {
  list(): Promise<MaterialRow[]>
  get(id: string): Promise<MaterialDetail>
  create(input: MaterialInput): Promise<MaterialDetail>
  update(id: string, input: MaterialInput): Promise<MaterialDetail>
  /** Bestandsbewegung buchen: delta > 0 = Zugang, < 0 = Abgang. */
  addMovement(id: string, m: { delta: number; reason: MovementReason; note?: string }): Promise<MaterialDetail>
}

/** Checklisten-Vorlage einer Aufgabe (Offline-Start): die Prüfpunkte OHNE Item-Ids.
 *  Der Client cacht sie online, um offline dasselbe Gerüst zu bauen wie der Server. */
export interface ChecklistItemTemplate {
  position: number
  label: string
  itemType: ChecklistItemType
  unit: string | null
}

export interface ProtocolsApi {
  /** Idempotent per client-generierter UUID (AP 7.2 Schritt 2):
   *  Wiederholung mit derselben clientProtocolId liefert DASSELBE Protokoll. */
  start(taskId: string, clientProtocolId: string): Promise<Protocol>
  /** Offline-Start: Checklisten-Vorlage der Aufgabe (zum Vorab-Cachen). */
  getChecklist(taskId: string): Promise<ChecklistItemTemplate[]>
  get(protocolId: string): Promise<Protocol | null>
  /** Resume-Flow: laufender Entwurf zur Aufgabe (Review-Befund — Client-UUID
   *  schützt nur Retries, nicht Wiedereinstieg nach Navigation). */
  findDraftByTask(taskId: string): Promise<Protocol | null>
  /** Klein & idempotent — Autosave nach jedem Punkt (AP 7.2 Schritt 4).
   *  Nach Abschluss: Fehler "eingefroren" (spiegelt DB-Trigger aus 008/009). */
  patchItem(protocolId: string, itemId: string, patch: ItemPatchInput): Promise<ProtocolItem>
  /** 025 (ADR-0022, 1→N): EIN weiteres Mangelfoto BINÄR hochladen (separat vom
   *  Patch). Gibt die Foto-Id zurück (offline: eine lokale, bis zum Sync). */
  uploadPhoto(protocolId: string, itemId: string, photo: Blob): Promise<string>
  /** Foto-Ids eines Prüfpunkts (Aufnahmereihenfolge; inkl. offline ausstehender). */
  listPhotos(protocolId: string, itemId: string): Promise<string[]>
  /** EIN Mangelfoto laden (Object-URL in der UI); null ⇒ nicht (mehr) vorhanden. */
  getPhoto(protocolId: string, itemId: string, photoId: string): Promise<Blob | null>
  /** EIN Mangelfoto löschen (Entwurf; nach Abschluss 409). */
  deletePhoto(protocolId: string, itemId: string, photoId: string): Promise<void>

  // ---- ADR-0053 (⑤): Wartungs-Dokumentationsfotos, zuordenbar zu einem Teil ----
  /** Alle Fotos der Wartung (mit Teil-Zuordnung). */
  listWartungsPhotos(protocolId: string): Promise<WartungsPhoto[]>
  /** Foto zur Wartung hochladen — optional an einen Prüfpunkt (itemId) ODER ein
   *  freies Teil (partLabel) ODER ohne Teil. Gibt die Foto-Id zurück. */
  uploadWartungsPhoto(
    protocolId: string, photo: Blob, opts?: { itemId?: string; partLabel?: string }): Promise<string>
  getWartungsPhoto(protocolId: string, photoId: string): Promise<Blob | null>
  deleteWartungsPhoto(protocolId: string, photoId: string): Promise<void>
  /** LESEND idempotent (Designentscheidung aus NEXT.md): erster Aufruf friert ein
   *  und setzt Hash; jeder weitere liefert unverändert denselben Zustand. */
  complete(protocolId: string, abschluss: {
    signerName: string | null
    customerAbsent: boolean
    signatureDataUrl: string | null
  }): Promise<Protocol>

  listDefects(): Promise<DefectRow[]>   // ALLE Status (Name war irreführend)
  setDefectStatus(defectId: string, status: DefectStatus): Promise<DefectRow>

  /** C5 (AP 8): PDF des abgeschlossenen Protokolls als Blob (Auth-Header nötig,
   *  daher kein simpler <a href> — Download über fetch + Object-URL). */
  downloadPdf(protocolId: string): Promise<Blob>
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
