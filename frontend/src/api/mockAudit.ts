// Aktivitätsprotokoll-Mock (Demo-/Mock-Modus). Ein paar Beispiel-Einträge, damit
// der Admin-Bereich im Demo etwas zeigt. Im Real-Modus kommt das echte,
// append-only geführte Protokoll aus dem Backend (Migration 018).
import type { AuditApi, AuditEntry, Paged } from './types'

const DEMO: AuditEntry[] = [
  { id: 3, createdAt: '2026-07-14T09:20:00Z', userId: 'a1', actorName: 'Chef (Demo)',
    action: 'org.settings_changed', entity: 'organization', entityId: 'b1',
    summary: 'Testmodus DEAKTIVIERT (Erinnerungen gehen jetzt an echte Kunden).' },
  { id: 2, createdAt: '2026-07-14T09:05:00Z', userId: 'a1', actorName: 'Chef (Demo)',
    action: 'user.created', entity: 'app_user', entityId: 't1',
    summary: 'Benutzer Thomas Meyer (meyer@demo-betrieb.de) als Techniker angelegt.' },
  { id: 1, createdAt: '2026-07-14T08:50:00Z', userId: 'a1', actorName: 'Chef (Demo)',
    action: 'protocol.completed', entity: 'protocol', entityId: 'p1',
    summary: 'Wartungsprotokoll abgeschlossen — unterschrieben von Herr Petersen.' },
]

export function createMockAudit(): AuditApi {
  return {
    async list(page, pageSize = 20): Promise<Paged<AuditEntry>> {
      const start = (page - 1) * pageSize
      return { items: DEMO.slice(start, start + pageSize), page, pageSize, total: DEMO.length }
    },
  }
}
