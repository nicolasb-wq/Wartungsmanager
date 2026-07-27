// D3b — kleiner Auswahl-Dialog: Lagerartikel suchen und in eine Position übernehmen.
// Genutzt von Rechnung (mit Lager-Abgang beim Stellen) und Angebot (nur Preis übernehmen).
import { useQuery } from '@tanstack/react-query'
import { useState } from 'react'
import { materialsApi } from '../api'
import { formatCents } from '../lib/money'
import type { MaterialRow } from '../api/types'

export default function MaterialPicker({ onPick, onClose }:
  { onPick: (m: MaterialRow) => void; onClose: () => void }) {
  const q = useQuery({ queryKey: ['materials'], queryFn: materialsApi.list })
  const [search, setSearch] = useState('')
  const treffer = (q.data ?? [])
    .filter((m) => m.active && m.name.toLowerCase().includes(search.toLowerCase()))

  return (
    <div className="mt-2 rounded-lg border border-(--color-accent) bg-(--color-surface-raised) p-3">
      <div className="flex items-center justify-between gap-2">
        <p className="text-sm font-medium">Material aus dem Lager</p>
        <button onClick={onClose} className="text-sm text-(--color-ink-muted) hover:underline">Schließen</button>
      </div>
      <input value={search} onChange={(e) => setSearch(e.target.value)} placeholder="Artikel suchen …" autoFocus
        className="mt-2 w-full rounded border border-(--color-line) bg-(--color-surface) px-3 py-2 text-sm" />
      {q.isPending && <p role="status" className="mt-2 text-sm text-(--color-ink-muted)">Lädt …</p>}
      {q.isError && (
        <p role="alert" className="mt-2 text-sm text-(--color-warn)">
          Die Artikelliste konnte nicht geladen werden.
        </p>
      )}
      {q.isSuccess && treffer.length === 0 && (
        <p className="mt-2 text-sm text-(--color-ink-muted)">Keine Artikel — erst im Lager anlegen.</p>
      )}
      <ul className="mt-2 max-h-56 divide-y divide-(--color-line) overflow-y-auto">
        {treffer.map((m) => (
          <li key={m.id} className="flex items-center justify-between gap-2 py-2 text-sm">
            <span>
              <span className="font-medium">{m.name}</span>
              <span className="ml-2 text-xs text-(--color-ink-muted)">
                Bestand {m.stock.toLocaleString('de-DE', { maximumFractionDigits: 2 })} {m.unit} · {formatCents(m.salePriceCents)}
              </span>
            </span>
            <button onClick={() => onPick(m)}
              className="shrink-0 rounded border border-(--color-accent) px-2.5 py-1 text-sm font-medium text-(--color-accent)">
              Übernehmen
            </button>
          </li>
        ))}
      </ul>
    </div>
  )
}
