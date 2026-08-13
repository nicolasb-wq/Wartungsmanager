// Primitive: Formularfelder (Design-Phase 0). Einspaltig, Label ÜBER dem Feld, nie Platzhalter
// als Label (ui-design.md Regel 6). Fehler im Bereich (role="alert"), aria-invalid am Feld.
// Fokus global über :focus-visible. Nur Tokens.
import { useId, forwardRef, type InputHTMLAttributes, type SelectHTMLAttributes, type TextareaHTMLAttributes, type ReactNode } from 'react'

const CONTROL =
  'w-full rounded-(--radius-md) border border-(--color-line) bg-(--color-surface-raised) ' +
  'px-3 py-2 text-(--color-ink) placeholder:text-(--color-ink-muted) ' +
  'focus-visible:border-(--color-accent) aria-[invalid=true]:border-(--color-overdue) ' +
  'disabled:opacity-45 disabled:cursor-not-allowed'
// Mobil ≥16px Schrift (ui-design.md Regel 7) gegen iOS-Auto-Zoom; Touch-Höhe ≥44px.
const SIZING = 'text-base min-h-11'

export interface FieldProps {
  label: ReactNode
  htmlFor?: string
  hint?: ReactNode
  error?: ReactNode
  required?: boolean
  children: (props: { id: string; describedBy?: string; invalid: boolean }) => ReactNode
}

/** Feld-Hülle: Label + optionaler Hinweis + Fehler. Reicht id/aria an das Control durch. */
export function Field({ label, hint, error, required, children }: FieldProps) {
  const id = useId()
  const hintId = `${id}-hint`
  const errId = `${id}-err`
  const describedBy = [error ? errId : null, hint ? hintId : null].filter(Boolean).join(' ') || undefined
  return (
    <div className="flex flex-col gap-1.5">
      <label htmlFor={id} className="text-sm font-medium text-(--color-ink)">
        {label}{required && <span aria-hidden="true" className="text-(--color-overdue)"> *</span>}
      </label>
      {children({ id, describedBy, invalid: !!error })}
      {hint && !error && <p id={hintId} className="text-xs text-(--color-ink-muted)">{hint}</p>}
      {error && <p id={errId} role="alert" className="text-xs text-(--color-overdue)">{error}</p>}
    </div>
  )
}

export const Input = forwardRef<HTMLInputElement, InputHTMLAttributes<HTMLInputElement>>(
  function Input({ className = '', ...rest }, ref) {
    return <input ref={ref} className={`${CONTROL} ${SIZING} ${className}`} {...rest} />
  },
)

export const Textarea = forwardRef<HTMLTextAreaElement, TextareaHTMLAttributes<HTMLTextAreaElement>>(
  function Textarea({ className = '', rows = 4, ...rest }, ref) {
    return <textarea ref={ref} rows={rows} className={`${CONTROL} text-base resize-y ${className}`} {...rest} />
  },
)

export const Select = forwardRef<HTMLSelectElement, SelectHTMLAttributes<HTMLSelectElement>>(
  function Select({ className = '', children, ...rest }, ref) {
    return <select ref={ref} className={`${CONTROL} ${SIZING} ${className}`} {...rest}>{children}</select>
  },
)
