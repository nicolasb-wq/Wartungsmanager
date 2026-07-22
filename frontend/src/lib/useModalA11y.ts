// A11y-Fundament für modale Dialoge (ADR-0027/Seq-11): Fokus-Falle (Tab bleibt im
// Dialog), Escape schließt, und der Fokus kehrt beim Schließen zum auslösenden
// Element zurück. Liefert ein Ref, das an den Dialog-Container gehängt wird.
import { useEffect, useRef } from 'react'

const FOCUSABLE =
  'a[href],button:not([disabled]),textarea:not([disabled]),input:not([disabled]),' +
  'select:not([disabled]),[tabindex]:not([tabindex="-1"])'

export function useModalA11y<T extends HTMLElement>(onClose: () => void) {
  const ref = useRef<T>(null)
  // onClose per Ref, damit die Escape-Behandlung nie eine veraltete Closure ruft.
  const onCloseRef = useRef(onClose)
  onCloseRef.current = onClose

  useEffect(() => {
    const restoreTo = document.activeElement as HTMLElement | null
    const el = ref.current

    const onKey = (e: KeyboardEvent) => {
      if (e.key === 'Escape') { e.preventDefault(); onCloseRef.current(); return }
      if (e.key !== 'Tab' || !el) return
      const focusable = Array.from(el.querySelectorAll<HTMLElement>(FOCUSABLE))
        .filter((n) => n.offsetParent !== null)   // nur sichtbare
      if (focusable.length === 0) return
      const first = focusable[0], last = focusable[focusable.length - 1]
      if (e.shiftKey && document.activeElement === first) { e.preventDefault(); last.focus() }
      else if (!e.shiftKey && document.activeElement === last) { e.preventDefault(); first.focus() }
    }

    document.addEventListener('keydown', onKey)
    return () => {
      document.removeEventListener('keydown', onKey)
      restoreTo?.focus?.()   // Fokus zurück zum Auslöser
    }
  }, [])

  return ref
}
