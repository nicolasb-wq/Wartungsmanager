// Primitive: Button (Design-Phase 0). Kapselt die bisher über die Seiten verteilten
// Roh-<button>-Klassen. Zustände laut ui-design.md: Normal/Hover/Aktiv/Fokus/Deaktiviert +
// Ladezustand MIT UNVERÄNDERTER BREITE (Spinner erst nach --spinner-delay = 400 ms).
// Fokus kommt global über :focus-visible (index.css). Nur Tokens, keine Rohwerte.
import { useEffect, useRef, useState, type ButtonHTMLAttributes, type ReactNode } from 'react'

type Variant = 'primary' | 'secondary' | 'ghost' | 'danger'
type Size = 'sm' | 'md' | 'lg'

export interface ButtonProps extends ButtonHTMLAttributes<HTMLButtonElement> {
  variant?: Variant
  size?: Size
  /** Ladezustand: Button deaktiviert; Spinner erscheint erst nach 400 ms (kein Flackern). */
  loading?: boolean
  /** Nur-Icon-Button (quadratisch); braucht `aria-label`. */
  iconOnly?: boolean
  leadingIcon?: ReactNode
  trailingIcon?: ReactNode
}

const VARIANT: Record<Variant, string> = {
  primary: 'bg-(--color-accent) text-(--color-accent-ink) hover:bg-(--primary-hover) active:bg-(--primary-hover)',
  secondary: 'border border-(--color-line) text-(--color-ink) bg-(--color-surface-raised) hover:bg-(--bg-subtle) active:bg-(--bg-inset)',
  ghost: 'text-(--color-accent) hover:bg-(--primary-subtle) active:bg-(--primary-subtle)',
  danger: 'bg-(--color-overdue) text-(--text-inverse) hover:opacity-90 active:opacity-80',
}
const SIZE: Record<Size, string> = {
  sm: 'min-h-8 px-2.5 text-xs gap-1.5',
  md: 'min-h-10 px-3.5 text-sm gap-2',
  lg: 'min-h-11 px-4 text-base gap-2',
}
const ICON_SIZE: Record<Size, string> = { sm: 'min-h-8 w-8', md: 'min-h-10 w-10', lg: 'min-h-11 w-11' }

export function Button({
  variant = 'primary', size = 'md', loading = false, iconOnly = false,
  leadingIcon, trailingIcon, disabled, children, className = '', type = 'button', ...rest
}: ButtonProps) {
  // Spinner erst nach 400 ms zeigen — verhindert Flackern bei schnellen Aktionen (ui-design.md).
  const [showSpinner, setShowSpinner] = useState(false)
  const t = useRef<ReturnType<typeof setTimeout> | null>(null)
  useEffect(() => {
    if (loading) { t.current = setTimeout(() => setShowSpinner(true), 400) }
    else { setShowSpinner(false); if (t.current) clearTimeout(t.current) }
    return () => { if (t.current) clearTimeout(t.current) }
  }, [loading])

  const base = 'relative inline-flex items-center justify-center rounded-(--radius-md) font-medium ' +
    'transition-colors disabled:opacity-45 disabled:cursor-not-allowed select-none'
  const shape = iconOnly ? ICON_SIZE[size] : SIZE[size]

  return (
    <button
      type={type}
      disabled={disabled || loading}
      aria-busy={loading || undefined}
      className={`${base} ${shape} ${VARIANT[variant]} ${className}`}
      {...rest}
    >
      {showSpinner && (
        <span aria-hidden="true"
          className="absolute inset-0 flex items-center justify-center">
          <span className="size-4 animate-spin rounded-full border-2 border-current border-r-transparent" />
        </span>
      )}
      {/* Inhalt behält die Breite; im Spinner-Zustand nur unsichtbar (kein Layoutsprung). */}
      <span className={`inline-flex items-center ${iconOnly ? '' : 'gap-2'} ${showSpinner ? 'invisible' : ''}`}>
        {leadingIcon}
        {!iconOnly && children}
        {iconOnly && children}
        {trailingIcon}
      </span>
    </button>
  )
}
