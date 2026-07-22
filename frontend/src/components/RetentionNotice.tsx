// ADR-0038: macht den Datenaufbewahrungs-Bericht (ADR-0035) AKTIV sichtbar — auf der
// Übersicht, wo der Admin landet — statt darauf zu warten, dass jemand in die
// Einstellungen schaut. Rein präsentational (count rein, JSX raus) ⇒ unit-testbar.
import { Link } from 'react-router-dom'

export function RetentionNotice({ count }: { count: number }) {
  if (count <= 0) return null
  return (
    <div role="status"
      className="mt-4 rounded-lg border border-(--color-warn) bg-(--color-surface-raised) p-4">
      <p className="text-sm">
        <strong>{count} {count === 1 ? 'Kunde ist' : 'Kunden sind'}</strong> zur Datenaufbewahrung
        fällig — die Löschung liegt über der Aufbewahrungsfrist. Bitte die Anonymisierung prüfen.{' '}
        <Link to="/einstellungen" className="font-medium text-(--color-accent) hover:underline">
          In den Einstellungen ansehen →
        </Link>
      </p>
    </div>
  )
}
