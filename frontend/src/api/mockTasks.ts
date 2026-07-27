// Mock mit denselben Regeln wie das Backend (BulkScheduler/Zustandsmaschine):
// Zuweisung nur für due/postponed/scheduled — sonst Teilfehler im Report.
import type {
  BulkItemOutcome, BulkScheduleOutcome,
  MaintenanceTask, ScheduleConflict, TasksApi, Technician,
} from './types'
import { statusLabel, type TaskStatus } from '../lib/ampel'

const ASSIGNABLE: TaskStatus[] = ['due', 'postponed', 'scheduled']
// Belegt den Techniker-Kalender (= BulkScheduler.BookedStatuses im Backend):
// nur diese Stati mit gesetztem Slot zählen als Konfliktbestand.
const BOOKED: TaskStatus[] = ['scheduled', 'confirmed', 'in_progress']

export interface TasksApiWithGlue extends TasksApi {
  _setStatus(taskId: string, status: TaskStatus): void
  _info(taskId: string): { assetLabel: string; customerName: string } | undefined
}

export function createMockTasks(seedTasks?: MaintenanceTask[]): TasksApiWithGlue {
  const technicians: Technician[] = [
    { id: 't-meyer', name: 'K. Meyer' },
    { id: 't-yildiz', name: 'A. Yıldız' },
  ]
  const tasks: MaintenanceTask[] = seedTasks ?? defaultSeed()

  // Halboffene Überlappung [start,ende) — identisch zu ScheduleConflicts.Overlaps.
  const overlaps = (aS: number, aE: number, bS: number, bE: number) => aS < bE && bS < aE

  return {
    /** Mock-interne Brücke für den Protokoll-Mock (Backend macht das transaktional). */
    _setStatus(taskId: string, status: TaskStatus) {
      const t = tasks.find((x) => x.id === taskId)
      if (t) t.status = status
    },
    _info(taskId: string) {
      const t = tasks.find((x) => x.id === taskId)
      return t ? { assetLabel: t.assetLabel, customerName: t.customerName } : undefined
    },
    async list() { return [...tasks] },
    async technicians() { return technicians },
    async bulkAssign(taskIds, technicianId): Promise<BulkItemOutcome[]> {
      return taskIds.map((id) => {
        const t = tasks.find((x) => x.id === id)
        if (!t) return { taskId: id, success: false, error: 'Aufgabe nicht gefunden.' }
        if (!ASSIGNABLE.includes(t.status))
          return { taskId: id, success: false,
            error: `Status „${statusLabel[t.status]}" erlaubt keine Zuweisung.` }
        t.technicianId = technicianId
        if (t.status === 'due' || t.status === 'postponed') t.status = 'scheduled'
        return { taskId: id, success: true, error: null }
      })
    },
    // Spiegelt BulkScheduler.Apply + das physische DB-Netz (Migration 017): dedup
    // im Batch, Ende>Beginn, Status-Prüfung, Konflikt gegen Bestand UND bereits
    // terminierte Positionen des Batches. Konflikte BLOCKIEREN hart — ein Override
    // gibt es bewusst nicht, weil die DB überlappende Techniker-Slots ohnehin
    // ablehnt. Nur Erfolge belegen den Slot für Folge-Positionen.
    async bulkSchedule(items): Promise<BulkScheduleOutcome[]> {
      // Bestand: fest gebuchte Slots aller Aufgaben (auch die nicht im Batch sind).
      const effective = tasks
        .filter((t) => t.technicianId && t.scheduledStart && t.scheduledEnd
          && BOOKED.includes(t.status))
        .map((t) => ({ taskId: t.id, technicianId: t.technicianId!,
          start: Date.parse(t.scheduledStart!), end: Date.parse(t.scheduledEnd!) }))
      const seen = new Set<string>()
      const outcomes: BulkScheduleOutcome[] = []

      for (const it of items) {
        const fail = (error: string): BulkScheduleOutcome =>
          ({ taskId: it.taskId, success: false, error, conflicts: [] })
        if (seen.has(it.taskId)) { outcomes.push(fail('Aufgabe ist doppelt im Batch enthalten.')); continue }
        seen.add(it.taskId)
        const start = Date.parse(it.start), end = Date.parse(it.end)
        if (!(end > start)) { outcomes.push(fail('Terminende muss nach dem Beginn liegen.')); continue }
        const t = tasks.find((x) => x.id === it.taskId)
        if (!t) { outcomes.push(fail('Aufgabe nicht gefunden.')); continue }
        // Umterminierung einer bereits terminierten Aufgabe ist ein Attribut-Update,
        // kein Statusübergang (Review-Befund). Sonst nur due/postponed → scheduled.
        if (t.status !== 'scheduled' && !ASSIGNABLE.includes(t.status)) {
          outcomes.push(fail(`Status „${statusLabel[t.status]}" erlaubt keine Terminierung.`)); continue
        }
        // Konflikt: derselbe Techniker, andere Aufgabe, überlappender Slot.
        const conflicts: ScheduleConflict[] = effective
          .filter((s) => s.technicianId === it.technicianId && s.taskId !== it.taskId
            && overlaps(start, end, s.start, s.end))
          .map((s) => ({ existingTaskId: s.taskId,
            overlapStart: new Date(Math.max(start, s.start)).toISOString(),
            overlapEnd: new Date(Math.min(end, s.end)).toISOString() }))
        if (conflicts.length > 0) {
          outcomes.push({ taskId: it.taskId, success: false,
            error: 'Terminkonflikt beim Techniker.', conflicts })
          continue
        }
        effective.push({ taskId: it.taskId, technicianId: it.technicianId, start, end })
        t.status = 'scheduled'
        t.technicianId = it.technicianId
        t.scheduledStart = it.start
        t.scheduledEnd = it.end
        outcomes.push({ taskId: it.taskId, success: true, error: null, conflicts })
      }
      return outcomes
    },
    // Umterminieren per Klick (ADR-0026): identische Regeln wie bulkSchedule, nur
    // genau EINE Position ⇒ genau EIN Outcome. Techniker-Wechsel ist erlaubt.
    async revokeRescheduleLink(): Promise<void> { /* Mock: nichts zu widerrufen */ },
    async reschedule(item): Promise<BulkScheduleOutcome> {
      const [outcome] = await this.bulkSchedule([item])
      return outcome
    },
  }
}

