// @vitest-environment node
import { describe, expect, it } from 'vitest'
import type { UserRole } from '../../api/types'
import { ASSIGNABLE_ROLES, ROLE_LABEL } from '../roles'

// Die 6 Rollen des Konzepts — vollständige Aufzählung, damit ein neu hinzugefügter
// Rollenwert im Typ hier auffällt (Label + ggf. Vergabe müssen mitgezogen werden).
const ALL_ROLES: UserRole[] = [
  'admin', 'office', 'technician', 'geschaeftsfuehrer', 'disponent', 'kunde',
]

describe('ROLE_LABEL', () => {
  it('hat für jede Rolle ein nicht-leeres Label', () => {
    for (const r of ALL_ROLES) {
      expect(ROLE_LABEL[r], `Label fehlt für Rolle ${r}`).toBeTruthy()
    }
  })

  it('vergibt keine doppelten Labels (jede Rolle eindeutig benannt)', () => {
    const labels = ALL_ROLES.map((r) => ROLE_LABEL[r])
    expect(new Set(labels).size).toBe(ALL_ROLES.length)
  })
})

describe('ASSIGNABLE_ROLES (Etappe B: „Kunde" scharfgeschaltet)', () => {
  it('enthält „kunde" — der Kundenportal-Zugang ist vergebbar', () => {
    // Regressions-Riegel: „kunde" war vor Etappe B bewusst ausgeschlossen; das Entfernen
    // würde das Anlegen von Kundenzugängen in der Verwaltung unmöglich machen.
    expect(ASSIGNABLE_ROLES).toContain('kunde')
  })

  it('jede vergebbare Rolle hat ein Label', () => {
    for (const r of ASSIGNABLE_ROLES) {
      expect(ROLE_LABEL[r], `Label fehlt für vergebbare Rolle ${r}`).toBeTruthy()
    }
  })

  it('enthält keine Duplikate', () => {
    expect(new Set(ASSIGNABLE_ROLES).size).toBe(ASSIGNABLE_ROLES.length)
  })

  it('nennt nur echte Rollen des Modells', () => {
    for (const r of ASSIGNABLE_ROLES) {
      expect(ALL_ROLES).toContain(r)
    }
  })
})
