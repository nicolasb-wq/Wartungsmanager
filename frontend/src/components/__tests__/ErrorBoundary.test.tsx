// @vitest-environment jsdom
import { describe, expect, it } from 'vitest'
import { act } from 'react'
import { createRoot } from 'react-dom/client'
import type { ReactNode } from 'react'
import { ErrorBoundary } from '../ErrorBoundary'

function Boom(): never { throw new Error('kaputt') }

async function render(node: ReactNode) {
  const container = document.createElement('div')
  document.body.appendChild(container)
  const root = createRoot(container)
  await act(async () => { root.render(node) })
  return { container, cleanup: async () => { await act(async () => root.unmount()); container.remove() } }
}

describe('ErrorBoundary (ADR-0036)', () => {
  it('reicht die Kinder durch, wenn nichts wirft', async () => {
    const { container, cleanup } = await render(<ErrorBoundary><p>Inhalt ok</p></ErrorBoundary>)
    expect(container.textContent).toContain('Inhalt ok')
    expect(container.textContent).not.toContain('Es ist ein Fehler aufgetreten')
    await cleanup()
  })

  it('fängt einen Render-Fehler und zeigt die bedienbare Ausweichansicht', async () => {
    const { container, cleanup } = await render(<ErrorBoundary><Boom /></ErrorBoundary>)
    expect(container.textContent).toContain('Es ist ein Fehler aufgetreten')
    expect(container.querySelector('[role="alert"]')).not.toBeNull()
    expect(container.querySelector('button')?.textContent).toBeTruthy()   // bedienbar
    await cleanup()
  })

  it('getDerivedStateFromError legt den Fehlerzustand ab', () => {
    expect(ErrorBoundary.getDerivedStateFromError(new Error('x')).error?.message).toBe('x')
  })
})
