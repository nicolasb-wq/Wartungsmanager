// @vitest-environment jsdom
import { describe, expect, it } from 'vitest'
import { act } from 'react'
import { createRoot } from 'react-dom/client'
import { MemoryRouter } from 'react-router-dom'
import type { ReactNode } from 'react'
import { RetentionNotice } from '../RetentionNotice'

async function render(node: ReactNode) {
  const container = document.createElement('div')
  document.body.appendChild(container)
  const root = createRoot(container)
  await act(async () => { root.render(<MemoryRouter>{node}</MemoryRouter>) })
  return { container, cleanup: async () => { await act(async () => root.unmount()); container.remove() } }
}

describe('RetentionNotice (ADR-0038)', () => {
  it('rendert nichts, wenn keine Kandidaten fällig sind', async () => {
    const { container, cleanup } = await render(<RetentionNotice count={0} />)
    expect(container.textContent).toBe('')
    await cleanup()
  })

  it('zeigt den Hinweis + Link zu den Einstellungen bei fälligen Kandidaten', async () => {
    const { container, cleanup } = await render(<RetentionNotice count={3} />)
    expect(container.textContent).toContain('3')
    expect(container.textContent).toContain('Datenaufbewahrung')
    expect(container.querySelector('[role="status"]')).not.toBeNull()
    expect(container.querySelector('a[href="/einstellungen"]')).not.toBeNull()
    await cleanup()
  })

  it('formuliert Singular korrekt', async () => {
    const { container, cleanup } = await render(<RetentionNotice count={1} />)
    expect(container.textContent).toContain('1 Kunde ist')
    await cleanup()
  })
})
