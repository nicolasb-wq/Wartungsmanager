// ADR-0051 (④a): Techniker-Übersicht-Mock (Demo-/Mock-Modus). Zwei plausible Techniker
// mit unterschiedlicher Auslastung, zugeordneten Kunden und vergangenen/kommenden Terminen.
// Die echte Aggregation (TechnicianWorkload.Compute) + Org-Scope stecken im Backend.
import type { TechnicianAppointment, TechniciansApi, TechnicianOverview } from './types'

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

export function createMockTechnicians(): TechniciansApi {
  const list: TechnicianOverview[] = [
    {
      id: 'tech-1', name: 'Jan Bauer',
      upcomingCount: 3, next7Count: 2, openCount: 5,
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
      upcomingCount: 1, next7Count: 1, openCount: 2,
      customers: ['Kanzlei Vogt'],
      upcoming: [appt(2, 'Kanzlei Vogt', 'Klimagerät Serverraum', 'Norderstedt', 'scheduled')],
      recentPast: [appt(-4, 'Kanzlei Vogt', 'Klimagerät Serverraum', 'Norderstedt', 'completed')],
    },
  ]
  return { async overview() { return list } }
}
