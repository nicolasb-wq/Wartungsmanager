// Mahnwesen (ADR-0070) — Mahnstufen-Logik + Standardtexte für die Frontend-Seite. Spiegelt
// bewusst die Backend-Klasse Dunning (Wm.Domain.Sales) 1:1, damit Vorschau (nächste Stufe,
// Gebühr, Gesamtforderung) und tatsächlicher Versand dieselbe Mathematik ergeben. Das Backend
// bleibt die maßgebliche Quelle — hier nur die Anzeige/Vorbelegung.
import { formatCents } from './money'
import { localDay } from './plan'

/** Höchste Mahnstufe (2. Mahnung). */
export const MAX_DUNNING_LEVEL = 3

/** Nächste Stufe bei einem Mahn-Klick (gedeckelt bei der 2. Mahnung). */
export function nextDunningLevel(current: number): number {
  return Math.min(Math.max(current, 0) + 1, MAX_DUNNING_LEVEL)
}

/** Fällige Mahngebühr (Cent) auf einer Stufe: gebührenfrei bis Stufe 1, danach je Stufe eine
 * Gebühr (Stufe 2 → 1×, Stufe 3 → 2×). */
export function dunningFeeCents(level: number, perLevelFeeCents: number): number {
  return Math.max(0, level - 1) * Math.max(0, perLevelFeeCents)
}

/** Bezeichnung der Mahnstufe. */
export function dunningStageLabel(level: number): string {
  switch (level) {
    case 1: return 'Zahlungserinnerung'
    case 2: return '1. Mahnung'
    case 3: return '2. Mahnung'
    default: return '—'
  }
}

/** Überfällig = gestellt und Fälligkeitsdatum liegt vor heute (Datum ohne Uhrzeit). */
export function isOverdue(status: string, dueOn: string | null, today = new Date()): boolean {
  if (status !== 'issued' || !dueOn) return false
  // FE-2 (v2, V2-3-Familie): lokaler (Berliner) Kalendertag, NICHT der UTC-Tag. Sonst gilt eine
  // gestern fällige Rechnung im Fenster 00:00–02:00 Ortszeit fälschlich als nicht überfällig —
  // und der „Mahnen"-Knopf verschwindet.
  const heute = localDay(today)
  return dueOn < heute
}

function formatDate(iso: string | null): string {
  return iso ? new Date(iso).toLocaleDateString('de-DE') : '—'
}

/** Standard-Betreff + -Text einer Mahnung (vor dem Senden bearbeitbar). Stufe bestimmt Ton und
 * Bezeichnung; Beträge (Rechnungsbetrag, Mahngebühr, Gesamt) werden eingesetzt. */
export function defaultReminderEmail(input: {
  orgName: string
  number: number | null
  level: number
  grossCents: number
  feeCents: number
  /** Bereits gezahlte Summe (Cent). Z2-6: wird sichtbar abgezogen; die Forderung ist der OFFENE
   * Rest (Rechnung + Gebühr − gezahlt), nie der volle Bruttobetrag. */
  paidCents: number
  dueOn: string | null
}): { subject: string; body: string } {
  const stage = dunningStageLabel(input.level)
  const bez = input.number === null ? '(Entwurf)' : `Nr. ${input.number}`
  const gruss = `Mit freundlichen Grüßen${input.orgName ? '\n' + input.orgName : ''}`

  const anrede = input.level >= 2
    ? `leider konnten wir für unsere Rechnung ${bez} bis heute keinen Zahlungseingang feststellen.`
    : `sicher ist es Ihrer Aufmerksamkeit entgangen — unsere Rechnung ${bez} ist noch offen.`

  const gebuehrZeile = input.feeCents > 0
    ? `\nMahngebühr: ${formatCents(input.feeCents)}`
    : ''

  // Z2-6: Teilzahlung sichtbar abziehen; gemahnt wird der OFFENE Rest (Rechnung + Gebühr − gezahlt),
  // nie der volle Bruttobetrag. Eine Wahrheit — hier zentral gerechnet, spiegelt ReminderText.Build.
  const gezahltZeile = input.paidCents > 0
    ? `\nBereits gezahlt: −${formatCents(input.paidCents)}`
    : ''
  const totalCents = Math.max(0, input.grossCents + input.feeCents - input.paidCents)

  const bitte = input.level >= 2
    ? `Wir bitten Sie, den offenen Gesamtbetrag umgehend zu begleichen.`
    : `Wir bitten Sie, den offenen Betrag zeitnah zu begleichen.`

  return {
    subject: `${stage}: Rechnung ${bez}${input.orgName ? ' von ' + input.orgName : ''}`,
    body: `Sehr geehrte Damen und Herren,\n\n`
      + `${anrede}\n\n`
      + `Rechnungsbetrag: ${formatCents(input.grossCents)}`
      + `${input.dueOn ? ` (fällig am ${formatDate(input.dueOn)})` : ''}`
      + `${gebuehrZeile}`
      + `${gezahltZeile}\n`
      + `Zu zahlender Gesamtbetrag: ${formatCents(totalCents)}\n\n`
      + `${bitte} Die Rechnung finden Sie zur Erinnerung im Anhang.\n`
      + `Sollte sich Ihre Zahlung mit dieser Nachricht überschnitten haben, betrachten Sie sie bitte als gegenstandslos.\n\n`
      + gruss,
  }
}
