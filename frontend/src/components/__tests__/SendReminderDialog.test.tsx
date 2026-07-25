// @vitest-environment jsdom
// Mahnwesen (ADR-0070): Der Mahn-Dialog zeigt die Betrags-Aufstellung der nächsten Stufe,
// belegt Betreff/Text vor und meldet nach dem Senden das Ergebnis (inkl. Testmodus/Gebühr).
import { describe, expect, it, vi } from 'vitest'
import { act } from 'react'
import { createRoot } from 'react-dom/client'
import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import type { ReactNode } from 'react'
import SendReminderDialog from '../SendReminderDialog'
import type { ReminderResult } from '../../api/types'

async function render(node: ReactNode) {
  const qc = new QueryClient({ defaultOptions: { mutations: { retry: false } } })
  const container = document.createElement('div')
  document.body.appendChild(container)
  const root = createRoot(container)
  await act(async () => { root.render(<QueryClientProvider client={qc}>{node}</QueryClientProvider>) })
  return { container, cleanup: async () => { await act(async () => { root.unmount() }); container.remove() } }
}

// Wartet, bis der Container den erwarteten Text zeigt (React-Query-Mutation ist asynchron).
async function waitForText(container: HTMLElement, text: string, tries = 50) {
  for (let i = 0; i < tries; i++) {
    if (container.textContent?.includes(text)) return
    await act(async () => { await Promise.resolve() })
  }
}

describe('SendReminderDialog', () => {
  it('zeigt Stufe, Gesamtforderung und vorbelegten Betreff', async () => {
    const { container, cleanup } = await render(
      <SendReminderDialog
        stageLabel="1. Mahnung"
        grossCents={47600} feeCents={500} totalCents={48100}
        defaultTo="kunde@test.de" defaultSubject="1. Mahnung: Rechnung Nr. 7"
        defaultBody="Sehr geehrte Damen und Herren, …"
        onSend={async () => ({} as ReminderResult)}
        onClose={() => {}} />)

    expect(container.querySelector('[data-testid="mahnung-gesamt"]')?.textContent).toContain('481,00')
    const subject = container.querySelector('input:not([type=email])') as HTMLInputElement
    expect(subject.value).toContain('1. Mahnung')
    expect(container.querySelector('[data-testid="mahnung-senden"]')?.textContent).toContain('1. Mahnung senden')
    await cleanup()
  })

  it('sendet und meldet Testmodus-Umleitung + berechnete Mahngebühr', async () => {
    const onSend = vi.fn(async (): Promise<ReminderResult> => ({
      sentTo: 'betrieb@test.de', testMode: true, level: 2, stageLabel: '1. Mahnung',
      feeCents: 500, totalCents: 48100,
    }))
    const onSent = vi.fn()
    const { container, cleanup } = await render(
      <SendReminderDialog
        stageLabel="1. Mahnung"
        grossCents={47600} feeCents={500} totalCents={48100}
        defaultTo="kunde@test.de" defaultSubject="1. Mahnung" defaultBody="Text"
        onSend={onSend} onClose={() => {}} onSent={onSent} />)

    const btn = container.querySelector('[data-testid="mahnung-senden"]') as HTMLButtonElement
    await act(async () => { btn.dispatchEvent(new MouseEvent('click', { bubbles: true })) })
    await waitForText(container, '1. Mahnung versendet')

    expect(onSend).toHaveBeenCalledTimes(1)
    expect(onSent).toHaveBeenCalledTimes(1)
    expect(container.textContent).toContain('1. Mahnung versendet')
    expect(container.textContent).toContain('betrieb@test.de')
    expect(container.textContent).toContain('Mahngebühr 5,00')
    await cleanup()
  })
})
