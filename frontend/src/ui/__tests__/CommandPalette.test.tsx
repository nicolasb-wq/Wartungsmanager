// @vitest-environment jsdom
// Tests der Command Palette (⌘K). Stil wie im Repo: createRoot + act aus react-dom/client,
// Assertions auf DOM (kein @testing-library/react).
import { describe, expect, it, vi } from 'vitest'
import { act } from 'react'
import { createRoot } from 'react-dom/client'
import { type ReactNode } from 'react'
import { CommandPalette, type Command } from '../CommandPalette'

async function render(node: ReactNode) {
  const container = document.createElement('div')
  document.body.appendChild(container)
  const root = createRoot(container)
  await act(async () => { root.render(node) })
  return { container, cleanup: async () => { await act(async () => root.unmount()); container.remove() } }
}
const nativeValueSetter = Object.getOwnPropertyDescriptor(window.HTMLInputElement.prototype, 'value')!.set!
async function type(input: HTMLInputElement, value: string) {
  await act(async () => {
    nativeValueSetter.call(input, value)  // an Reacts Wert-Tracker vorbei, sonst feuert onChange nicht
    input.dispatchEvent(new Event('input', { bubbles: true }))
  })
}
async function key(input: HTMLElement, k: string) {
  await act(async () => {
    input.dispatchEvent(new KeyboardEvent('keydown', { key: k, bubbles: true }))
  })
}

function makeCommands(runNeuKunde = vi.fn(), runAufgaben = vi.fn()): Command[] {
  return [
    { id: 'neu-kunde', label: 'Neuer Kunde', group: 'Aktionen', keywords: 'crm anlegen', run: runNeuKunde },
    { id: 'go-aufgaben', label: 'Aufgaben', group: 'Springen zu', keywords: 'wartung', run: runAufgaben },
    { id: 'go-rechnungen', label: 'Rechnungen', group: 'Springen zu', keywords: 'faktura', run: vi.fn() },
  ]
}

describe('CommandPalette', () => {
  it('rendert nichts, wenn geschlossen', async () => {
    const { container, cleanup } = await render(
      <CommandPalette open={false} onClose={() => {}} commands={makeCommands()} />,
    )
    expect(document.querySelector('[role="dialog"]')).toBeNull()
    expect(container.querySelector('[data-testid="command-input"]')).toBeNull()
    await cleanup()
  })

  it('rendert als Dialog mit Combobox und listet alle Kommandos', async () => {
    const { cleanup } = await render(
      <CommandPalette open onClose={() => {}} commands={makeCommands()} />,
    )
    const dialog = document.querySelector('[role="dialog"]')!
    expect(dialog.getAttribute('aria-modal')).toBe('true')
    const input = document.querySelector('[data-testid="command-input"]')!
    expect(input.getAttribute('role')).toBe('combobox')
    expect(document.querySelectorAll('[role="option"]').length).toBe(3)
    await cleanup()
  })

  it('filtert live über Label und Keywords', async () => {
    const { cleanup } = await render(
      <CommandPalette open onClose={() => {}} commands={makeCommands()} />,
    )
    const input = document.querySelector('[data-testid="command-input"]') as HTMLInputElement
    await type(input, 'faktura')  // Treffer nur über keywords von „Rechnungen"
    const opts = document.querySelectorAll('[role="option"]')
    expect(opts.length).toBe(1)
    expect(opts[0].textContent).toContain('Rechnungen')
    await cleanup()
  })

  it('zeigt einen Leerzustand ohne Treffer', async () => {
    const { cleanup } = await render(
      <CommandPalette open onClose={() => {}} commands={makeCommands()} />,
    )
    const input = document.querySelector('[data-testid="command-input"]') as HTMLInputElement
    await type(input, 'xyznichtvorhanden')
    expect(document.querySelectorAll('[role="option"]').length).toBe(0)
    expect(document.querySelector('[role="listbox"]')!.textContent).toContain('Keine Treffer')
    await cleanup()
  })

  it('führt per Enter das aktive Kommando aus und schließt', async () => {
    const run = vi.fn()
    const onClose = vi.fn()
    const cmds: Command[] = [
      { id: 'a', label: 'Aufgaben', group: 'Springen zu', run },
    ]
    const { cleanup } = await render(
      <CommandPalette open onClose={onClose} commands={cmds} />,
    )
    const input = document.querySelector('[data-testid="command-input"]') as HTMLInputElement
    await key(input, 'Enter')
    expect(run).toHaveBeenCalledOnce()
    expect(onClose).toHaveBeenCalledOnce()
    await cleanup()
  })

  it('bewegt die Auswahl per Pfeiltaste und führt das zweite Kommando aus', async () => {
    const first = vi.fn()
    const second = vi.fn()
    const cmds: Command[] = [
      { id: 'a', label: 'Erstes', group: 'G', run: first },
      { id: 'b', label: 'Zweites', group: 'G', run: second },
    ]
    const { cleanup } = await render(
      <CommandPalette open onClose={() => {}} commands={cmds} />,
    )
    const input = document.querySelector('[data-testid="command-input"]') as HTMLInputElement
    await key(input, 'ArrowDown')
    await key(input, 'Enter')
    expect(second).toHaveBeenCalledOnce()
    expect(first).not.toHaveBeenCalled()
    await cleanup()
  })

  it('schließt per Escape ohne ein Kommando auszuführen', async () => {
    const run = vi.fn()
    const onClose = vi.fn()
    const { cleanup } = await render(
      <CommandPalette open onClose={onClose} commands={[{ id: 'a', label: 'A', group: 'G', run }]} />,
    )
    const input = document.querySelector('[data-testid="command-input"]') as HTMLInputElement
    await key(input, 'Escape')
    expect(onClose).toHaveBeenCalled()
    expect(run).not.toHaveBeenCalled()
    await cleanup()
  })
})
