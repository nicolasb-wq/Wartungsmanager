// @vitest-environment jsdom
// ZWEITPRÜFUNG Etappe 1 (Z-16) — Scheitert das ENTFERNEN einer Zahlung, muss das auf dem
// Bildschirm stehen. Vorher war nur der Buchungsfehler (`add.isError`) gerendert; ein 409 aus dem
// Freeze-Trigger („Rechnung nicht mehr änderbar") verschwand spurlos: die Zahlung blieb in der
// Liste, der Nutzer hielt sie für entfernt. Bei Geldbuchungen ist genau das die Stelle, an der man
// dem Bildschirm glauben können muss.
import { describe, expect, it, vi } from 'vitest'
import { act } from 'react'
import { createRoot } from 'react-dom/client'
import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import type { ReactNode } from 'react'
import { ApiError } from '../../api/http/client'
import type { InvoiceDetail } from '../../api/types'

// invoicesApi wird im Modul importiert — hier gegen einen scheiternden deletePayment tauschen.
const deletePayment = vi.fn()
vi.mock('../../api', () => ({ invoicesApi: { deletePayment: (...a: unknown[]) => deletePayment(...a) } }))

// Erst NACH dem Mock importieren, sonst greift die Ersetzung nicht.
const { default: ZahlungenSektion } = await import('../ZahlungenSektion')

async function render(node: ReactNode) {
  const qc = new QueryClient({ defaultOptions: { mutations: { retry: false } } })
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

/** Gestellte Rechnung über 476,00 € mit einer erfassten Zahlung von 100,00 €. */
const rechnung = {
  id: 'inv-1', number: 7, customerId: 'c-1', customerName: 'Kunde', customerEmail: null,
  status: 'issued', taxRatePercent: 19, smallBusiness: false, paymentTermDays: 14,
  title: null, notes: null, sourceQuoteId: null,
  issuedOn: '2026-07-01', dueOn: '2026-07-15', paidOn: null, createdAt: '2026-07-01T08:00:00Z',
  lines: [], subtotalCents: 40000, taxCents: 7600, grossCents: 47600,
  reminderLevel: 0, lastRemindedOn: null, reminderFeeCents: 0, orgReminderFeeCents: 500,
  paidCents: 10000, openCents: 37600,
  payments: [{ id: 'pay-1', amountCents: 10000, paidOn: '2026-07-05', note: 'Anzahlung' }],
} as unknown as InvoiceDetail

describe('ZahlungenSektion — Fehler beim Entfernen', () => {
  it('zeigt die Servermeldung, wenn das Entfernen einer Zahlung scheitert', async () => {
    deletePayment.mockRejectedValue(
      new ApiError(409, 'Diese Rechnung ist eingefroren und nicht mehr änderbar.'))
    vi.spyOn(window, 'confirm').mockReturnValue(true)

    const { container, cleanup } = await render(<ZahlungenSektion d={rechnung} />)

    const entfernen = [...container.querySelectorAll('button')]
      .find((b) => b.textContent?.includes('Entfernen'))
    expect(entfernen, 'Entfernen-Knopf muss vorhanden sein').toBeTruthy()
    await act(async () => { entfernen!.click() })

    expect(await warteAuf(container, 'eingefroren')).toBe(true)
    const alert = container.querySelector('[role=alert]')
    expect(alert?.textContent).toContain('nicht mehr änderbar')
    await cleanup()
  })
})
