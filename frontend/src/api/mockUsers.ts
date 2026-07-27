// AP 2.x: Mock der Benutzerverwaltung (Demo-/Mock-Modus). Der eingeloggte Nutzer
// gilt als Admin (Chef), damit die Benutzerverwaltung im Demo sichtbar ist. Die
// echte Rollen-/RLS-/Passwortlogik steckt im Backend und wird im Real-Modus gefahren.
import type {
  CompanyProfile, CompanyProfileApi, LegalApi, LegalTexts,
  Me, MeApi, OrgSettings, OrgSettingsApi, UserInput, UserRole, UsersApi, UserRow,
} from './types'

const ADMIN_ID = '00000000-0000-0000-0000-0000000000a1'

// Geteilter Demo-Zustand: der Testmodus wird von mockMe (für das Banner) UND
// mockOrgSettings gelesen/geschrieben, damit ein Umschalten im Demo sofort wirkt.
const demoOrg: OrgSettings = {
  externalMailTestMode: true, externalRemindersEnabled: true, reminderLeadDaysList: [7, 2, 1],
  defaultWeeklyCapacity: 15,   // C2 (ADR-0057)
  quoteTaxRatePercent: 19, smallBusiness: false,   // D1 (ADR-0060)
}

export function createMockMe(): MeApi {
  return {
    async get(): Promise<Me> {
      return {
        id: ADMIN_ID, email: 'chef@demo-betrieb.de', displayName: 'Chef (Demo)',
        role: 'admin', organizationId: '00000000-0000-0000-0000-0000000000b1',
        orgName: 'Demo-Betrieb', externalMailTestMode: demoOrg.externalMailTestMode,
      }
    },
  }
}

export function createMockOrgSettings(): OrgSettingsApi {
  return {
    async get() { return { ...demoOrg } },
    async update(settings: OrgSettings) {
      demoOrg.externalMailTestMode = settings.externalMailTestMode
      demoOrg.externalRemindersEnabled = settings.externalRemindersEnabled
      demoOrg.reminderLeadDaysList = settings.reminderLeadDaysList
      demoOrg.defaultWeeklyCapacity = settings.defaultWeeklyCapacity
      demoOrg.quoteTaxRatePercent = settings.quoteTaxRatePercent
      demoOrg.smallBusiness = settings.smallBusiness
      return { ...demoOrg }
    },

    // Z-25: Löschantrag im Demo-Modus — vollständig nachspielbar, aber ohne echte Folgen.
    // Der Zustand lebt im Modul, damit Beantragen → Banner → Widerruf sichtbar wird.
    async deletionState() { return { ...demoLoeschung, orgName: DEMO_BETRIEB, graceDays: 30 } },
    async requestDeletion(confirmName: string) {
      if (confirmName.trim() !== DEMO_BETRIEB) throw new Error('Name stimmt nicht')
      const wirksam = new Date(Date.now() + 30 * 864e5).toISOString().slice(0, 10)
      demoLoeschung = { requestedAt: new Date().toISOString(), effectiveOn: wirksam, pending: true }
      return { effectiveOn: wirksam, graceDays: 30 }
    },
    async cancelDeletion() {
      demoLoeschung = { requestedAt: null, effectiveOn: null, pending: false }
    },
  }
}

const DEMO_BETRIEB = 'Demo-Betrieb'
let demoLoeschung: { requestedAt: string | null; effectiveOn: string | null; pending: boolean } =
  { requestedAt: null, effectiveOn: null, pending: false }

// D1c: Absenderangaben des Betriebs (Demo). Vorbefüllt, damit das Angebots-PDF
// in der Vorführung gleich einen echten Absender trägt.
const demoCompany: CompanyProfile = {
  street: 'Handwerkerweg 5', postalCode: '20095', city: 'Hamburg',
  phone: '040 1234567', email: 'info@demo-betrieb.de',
  vatId: 'DE123456789', taxNumber: '12/345/67890',
  iban: 'DE02 1203 0000 0000 2020 51', bic: 'BYLADEM1001', bankName: 'Demo-Bank',
  defaultPaymentTermDays: 14, reminderFeeCents: 500,
}

export function createMockCompanyProfile(): CompanyProfileApi {
  return {
    async get() { return { ...demoCompany } },
    async update(profile: CompanyProfile) {
      Object.assign(demoCompany, profile)
      return { ...demoCompany }
    },
  }
}

// A3 (ADR-0068): Rechtstexte (Demo). Leer vorbelegt — im Demo befüllt der Nutzer sie
// über die Vorlagen. Der Wert wird geteilt gehalten, damit das Kunden-Portal (Mock)
// ein gepflegtes Impressum/Datenschutz zeigen kann.
export const demoLegal: LegalTexts = { impressum: null, datenschutz: null, agb: null }

export function createMockLegal(): LegalApi {
  return {
    async get() { return { ...demoLegal } },
    async update(texts: LegalTexts) {
      Object.assign(demoLegal, texts)
      return { ...demoLegal }
    },
  }
}

export function createMockUsers(): UsersApi {
  const users: UserRow[] = [
    { id: ADMIN_ID, email: 'chef@demo-betrieb.de', displayName: 'Chef (Demo)', role: 'admin', isActive: true, weeklyCapacity: null },
    { id: crypto.randomUUID(), email: 'meyer@demo-betrieb.de', displayName: 'Thomas Meyer', role: 'technician', isActive: true, weeklyCapacity: 12 },
    { id: crypto.randomUUID(), email: 'buero@demo-betrieb.de', displayName: 'Sabine Büro', role: 'office', isActive: true, weeklyCapacity: null },
  ]
  const clone = () => users.map((u) => ({ ...u }))
  return {
    async list() { return clone() },
    async create(input: UserInput) {
      if (users.some((u) => u.email.toLowerCase() === input.email.toLowerCase()))
        throw new Error('Für diese E-Mail existiert bereits ein Konto.')
      const u: UserRow = {
        id: crypto.randomUUID(), email: input.email,
        displayName: input.displayName, role: input.role, isActive: true,
        weeklyCapacity: input.weeklyCapacity ?? null,
      }
      users.push(u)
      return { ...u }
    },
    async update(id, patch: {
      displayName: string; role: UserRole; isActive: boolean; weeklyCapacity?: number | null
    }) {
      const u = users.find((x) => x.id === id)
      if (!u) throw new Error('Benutzer nicht gefunden.')
      if (id === ADMIN_ID && (patch.role !== 'admin' || !patch.isActive))
        throw new Error('Du kannst dir nicht selbst die Admin-Rolle entziehen oder dich deaktivieren.')
      u.displayName = patch.displayName; u.role = patch.role; u.isActive = patch.isActive
      u.weeklyCapacity = patch.weeklyCapacity ?? null
      return { ...u }
    },
    async setPassword(id) {
      if (!users.some((x) => x.id === id)) throw new Error('Benutzer nicht gefunden.')
    },
  }
}
