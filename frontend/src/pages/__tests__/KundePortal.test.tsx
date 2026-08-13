// @vitest-environment jsdom
// Rollen-Etappe B — das Kundenportal rendert die EIGENEN Daten (Kontakt + Rechnungen) aus
// portalApi. Die serverseitige Begrenzung ist in den Backend-Integrationstests bewiesen;
// hier geht es um die Darstellung.
import { describe, expect, it, vi } from 'vitest'
import { act } from 'react'
import { createRoot } from 'react-dom/client'
import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import type { ReactNode } from 'react'
import type { PortalMe, CustomerInvoices } from '../../api/types'

const ME: PortalMe = {
  customerId: 'c1', displayName: 'Bäckerei Petersen', email: 'k@petersen.de', phone: '040 1',
  street: 'Mühlenweg 4', postalCode: '20095', city: 'Hamburg', orgName: 'Demo-Betrieb',
}
const INV: CustomerInvoices = {
  items: [{ id: 'r1', number: 1042, status: 'issued', grossCents: 41100, openCents: 41100,
    issuedOn: '2026-07-01', dueOn: '2026-07-15', paidOn: null, createdAt: '2026-07-01T09:00:00Z' }],
  openTotalCents: 41100, overdueOpenCents: 41100,
}

vi.mock('../../api', () => ({
  portalApi: { me: async () => ME, invoices: async () => INV },
}))
vi.mock('../../auth/AuthContext', () => ({ useAuth: () => ({ logout: vi.fn() }) }))

const { default: KundePortal } = await import('../KundePortal')

async function render(node: ReactNode) {
  const qc = new QueryClient({ defaultOptions: { queries: { retry: false } } })
  const container = document.createElement('div')
  document.body.appendChild(container)
  const root = createRoot(container)
  await act(async () => { root.render(<QueryClientProvider client={qc}>{node}</QueryClientProvider>) })
  return { container, cleanup: async () => { await act(async () => { root.unmount() }); container.remove() } }
}
async function warteAuf(container: HTMLElement, text: string, tries = 50) {
  for (let i = 0; i < tries; i++) {
    if (container.textContent?.includes(text)) return true
    await act(async () => { await Promise.resolve() })
  }
  return false
}

describe('KundePortal', () => {
  it('zeigt eigenen Kontakt, Betriebsnamen und eigene Rechnungen', async () => {
    const { container, cleanup } = await render(<KundePortal />)
    expect(await warteAuf(container, 'Bäckerei Petersen')).toBe(true)
    expect(container.textContent).toContain('Demo-Betrieb')     // Betrieb im Kopf
    expect(container.textContent).toContain('1042')             // eigene Rechnungsnummer
    expect(container.textContent).toContain('Offener Betrag')   // Saldo-Kachel
    // Abmelden ist erreichbar (data-testid nach Muster).
    expect(container.querySelector('[data-testid="portal-logout"]')).not.toBeNull()
    await cleanup()
  })
})
