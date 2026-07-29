// Mock des Kundenportals (Rollen-Etappe B). Liefert Demo-Daten für die Kunden-Ansicht,
// damit das Portal ohne Backend vorführbar/testbar ist.
import type { PortalApi, PortalMe, CustomerInvoices } from './types'

const DEMO_ME: PortalMe = {
  customerId: 'demo-kunde',
  displayName: 'Bäckerei Petersen',
  email: 'kontakt@baeckerei-petersen.de',
  phone: '040 123456',
  street: 'Mühlenweg 4',
  postalCode: '20095',
  city: 'Hamburg',
  orgName: 'Demo-Betrieb',
}

const DEMO_INVOICES: CustomerInvoices = {
  items: [
    { id: 'r1', number: 1042, status: 'issued', grossCents: 41100, openCents: 41100,
      issuedOn: '2026-07-01', dueOn: '2026-07-15', paidOn: null, createdAt: '2026-07-01T09:00:00Z' },
    { id: 'r2', number: 1021, status: 'paid', grossCents: 23800, openCents: 0,
      issuedOn: '2026-05-03', dueOn: '2026-05-17', paidOn: '2026-05-10', createdAt: '2026-05-03T09:00:00Z' },
  ],
  openTotalCents: 41100,
  overdueOpenCents: 41100,
}

export function createMockPortal(): PortalApi {
  return {
    me: async () => DEMO_ME,
    invoices: async () => DEMO_INVOICES,
  }
}
