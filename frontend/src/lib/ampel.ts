// Ampel-Semantik (PRD Abschnitt 6) als pure, testbare Funktion —
// dieselben Regeln wie WeeklyDigest im Backend (dort dokumentiert).
export type TaskStatus =
  | 'due' | 'scheduled' | 'confirmed' | 'in_progress'
  | 'completed' | 'postponed' | 'failed' | 'cancelled'

export type Ampel = 'ok' | 'warn' | 'overdue'

const CLOSED: TaskStatus[] = ['completed', 'cancelled', 'failed']

export function ampelFor(
  status: TaskStatus, dueUntilIso: string, dueFromIso: string, todayIso: string,
): Ampel {
  if (CLOSED.includes(status)) return 'ok'
  if (dueUntilIso < todayIso) return 'overdue'          // Fenster komplett vorbei
  if (status === 'due' && dueFromIso.slice(0, 7) === todayIso.slice(0, 7)) return 'warn'
  return 'ok'
}

export const ampelClass: Record<Ampel, string> = {
  ok: 'text-(--color-ok)',
  warn: 'text-(--color-warn)',
  overdue: 'text-(--color-overdue)',
}

export const statusLabel: Record<TaskStatus, string> = {
  due: 'Fällig', scheduled: 'Terminiert', confirmed: 'Bestätigt',
  in_progress: 'In Arbeit', completed: 'Erledigt', postponed: 'Verschoben',
  failed: 'Fehlgeschlagen', cancelled: 'Storniert',
}
