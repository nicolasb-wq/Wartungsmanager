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

    // Sichtbar = hat eine Box (offsetParent) ODER ist `position:fixed` (deren
    // offsetParent ist IMMER null — sonst fiele ein fixiertes Bedienelement im
    // Dialog stillschweigend aus dem Tab-Zyklus).
    const sichtbar = (n: HTMLElement) => {
      if (n.offsetParent !== null) return true
      // `position:fixed` hat immer offsetParent===null; nur dann noch den Stil prüfen,
      // damit ein fixiertes, aber ausgeblendetes (display:none/visibility:hidden)
      // Element NICHT fälschlich in den Tab-Zyklus gerät (fokussieren wäre ein No-op,
      // das das Umbrechen der Falle stoppt).
      const s = getComputedStyle(n)
      return s.position === 'fixed' && s.display !== 'none' && s.visibility !== 'hidden'
    }
    const focusablesOf = (root: HTMLElement) =>
      Array.from(root.querySelectorAll<HTMLElement>(FOCUSABLE)).filter(sichtbar)

    // Fokus beim Öffnen IN den Dialog holen — sonst bliebe er auf dem (nun
    // verdeckten) Auslöser, und Tab könnte in den Hintergrund entkommen, bis
    // erstmals ein Rand der Falle erreicht wird. Einen bereits im Dialog
    // gesetzten Fokus (z. B. autoFocus) respektieren wir.
    if (el && !el.contains(document.activeElement)) {
      (focusablesOf(el)[0] ?? el).focus()
    }

    const onKey = (e: KeyboardEvent) => {
      if (e.key === 'Escape') { e.preventDefault(); onCloseRef.current(); return }
      if (e.key !== 'Tab' || !el) return
      const focusable = focusablesOf(el)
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
