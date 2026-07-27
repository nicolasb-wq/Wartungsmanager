import { describe, expect, it } from 'vitest'
import type { MaintenanceTask } from '../../api/types'
import {
  berlinDay, bookedMinutes, durationMinutes, formatHours, localDay, localTime, shiftDay, slotIso,
  termineFor, utilizationPct, weekDays, weekStart, weekdayLabel, type Termin,
} from '../plan'
import type { TaskStatus } from '../ampel'

// Slots über lokale Date-Konstruktion → toISOString: rundet in JEDER Zeitzone
// stabil zurück (localDay/localTime lesen lokal, der Test bleibt TZ-unabhängig).
const iso = (y: number, mo: number, d: number, h: number, mi: number) =>
  new Date(y, mo - 1, d, h, mi).toISOString()

const mk = (status: TaskStatus, tech: string | null,
  start: string | null = null, end: string | null = null): MaintenanceTask => ({
  id: crypto.randomUUID(), assetLabel: 'Anlage', customerName: 'K', postalCode: '20095',
  city: 'HH', status, dueFrom: '2026-07-01', dueUntil: '2026-07-31',
  technicianId: tech, scheduledStart: start, scheduledEnd: end,
})

describe('plan: localDay / shiftDay / localTime', () => {
  it('localDay liest den lokalen Kalendertag (Round-Trip stabil)', () => {
    expect(localDay(new Date(iso(2026, 7, 20, 9, 0)))).toBe('2026-07-20')
  })
  it('shiftDay überschreitet Monats-/Jahresgrenzen korrekt', () => {
    expect(shiftDay('2026-07-20', 1)).toBe('2026-07-21')
    expect(shiftDay('2026-07-01', -1)).toBe('2026-06-30')
    expect(shiftDay('2026-12-31', 1)).toBe('2027-01-01')
  })
  it('localTime formatiert HH:MM lokal', () => {
    expect(localTime(new Date(iso(2026, 7, 20, 8, 5)))).toBe('08:05')
  })
})

describe('plan: Woche (Mo-basiert)', () => {
  // 2026-07-20 ist ein Montag.
  it('weekStart liefert den Montag der Woche', () => {
    expect(weekStart('2026-07-20')).toBe('2026-07-20')      // Mo selbst
    expect(weekStart('2026-07-22')).toBe('2026-07-20')      // Mi → Mo
    expect(weekStart('2026-07-26')).toBe('2026-07-20')      // So → Mo derselben Woche
  })
  it('weekStart überschreitet die Monatsgrenze', () => {
    expect(weekStart('2026-08-01')).toBe('2026-07-27')      // Sa 01.08. → Mo 27.07.
  })
  it('weekDays sind 7 Tage Mo–So', () => {
    const w = weekDays('2026-07-22')
    expect(w).toHaveLength(7)
    expect(w[0]).toBe('2026-07-20')
    expect(w[6]).toBe('2026-07-26')
  })
  it('weekdayLabel kürzt korrekt ab', () => {
    expect(weekdayLabel('2026-07-20')).toBe('Mo')
    expect(weekdayLabel('2026-07-26')).toBe('So')
  })
})

