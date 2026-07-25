// A2 (ADR-0069): Standard-Betreff + -Text für den Beleg-Mailversand. Reine Vorschläge,
// die das Büro vor dem Senden bearbeitet. Betriebsname wird eingesetzt, wenn bekannt.

const gruss = (orgName: string) =>
  `Mit freundlichen Grüßen${orgName ? '\n' + orgName : ''}`

export function defaultQuoteEmail(orgName: string, number: number): { subject: string; body: string } {
  return {
    subject: `Ihr Angebot Nr. ${number}${orgName ? ' von ' + orgName : ''}`,
    body: `Sehr geehrte Damen und Herren,\n\n`
      + `anbei erhalten Sie unser Angebot Nr. ${number} als PDF-Datei.\n`
      + `Bei Fragen stehen wir Ihnen gerne zur Verfügung.\n\n`
      + gruss(orgName),
  }
}

export function defaultInvoiceEmail(orgName: string, number: number | null): { subject: string; body: string } {
  const bez = number === null ? '(Entwurf)' : `Nr. ${number}`
  return {
    subject: `Ihre Rechnung ${bez}${orgName ? ' von ' + orgName : ''}`,
    body: `Sehr geehrte Damen und Herren,\n\n`
      + `anbei erhalten Sie unsere Rechnung ${bez} als PDF-Datei.\n`
      + `Die Zahlungsangaben entnehmen Sie bitte der Rechnung.\n\n`
      + gruss(orgName),
  }
}
