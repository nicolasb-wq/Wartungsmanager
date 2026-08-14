// @vitest-environment node
import { describe, expect, it } from 'vitest'
import type { DefectStatus } from '../../api/types'
import { canDefectTransition, DEFECT_TRANSITIONS } from '../defectTransitions'

// 1:1-Spiegel der Backend-DefectStateMachine:
//   open → quoted | dismissed
//   quoted → done | dismissed | open
//   done, dismissed: terminal
const ALL: DefectStatus[] = ['open', 'quoted', 'done', 'dismissed']

describe('canDefectTransition (Spiegel der Backend-DefectStateMachine)', () => {
  it('erlaubt genau die spezifizierten Übergänge ab open', () => {
    expect(canDefectTransition('open', 'quoted')).toBe(true)
    expect(canDefectTransition('open', 'dismissed')).toBe(true)
    // open→done überspringt quoted — muss verboten sein (Backend gäbe 409).
    expect(canDefectTransition('open', 'done')).toBe(false)
    expect(canDefectTransition('open', 'open')).toBe(false)
  })

  it('erlaubt ab quoted done, dismissed und die Rücknahme nach open', () => {
    expect(canDefectTransition('quoted', 'done')).toBe(true)
    expect(canDefectTransition('quoted', 'dismissed')).toBe(true)
    expect(canDefectTransition('quoted', 'open')).toBe(true)
    expect(canDefectTransition('quoted', 'quoted')).toBe(false)
  })

  it('behandelt done und dismissed als terminal (keine Reaktivierung)', () => {
    for (const to of ALL) {
      expect(canDefectTransition('done', to), `done→${to}`).toBe(false)
      expect(canDefectTransition('dismissed', to), `dismissed→${to}`).toBe(false)
    }
    expect(DEFECT_TRANSITIONS.done).toEqual([])
    expect(DEFECT_TRANSITIONS.dismissed).toEqual([])
  })

  it('kein Selbst-Übergang und kein unbekanntes Ziel', () => {
    for (const from of ALL) {
      expect(canDefectTransition(from, from), `${from}→${from}`).toBe(false)
    }
    // @ts-expect-error absichtlich ungültiges Ziel
    expect(canDefectTransition('open', 'nonsense')).toBe(false)
  })
})
