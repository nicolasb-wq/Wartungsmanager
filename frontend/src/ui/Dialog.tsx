// Primitive: Dialog (Design-Phase 0) — modaler Overlay-Dialog. Kapselt das bisher pro Seite
// inline gebaute Muster (Protokoll.tsx u. a.) und nutzt die vorhandene Fokus-Falle useModalA11y
// (Tab-Falle, Escape schließt, Fokus-Rückgabe). role=dialog/aria-modal, betitelt via aria-labelledby.
import { useId, type ReactNode } from 'react'
import { useModalA11y } from '../lib/useModalA11y'

export interface DialogProps {
  open: boolean
  onClose: () => void
  title: ReactNode
  children: ReactNode
  /** Aktionsleiste (Buttons) unten rechts. */
  actions?: ReactNode
}

export function Dialog({ open, onClose, title, children, actions }: DialogProps) {
  if (!open) return null
  return <DialogInner onClose={onClose} title={title} actions={actions}>{children}</DialogInner>
}

function DialogInner({ onClose, title, children, actions }: Omit<DialogProps, 'open'>) {
  const ref = useModalA11y<HTMLDivElement>(onClose)
  const titleId = useId()
  return (
    <div className="fixed inset-0 z-(--z-modal) flex items-center justify-center p-4">
      <button type="button" aria-label="Dialog schließen" onClick={onClose}
        className="absolute inset-0 bg-black/40" />
      <div ref={ref} role="dialog" aria-modal="true" aria-labelledby={titleId}
        className="relative w-full max-w-md rounded-(--radius-lg) border border-(--color-line) bg-(--color-surface-raised) p-4 shadow-(--shadow-lg)">
        <h2 id={titleId} className="text-lg font-semibold text-(--color-ink)">{title}</h2>
        <div className="mt-3 text-sm text-(--color-ink)">{children}</div>
        {actions && <div className="mt-4 flex justify-end gap-2">{actions}</div>}
      </div>
    </div>
  )
}
