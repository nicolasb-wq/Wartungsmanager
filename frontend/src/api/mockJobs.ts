// Mock für den Erinnerungslauf (Demo-/Mock-Modus). Kein echter Versand — der Mock
// meldet einen plausiblen Report, damit der „Jetzt senden"-Knopf sichtbar wirkt.
import type { DigestPreview, JobsApi, ReminderRun } from './types'

export function createMockJobs(): JobsApi {
  return {
    async runReminders(): Promise<ReminderRun> {
      // Testmodus ist im Mock konzeptuell AN → umgeleitet statt echt gesendet.
      return { planned: 1, sent: 0, redirected: 1, blocked: 0, failed: 0, deferred: 0 }
    },
    async previewDigest(): Promise<DigestPreview> {
      // Demo-Vorschau: eine plausible Lage inkl. Retention-Zeile, damit der Knopf wirkt.
      return {
        overdue: 2, dueThisMonth: 3, unconfirmedNext7Days: 1, retentionDue: 1,
        subject: 'Ihr Wartungs-Wochenüberblick: 2 überfällig, 3 fällig',
        body: 'Guten Morgen! Ihr Wochenüberblick:\n⚠ 2 Wartungen sind ÜBERFÄLLIG.\n'
          + '• 3 Wartungen diesen Monat fällig.\n• 1 Termin in den nächsten 7 Tagen noch unbestätigt.\n'
          + '🗂 1 gelöschter Kunde ist zur Datenaufbewahrung fällig (Anonymisierung ausstehend).',
        skippedReason: null,
      }
    },
  }
}
