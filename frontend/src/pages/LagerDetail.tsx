// D3 (ADR-0066) — Artikel-Detail (Büro-only): Stammdaten bearbeiten, Bestandsbewegung buchen
// (Zugang/Abgang/Korrektur) und die Bewegungshistorie sehen. Bestand ändert sich nur über
// Bewegungen; ein Abgang unter 0 wird abgewiesen.
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { useEffect, useState } from 'react'
import { Link, useParams } from 'react-router-dom'
import { materialsApi } from '../api'
import { ApiError } from '../api/http/client'
import { ListSkeleton, LoadError } from '../components/ListStates'
import { formatCents, parseEuroToCents } from '../lib/money'
import type { MovementReason } from '../api/types'

const REASON_LABEL: Record<MovementReason, string> = {
  purchase: 'Zugang (Lieferung)', consumption: 'Abgang (Entnahme)', correction: 'Korrektur',
}

// Praktische Buchungsarten: Grund + Vorzeichen.
const KINDS: { key: string; label: string; reason: MovementReason; sign: 1 | -1 }[] = [
  { key: 'in', label: 'Zugang (Lieferung)', reason: 'purchase', sign: 1 },
  { key: 'out', label: 'Abgang (Entnahme)', reason: 'consumption', sign: -1 },
  { key: 'corr+', label: 'Korrektur +', reason: 'correction', sign: 1 },
  { key: 'corr-', label: 'Korrektur −', reason: 'correction', sign: -1 },
]

function formatQty(n: number): string {
  return n.toLocaleString('de-DE', { maximumFractionDigits: 2 })
}

