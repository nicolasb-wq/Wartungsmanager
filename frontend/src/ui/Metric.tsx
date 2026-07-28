// Primitive: Metric / KPI-Kachel (Design-Phase 0) — für die rollenbasierten Dashboards
// (Konzept). Große Zahl + Label + optionaler Trend/Ton. Ton trägt Farbe UND bleibt über den
// Text lesbar (Design-Regel 2: Farbe nie allein bedeutungstragend).
import type { ReactNode } from 'react'

type Tone = 'neutral' | 'ok' | 'warn' | 'over' | 'info'
const TONE: Record<Tone, string> = {
  neutral: 'text-(--color-ink)',
  ok: 'text-(--status-ok)',
  warn: 'text-(--status-due)',
  over: 'text-(--status-over)',
  info: 'text-(--status-info)',
}

export interface MetricProps {
  label: ReactNode
  value: ReactNode
  /** Zusatzzeile unter dem Wert (z. B. „6 Rechnungen > 30 Tage"). */
  sub?: ReactNode
  tone?: Tone
  icon?: ReactNode
}

export function Metric({ label, value, sub, tone = 'neutral', icon }: MetricProps) {
  return (
    <div className="flex items-start gap-3">
      {icon && <span aria-hidden="true" className="mt-0.5 text-(--color-ink-muted)">{icon}</span>}
      <div className="min-w-0">
        <div className={`text-2xl font-semibold tabular-nums ${TONE[tone]}`}>{value}</div>
        <div className="text-sm font-medium text-(--color-ink)">{label}</div>
        {sub && <div className="text-xs text-(--color-ink-muted)">{sub}</div>}
      </div>
    </div>
  )
}
