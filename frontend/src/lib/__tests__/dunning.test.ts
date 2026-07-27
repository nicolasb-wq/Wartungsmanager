// Mahnwesen (ADR-0070): Mahnstufen-Logik + Standardtexte (spiegelt die Backend-Klasse Dunning).
import { describe, expect, it } from 'vitest'
import {
  defaultReminderEmail, dunningFeeCents, dunningStageLabel, isOverdue, nextDunningLevel,
} from '../dunning'

describe('nextDunningLevel', () => {
  it('eskaliert Schritt für Schritt und deckelt bei der 2. Mahnung', () => {
    expect(nextDunningLevel(0)).toBe(1)
    expect(nextDunningLevel(1)).toBe(2)
    expect(nextDunningLevel(2)).toBe(3)
    expect(nextDunningLevel(3)).toBe(3)
    expect(nextDunningLevel(-4)).toBe(1)
  })
})

describe('dunningFeeCents', () => {
  it('Zahlungserinnerung frei, danach je Stufe eine Gebühr', () => {
    expect(dunningFeeCents(0, 500)).toBe(0)
    expect(dunningFeeCents(1, 500)).toBe(0)
    expect(dunningFeeCents(2, 500)).toBe(500)
    expect(dunningFeeCents(3, 500)).toBe(1000)
    expect(dunningFeeCents(3, 0)).toBe(0)
    expect(dunningFeeCents(2, -10)).toBe(0)
  })
})

describe('dunningStageLabel', () => {
  it('benennt die Mahnstufen', () => {
    expect(dunningStageLabel(0)).toBe('—')
    expect(dunningStageLabel(1)).toBe('Zahlungserinnerung')
    expect(dunningStageLabel(2)).toBe('1. Mahnung')
    expect(dunningStageLabel(3)).toBe('2. Mahnung')
  })
})

describe('isOverdue', () => {
  const heute = new Date('2026-07-25T10:00:00Z')
  it('gestellt + Fälligkeit vor heute ⇒ überfällig', () => {
    expect(isOverdue('issued', '2026-07-24', heute)).toBe(true)
  })
  it('Fälligkeit heute oder später ⇒ nicht überfällig', () => {
    expect(isOverdue('issued', '2026-07-25', heute)).toBe(false)
    expect(isOverdue('issued', '2026-08-01', heute)).toBe(false)
  })
  it('nur gestellte Rechnungen (nicht Entwurf/bezahlt), Datum nötig', () => {
    expect(isOverdue('draft', '2026-07-01', heute)).toBe(false)
    expect(isOverdue('paid', '2026-07-01', heute)).toBe(false)
    expect(isOverdue('issued', null, heute)).toBe(false)
  })
})

describe('defaultReminderEmail', () => {
  it('setzt Stufe, Beträge und Gesamtforderung in Betreff/Text ein', () => {
    const { subject, body } = defaultReminderEmail({
      orgName: 'Muster GmbH', number: 7, level: 2,
      grossCents: 47600, feeCents: 500, paidCents: 0, dueOn: '2026-07-10',
    })
    expect(subject).toContain('1. Mahnung')
    expect(subject).toContain('Nr. 7')
    expect(body).toContain('476,00')      // Rechnungsbetrag
    expect(body).toContain('5,00')        // Mahngebühr
    expect(body).toContain('481,00')      // Gesamt (ohne Teilzahlung)
    expect(body).toContain('Muster GmbH')
    expect(body).not.toContain('Bereits gezahlt')
  })

  it('Z2-6: Teilzahlung wird abgezogen — nicht der volle Bruttobetrag gemahnt', () => {
    // 1.190,00 € + 5,00 € Gebühr, 1.000,00 € Anzahlung ⇒ OFFEN 195,00 €.
    const { body } = defaultReminderEmail({
      orgName: 'Muster GmbH', number: 8, level: 2,
      grossCents: 119000, feeCents: 500, paidCents: 100000, dueOn: '2026-07-10',
    })
    expect(body).toContain('1.190,00')                          // Rechnungsbetrag = voller Brutto
    expect(body).toContain('Bereits gezahlt: −1.000,00')        // Teilzahlung sichtbar abgezogen
    expect(body).toContain('Zu zahlender Gesamtbetrag: 195,00') // offener Rest
    expect(body).not.toContain('1.195,00')                      // NICHT der volle Betrag
  })

  it('Zahlungserinnerung nennt keine Mahngebühr', () => {
    const { body } = defaultReminderEmail({
      orgName: '', number: 3, level: 1,
      grossCents: 10000, feeCents: 0, paidCents: 0, dueOn: null,
    })
    expect(body).not.toContain('Mahngebühr')
    expect(body).toContain('100,00')
  })
})
