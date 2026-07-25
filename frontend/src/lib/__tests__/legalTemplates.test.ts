// A3 (ADR-0068): Vorlagen für die Rechtstexte. Prüft, dass bekannte Betriebsangaben
// vorbefüllt werden und Lücken als [Platzhalter] stehen bleiben (Starthilfe, keine
// Rechtsberatung).
import { describe, expect, it } from 'vitest'
import { buildAgb, buildDatenschutz, buildImpressum } from '../legalTemplates'

describe('legalTemplates', () => {
  it('Impressum befüllt bekannte Angaben und lässt Lücken als Platzhalter', () => {
    const txt = buildImpressum({
      orgName: 'Muster Heizungsbau GmbH', street: 'Handwerkerweg 5',
      postalCode: '20095', city: 'Hamburg', email: 'info@muster.de',
    })
    expect(txt).toContain('Muster Heizungsbau GmbH')
    expect(txt).toContain('Handwerkerweg 5')
    expect(txt).toContain('20095 Hamburg')
    expect(txt).toContain('info@muster.de')
    // Kein Telefon übergeben ⇒ Platzhalter bleibt stehen.
    expect(txt).toContain('[Telefonnummer]')
  })

  it('Impressum ganz ohne Angaben ist reine Platzhalter-Vorlage', () => {
    const txt = buildImpressum()
    expect(txt).toContain('[Firmenname / Inhaber]')
    expect(txt).toContain('[PLZ Ort]')
    expect(txt).toContain('§ 5 DDG')
  })

  it('Datenschutz nennt Verantwortlichen und DSGVO-Rechte', () => {
    const txt = buildDatenschutz({ orgName: 'Muster GmbH' })
    expect(txt).toContain('Muster GmbH')
    expect(txt).toContain('Art. 15')            // Auskunftsrecht
    expect(txt).toContain('Verantwortlicher')
  })

  it('AGB nennt den Betrieb und Werkvertragsrecht', () => {
    const txt = buildAgb({ orgName: 'Muster GmbH' })
    expect(txt).toContain('Muster GmbH')
    expect(txt).toContain('§§ 631 ff. BGB')
  })
})