export default function LagerDetail() {
  const { id = '' } = useParams()
  const qc = useQueryClient()
  const q = useQuery({ queryKey: ['material', id], queryFn: () => materialsApi.get(id) })

  // Stammdaten-Formular.
  const [name, setName] = useState('')
  const [unit, setUnit] = useState('')
  const [minStock, setMinStock] = useState('')
  const [purchase, setPurchase] = useState('')
  const [sale, setSale] = useState('')
  const [active, setActive] = useState(true)
  useEffect(() => {
    if (!q.data) return
    setName(q.data.name); setUnit(q.data.unit)
    setMinStock(String(q.data.minStock).replace('.', ','))
    setPurchase((q.data.purchasePriceCents / 100).toFixed(2).replace('.', ','))
    setSale((q.data.salePriceCents / 100).toFixed(2).replace('.', ','))
    setActive(q.data.active)
  }, [q.data])

  const save = useMutation({
    mutationFn: () => materialsApi.update(id, {
      name: name.trim(), unit: unit.trim() || 'Stk',
      minStock: Number(minStock.replace(',', '.')) || 0,
      purchasePriceCents: parseEuroToCents(purchase) ?? 0,
      salePriceCents: parseEuroToCents(sale) ?? 0,
      active,
    }),
    onSuccess: () => { qc.invalidateQueries({ queryKey: ['material', id] }); qc.invalidateQueries({ queryKey: ['materials'] }) },
  })

  // Bewegungs-Formular.
  const [kind, setKind] = useState('in')
  const [menge, setMenge] = useState('')
  const [note, setNote] = useState('')
  const move = useMutation({
    mutationFn: () => {
      const k = KINDS.find((x) => x.key === kind)!
      const qty = Number(menge.replace(',', '.')) || 0
      return materialsApi.addMovement(id, { delta: k.sign * qty, reason: k.reason, note: note.trim() || undefined })
    },
    onSuccess: () => {
      setMenge(''); setNote('')
      qc.invalidateQueries({ queryKey: ['material', id] }); qc.invalidateQueries({ queryKey: ['materials'] })
    },
  })

  if (q.isPending) return <div className="mt-4"><ListSkeleton rows={4} label="Artikel wird geladen …" /></div>
  // Ladefehler (Netz/Server) NICHT mit „nicht gefunden" verwechseln — ersterer ist
  // wiederholbar, letzterer nicht.
  if (q.isError) return (
    <div className="mt-4"><LoadError message="Artikel konnte nicht geladen werden." onRetry={() => void q.refetch()} /></div>
  )
  if (!q.data) return <p role="alert" className="mt-4 text-sm text-(--color-warn)">Artikel nicht gefunden.</p>
  const m = q.data
  const feld = 'mt-1 w-full rounded border border-(--color-line) bg-(--color-surface) px-3 py-2 text-sm'
  const mengeGueltig = Number(menge.replace(',', '.')) > 0

  return (
    <section className="mx-auto max-w-3xl">
      <Link to="/lager" className="text-sm text-(--color-accent) hover:underline">← Lager</Link>
      <div className="mt-1 flex flex-wrap items-baseline justify-between gap-2">
        <h1 className="text-xl font-semibold">{m.name}</h1>
        <span className={`text-lg font-semibold tabular-nums ${m.isLow ? 'text-(--color-overdue)' : ''}`}>
          {formatQty(m.stock)} {m.unit}{m.isLow ? ' · nachbestellen' : ''}
        </span>
      </div>

      {/* Bestandsbewegung */}
      <div className="mt-4 rounded-lg border border-(--color-line) bg-(--color-surface-raised) p-4">
        <p className="text-sm font-medium">Bestandsbewegung buchen</p>
        <div className="mt-2 flex flex-wrap items-end gap-2">
          <label className="text-sm text-(--color-ink-muted)">Art
            <select value={kind} onChange={(e) => setKind(e.target.value)}
              className="mt-1 block rounded border border-(--color-line) bg-(--color-surface) px-3 py-2 text-sm">
              {KINDS.map((k) => <option key={k.key} value={k.key}>{k.label}</option>)}
            </select>
          </label>
          <label className="text-sm text-(--color-ink-muted)">Menge ({m.unit})
            <input value={menge} onChange={(e) => setMenge(e.target.value)} inputMode="decimal" placeholder="0"
              className="mt-1 block w-24 rounded border border-(--color-line) bg-(--color-surface) px-3 py-2 text-sm" />
          </label>
          <label className="flex-1 text-sm text-(--color-ink-muted)">Notiz (optional)
            <input value={note} onChange={(e) => setNote(e.target.value)} placeholder="z. B. Lieferschein-Nr."
              className="mt-1 block w-full rounded border border-(--color-line) bg-(--color-surface) px-3 py-2 text-sm" />
          </label>
          <button onClick={() => move.mutate()} disabled={!mengeGueltig || move.isPending}
            className="rounded bg-(--color-accent) px-3 py-2 text-sm font-medium text-(--color-accent-ink) disabled:opacity-40">
            Buchen
          </button>
        </div>
        {move.isError && (
          <p role="alert" className="mt-2 text-sm text-(--color-overdue)">
            {move.error instanceof ApiError ? move.error.message : 'Buchen fehlgeschlagen.'}
          </p>
        )}
      </div>

      {/* Historie */}
      {m.movements.length > 0 && (
        <div className="mt-4 overflow-x-auto rounded-lg border border-(--color-line)">
          <table className="w-full text-sm">
            <thead>
              <tr className="border-b border-(--color-line) text-left text-(--color-ink-muted)">
                <th className="p-2 font-medium">Datum</th>
                <th className="p-2 font-medium">Art</th>
                <th className="p-2 text-right font-medium">Menge</th>
                <th className="p-2 font-medium">Notiz</th>
              </tr>
            </thead>
            <tbody>
              {m.movements.map((mv) => (
                <tr key={mv.id} className="border-b border-(--color-line) last:border-0">
                  <td className="p-2 text-(--color-ink-muted)">{new Date(mv.createdAt).toLocaleString('de-DE')}</td>
                  <td className="p-2">{REASON_LABEL[mv.reason]}</td>
                  <td className={`p-2 text-right tabular-nums ${mv.delta < 0 ? 'text-(--color-warn)' : 'text-(--color-ok)'}`}>
                    {mv.delta > 0 ? '+' : ''}{formatQty(mv.delta)} {m.unit}
                  </td>
                  <td className="p-2 text-(--color-ink-muted)">{mv.note ?? '—'}</td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}

      {/* Stammdaten */}
      <details className="mt-4 rounded-lg border border-(--color-line) bg-(--color-surface-raised) p-4">
        <summary className="cursor-pointer text-sm font-medium">Stammdaten bearbeiten</summary>
        <div className="mt-3 grid grid-cols-1 gap-2 sm:grid-cols-2">
          <label className="block text-sm text-(--color-ink-muted)">Name
            <input className={feld} value={name} onChange={(e) => setName(e.target.value)} />
          </label>
          <label className="block text-sm text-(--color-ink-muted)">Einheit
            <input className={feld} value={unit} onChange={(e) => setUnit(e.target.value)} />
          </label>
          <label className="block text-sm text-(--color-ink-muted)">Mindestbestand
            <input className={feld} inputMode="decimal" value={minStock} onChange={(e) => setMinStock(e.target.value)} />
          </label>
          <div />
          <label className="block text-sm text-(--color-ink-muted)">Einkaufspreis (netto)
            <input className={feld} inputMode="decimal" value={purchase} onChange={(e) => setPurchase(e.target.value)} />
          </label>
          <label className="block text-sm text-(--color-ink-muted)">Verkaufspreis (netto)
            <input className={feld} inputMode="decimal" value={sale} onChange={(e) => setSale(e.target.value)} />
          </label>
        </div>
        <label className="mt-2 flex items-center gap-2 text-sm">
          <input type="checkbox" checked={active} onChange={(e) => setActive(e.target.checked)} />
          <span>Aktiv (Häkchen entfernen = ausmustern; bleibt für die Historie erhalten)</span>
        </label>
        <div className="mt-3 flex items-center gap-3">
          <button onClick={() => save.mutate()} disabled={save.isPending || name.trim() === ''}
            className="rounded bg-(--color-accent) px-3 py-2 text-sm font-medium text-(--color-accent-ink) disabled:opacity-40">
            {save.isPending ? 'Speichert …' : 'Speichern'}
          </button>
          {save.isSuccess && !save.isPending && <span role="status" className="text-sm text-(--color-ok)">Gespeichert ✓</span>}
          {save.isError && (
            <span role="alert" className="text-sm text-(--color-overdue)">
              {save.error instanceof ApiError ? save.error.message : 'Speichern fehlgeschlagen.'}
            </span>
          )}
          <span className="ml-auto text-xs text-(--color-ink-muted)">Verkaufspreis aktuell: {formatCents(m.salePriceCents)}</span>
        </div>
      </details>
    </section>
  )
}
