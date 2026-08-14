// @vitest-environment node
import { describe, expect, it } from 'vitest'
import type { ContractStatus } from '../../api/types'
import {
  CONTRACT_STATUS_LABEL, CONTRACT_STATUS_TONE, INTERVAL_LABEL, termLabel,
} from '../contracts'

describe('termLabel (Spiegel von ContractMath.TermLabel)', () => {
  it('reine Jahre — Singular/Plural', () => {
    expect(termLabel(12)).toBe('1 Jahr')
    expect(termLabel(24)).toBe('2 Jahre')
  })
  it('reine Monate — Singular/Plural', () => {
    expect(termLabel(1)).toBe('1 Monat')
    expect(termLabel(6)).toBe('6 Monate')
    expect(termLabel(11)).toBe('11 Monate')
  })
  it('Jahre + Monate kombiniert', () => {
    expect(termLabel(13)).toBe('1 Jahr 1 Monat')
    expect(termLabel(30)).toBe('2 Jahre 6 Monate')
  })
  it('null Monate ⇒ „0 Monate" (kein leerer String)', () => {
    expect(termLabel(0)).toBe('0 Monate')
  })
})

describe('Vertrags-Anzeigetabellen', () => {
  const STATES: ContractStatus[] = ['draft', 'active', 'cancelled', 'expired']

  it('jeder Vertragsstatus hat Label und Ton', () => {
    for (const s of STATES) {
      expect(CONTRACT_STATUS_LABEL[s], `Label fehlt für ${s}`).toBeTruthy()
      expect(CONTRACT_STATUS_TONE[s], `Ton fehlt für ${s}`).toBeTruthy()
    }
  })

  it('aktiver Vertrag trägt den ok-Ton, gekündigter den over-Ton', () => {
    expect(CONTRACT_STATUS_TONE.active).toBe('ok')
    expect(CONTRACT_STATUS_TONE.cancelled).toBe('over')
  })

  it('jedes Abrechnungsintervall hat ein Label', () => {
    expect(INTERVAL_LABEL.monthly).toBeTruthy()
    expect(INTERVAL_LABEL.quarterly).toBeTruthy()
    expect(INTERVAL_LABEL.yearly).toBeTruthy()
  })
})