function defaultSeed(): MaintenanceTask[] {
  const mk = (asset: string, kunde: string, plz: string, ort: string,
    status: TaskStatus, monat: string, tech: string | null = null,
    slot: [string, string] | null = null): MaintenanceTask => ({
    id: crypto.randomUUID(), assetLabel: asset, customerName: kunde,
    postalCode: plz, city: ort, status,
    dueFrom: `${monat}-01`,
    dueUntil: `${monat}-${lastDay(monat)}`,
    technicianId: tech,
    scheduledStart: slot?.[0] ?? null,
    scheduledEnd: slot?.[1] ?? null,
  })
  return [
    mk('Gastherme Keller', 'Bäckerei Petersen', '20095', 'Hamburg', 'due', '2026-07'),
    mk('Enthärtungsanlage', 'Dr. Krüger Zahnarztpraxis', '20144', 'Hamburg', 'due', '2026-07'),
    mk('WP Luft/Wasser', 'Familie Yilmaz', '21073', 'Hamburg', 'due', '2026-06'),        // überfällig
    mk('Hebeanlage', 'WEG Elbchaussee 12', '22763', 'Hamburg', 'scheduled', '2026-07', 't-meyer',
      ['2026-07-20T08:00:00Z', '2026-07-20T10:00:00Z']),
    mk('Lüftungsanlage', 'Kita Sonnenblume', '22111', 'Hamburg', 'confirmed', '2026-07', 't-yildiz',
      ['2026-07-21T09:00:00Z', '2026-07-21T11:00:00Z']),
    mk('Gastherme DG', 'Familie Öztürk', '21029', 'Hamburg', 'due', '2026-08'),
    mk('Ölkessel', 'Gasthof Alte Mühle', '21335', 'Lüneburg', 'due', '2026-08'),
    mk('Solarthermie', 'Pension Seeblick', '23570', 'Lübeck', 'completed', '2026-06'),
    mk('Klimasplitgerät', 'Autohaus Brandt', '21337', 'Lüneburg', 'postponed', '2026-09'),
  ]
}

function lastDay(yyyyMm: string): string {
  const [y, m] = yyyyMm.split('-').map(Number)
  return String(new Date(y, m, 0).getDate()).padStart(2, '0')
}