describe('plan: termineFor (Tagesagenda eines Technikers)', () => {
  const day = '2026-07-20'
  it('gruppiert nach Techniker + Tag und sortiert nach Startzeit', () => {
    const spaet = mk('scheduled', 't-meyer', iso(2026, 7, 20, 11, 0), iso(2026, 7, 20, 12, 0))
    const frueh = mk('scheduled', 't-meyer', iso(2026, 7, 20, 8, 0), iso(2026, 7, 20, 9, 0))
    const list = termineFor([spaet, frueh], 't-meyer', day)
    expect(list.map((t) => t.task.id)).toEqual([frueh.id, spaet.id])   // früh vor spät
  })
  it('blendet anderen Techniker, anderen Tag, storniert und slotlose aus', () => {
    const tasks = [
      mk('scheduled', 't-yildiz', iso(2026, 7, 20, 8, 0), iso(2026, 7, 20, 9, 0)), // and. Techniker
      mk('scheduled', 't-meyer', iso(2026, 7, 21, 8, 0), iso(2026, 7, 21, 9, 0)),  // and. Tag
      mk('cancelled', 't-meyer', iso(2026, 7, 20, 8, 0), iso(2026, 7, 20, 9, 0)),  // storniert
      mk('due', 't-meyer'),                                                        // kein Slot
    ]
    expect(termineFor(tasks, 't-meyer', day)).toHaveLength(0)
  })
  it('zeigt terminierte, bestätigte und laufende Buchungen (auch erledigte am Tag)', () => {
    const tasks = [
      mk('scheduled', 't-meyer', iso(2026, 7, 20, 8, 0), iso(2026, 7, 20, 9, 0)),
      mk('confirmed', 't-meyer', iso(2026, 7, 20, 9, 0), iso(2026, 7, 20, 10, 0)),
      mk('completed', 't-meyer', iso(2026, 7, 20, 10, 0), iso(2026, 7, 20, 11, 0)),
    ]
    expect(termineFor(tasks, 't-meyer', day)).toHaveLength(3)
  })
})

describe('plan: slotIso / durationMinutes', () => {
  it('legt lückenlose Anschluss-Slots (back-to-back, halboffen)', () => {
    const a = slotIso('2026-07-20', '08:00', 0, 60)
    const b = slotIso('2026-07-20', '08:00', 60, 60)
    expect(a.end).toBe(b.start)                    // 09:00 == 09:00 → kein Overlap
    expect(new Date(a.start).getTime()).toBeLessThan(new Date(a.end).getTime())
  })
  it('durationMinutes misst die Termindauer', () => {
    const t: Termin = {
      task: mk('scheduled', 't-meyer'),
      start: new Date(iso(2026, 7, 20, 8, 0)), end: new Date(iso(2026, 7, 20, 9, 30)),
    }
    expect(durationMinutes(t)).toBe(90)
  })
})

describe('plan: Auslastung', () => {
  const termin = (h: number, dauerMin: number): Termin => ({
    task: mk('scheduled', 't-meyer'),
    start: new Date(iso(2026, 7, 20, h, 0)),
    end: new Date(new Date(iso(2026, 7, 20, h, 0)).getTime() + dauerMin * 60000),
  })
  it('bookedMinutes summiert die Termindauern', () => {
    expect(bookedMinutes([termin(8, 60), termin(9, 90)])).toBe(150)
    expect(bookedMinutes([])).toBe(0)
  })
  it('formatHours schreibt H:MM h', () => {
    expect(formatHours(0)).toBe('0:00 h')
    expect(formatHours(90)).toBe('1:30 h')
    expect(formatHours(480)).toBe('8:00 h')
  })
  it('utilizationPct bezieht sich auf den 8-h-Richttag (Überbuchung > 100)', () => {
    expect(utilizationPct(240)).toBe(50)
    expect(utilizationPct(480)).toBe(100)
    expect(utilizationPct(600)).toBe(125)
  })

  it('berlinDay pinnt den Kalendertag auf Europe/Berlin (nicht Gerätezeit/UTC)', () => {
    // 2026-06-15 21:30 UTC = 15.06. 23:30 Berlin (Sommerzeit +02:00) ⇒ noch der 15.
    expect(berlinDay(new Date('2026-06-15T21:30:00Z'))).toBe('2026-06-15')
    // 2026-06-15 22:30 UTC = 16.06. 00:30 Berlin ⇒ schon der 16. (UTC läge noch beim 15.).
    expect(berlinDay(new Date('2026-06-15T22:30:00Z'))).toBe('2026-06-16')
    // Winter (+01:00): 2026-01-15 23:30 UTC = 16.01. 00:30 Berlin ⇒ der 16.
    expect(berlinDay(new Date('2026-01-15T23:30:00Z'))).toBe('2026-01-16')
  })
})
