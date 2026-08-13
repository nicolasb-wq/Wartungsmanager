// @vitest-environment jsdom
// Tests der Design-Phase-0-Primitive. Stil wie im Repo: createRoot + act aus react-dom/client,
// Assertions auf DOM (kein @testing-library/react).
import { describe, expect, it, vi } from 'vitest'
import { act } from 'react'
import { createRoot } from 'react-dom/client'
import { useState, type ReactNode } from 'react'
import { Button, Field, Input, Tabs, Dialog, DataTable, Metric } from '..'

async function render(node: ReactNode) {
  const container = document.createElement('div')
  document.body.appendChild(container)
  const root = createRoot(container)
  await act(async () => { root.render(node) })
  return { container, cleanup: async () => { await act(async () => root.unmount()); container.remove() } }
}
async function click(el: Element | null) { await act(async () => { (el as HTMLElement)?.click() }) }

describe('Button', () => {
  it('zeigt das Label und ist im Ladezustand deaktiviert + aria-busy', async () => {
    const { container, cleanup } = await render(<Button loading>Speichern</Button>)
    const btn = container.querySelector('button')!
    expect(btn.textContent).toContain('Speichern')
    expect(btn.disabled).toBe(true)
    expect(btn.getAttribute('aria-busy')).toBe('true')
    await cleanup()
  })
  it('ruft onClick im Normalzustand', async () => {
    const fn = vi.fn()
    const { container, cleanup } = await render(<Button onClick={fn}>Los</Button>)
    await click(container.querySelector('button'))
    expect(fn).toHaveBeenCalledOnce()
    await cleanup()
  })
})

describe('Field', () => {
  it('verknüpft Label und Feld und zeigt Fehler als role=alert + aria-invalid', async () => {
    const { container, cleanup } = await render(
      <Field label="E-Mail" error="Pflichtfeld">
        {({ id, describedBy, invalid }) => (
          <Input id={id} aria-describedby={describedBy} aria-invalid={invalid} />
        )}
      </Field>,
    )
    const label = container.querySelector('label')!
    const input = container.querySelector('input')!
    expect(label.getAttribute('for')).toBe(input.id)
    expect(input.getAttribute('aria-invalid')).toBe('true')
    const err = container.querySelector('[role="alert"]')!
    expect(err.textContent).toBe('Pflichtfeld')
    expect(input.getAttribute('aria-describedby')).toContain(err.id)
    await cleanup()
  })
})

describe('Tabs', () => {
  function Harness() {
    const [v, setV] = useState('a')
    return (
      <Tabs value={v} onChange={setV} aria-label="Test"
        tabs={[{ id: 'a', label: 'Eins' }, { id: 'b', label: 'Zwei' }]} />
    )
  }
  it('markiert den aktiven Tab per aria-selected und wechselt per Klick', async () => {
    const { container, cleanup } = await render(<Harness />)
    const [t1, t2] = Array.from(container.querySelectorAll('[role="tab"]')) as HTMLButtonElement[]
    expect(t1.getAttribute('aria-selected')).toBe('true')
    expect(t2.getAttribute('aria-selected')).toBe('false')
    await click(t2)
    expect(t2.getAttribute('aria-selected')).toBe('true')
    expect(t1.getAttribute('aria-selected')).toBe('false')
    await cleanup()
  })
})

describe('Dialog', () => {
  it('rendert nur wenn offen und trägt role=dialog + aria-modal', async () => {
    const closed = await render(<Dialog open={false} onClose={() => {}} title="X">Inhalt</Dialog>)
    expect(closed.container.querySelector('[role="dialog"]')).toBeNull()
    await closed.cleanup()

    const open = await render(<Dialog open onClose={() => {}} title="Titel">Inhalt</Dialog>)
    const d = document.querySelector('[role="dialog"]')!
    expect(d.getAttribute('aria-modal')).toBe('true')
    expect(d.textContent).toContain('Titel')
    expect(d.textContent).toContain('Inhalt')
    await open.cleanup()
  })
})

describe('DataTable', () => {
  const rows = [{ id: '1', nr: 'WA-1', ort: 'Köln' }, { id: '2', nr: 'WA-2', ort: 'Bonn' }]
  it('rendert Tabelle (breit) UND Kartenliste (schmal) mit allen Zeilen', async () => {
    const { container, cleanup } = await render(
      <DataTable rows={rows} keyOf={(r) => r.id}
        columns={[
          { key: 'nr', header: 'Nr.', render: (r) => r.nr, mono: true },
          { key: 'ort', header: 'Ort', render: (r) => r.ort },
        ]} />,
    )
    expect(container.querySelectorAll('table tbody tr').length).toBe(2)   // Tabelle
    expect(container.querySelectorAll('ul li').length).toBe(2)            // Kartenliste
    expect(container.querySelectorAll('th').length).toBe(2)
    expect(container.textContent).toContain('WA-1')
    expect(container.textContent).toContain('Bonn')
    await cleanup()
  })
})

describe('Metric', () => {
  it('zeigt Wert, Label und Zusatz', async () => {
    const { container, cleanup } = await render(<Metric value="18" label="Aufträge" sub="12 Wartungen" tone="over" />)
    expect(container.textContent).toContain('18')
    expect(container.textContent).toContain('Aufträge')
    expect(container.textContent).toContain('12 Wartungen')
    await cleanup()
  })
})
