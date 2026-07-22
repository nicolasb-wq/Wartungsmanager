# ADR-0039: Globaler Offline-/Sync-Indikator im App-Shell

Status: akzeptiert (2026-07-22).
Bezug: `api/offline.ts` (`offlineStatusText` rein + `useOfflineStatus`-Hook),
`App.tsx` (Indikator im `<main>`). Test: `offlineStatus.test.ts`.

## Kontext
Offline-Hinweise waren bisher PRO SEITE verstreut (Aufgaben, Protokoll, Kundenakte).
Auf Übersicht, Plan, Chancen, Kunden und Einstellungen bekam ein Monteur im Funkloch
GAR KEINE Rückmeldung zur Verbindung — und nirgends eine AGGREGIERTE Zahl „wie viele
Änderungen warten insgesamt" (über Protokoll-, Anlagen- und Task-Outbox hinweg).

## Entscheidung
Ein persistenter Indikator ganz oben im `<main>` (also auf JEDER Seite hinter Auth)
zeigt den app-weiten Zustand:
- **offline, nichts ausstehend:** „Offline — zwischengespeicherter Stand",
- **offline, N ausstehend:** „Offline — N Änderungen warten auf Verbindung",
- **online, N ausstehend:** „N Änderungen werden synchronisiert …",
- **online, nichts ausstehend:** ausgeblendet (kein Rauschen).

`useOfflineStatus()` summiert die `pending`-Zahlen der drei Outboxen (Protokolle
ADR-0018, Anlagen ADR-0023, Tasks ADR-0033) und liest den Online-Zustand über
`useOnline`. Die Textbildung steckt in der reinen Funktion `offlineStatusText`
(Singular/Plural + Verb-Kongruenz), damit sie ohne DOM unit-testbar ist. Der Indikator
ist eine `role="status"`-Live-Region (a11y, ADR-0034); das Icon ist `aria-hidden`.

## Begründung
- **Verbindungszustand gehört in den Shell.** Für eine Feld-App ist „bin ich gerade
  offline und wie viel hängt noch?" eine Dauerfrage — die Antwort muss überall sichtbar
  sein, nicht nur auf den drei Seiten mit eigenem Banner.
- **Aggregat statt Insellösungen.** Eine Zahl über alle Outboxen beantwortet „ist alles
  durch?" verlässlich; die per-Seite-Banner bleiben für den seitenspezifischen Kontext.
- **Reine Textfunktion.** `offlineStatusText` ist der testbare Kern; der Hook ist nur
  Verdrahtung (Subscriptions).

## Konsequenzen / Grenzen
- **Milde Redundanz** auf Aufgaben/Protokoll/Kundenakte (dort gibt es weiter einen
  seitenspezifischen Hinweis). Bewusst belassen — der globale Indikator trägt die
  Aggregat-Zahl, die Seiten-Banner die Kontext-Formulierung; kein Widerspruch.
- **Bewiesen:** 4 Vitest (`offlineStatusText`: null bei online+leer; Sync-Text online;
  Offline-Text mit/ohne ausstehende; Singular/Plural inkl. „wird"/„wartet"), 136 Vitest
  gesamt, tsc + Build grün, gesammelte E2E-Suite **12 grün** (App-Shell-Änderung ohne
  Regression).
