// A3 (ADR-0068): Vorlagen für die Rechtstexte (Impressum, Datenschutzerklärung, AGB).
// Reine Text-Bausteine als STARTHILFE — bewusst KEINE Rechtsberatung. Sie werden im
// Frontend erzeugt und in die bearbeitbaren Felder eingesetzt; bekannte Betriebsangaben
// (Name/Anschrift/Kontakt/Steuer-Identität) werden vorbefüllt, Lücken bleiben als
// eckige [Platzhalter] stehen, die der Betrieb ersetzt. Das Backend speichert nur den
// fertigen Text; es kennt diese Vorlagen nicht.

/** Bekannte Betriebsangaben, mit denen die Vorlagen vorbefüllt werden (alles optional). */
export interface LegalTemplateData {
  orgName?: string | null
  street?: string | null
  postalCode?: string | null
  city?: string | null
  phone?: string | null
  email?: string | null
  vatId?: string | null
}

const or = (value: string | null | undefined, placeholder: string) => {
  const v = value?.trim()
  return v ? v : placeholder
}

/** Ort-Zeile „PLZ Ort" (oder Platzhalter), robust gegen fehlende Teile. */
const ortZeile = (d: LegalTemplateData) => {
  const plz = d.postalCode?.trim()
  const ort = d.city?.trim()
  if (plz && ort) return `${plz} ${ort}`
  if (ort) return ort
  return '[PLZ Ort]'
}

/** Impressum nach dem Muster der Anbieterkennzeichnung (§ 5 DDG / früher § 5 TMG). */
export function buildImpressum(d: LegalTemplateData = {}): string {
  return [
    'Impressum',
    '',
    'Angaben gemäß § 5 DDG (Digitale-Dienste-Gesetz):',
    '',
    or(d.orgName, '[Firmenname / Inhaber]'),
    or(d.street, '[Straße und Hausnummer]'),
    ortZeile(d),
    '',
    'Vertreten durch: [Name der/des Vertretungsberechtigten]',
    '',
    'Kontakt:',
    `Telefon: ${or(d.phone, '[Telefonnummer]')}`,
    `E-Mail: ${or(d.email, '[E-Mail-Adresse]')}`,
    '',
    'Umsatzsteuer-Identifikationsnummer gemäß § 27 a Umsatzsteuergesetz:',
    or(d.vatId, '[USt-IdNr., falls vorhanden]'),
    '',
    'Berufsbezeichnung und berufsrechtliche Regelungen:',
    'Berufsbezeichnung: [z. B. Installateur- und Heizungsbauermeister]',
    'Zuständige Handwerkskammer: [zuständige Kammer / Aufsichtsbehörde]',
    'Verliehen in: Deutschland',
    '',
    'Verbraucherstreitbeilegung / Universalschlichtungsstelle:',
    'Wir sind nicht bereit oder verpflichtet, an Streitbeilegungsverfahren vor einer',
    'Verbraucherschlichtungsstelle teilzunehmen.',
  ].join('\n')
}

/** Datenschutzerklärung — knappe DSGVO-Grundstruktur zum Anpassen. */
export function buildDatenschutz(d: LegalTemplateData = {}): string {
  return [
    'Datenschutzerklärung',
    '',
    '1. Verantwortlicher',
    'Verantwortlich für die Datenverarbeitung ist:',
    or(d.orgName, '[Firmenname / Inhaber]'),
    or(d.street, '[Straße und Hausnummer]'),
    ortZeile(d),
    `E-Mail: ${or(d.email, '[E-Mail-Adresse]')}`,
    `Telefon: ${or(d.phone, '[Telefonnummer]')}`,
    '',
    '2. Zwecke und Rechtsgrundlagen der Verarbeitung',
    'Wir verarbeiten personenbezogene Daten unserer Kundinnen und Kunden ausschließlich zur',
    'Anbahnung, Durchführung und Abrechnung von Wartungs- und Instandhaltungsleistungen',
    '(Art. 6 Abs. 1 lit. b DSGVO) sowie zur Erfüllung gesetzlicher Aufbewahrungspflichten',
    '(Art. 6 Abs. 1 lit. c DSGVO).',
    '',
    '3. Kategorien von Daten',
    'Stammdaten (Name, Anschrift, Kontaktdaten), Objekt- und Anlagendaten, Termin- und',
    'Wartungsverläufe sowie Rechnungsdaten.',
    '',
    '4. Empfänger',
    'Eine Weitergabe erfolgt nur, soweit dies zur Leistungserbringung erforderlich ist',
    '(z. B. an Subunternehmer) oder gesetzlich vorgeschrieben ist (z. B. Steuerberatung,',
    'Finanzbehörden).',
    '',
    '5. Speicherdauer',
    'Wir speichern personenbezogene Daten nur so lange, wie es für die genannten Zwecke',
    'erforderlich ist bzw. gesetzliche Aufbewahrungsfristen (i. d. R. 6–10 Jahre) es verlangen.',
    '',
    '6. Ihre Rechte',
    'Sie haben das Recht auf Auskunft (Art. 15), Berichtigung (Art. 16), Löschung (Art. 17),',
    'Einschränkung der Verarbeitung (Art. 18), Datenübertragbarkeit (Art. 20) und Widerspruch',
    '(Art. 21). Zudem können Sie sich bei einer Datenschutz-Aufsichtsbehörde beschweren.',
    '',
    '7. Kontakt in Datenschutzfragen',
    `Wenden Sie sich hierzu an: ${or(d.email, '[E-Mail-Adresse]')}`,
  ].join('\n')
}

/** AGB — sehr knappes Grundgerüst als Platzhalter; unbedingt fachlich prüfen lassen. */
export function buildAgb(d: LegalTemplateData = {}): string {
  return [
    'Allgemeine Geschäftsbedingungen (AGB)',
    '',
    `von ${or(d.orgName, '[Firmenname / Inhaber]')}`,
    '',
    '1. Geltungsbereich',
    'Diese AGB gelten für alle Verträge über Wartungs-, Instandhaltungs- und',
    'Reparaturleistungen zwischen uns und dem Auftraggeber.',
    '',
    '2. Angebot und Vertragsschluss',
    'Unsere Angebote sind freibleibend. Ein Vertrag kommt durch schriftliche',
    'Auftragsbestätigung oder durch Beginn der Ausführung zustande.',
    '',
    '3. Preise und Zahlung',
    'Es gelten die im Angebot bzw. in der Auftragsbestätigung genannten Preise zzgl. der',
    'gesetzlichen Umsatzsteuer. Rechnungen sind innerhalb des angegebenen Zahlungsziels ohne',
    'Abzug zu zahlen.',
    '',
    '4. Ausführung und Termine',
    'Terminzusagen sind nur verbindlich, wenn sie ausdrücklich bestätigt wurden.',
    '',
    '5. Gewährleistung',
    'Es gelten die gesetzlichen Gewährleistungsregelungen des Werkvertragsrechts (§§ 631 ff. BGB).',
    '',
    '6. Haftung',
    'Wir haften unbeschränkt bei Vorsatz und grober Fahrlässigkeit sowie bei Verletzung von',
    'Leben, Körper und Gesundheit. Im Übrigen ist die Haftung auf den vorhersehbaren,',
    'vertragstypischen Schaden begrenzt.',
    '',
    '7. Schlussbestimmungen',
    'Es gilt das Recht der Bundesrepublik Deutschland. Sollten einzelne Bestimmungen unwirksam',
    'sein, bleibt die Wirksamkeit der übrigen Bestimmungen unberührt.',
  ].join('\n')
}
