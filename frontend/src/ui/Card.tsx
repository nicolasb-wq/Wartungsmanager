// Primitive: Card (Design-Phase 0). Ersetzt das über die Seiten wiederholte
// `rounded-lg border border-(--color-line) bg-(--color-surface-raised) p-4`-Muster.
// Dezent gerundet (Konzept-Linie, nicht 0px). Optionale Elevation via --shadow-*.
import type { HTMLAttributes, ReactNode } from 'react'

type Elevation = 'none' | 'sm' | 'md' | 'lg'
const ELEV: Record<Elevation, string> = {
  none: '', sm: 'shadow-(--shadow-sm)', md: 'shadow-(--shadow-md)', lg: 'shadow-(--shadow-lg)',
}

export interface CardProps extends HTMLAttributes<HTMLDivElement> {
  elevation?: Elevation
  /** Kompaktere Innenabstände für dichte Desktop-Ansichten. */
  dense?: boolean
}

export function Card({ elevation = 'none', dense = false, className = '', children, ...rest }: CardProps) {
  return (
    <div
      className={`rounded-(--radius-lg) border border-(--color-line) bg-(--color-surface-raised) ${
        dense ? 'p-3' : 'p-4'} ${ELEV[elevation]} ${className}`}
      {...rest}
    >
      {children}
    </div>
  )
}

export function CardKicker({ children }: { children: ReactNode }) {
  return <div className="text-2xs font-semibold uppercase tracking-wider text-(--color-accent)">{children}</div>
}
export function CardTitle({ children }: { children: ReactNode }) {
  return <h3 className="text-md font-semibold text-(--color-ink)">{children}</h3>
}
export function CardBody({ children }: { children: ReactNode }) {
  return <div className="text-sm text-(--color-ink-muted)">{children}</div>
}
export function CardMeta({ children }: { children: ReactNode }) {
  return <div className="flex items-center gap-1.5 text-xs text-(--color-ink-muted)">{children}</div>
}
