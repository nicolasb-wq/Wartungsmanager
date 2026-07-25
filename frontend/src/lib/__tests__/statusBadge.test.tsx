// @vitest-environment jsdom
// Design-System §9.2: StatusBadge trägt IMMER Punkt + Text; die Zuordnung Status→Ton
// ist zentral und deckt jeden Status ab.
import { describe, expect, it } from 'vitest'
import { act } from 'react'
import { createRoot } from 'react-dom/client'
import StatusBadge, { type StatusTone } from '../../components/StatusBadge'
import { DEFECT_TONE, INVOICE_TONE, QUOTE_TONE } from '../statusBadge'

const TONES: StatusTone[] = ['ok', 'due', 'over', 'info', 'active', 'idle']

describe('Status-Zuordnung', () => {
  it('Angebot: alle vier Status haben einen gültigen Ton', () => {
    expect(Object.keys(QUOTE_TONE).sort()).toEqual(['accepted', 'draft', 'rejected', 'sent'])
    for (const tone of Object.values(QUOTE_TONE)) expect(TONES).toContain(tone)
    expect(QUOTE_TONE.accepted).toBe('ok')
    expect(QUOTE_TONE.rejected).toBe('over')
  })

  it('Rechnung: alle vier Status haben einen gültigen Ton, Storno neutral', () => {
    expect(Object.keys(INVOICE_TONE).sort()).toEqual(['cancelled', 'draft', 'issued', 'paid'])
    for (const tone of Object.values(INVOICE_TONE)) expect(TONES).toContain(tone)
    expect(INVOICE_TONE.paid).toBe('ok')
    expect(INVOICE_TONE.cancelled).toBe('idle')
  })

  it('Mangel/Chance: alle vier Status haben einen gültigen Ton', () => {
    expect(Object.keys(DEFECT_TONE).sort()).toEqual(['dismissed', 'done', 'open', 'quoted'])
    for (const tone of Object.values(DEFECT_TONE)) expect(TONES).toContain(tone)
    expect(DEFECT_TONE.done).toBe('ok')
    expect(DEFECT_TONE.dismissed).toBe('idle')
  })
})

describe('StatusBadge', () => {
  it('rendert Text UND einen Punkt (nie nur Farbe) mit Status-Token', async () => {
    const container = document.createElement('div')
    document.body.appendChild(container)
    const root = createRoot(container)
    await act(async () => { root.render(<StatusBadge tone="ok" label="Bezahlt" testid="rechnung-status" />) })

    const badge = container.querySelector('[data-testid="rechnung-status"]') as HTMLElement
    expect(badge).not.toBeNull()
    expect(badge.textContent).toContain('Bezahlt')                 // Text vorhanden
    const dot = badge.querySelector('[aria-hidden="true"]') as HTMLElement
    expect(dot).not.toBeNull()                                     // Punkt vorhanden
    expect(badge.style.color).toContain('--status-ok')            // Token, kein Hex
    expect(dot.style.backgroundColor).toContain('--status-ok')

    await act(async () => { root.unmount() })
    container.remove()
  })
})
