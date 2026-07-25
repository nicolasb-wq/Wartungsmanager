// Design-System §6.1 — einheitlicher Kopf für Objektseiten: Zurück-Link, Titel,
// Status (Farbe UND Text) neben dem Titel, optionale Monospace-Identitätszeile
// (technische Nr./IDs) und bis zu zwei Primäraktionen. Damit sehen alle Detailseiten
// (Angebot, Rechnung, später Kunde/Material) im Kopf gleich aus.
import { Link } from 'react-router-dom'
import type { ReactNode } from 'react'

export default function ObjektKopf({ backTo, backLabel, title, status, identity, subtitle, actions }: {
  backTo: string
  backLabel: string
  title: string
  status?: ReactNode
  /** Technische Identitätszeile in Monospace (z. B. „AN-2041 · Bj. 2019"). */
  identity?: ReactNode
  /** Erläuternde Unterzeile in normaler Schrift (z. B. Kunde/MwSt). */
  subtitle?: ReactNode
  /** Bis zu zwei Primäraktionen; weitere gehören ins ⋯-Menü (SPEC §6.1). */
  actions?: ReactNode
}) {
  return (
    <div className="mb-4">
      <Link to={backTo} className="text-sm text-(--color-ink-muted) hover:underline">← {backLabel}</Link>
      <div className="mt-1 flex flex-wrap items-start justify-between gap-3">
        <div className="min-w-0">
          <div className="flex flex-wrap items-center gap-2">
            <h1 className="text-xl font-semibold">{title}</h1>
            {status}
          </div>
          {identity && <p className="mt-0.5 font-mono text-xs text-(--color-ink-muted)">{identity}</p>}
          {subtitle && <p className="mt-1 text-sm text-(--color-ink-muted)">{subtitle}</p>}
        </div>
        {actions && <div className="flex shrink-0 flex-wrap gap-2">{actions}</div>}
      </div>
    </div>
  )
}
