// Rollen-Anzeige und -Auswahl (Konzept: 6 Rollen). Einzige Quelle für Labels und die
// Liste vergebbarer Rollen — App-Shell und Benutzerverwaltung teilen sie sich.
// Die Rechteprüfung selbst passiert serverseitig (Program.cs-Policies); hier nur Anzeige.
import type { UserRole } from '../api/types'

export const ROLE_LABEL: Record<UserRole, string> = {
  admin: 'Administrator',
  geschaeftsfuehrer: 'Geschäftsführer',
  disponent: 'Disponent',
  office: 'Büro',
  technician: 'Monteur',
  kunde: 'Kunde',
}

// In der Benutzerverwaltung vergebbare Rollen (Reihenfolge = Anzeige). „Kunde" fehlt
// bewusst — die Rolle existiert im Modell, ist aber noch nicht scharfgeschaltet (Etappe B:
// eigene Datenbegrenzung). Der Server weist ein „kunde" beim Anlegen/Ändern ebenfalls ab.
export const ASSIGNABLE_ROLES: readonly UserRole[] = [
  'geschaeftsfuehrer', 'disponent', 'office', 'technician', 'kunde', 'admin',
]
