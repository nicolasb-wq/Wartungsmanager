// Design-System §5 / ui-design.md „Zustände sind Pflicht": wiederverwendbare
// Listen-Zustände. Laden = Skelett in Zeilenhöhe (kein Spinner, kein Layoutsprung),
// Leer = was fehlt + warum + Primärhandlung (§9.8), Fehler = im Bereich mit
// „Erneut versuchen" (kein Toast). Alle Werte aus Tokens.
import { Link } from 'react-router-dom'

/** Ladeskelett in endgültiger Zeilenhöhe (--row-h), damit nichts springt. */
export function ListSkeleton({ rows = 5, label = 'Wird geladen …' }: { rows?: number; label?: string }) {
  return (
    <div className="mt-4 overflow-hidden rounded-lg border border-(--color-line)" role="status" aria-live="polite">
      <span className="sr-only">{label}</span>
      {Array.from({ length: rows }).map((_, i) => (
        <div key={i}
          className="flex items-center gap-4 border-b border-(--color-line) px-3 last:border-0"
          style={{ height: 'var(--row-h)' }}>
          <div className="h-3 w-16 animate-pulse rounded bg-(--color-line)" />
          <div className="h-3 flex-1 animate-pulse rounded bg-(--color-line)" />
          <div className="h-3 w-20 animate-pulse rounded bg-(--color-line)" />
        </div>
      ))}
    </div>
  )
}

/** Leerer Zustand (§9.8): was fehlt, warum das normal ist, eine Primärhandlung.
 *  Keine Illustration. Handlung entweder als Link (to) oder Knopf (onClick). */
export function EmptyState({ title, hint, action }: {
  title: string
  hint?: string
  action?: { label: string; to?: string; onClick?: () => void }
}) {
  const btn = 'mt-4 inline-block rounded bg-(--color-accent) px-3 py-2 text-sm font-medium text-(--color-accent-ink)'
  return (
    <div className="mt-4 rounded-lg border border-(--color-line) bg-(--color-surface-raised) px-4 py-10 text-center">
      <p className="font-medium">{title}</p>
      {hint && <p className="mx-auto mt-1 max-w-md text-sm text-(--color-ink-muted)">{hint}</p>}
      {action && (action.to
        ? <Link to={action.to} className={btn}>{action.label}</Link>
        : <button type="button" onClick={action.onClick} className={btn}>{action.label}</button>)}
    </div>
  )
}

/** Ladefehler IM Bereich (nicht als Toast) mit Wiederholung. */
export function LoadError({ message, onRetry }: { message: string; onRetry: () => void }) {
  return (
    <div role="alert" className="mt-4 rounded-lg border border-(--color-warn) bg-(--color-surface-raised) px-4 py-4">
      <p className="text-sm">{message}</p>
      <button type="button" onClick={onRetry}
        className="mt-2 rounded border border-(--color-line) px-3 py-1.5 text-sm font-medium hover:border-(--color-accent)">
        Erneut versuchen
      </button>
    </div>
  )
}
