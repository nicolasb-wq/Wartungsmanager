// A2 (ADR-0069): Standard-Betreff/-Text für den Beleg-Mailversand.
import { describe, expect, it } from 'vitest'
import { defaultInvoiceEmail, defaultQuoteEmail } from '../documentEmail'

describe('documentEmail', () => {
  it('Angebot: Nummer + Betriebsname in Betreff und Text', () => {
    const { subject, body } = defaultQuoteEmail('Muster GmbH', 42)
    expect(subject).toContain('Angebot Nr. 42')
    expect(subject).toContain('Muster GmbH')
    expect(body).toContain('Angebot Nr. 42')
    expect(body).toContain('Mit freundlichen Grüßen')
    expect(body).toContain('Muster GmbH')
  })

  it('Rechnung: Nummer im Betreff; Entwurf (null) sauber benannt', () => {
    expect(defaultInvoiceEmail('Muster GmbH', 7).subject).toContain('Rechnung Nr. 7')
    expect(defaultInvoiceEmail('Muster GmbH', null).subject).toContain('(Entwurf)')
  })

  it('ohne Betriebsname bleibt der Text sauber (kein leerer Namenszusatz)', () => {
    const { subject, body } = defaultQuoteEmail('', 1)
    expect(subject).toBe('Ihr Angebot Nr. 1')
    expect(body.endsWith('Mit freundlichen Grüßen')).toBe(true)
  })
})
