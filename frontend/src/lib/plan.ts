// Tagesplan-Logik als pure, testbare Funktionen — dieselbe Slot-Konvention wie
// das Backend (halboffen [Start,Ende), Techniker-gebunden). Wird von der Plan-
// Seite (Tagesansicht) und von „Aufgaben" (Batch-Terminierung) geteilt, damit
// die Zeit-Arithmetik an genau einer Stelle lebt.
import type { MaintenanceTask } from '../api/types'

/** Lokaler Kalendertag eines Zeitpunkts als YYYY-MM-DD (nicht UTC — der Techniker
 *  denkt in seiner Ortszeit; ein 23:00-UTC-Termin kann lokal schon „morgen" sein). */
export function localDay(d: Date): string {
  const y = d.getFullYear()
  const m = String(d.getMonth() + 1).padStart(2, '0')
  const day = String(d.getDate()).padStart(2, '0')
  return `${y}-${m}-${day}`
}

/** Kalendertag (YYYY-MM-DD) FEST in Europe/Berlin — für PERSISTIERTE Geschäftstage,
 *  die unabhängig von der Geräte-Zeitzone stimmen müssen (z. B. das Abschlussdatum
 *  eines Protokolls, das die Basis der Folge-Fälligkeit bildet). Anders als
 *  `localDay` (bewusst Gerätezeit für die Techniker-Tagesansicht) pinnt dies auf
 *  Berlin — ein Gerät mit abweichender Zeitzone schriebe sonst den falschen Tag. */
export function berlinDay(d: Date = new Date()): string {
  // en-CA liefert YYYY-MM-DD; timeZone erzwingt Berlin statt Gerätezeit.
  return new Intl.DateTimeFormat('en-CA', {
    timeZone: 'Europe/Berlin', year: 'numeric', month: '2-digit', day: '2-digit',
  }).format(d)
}

/** Verschiebt einen YYYY-MM-DD-Tag um n Tage (für den Vor/Zurück-Stepper). */
export function shiftDay(dayIso: string, delta: number): string {
  const [y, m, d] = dayIso.split('-').map(Number)
  return localDay(new Date(y, m - 1, d + delta))
}

const WOCHENTAGE = ['Mo', 'Di', 'Mi', 'Do', 'Fr', 'Sa', 'So'] as const

/** Montag der Woche, in der dayIso liegt (Wochenstart Mo, deutscher Standard). */
export function weekStart(dayIso: string): string {
  const [y, m, d] = dayIso.split('-').map(Number)
  const offset = (new Date(y, m - 1, d).getDay() + 6) % 7   // Mo=0 … So=6
  return shiftDay(dayIso, -offset)
}

/** Die 7 Tage (Mo–So) der Woche um dayIso als YYYY-MM-DD. */
export function weekDays(dayIso: string): string[] {
  const start = weekStart(dayIso)
  return Array.from({ length: 7 }, (_, i) => shiftDay(start, i))
}

/** Kurzes Wochentagskürzel (Mo…So) eines YYYY-MM-DD-Tages. */
export function weekdayLabel(dayIso: string): string {
  const [y, m, d] = dayIso.split('-').map(Number)
  return WOCHENTAGE[(new Date(y, m - 1, d).getDay() + 6) % 7]
}

export interface Termin {
  task: MaintenanceTask
  start: Date
  end: Date
}

/** Die Termine EINES Technikers an EINEM lokalen Tag, nach Startzeit sortiert.
 *  Stornierte Buchungen zählen nicht (kein realer Slot, auch nicht im DB-Netz). */
export function termineFor(
  tasks: MaintenanceTask[], technicianId: string, dayIso: string,
): Termin[] {
  return tasks
    .filter((t) => t.technicianId === technicianId
      && t.scheduledStart != null && t.scheduledEnd != null
      && t.status !== 'cancelled'
      && localDay(new Date(t.scheduledStart)) === dayIso)
    .map((t) => ({ task: t, start: new Date(t.scheduledStart!), end: new Date(t.scheduledEnd!) }))
    .sort((a, b) => a.start.getTime() - b.start.getTime())
}

/** Baut aus Datum + Startzeit (Lokalzeit) + Versatz + Dauer einen halboffenen
 *  Slot als ISO-Zeitstempel (UTC) — Backend DateTimeOffset / ICS sind UTC-fest. */
export function slotIso(dateStr: string, timeStr: string, offsetMin: number, durMin: number) {
  const base = new Date(`${dateStr}T${timeStr}:00`)
  const start = new Date(base.getTime() + offsetMin * 60000)
  const end = new Date(start.getTime() + durMin * 60000)
  return { start: start.toISOString(), end: end.toISOString() }
}

/** HH:MM in Lokalzeit (für Vorbelegung/Anzeige). */
export function localTime(d: Date): string {
  return `${String(d.getHours()).padStart(2, '0')}:${String(d.getMinutes()).padStart(2, '0')}`
}

/** Dauer eines Termins in Minuten (für die Vorbelegung beim Umterminieren). */
export function durationMinutes(t: Termin): number {
  return Math.round((t.end.getTime() - t.start.getTime()) / 60000)
}

/** 8-Stunden-Richttag als Bezugsgröße für die Auslastungsanzeige. */
export const WORKDAY_MINUTES = 480

/** Summe der belegten Minuten einer Terminliste (Auslastung). */
export function bookedMinutes(termine: Termin[]): number {
  return termine.reduce((s, t) => s + durationMinutes(t), 0)
}

/** Belegte Minuten als „H:MM h" (z. B. 90 → „1:30 h"). */
export function formatHours(min: number): string {
  return `${Math.floor(min / 60)}:${String(min % 60).padStart(2, '0')} h`
}

/** Auslastung in Prozent eines Richttags (kann > 100 sein = Überbuchung). */
export function utilizationPct(min: number, workday = WORKDAY_MINUTES): number {
  return Math.round((min / workday) * 100)
}
