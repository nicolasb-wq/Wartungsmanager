# ADR-0047: Kalender-Abo per Ein-Klick-Button (Google / Outlook / Apple)

Status: akzeptiert (2026-07-22).
Bezug: `lib/calendarLinks.ts` (`calendarSubscribeLinks`), `pages/Einstellungen.tsx`
(Sektion „Kalender-Abo"). Test: `lib/__tests__/calendarLinks.test.ts`. Baut auf
AP 5.3 (ICS-Feed pro Nutzer, ADR-0010-Umfeld).

## Kontext
Das Kalender-Abo zeigte bisher die rohe Feed-URL plus „Kopieren". Der Nutzer musste die
Adresse kopieren, seinen Kalender öffnen und dort manuell „per URL abonnieren" finden —
mehrere Schritte, fehleranfällig. Gewünscht: **je ein Button für Google, Outlook und
Apple**, der direkt in den Abo-Dialog des jeweiligen Kalenders führt.

## Entscheidung
Eine reine Funktion `calendarSubscribeLinks(feedUrl)` bildet aus der Feed-URL drei
Deep-Links:
- **Apple**: `webcal://…` (Schema-Tausch) — öffnet auf macOS/iOS die Kalender-App mit
  Abo-Dialog; auf Windows den als webcal-Handler gesetzten Kalender.
- **Google**: `https://calendar.google.com/calendar/render?cid=<encoded webcal>` —
  „per URL hinzufügen" (auto-aktualisierendes Abo).
- **Outlook**: der OWA-Dialog `…/owa/?…&rru=addsubscription&url=<encoded https>&name=…`
  (Outlook.com/Hotmail privat).

Die Einstellungen-Sektion zeigt die drei Buttons prominent (Google/Outlook im neuen Tab,
Apple übergibt ans OS). Die **rohe Adresse + Kopieren** bleibt als ausklappbarer Rückfall
(„Anderer Kalender? Adresse manuell hinzufügen") erhalten — inkl. Hinweis für Outlook mit
Microsoft-365-Geschäftskonto. Die „Neue Adresse erzeugen"-Rotation bleibt unverändert.

## Begründung
- **Ein Klick statt fünf Schritte.** Der häufige Fall (Google/Apple/Outlook.com) ist damit
  trivial; der Kunde landet direkt im Bestätigungsdialog seines Kalenders.
- **Reine, testbare Linkbildung.** `calendarSubscribeLinks` ist ohne DOM unit-getestet
  (Schema-Tausch, korrektes URL-Encoding, Kalendername) — die UI ist nur `<a href>`.
- **Rückfall statt Alles-oder-nichts.** Die Deep-Links zeigen auf **fremde** Web-UIs, deren
  Adress-Schemata wir nicht kontrollieren und die sich ändern können (*prüfbedürftig*).
  Die rohe Adresse ist der garantiert stabile Weg und bleibt erreichbar.

## Konsequenzen / Grenzen
- **Feed muss öffentlich erreichbar sein.** Google und Outlook holen den ICS-Feed
  **serverseitig** — die Feed-URL muss von außen erreichbar sein. In Produktion ist das die
  echte HTTPS-Domain; in der lokalen Demo (`localhost`) funktionieren Google/Outlook-Abos
  daher NICHT (Apple auch nur auf demselben Gerät). Das ist keine Regression, sondern
  inhärent — im echten Betrieb mit öffentlicher Domain greifen alle drei.
- **Outlook-Geschäftskonten.** Der Button zielt auf Outlook.com (privat). Microsoft-365-
  Arbeitskonten (`outlook.office.com`) nutzen den Rückfall („Aus dem Web abonnieren" mit der
  Adresse) — im UI ausdrücklich benannt.
- **Drittanbieter-Schemata.** Ändern Google/Microsoft ihre Deep-Link-Formate, greift der
  Rückfall; ein Update der Linkbildung wäre dann eine Ein-Zeilen-Änderung an EINER Stelle.
- **Bewiesen:** 5 Vitest (`calendarSubscribeLinks`: webcal-Tausch http/https, Google
  render?cid encoded, Outlook rru=addsubscription + url + name, Default-Name), 148 Vitest
  gesamt, tsc + Build grün, axe-Pass grün (Einstellungen mit den neuen Buttons gescannt).
