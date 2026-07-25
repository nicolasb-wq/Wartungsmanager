// @vitest-environment jsdom
// Design-System §6.1: Objektseiten-Kopf — Zurück-Link, Titel, Status neben dem Titel,
// optionale Monospace-Identität + Unterzeile + Aktionen.
import { describe, expect, it } from 'vitest'
import { act } from 'react'
import { createRoot } from 'react-dom/client'
import { MemoryRouter } from 'react-router-dom'
import type { ReactNode } from 'react'
import ObjektKopf from '../ObjektKopf'

async function render(node: ReactNode) {
  const container = document.createElement('div')
  document.body.appendChild(container)
  const root = createRoot(container)
  await act(async () => { root.render(<MemoryRouter>{node}</MemoryRouter>) })
  return { container, cleanup: async () => { await act(async () => { root.unmount() }); container.remove() } }
}

describe('ObjektKopf', () => {
  it('rendert Titel als h1, Zurück-Link, Status, Identität und Unterzeile', async () => {
    const { container, cleanup } = await render(
      <ObjektKopf
        backTo="/rechnungen" backLabel="Rechnungen"
        title="Rechnung #7"
        status={<span data-testid="st">GESTELLT</span>}
        identity="AN-2041 · Bj. 2019"
        subtitle="Kunde Käufer · MwSt 19%"
        actions={<button>Aktion</button>} />)

    const h1 = container.querySelector('h1') as HTMLElement
    expect(h1.textContent).toBe('Rechnung #7')
    expect(container.querySelector('a[href="/rechnungen"]')?.textContent).toContain('Rechnungen')
    expect(container.querySelector('[data-testid="st"]')).not.toBeNull()
    // Identität in Monospace (Tailwind font-mono).
    const ident = Array.from(container.querySelectorAll('p')).find((p) => p.textContent?.includes('AN-2041'))
    expect(ident?.className).toContain('font-mono')
    expect(container.textContent).toContain('Kunde Käufer · MwSt 19%')
    expect(container.querySelector('button')?.textContent).toBe('Aktion')
    await cleanup()
  })

  it('ohne Status/Identität/Aktionen läuft es und zeigt nur den Titel', async () => {
    const { container, cleanup } = await render(
      <ObjektKopf backTo="/kunden" backLabel="Kunden" title="Meier GmbH" />)
    expect(container.querySelector('h1')?.textContent).toBe('Meier GmbH')
    expect(container.querySelector('.font-mono')).toBeNull()
    await cleanup()
  })
})
