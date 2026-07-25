// @vitest-environment jsdom
// Design-System §5: Listen-Zustände. Skelett (Laden), Leer (Handlung), Fehler (Retry).
import { describe, expect, it, vi } from 'vitest'
import { act } from 'react'
import { createRoot } from 'react-dom/client'
import { MemoryRouter } from 'react-router-dom'
import type { ReactNode } from 'react'
import { EmptyState, ListSkeleton, LoadError } from '../ListStates'

async function render(node: ReactNode) {
  const container = document.createElement('div')
  document.body.appendChild(container)
  const root = createRoot(container)
  await act(async () => { root.render(<MemoryRouter>{node}</MemoryRouter>) })
  return { container, cleanup: async () => { await act(async () => { root.unmount() }); container.remove() } }
}

describe('ListStates', () => {
  it('ListSkeleton: role=status und die gewünschte Zeilenzahl', async () => {
    const { container, cleanup } = await render(<ListSkeleton rows={4} />)
    const region = container.querySelector('[role="status"]') as HTMLElement
    expect(region).not.toBeNull()
    // 4 Skelett-Zeilen (die Kind-<div> mit fester Höhe), plus sr-only Label.
    expect(region.querySelectorAll(':scope > div').length).toBe(4)
    await cleanup()
  })

  it('EmptyState: Titel, Hinweis und Primärhandlung als Link', async () => {
    const { container, cleanup } = await render(
      <EmptyState title="Noch keine Angebote." hint="Aus Mängeln." action={{ label: 'Zu den Chancen', to: '/chancen' }} />)
    expect(container.textContent).toContain('Noch keine Angebote.')
    expect(container.textContent).toContain('Aus Mängeln.')
    const link = container.querySelector('a[href="/chancen"]') as HTMLAnchorElement
    expect(link).not.toBeNull()
    expect(link.textContent).toContain('Zu den Chancen')
    await cleanup()
  })

  it('LoadError: role=alert und „Erneut versuchen" löst onRetry aus', async () => {
    const onRetry = vi.fn()
    const { container, cleanup } = await render(<LoadError message="Fehlgeschlagen." onRetry={onRetry} />)
    const alert = container.querySelector('[role="alert"]') as HTMLElement
    expect(alert).not.toBeNull()
    expect(alert.textContent).toContain('Fehlgeschlagen.')
    const btn = alert.querySelector('button') as HTMLButtonElement
    await act(async () => { btn.click() })
    expect(onRetry).toHaveBeenCalledTimes(1)
    await cleanup()
  })
})
