# ADR-0015: Erinnerungen auf Knopfdruck + bewiesener SMTP-Weg

Status: akzeptiert (2026-07-18) · Bezug: JobEndpoints, SmtpMailTransportTests, MailSenders, appsettings.Development

## Kontext
Der Reminder-Weg (Plan→Send→SendGate→EmailSender→SmtpMailTransport) war seit B7/B8
vollständig **codiert**, aber in zwei Punkten nicht *bewiesen* und nicht *nutzbar*:

1. **Der reale SMTP-Weg war nie ausgeführt.** Alle Job-Tests fälschten
   `IMailTransport` (CountingMailTransport). `SmtpMailTransport` (MailKit:
   Connect/EHLO/MAIL/RCPT/DATA) lief in keinem Test — genau die Stelle, an der
   „läuft im Code" und „stellt echt zu" auseinanderfallen.
2. **Auslösbar nur um 03:00 (Hangfire-Cron), org-übergreifend.** Kein Weg, den
   Lauf für den eigenen Betrieb sofort zu starten — weder für einen Piloten
   („jetzt senden") noch zum Sicht-/Prüfbarmachen der Zustellung.
3. **Dev sendete nirgends hin.** `appsettings.Development` hatte keinen Mail-
   Abschnitt ⇒ LoggingMailTransport ⇒ Erinnerungen wurden nur geloggt.

Ein End-to-End-Lauf gegen einen echten SMTP-Server deckte zusätzlich einen
**stillen Inhaltsfehler** auf: der Planer reiht das Template `customer_reminder`
ein, `MailTemplates.Render` mappte aber nur `reminder_upcoming` ⇒ jede
Kunden-Erinnerung fiel in den generischen Fallback („Nachricht Ihres
Fachbetriebs") statt „Erinnerung: Ihre Wartung steht an".

## Entscheidung
1. **SMTP-Weg beweisen:** `SmtpMailTransportTests` fährt `SmtpMailTransport` gegen
   einen minimalen In-Process-SMTP-Sink (funktional wie Mailpit). Prüft Zustellung
   inkl. From/To/Subject/Body und `[TESTMODUS]`-Banner.
2. **`POST /api/jobs/run-reminders` (admin-only):** fährt Plan→Send **nur für die
   eigene Org** (RLS über den Request-Scope — KEIN Cross-Org wie der Cron-Job) und
   liefert `{planned, sent, redirected, blocked}`. Der Testmodus-Schutz greift wie
   im Job (Umleitung an die Betriebsadresse). Audit-Eintrag `reminders.run_manually`.
   Frontend: Knopf „Erinnerungen jetzt senden" im Admin-Versandbereich.
3. **Template-Drift beheben:** `MailTemplates` referenziert die Planer-Konstante
   `ReminderPlanner.TemplateCustomerReminder` direkt (Case-Label auf `const`) —
   ein erneuter Drift ist damit ausgeschlossen. Test sperrt den Betreff.
4. **Dev sendet an Mailpit:** `appsettings.Development` → `Mail:Host=localhost:1025`,
   `UseTls=false`. `dev-up.sh` startet Mailpit mit (UI :8025). Integrationstests
   ersetzen den Transport hart (kein Netz, siehe WmApiFactory).

## Begründung
- **Admin, nicht office:** Externe Kunden-Mails auslösen ist eine Betriebs-/
  Freigabeentscheidung derselben Klasse wie Testmodus/Kill-Switch (beide admin).
- **Per-Org statt Cron-Job:** Der Hangfire-Job iteriert absichtlich alle Orgs mit
  Migrator-Rechten. Ein Request-getriggerter Lauf muss auf die eigene Org
  begrenzt bleiben — deshalb die Reminder-**Services** direkt (RLS-gebunden), nicht
  `MaintenanceJobs`.
- **In-Process-Sink statt Mailpit im Test:** kein Docker-Zwang in CI; beweist den
  MailKit-Weg deterministisch.

## Konsequenzen
- Bewiesen: SmtpMailTransport stellt echt zu (2 Tests); Endpunkt plant+sendet
  per-Org, admin-only 403 (2 Integrationstests); Durchstich fährt den echten
  Endpunkt + prüft den Audit-Eintrag. **Live (diese Session):** gegen einen echten
  SMTP-Server auf :1025 lief register→seed→`run-reminders` → Betreff
  `[TESTMODUS] Erinnerung: Ihre Wartung steht an` an der Betriebsadresse.
- Der nächtliche Cron-Job bleibt unverändert die Regel-Automatik; der Knopf ist
  die manuelle Ergänzung.
- Ohne Mailpit läuft der Dev-Send auf einen Connection-Fehler (kein stiller
  Fallback) — bewusst: `dev-up.sh` startet Mailpit mit; wer ohne will, setzt
  `Mail__Host=""`.
