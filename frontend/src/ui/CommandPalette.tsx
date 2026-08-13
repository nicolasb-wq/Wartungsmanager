// Command Palette (⌘K) — globale Suche + Schnellaktionen (Design-Roadmap, additiv).
// Modal mit Fokus-Falle/Escape (useModalA11y). Combobox-Muster: Eingabe filtert live, Pfeil hoch/runter
// wählt, Enter führt aus. Rollen-Filterung passiert beim Aufrufer (nur erlaubte Kommandos reingeben).
// v1: Ziele (Navigation) + Aktionen. Datensuche (Kunde/Anlage/Seriennummer) folgt mit Such-Endpoint.
import { useMemo, useRef, useState, type KeyboardEvent, type ReactNode } from 'react'
import { useModalA11y } from '../lib/useModalA11y'

export interface Command {
  id: string
  label: string
  hint?: string
  group: string
  icon?: ReactNode
  keywords?: string
  run: () => void
}

export interface CommandPaletteProps {
  open: boolean
  onClose: () => void
  commands: Command[]
  placeholder?: string
}

export function CommandPalette(props: CommandPaletteProps) {
  if (!props.open) return null
  return <Palette {...props} />
}

function Palette({ onClose, commands, placeholder = 'Suchen oder Befehl …' }: CommandPaletteProps) {
  const ref = useModalA11y<HTMLDivElement>(onClose)
  const [q, setQ] = useState('')
  const [active, setActive] = useState(0)
  const listRef = useRef<HTMLUListElement>(null)

  const filtered = useMemo(() => {
    const needle = q.trim().toLowerCase()
    if (!needle) return commands
    return commands.filter((c) =>
      (c.label + ' ' + (c.keywords ?? '') + ' ' + (c.hint ?? '')).toLowerCase().includes(needle))
  }, [q, commands])

  // Nach Gruppe ordnen, aber flachen Index für die Tastatur behalten.
  const groups = useMemo(() => {
    const map = new Map<string, Command[]>()
    for (const c of filtered) { const a = map.get(c.group) ?? []; a.push(c); map.set(c.group, a) }
    return [...map.entries()]
  }, [filtered])

  const clamp = (i: number) => Math.max(0, Math.min(i, filtered.length - 1))
  const runAt = (i: number) => { const c = filtered[i]; if (c) { onClose(); c.run() } }

  const onKeyDown = (e: KeyboardEvent) => {
    if (e.key === 'ArrowDown') { e.preventDefault(); setActive((i) => clamp(i + 1)) }
    else if (e.key === 'ArrowUp') { e.preventDefault(); setActive((i) => clamp(i - 1)) }
    else if (e.key === 'Enter') { e.preventDefault(); runAt(active) }
    else if (e.key === 'Escape') { e.preventDefault(); onClose() }
  }

  const activeId = filtered[active] ? `cmd-opt-${filtered[active].id}` : undefined

  return (
    <div className="fixed inset-0 z-(--z-modal) flex items-start justify-center p-4 pt-[12vh]">
      <button type="button" aria-label="Schließen" onClick={onClose} className="absolute inset-0 bg-black/40" />
      <div ref={ref} role="dialog" aria-modal="true" aria-label="Suchen und Befehle"
        className="relative flex w-full max-w-xl flex-col overflow-hidden rounded-(--radius-lg) border border-(--color-line) bg-(--color-surface-raised) shadow-(--shadow-lg)">
        <input
          autoFocus
          value={q}
          onChange={(e) => { setQ(e.target.value); setActive(0) }}
          onKeyDown={onKeyDown}
          role="combobox"
          aria-expanded="true"
          aria-controls="cmd-listbox"
          aria-activedescendant={activeId}
          aria-autocomplete="list"
          placeholder={placeholder}
          data-testid="command-input"
          className="w-full border-b border-(--color-line) bg-transparent px-4 py-3 text-base text-(--color-ink) placeholder:text-(--color-ink-muted) focus:outline-none"
        />
        <ul ref={listRef} id="cmd-listbox" role="listbox" aria-label="Ergebnisse"
          className="max-h-[50vh] overflow-y-auto p-1">
          {filtered.length === 0 && (
            <li className="px-3 py-6 text-center text-sm text-(--color-ink-muted)">
              Keine Treffer für „{q}"
            </li>
          )}
          {groups.map(([group, items]) => (
            <li key={group}>
              <div className="px-3 pb-1 pt-2 text-2xs font-semibold uppercase tracking-wider text-(--color-ink-muted)">{group}</div>
              <ul>
                {items.map((c) => {
                  const idx = filtered.indexOf(c)
                  const isActive = idx === active
                  return (
                    <li
                      key={c.id}
                      id={`cmd-opt-${c.id}`}
                      role="option"
                      aria-selected={isActive}
                      onMouseEnter={() => setActive(idx)}
                      onClick={() => runAt(idx)}
                      className={`flex cursor-pointer items-center gap-3 rounded-(--radius-md) px-3 py-2 text-sm ${
                        isActive ? 'bg-(--primary-subtle) text-(--color-ink)' : 'text-(--color-ink)'}`}
                    >
                      {c.icon && <span aria-hidden="true" className="text-(--color-ink-muted)">{c.icon}</span>}
                      <span className="flex-1">{c.label}</span>
                      {c.hint && <span className="text-xs text-(--color-ink-muted)">{c.hint}</span>}
                    </li>
                  )
                })}
              </ul>
            </li>
          ))}
        </ul>
      </div>
    </div>
  )
}
