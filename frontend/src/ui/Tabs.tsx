// Primitive: Tabs (Design-Phase 0) — ECHTE ARIA-Tabs (role=tablist/tab/tabpanel), anders als die
// bisherigen NavLink-„Tabs". Roving-Tabindex + Pfeiltasten/Home/End, aria-selected. Unterstrich-Stil.
import { useRef, type KeyboardEvent, type ReactNode } from 'react'

export interface TabItem { id: string; label: ReactNode; disabled?: boolean }

export interface TabsProps {
  tabs: TabItem[]
  value: string
  onChange: (id: string) => void
  /** id-Präfix für die ARIA-Verknüpfung tab↔panel. */
  idBase?: string
  'aria-label'?: string
}

export function Tabs({ tabs, value, onChange, idBase = 'tabs', 'aria-label': ariaLabel }: TabsProps) {
  const refs = useRef<(HTMLButtonElement | null)[]>([])
  const enabled = tabs.map((t, i) => ({ t, i })).filter((x) => !x.t.disabled)

  const onKeyDown = (e: KeyboardEvent<HTMLDivElement>) => {
    const pos = enabled.findIndex((x) => x.t.id === value)
    if (pos < 0) return
    let next = pos
    if (e.key === 'ArrowRight' || e.key === 'ArrowDown') next = (pos + 1) % enabled.length
    else if (e.key === 'ArrowLeft' || e.key === 'ArrowUp') next = (pos - 1 + enabled.length) % enabled.length
    else if (e.key === 'Home') next = 0
    else if (e.key === 'End') next = enabled.length - 1
    else return
    e.preventDefault()
    const target = enabled[next]
    onChange(target.t.id)
    refs.current[target.i]?.focus()
  }

  return (
    <div role="tablist" aria-label={ariaLabel} onKeyDown={onKeyDown}
      className="flex gap-1 overflow-x-auto border-b border-(--color-line)">
      {tabs.map((t, i) => {
        const selected = t.id === value
        return (
          <button
            key={t.id}
            ref={(el) => { refs.current[i] = el }}
            role="tab"
            id={`${idBase}-tab-${t.id}`}
            aria-selected={selected}
            aria-controls={`${idBase}-panel-${t.id}`}
            tabIndex={selected ? 0 : -1}
            disabled={t.disabled}
            onClick={() => onChange(t.id)}
            className={`-mb-px min-h-11 whitespace-nowrap border-b-2 px-3 py-2 text-sm disabled:opacity-45 ${
              selected
                ? 'border-(--color-accent) font-medium text-(--color-ink)'
                : 'border-transparent text-(--color-ink-muted) hover:text-(--color-ink)'
            }`}
          >
            {t.label}
          </button>
        )
      })}
    </div>
  )
}

/** Panel zum aktiven Tab. Nur das aktive Panel rendern (aria-labelledby verweist auf den Tab). */
export function TabPanel({ id, idBase = 'tabs', children }: { id: string; idBase?: string; children: ReactNode }) {
  return (
    <div role="tabpanel" id={`${idBase}-panel-${id}`} aria-labelledby={`${idBase}-tab-${id}`} tabIndex={0}
      className="focus:outline-none">
      {children}
    </div>
  )
}
