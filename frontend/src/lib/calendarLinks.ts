// ADR-0047 — „Ein-Klick-Abonnieren" für den persönlichen ICS-Feed. Wandelt die
// Feed-URL in Deep-Links, die den Kunden DIREKT in den Abo-/„Aus dem Web hinzufügen"-
// Dialog seines Kalenders bringen (statt die Adresse manuell kopieren zu müssen).
// Rein (unit-getestet), damit die Linkbildung ohne DOM prüfbar ist.

export interface CalendarLinks {
  /** Apple Kalender (macOS/iOS): webcal-Schema öffnet die Kalender-App mit Abo-Dialog. */
  apple: string
  /** Google Kalender: „Per URL hinzufügen" — abonniert den Feed (auto-aktualisierend). */
  google: string
  /** Outlook.com (privat/Hotmail): OWA-Dialog „Aus dem Web hinzufügen". */
  outlook: string
}

/**
 * Baut die Abo-Deep-Links aus der (öffentlichen) ICS-Feed-URL.
 *
 * WICHTIG: Google und Outlook holen den Feed SERVERSEITIG ab — die Feed-URL muss von
 * außen erreichbar sein (in Produktion die echte HTTPS-Domain; `localhost` funktioniert
 * dort NICHT). Apple lädt vom Gerät des Kunden. Ein Abo aktualisiert sich fortlaufend.
 */
export function calendarSubscribeLinks(
  feedUrl: string, calendarName = 'Wartungstermine',
): CalendarLinks {
  const webcal = feedUrl.replace(/^https?:\/\//i, 'webcal://')
  const enc = encodeURIComponent
  return {
    apple: webcal,
    google: `https://calendar.google.com/calendar/render?cid=${enc(webcal)}`,
    outlook: 'https://outlook.live.com/owa/?path=/calendar/action/compose'
      + `&rru=addsubscription&url=${enc(feedUrl)}&name=${enc(calendarName)}`,
  }
}
