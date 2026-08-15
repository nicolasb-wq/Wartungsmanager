// Primitive: DataTable (Design-Phase 0) — konfigurationsgetrieben. Auf breiten Ansichten eine
// echte Tabelle (Uppercase-Header mit 2px-Regel, Zahlen rechtsbündig/tabular), bei schmaler Breite
// automatisch ein KARTEN-Layout (kein horizontales Scrollen, ui-design.md Regel 7). Alle Spalten
// bleiben erhalten; `hideOnCard` blendet nur redundante Spalten in der Kartenansicht aus.
import type { KeyboardEvent, ReactNode } from 'react'

export interface Column<T> {
  key: string
  header: ReactNode
  render: (row: T) => ReactNode
  align?: 'left' | 'right'
  /** Monospace + rechtsbündig für IDs/Messwerte/Beträge. */
  mono?: boolean
  /** In der schmalen Kartenansicht weglassen (z. B. wenn schon im Titel enthalten). */
  hideOnCard?: boolean
}

export interface DataTableProps<T> {
  columns: Column<T>[]
  rows: T[]
  keyOf: (row: T) => string
  caption?: ReactNode
  onRowClick?: (row: T) => void
}

export function DataTable<T>({ columns, rows, keyOf, caption, onRowClick }: DataTableProps<T>) {
  const alignCls = (c: Column<T>) => `${c.align === 'right' || c.mono ? 'text-right' : 'text-left'} ${c.mono ? 'font-mono tabular-nums' : ''}`
  const clickable = !!onRowClick
  // A11y: eine anklickbare Zeile muss auch per TASTATUR bedienbar sein (Enter/Leertaste),
  // sonst ist sie für Tastatur-/AT-Nutzer tot (Regel 9). Der sichtbare Fokus kommt aus dem
  // globalen :focus-visible (index.css). Ohne onRowClick bleibt die Zeile nicht fokussierbar.
  const rowProps = (row: T) => (clickable
    ? {
        onClick: () => onRowClick!(row),
        role: 'button', tabIndex: 0,
        onKeyDown: (e: KeyboardEvent) => {
          if (e.key === 'Enter' || e.key === ' ') { e.preventDefault(); onRowClick!(row) }
        },
      }
    : {})

  return (
    <>
      {/* Breit: echte Tabelle im eigenen Scroll-Container (nie das Dokument scrollen). */}
      <div className="hidden overflow-x-auto rounded-(--radius-lg) border border-(--color-line) md:block">
        <table className="w-full text-sm">
          {caption && <caption className="sr-only">{caption}</caption>}
          <thead>
            <tr className="border-b-2 border-(--color-line) text-left">
              {columns.map((c) => (
                <th key={c.key} scope="col"
                  className={`px-3 py-2 text-2xs font-semibold uppercase tracking-wider text-(--color-ink-muted) ${alignCls(c)}`}>
                  {c.header}
                </th>
              ))}
            </tr>
          </thead>
          <tbody>
            {rows.map((row) => (
              <tr key={keyOf(row)} {...rowProps(row)}
                className={`border-b border-(--color-line) last:border-0 ${clickable ? 'cursor-pointer hover:bg-(--bg-subtle)' : ''}`}>
                {columns.map((c) => (
                  <td key={c.key} className={`px-3 py-2 align-top text-(--color-ink) ${alignCls(c)}`}>{c.render(row)}</td>
                ))}
              </tr>
            ))}
          </tbody>
        </table>
      </div>

      {/* Schmal: je Zeile eine Karte, alle Felder als Label→Wert (nichts weglassen). */}
      <ul className="space-y-2 md:hidden">
        {rows.map((row) => (
          <li key={keyOf(row)}>
            <div {...rowProps(row)}
              className={`rounded-(--radius-lg) border border-(--color-line) bg-(--color-surface-raised) p-3 ${clickable ? 'cursor-pointer' : ''}`}>
              <dl className="space-y-1">
                {columns.filter((c) => !c.hideOnCard).map((c) => (
                  <div key={c.key} className="flex items-baseline justify-between gap-3">
                    <dt className="text-2xs font-semibold uppercase tracking-wider text-(--color-ink-muted)">{c.header}</dt>
                    <dd className={`text-sm text-(--color-ink) ${c.mono ? 'font-mono tabular-nums' : 'text-right'}`}>{c.render(row)}</dd>
                  </div>
                ))}
              </dl>
            </div>
          </li>
        ))}
      </ul>
    </>
  )
}
