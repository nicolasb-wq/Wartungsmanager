// AP 7.4: Erlaubte Mangel-Statusübergänge — 1:1-Spiegel der Backend-
// DefectStateMachine (Wm.Domain/Maintenance/DefectStateMachine.cs):
//   open → quoted | dismissed
//   quoted → done | dismissed | open
//   done, dismissed: terminal
// Review-Befund: Mock + UI erlaubten zuvor JEDEN Übergang (z. B. open→done
// unter Umgehung von quoted, oder Reaktivierung aus done) — gegen das echte
// Backend hätte das 409-Fehler produziert, die im Mock nie sichtbar wurden.
import type { DefectStatus } from '../api/types'

export const DEFECT_TRANSITIONS: Record<DefectStatus, DefectStatus[]> = {
  open: ['quoted', 'dismissed'],
  quoted: ['done', 'dismissed', 'open'],
  done: [],
  dismissed: [],
}

export function canDefectTransition(from: DefectStatus, to: DefectStatus): boolean {
  return DEFECT_TRANSITIONS[from]?.includes(to) ?? false
}
