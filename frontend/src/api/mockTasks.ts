// Mock mit denselben Regeln wie das Backend (BulkScheduler/Zustandsmaschine):
// Zuweisung nur für due/postponed/scheduled — sonst Teilfehler im Report.
import type { BulkItemOutcome, MaintenanceTask, TasksApi, Technician } from './types'
import { statusLabel, type TaskStatus } from '../lib/ampel'

const ASSIGNABLE: TaskStatus[] = ['due', 'postponed', 'scheduled']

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
  }
}

function defaultSeed(): MaintenanceTask[] {
  const mk = (asset: string, kunde: string, plz: string, ort: string,
    status: TaskStatus, monat: string, tech: string | null = null): MaintenanceTask => ({
    id: crypto.randomUUID(), assetLabel: asset, customerName: kunde,
    postalCode: plz, city: ort, status,
    dueFrom: `${monat}-01`,
    dueUntil: `${monat}-${lastDay(monat)}`,
    technicianId: tech,
  })
  return [
    mk('Gastherme Keller', 'Bäckerei Petersen', '20095', 'Hamburg', 'due', '2026-07'),
    mk('Enthärtungsanlage', 'Dr. Krüger Zahnarztpraxis', '20144', 'Hamburg', 'due', '2026-07'),
    mk('WP Luft/Wasser', 'Familie Yilmaz', '21073', 'Hamburg', 'due', '2026-06'),        // überfällig
    mk('Hebeanlage', 'WEG Elbchaussee 12', '22763', 'Hamburg', 'scheduled', '2026-07', 't-meyer'),
    mk('Lüftungsanlage', 'Kita Sonnenblume', '22111', 'Hamburg', 'confirmed', '2026-07', 't-yildiz'),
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
