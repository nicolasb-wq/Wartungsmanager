// Mock für den Erinnerungslauf (Demo-/Mock-Modus). Kein echter Versand — der Mock
// meldet einen plausiblen Report, damit der „Jetzt senden"-Knopf sichtbar wirkt.
import type { JobsApi, ReminderRun } from './types'

export function createMockJobs(): JobsApi {
  return {
    async runReminders(): Promise<ReminderRun> {
      // Testmodus ist im Mock konzeptuell AN → umgeleitet statt echt gesendet.
      return { planned: 1, sent: 0, redirected: 1, blocked: 0 }
    },
  }
}
