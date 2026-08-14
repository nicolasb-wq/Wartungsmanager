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

// In der Benutzerverwaltung vergebbare Rollen (Reihenfolge = Anzeige). „Kunde" ist seit
// Etappe B scharfgeschaltet (Kundenportal): Der Zugang wird auf EINEN Kunden begrenzt, daher
// verlangt die Verwaltung beim Anlegen eines „kunde" zusätzlich eine Kundenauswahl (customerId)
// und der Server lehnt ein „kunde" ohne gültigen Kundenbezug ab (UserEndpoints/UserService).
export const ASSIGNABLE_ROLES: readonly UserRole[] = [
  'geschaeftsfuehrer', 'disponent', 'office', 'technician', 'kunde', 'admin',
]
