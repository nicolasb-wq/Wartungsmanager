// ADR-0049/0050: Reschedule-Mock (Demo-/Mock-Modus). Bildet die login-lose Verschiebe-
// Seite ohne Backend nach: ein plausibler Demo-Termin, „Nähe"-Vorschläge (③ — hier
// vereinfacht Werktage im Fenster als Platzhalter für Tage, an denen ohnehin ein
// Techniker in der Region ist) und ein in-memory gemerkter Wunschtermin. Die echte
// HMAC-Token-Prüfung, RLS-Absicherung und PLZ-Nähe-Query stecken im Backend.
import type { RescheduleApi, RescheduleView } from './types'
import { demoLegal } from './mockUsers'

const iso = (d: Date) => d.toLocaleDateString('sv-SE')            // YYYY-MM-DD (lokal)
const addDays = (d: Date, n: number) => { const x = new Date(d); x.setDate(x.getDate() + n); return x }
const isWeekday = (d: Date) => d.getDay() !== 0 && d.getDay() !== 6

export function createMockReschedule(): RescheduleApi {
  const today = new Date(); today.setHours(0, 0, 0, 0)
  const dueFrom = addDays(today, 3)
  const dueUntil = addDays(today, 30)
  // MinDate: morgen, aber nicht vor Fensterbeginn (wie RescheduleWindow.MinDate).
  const tomorrow = addDays(today, 1)
  const minDate = dueFrom > tomorrow ? dueFrom : tomorrow

  const suggestions: string[] = []
  for (let d = new Date(minDate); d <= dueUntil && suggestions.length < 6; d = addDays(d, 1))
    if (isWeekday(d)) suggestions.push(iso(d))

  let requested: string | null = null

  const view = (): RescheduleView => ({
    customerName: 'Erika Beispiel',
    assetLabel: 'Gastherme Keller',
    status: 'due',
    dueFrom: iso(dueFrom),
    dueUntil: iso(dueUntil),
    scheduledStart: null,
    orgName: 'Muster Heizungsbau GmbH',
    alreadyRequestedDate: requested,
    suggestions,
    minDate: iso(minDate),
    maxDate: iso(dueUntil),
    impressum: demoLegal.impressum,       // A3: gepflegte Rechtstexte des Betriebs (Demo)
    datenschutz: demoLegal.datenschutz,
  })

  return {
    async get(token) {
      if (!token) throw new Error('Kein Token.')
      return view()
    },
    async submit(_token, isoDate) {
      if (isoDate < iso(minDate) || isoDate > iso(dueUntil))
        throw new Error('Bitte ein Datum innerhalb des möglichen Zeitraums wählen.')
      requested = isoDate
      return { requestedDate: isoDate }
    },
  }
}
