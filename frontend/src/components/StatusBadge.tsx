// Design-System §9.2 — Status-Badge: IMMER Punkt + Text, nie nur Farbe.
// Token-getrieben (--status-*, --status-*-bg aus tokens.css); die feste Zuordnung
// „Status → Ton" liegt zentral in lib/statusBadge.ts, damit ein „Bezahlt" überall
// gleich aussieht. Farbe/Fläche/Schriftgröße kommen ausschließlich aus Tokens.

export type StatusTone = 'ok' | 'due' | 'over' | 'info' | 'active' | 'idle'

export default function StatusBadge({ tone, label, testid }: {
  tone: StatusTone
  label: string
  testid?: string
}) {
  return (
    <span
      data-testid={testid}
      className="inline-flex items-center gap-1.5 rounded-(--radius-sm) px-2 py-0.5 font-semibold uppercase tracking-wide"
      style={{
        color: `var(--status-${tone})`,
        backgroundColor: `var(--status-${tone}-bg)`,
        fontSize: 'var(--text-2xs)',
      }}
    >
      <span
        aria-hidden="true"
        className="inline-block size-1.5 rounded-full"
        style={{ backgroundColor: `var(--status-${tone})` }}
      />
      {label}
    </span>
  )
}
