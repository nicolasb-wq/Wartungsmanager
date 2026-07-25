// ADR-0051/0052 (④a/④b): Techniker-Übersicht + Nachrichten-Mock (Demo-/Mock-Modus).
// Zwei Techniker mit Auslastung/Terminen + ein in-memory Nachrichten-Verlauf je Techniker
// (beide Richtungen, Lese-Quittung, ungelesen-Zähler). Die echte Aggregation, RLS und
// Persistenz stecken im Backend.
import type { TechnicianAppointment, TechniciansApi, TechnicianMessage, TechnicianOverview } from './types'

const iso = (daysFromNow: number, hour = 8) => {
  const d = new Date()
  d.setDate(d.getDate() + daysFromNow)
  d.setHours(hour, 0, 0, 0)
  return d.toISOString()
}

const appt = (
  daysFromNow: number, customerName: string, assetLabel: string, city: string,
  status: TechnicianAppointment['status'],
): TechnicianAppointment => ({
  taskId: `t-${customerName}-${daysFromNow}`, start: iso(daysFromNow), customerName, assetLabel, city, status,
})

// „Ich" im Mock = der erste Techniker (die Techniker-Seite /me/messages nutzt seinen Verlauf).
const ME = 'tech-1'

export function createMockTechnicians(): TechniciansApi {
  const overviews: TechnicianOverview[] = [
    {
      id: 'tech-1', name: 'Jan Bauer',
      upcomingCount: 3, next7Count: 2, openCount: 5, unreadCount: 0, capacityPerWeek: 15,
      customers: ['Bäckerei Krause', 'Familie Meier', 'Hausverwaltung Nord'],
      upcoming: [
        appt(1, 'Familie Meier', 'Gastherme Keller', 'Hamburg', 'scheduled'),
        appt(3, 'Bäckerei Krause', 'Lüftung Backstube', 'Hamburg', 'confirmed'),
        appt(9, 'Hausverwaltung Nord', 'Heizzentrale', 'Hamburg', 'scheduled'),
      ],
      recentPast: [
        appt(-2, 'Familie Meier', 'Gastherme Keller', 'Hamburg', 'completed'),
        appt(-6, 'Bäckerei Krause', 'Lüftung Backstube', 'Hamburg', 'completed'),
      ],
    },
    {
      id: 'tech-2', name: 'Petra Schulz',
      upcomingCount: 1, next7Count: 1, openCount: 2, unreadCount: 0, capacityPerWeek: 12,
      customers: ['Kanzlei Vogt'],
      upcoming: [appt(2, 'Kanzlei Vogt', 'Klimagerät Serverraum', 'Norderstedt', 'scheduled')],
      recentPast: [appt(-4, 'Kanzlei Vogt', 'Klimagerät Serverraum', 'Norderstedt', 'completed')],
    },
  ]

  // Verlauf je Techniker (in-memory). Startzustand: eine Büro-Nachricht an Jan Bauer und
  // eine (ungelesene) Antwort von ihm — so sind beide „ungelesen"-Badges in der Demo aktiv.
  let seq = 1
  const threads: Record<string, TechnicianMessage[]> = {
    'tech-1': [
      {
        id: `m-${seq++}`, technicianId: 'tech-1', fromTechnician: false, senderName: 'Sabine Büro',
        body: 'Bei Familie Meier bitte die Rechnung mitnehmen.', relatedTaskId: 't-Familie Meier-1',
        relatedTaskLabel: 'Gastherme Keller — Familie Meier', createdAt: iso(-1, 9), read: false,
      },
      {
        id: `m-${seq++}`, technicianId: 'tech-1', fromTechnician: true, senderName: 'Jan Bauer',
        body: 'Alles klar, ist notiert.', relatedTaskId: null, relatedTaskLabel: null,
        createdAt: iso(-1, 12), read: false,
      },
    ],
    'tech-2': [],
  }
  const sync = (techId: string) => {
    const o = overviews.find((x) => x.id === techId)
    if (o) o.unreadCount = (threads[techId] ?? []).filter((m) => m.fromTechnician && !m.read).length
  }
  Object.keys(threads).forEach(sync)   // Startzustand der Badges ableiten

  return {
    async overview() { return overviews },
    async thread(technicianId) {
      const t = threads[technicianId] ?? (threads[technicianId] = [])
      t.forEach((m) => { if (m.fromTechnician) m.read = true })   // Büro quittiert Techniker-Nachrichten
      sync(technicianId)
      return t
    },
    async send(technicianId, body, relatedTaskId) {
      const t = threads[technicianId] ?? (threads[technicianId] = [])
      const msg: TechnicianMessage = {
        id: `m-${seq++}`, technicianId, fromTechnician: false, senderName: 'Sabine Büro',
        body, relatedTaskId: relatedTaskId ?? null,
        relatedTaskLabel: relatedTaskId
          ? overviews.flatMap((o) => o.upcoming).find((a) => a.taskId === relatedTaskId)?.assetLabel ?? null
          : null,
        createdAt: new Date().toISOString(), read: false,
      }
      t.push(msg); sync(technicianId)
      return msg
    },
    async myThread() {
      const t = threads[ME] ?? (threads[ME] = [])
      t.forEach((m) => { if (!m.fromTechnician) m.read = true })   // Techniker quittiert Büro-Nachrichten
      return t
    },
    async reply(body) {
      const t = threads[ME] ?? (threads[ME] = [])
      const msg: TechnicianMessage = {
        id: `m-${seq++}`, technicianId: ME, fromTechnician: true, senderName: 'Jan Bauer',
        body, relatedTaskId: null, relatedTaskLabel: null, createdAt: new Date().toISOString(), read: false,
      }
      t.push(msg); sync(ME)
      return msg
    },
    async myUnreadCount() {
      return (threads[ME] ?? []).filter((m) => !m.fromTechnician && !m.read).length
    },
  }
}
