// ADR-0036: Globaler Auffang für UNERWARTETE Render-Fehler. Ohne ihn führt ein
// geworfener Fehler in irgendeiner Komponente zum weißen Bildschirm — auf einem
// Feld-Handy im Keller besonders übel. Der Boundary fängt Render-/Lifecycle-Fehler
// (NICHT Event-Handler/async — die behandeln die React-Query-Fehlerzustände) und
// zeigt eine bedienbare Ausweichansicht mit „Neu laden".
import { Component, type ErrorInfo, type ReactNode } from 'react'
import { reportClientError } from '../api/clientErrors'

interface Props { children: ReactNode }
interface State { error: Error | null }

export class ErrorBoundary extends Component<Props, State> {
  state: State = { error: null }

  static getDerivedStateFromError(error: Error): State {
    return { error }
  }

  componentDidCatch(error: Error, info: ErrorInfo) {
    // Für die Diagnose in der Konsole/Log — der Nutzer sieht nur die Ausweichansicht.
    console.error('[wm] Unerwarteter Fehler in der Oberfläche:', error, info.componentStack)
    // FE-L15: zusätzlich best-effort an den Server melden (Feldgeräte-Diagnose).
    reportClientError(error, info.componentStack ?? null)
  }

  render() {
    if (!this.state.error) return this.props.children
    return (
      <div role="alert"
        className="mx-auto mt-16 max-w-md rounded-lg border border-(--color-line) bg-(--color-surface-raised) p-6 text-center">
        <h1 className="text-lg font-semibold">Es ist ein Fehler aufgetreten</h1>
        <p className="mt-2 text-sm text-(--color-ink-muted)">
          Diese Ansicht konnte nicht geladen werden. Bereits erfasste, noch nicht
          synchronisierte Daten bleiben lokal gespeichert und gehen nicht verloren.
        </p>
        <div className="mt-4 flex justify-center gap-2">
          <button
            onClick={() => this.setState({ error: null })}
            className="rounded border border-(--color-line) px-3 py-2 text-sm font-medium">
            Erneut versuchen
          </button>
          <button
            onClick={() => window.location.reload()}
            className="rounded bg-(--color-accent) px-3 py-2 text-sm font-medium text-(--color-accent-ink)">
            Neu laden
          </button>
        </div>
      </div>
    )
  }
}
