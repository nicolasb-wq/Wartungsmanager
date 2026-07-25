# ADR-0075: Sammel-Mahnung (alle Überfälligen auf einmal)

Status: akzeptiert (2026-07-25). Baut auf dem Mahnwesen (ADR-0070), den Zahlungen (ADR-0071) und den
Offenen Posten auf.
Bezug (Backend): `Wm.Domain/Sales/Invoice.cs` (`ReminderText`), `Wm.Infrastructure/Mail/
InvoiceReminderService.cs` (`RunOverdueRemindersAsync`, `SendDefaultAsync`), `Wm.Api/Sales/
InvoiceEndpoints.cs` (POST `/invoices/reminders/run`).
Bezug (Frontend): `pages/OffenePosten.tsx` (Knopf + Ergebnis), `api/types.ts`/http/mocks (`runReminders`).

## Kontext
Das Mahnwesen (ADR-0070) mahnt eine Rechnung manuell — mit editierbarem Text. Bei mehreren überfälligen
Rechnungen ist das mühsam. Gebraucht wird ein **„Mahnlauf": ein Klick mahnt alle Überfälligen**.

## Entscheidung
- **Server-seitiger Standardtext.** Für die Sammel-Mahnung wird nicht je Rechnung von Hand editiert;
  Betreff/Text erzeugt `ReminderText.Build` in der Domäne (spiegelt die Frontend-Vorlage
  `lib/dunning.ts`), Beträge kommen fertig gerechnet — eine Wahrheit, keine Client-Eingabe.
- **Wiederverwendung des Einzel-Mahnwegs.** `RunOverdueRemindersAsync` sucht alle gestellten,
  überfälligen Rechnungen (früheste Fälligkeit zuerst) und ruft je Rechnung `SendDefaultAsync`, das
  intern den bestehenden `SendAsync`-Pfad nutzt: **eine Stufe eskalieren**, Mahngebühr setzen,
  Testmodus-Umleitung an die Betriebsadresse, Rechnungs-PDF im Anhang, Mahnstand erst nach Versand
  fortführen. Kein Empfänger ⇒ diese Rechnung wird übersprungen (Stand unverändert), der Lauf bricht
  nicht ab.
- **Ergebnis-Zusammenfassung** statt Einzelrückmeldung: `{total, sent, redirectedTestMode, noRecipient,
  failed}` — plus ein Audit-Eintrag `invoice.reminders_run`.
- **Endpoint** `POST /api/v1/invoices/reminders/run` (office-only, ohne Body). Ausgelöst über den Knopf
  „Überfällige mahnen (N)" auf der Offene-Posten-Seite, mit Rückfrage; das Ergebnis erscheint als Banner.
- **Keine Datenmodell-Änderung** — nutzt Rechnungen/Zahlungen/Mahnstand wie sie sind.

## Begründung
- **Ein Weg für Einzel- und Sammel-Mahnung** (derselbe `SendAsync`-Kern) statt Parallel-Logik.
- **Standardtext im Backend** hält Beträge/Stufe maßgeblich server-seitig und macht den Lauf
  integration-testbar (kein Durchreichen von N editierten Texten).
- **Überspringen statt Abbrechen** bei fehlender E-Mail: ein einzelner Kunde ohne Adresse darf den
  ganzen Lauf nicht stoppen.

## Konsequenzen
- Der Sammel-Lauf **eskaliert jede überfällige Rechnung um eine Stufe** (auch schon gemahnte) — das ist
  der gewünschte „nächste Mahnschritt für alle". Wer einzelne anders behandeln will, mahnt sie einzeln.
- Der Standardtext ist bewusst NICHT pro Rechnung editierbar (das bleibt der Einzel-Mahnung vorbehalten).
- Für echten Kundenversand ist wie immer die SMTP-Konfiguration nötig; ohne sie läuft es über den
  Logging-Fallback bzw. im Testmodus an die Betriebsadresse.
