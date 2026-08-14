// D3 (ADR-0066) — Lager-Übersicht (Büro-only): Artikel mit Bestand + Nachbestell-Warnung;
// neuen Artikel anlegen. Bestandsbewegungen laufen im Detail.
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { useState } from 'react'
import { Link } from 'react-router-dom'
import { materialsApi } from '../api'
import { ApiError } from '../api/http/client'
import { EmptyState, ListSkeleton, LoadError } from '../components/ListStates'
import { formatCents, parseEuroToCents } from '../lib/money'

function formatQty(n: number): string {
  return n.toLocaleString('de-DE', { maximumFractionDigits: 2 })
}

export default function Lager() {
  const q = useQuery({ queryKey: ['materials'], queryFn: materialsApi.list })
  const [neu, setNeu] = useState(false)
  const lowCount = q.data?.filter((m) => m.isLow).length ?? 0

  return (
    <section className="mx-auto max-w-4xl">
      <div className="flex flex-wrap items-center justify-between gap-2">
        <h1 className="text-xl font-semibold">Lager</h1>
        <button onClick={() => setNeu(true)} data-testid="lager-artikel-anlegen"
          className="rounded bg-(--color-accent) px-3 py-1.5 text-sm font-medium text-(--color-accent-ink)">
          Artikel anlegen
        </button>
      </div>
      <p className="mt-1 text-sm text-(--color-ink-muted)">
        Material mit Bestand. {lowCount > 0
          ? <span className="text-(--color-overdue)">{lowCount} Artikel unter Mindestbestand — nachbestellen.</span>
          : 'Bestand über Mindestbestand.'}
      </p>

      {neu && <NeuerArtikel onClose={() => setNeu(false)} />}

      {q.isPending && <ListSkeleton rows={5} label="Lager wird geladen …" />}
      {q.isError && (
        <LoadError message="Lager konnte nicht geladen werden." onRetry={() => void q.refetch()} />
      )}
      {q.isSuccess && q.data.length === 0 && (
        <EmptyState
          title="Noch keine Artikel."
          hint="Lege den ersten Lagerartikel an, um Bestand und Mindestbestand zu führen."
          // Zweitprüfung Etappe 6 (Z-30): EIGENE Beschriftung, nicht dieselbe wie oben in der
          // Kopfzeile. Zwei Knöpfe mit identischem zugänglichem Namen auf einer Seite sind
          // (a) für Screenreader nicht unterscheidbar und (b) für jeden Test mehrdeutig — der
          // Lauf kippt dann je nachdem, ob der Leerzustand gerade gerendert ist oder nicht.
          // Genau dieser Fehler ist in der Erstprüfung schon einmal aufgetreten (P-06).
          action={{ label: 'Ersten Artikel anlegen', onClick: () => setNeu(true) }} />
      )}

      {q.isSuccess && q.data.length > 0 && (
        <div className="mt-4 overflow-x-auto rounded-lg border border-(--color-line)">
          <table className="w-full text-sm">
            <thead>
              <tr className="border-b border-(--color-line) text-left text-(--color-ink-muted)">
                <th className="p-2 font-medium">Artikel</th>
                <th className="p-2 text-right font-medium">Bestand</th>
                <th className="p-2 text-right font-medium">Mindest</th>
                <th className="p-2 text-right font-medium">Verkauf (netto)</th>
              </tr>
            </thead>
            <tbody>
              {q.data.map((m) => (
                <tr key={m.id} className={`border-b border-(--color-line) last:border-0 hover:bg-(--color-surface-raised) ${
                  !m.active ? 'opacity-50' : ''}`}>
                  <td className="p-2">
                    <Link to={`/lager/${m.id}`} className="font-medium text-(--color-accent) hover:underline">{m.name}</Link>
                    {m.isLow && <span className="ml-2 rounded-full bg-(--color-overdue) px-2 py-0.5 text-xs font-medium text-(--color-on-strong)">nachbestellen</span>}
                    {!m.active && <span className="ml-2 text-xs text-(--color-ink-muted)">(ausgemustert)</span>}
                  </td>
                  <td className={`p-2 text-right tabular-nums ${m.isLow ? 'font-semibold text-(--color-overdue)' : ''}`}>
                    {formatQty(m.stock)} {m.unit}
                  </td>
                  <td className="p-2 text-right tabular-nums text-(--color-ink-muted)">{formatQty(m.minStock)} {m.unit}</td>
                  <td className="p-2 text-right tabular-nums">{formatCents(m.salePriceCents)}</td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}
    </section>
  )
}

function NeuerArtikel({ onClose }: { onClose: () => void }) {
  const qc = useQueryClient()
  const [name, setName] = useState('')
  const [unit, setUnit] = useState('Stk')
  const [minStock, setMinStock] = useState('0')
  const [purchase, setPurchase] = useState('')
  const [sale, setSale] = useState('')

  const create = useMutation({
    mutationFn: () => materialsApi.create({
      name: name.trim(), unit: unit.trim() || 'Stk',
      minStock: Number(minStock.replace(',', '.')) || 0,
      purchasePriceCents: parseEuroToCents(purchase) ?? 0,
      salePriceCents: parseEuroToCents(sale) ?? 0,
      active: true,
    }),
    onSuccess: () => { qc.invalidateQueries({ queryKey: ['materials'] }); onClose() },
  })
  const feld = 'mt-1 w-full rounded border border-(--color-line) bg-(--color-surface) px-3 py-2 text-sm'
  const bereit = name.trim() !== ''

  return (
    <div className="mt-3 rounded-lg border border-(--color-accent) bg-(--color-surface-raised) p-3">
      <div className="flex items-center justify-between gap-2">
        <p className="text-sm font-medium">Neuer Artikel</p>
        <button onClick={onClose} className="text-sm text-(--color-ink-muted) hover:underline">Abbrechen</button>
      </div>
      <div className="mt-2 grid grid-cols-1 gap-2 sm:grid-cols-2">
        <label className="block text-sm text-(--color-ink-muted)">Name *
          <input className={feld} value={name} autoFocus onChange={(e) => setName(e.target.value)} />
        </label>
        <label className="block text-sm text-(--color-ink-muted)">Einheit
          <input className={feld} value={unit} placeholder="Stk, m, l …" onChange={(e) => setUnit(e.target.value)} />
        </label>
        <label className="block text-sm text-(--color-ink-muted)">Mindestbestand
          <input className={feld} inputMode="decimal" value={minStock} onChange={(e) => setMinStock(e.target.value)} />
        </label>
        <div />
        <label className="block text-sm text-(--color-ink-muted)">Einkaufspreis (netto)
          <input className={feld} inputMode="decimal" value={purchase} placeholder="0,00" onChange={(e) => setPurchase(e.target.value)} />
        </label>
        <label className="block text-sm text-(--color-ink-muted)">Verkaufspreis (netto)
          <input className={feld} inputMode="decimal" value={sale} placeholder="0,00" onChange={(e) => setSale(e.target.value)} />
        </label>
      </div>
      {create.isError && (
        <p role="alert" className="mt-2 text-sm text-(--color-overdue)">
          {create.error instanceof ApiError ? create.error.message : 'Anlegen fehlgeschlagen.'}
        </p>
      )}
      <div className="mt-3 flex justify-end">
        <button disabled={!bereit || create.isPending} onClick={() => create.mutate()}
          className="rounded bg-(--color-accent) px-3 py-2 text-sm font-medium text-(--color-accent-ink) disabled:opacity-40">
          Anlegen
        </button>
      </div>
    </div>
  )
}
