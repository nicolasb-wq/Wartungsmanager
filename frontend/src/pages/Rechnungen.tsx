// D2 (ADR-0063) — Rechnungen-Übersicht (Büro-only). Reine Liste mit Link ins Detail;
// neue Rechnungen entstehen aus angenommenen Angeboten (Seite „Angebote") oder frei hier.
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { useState } from 'react'
import { Link, useNavigate } from 'react-router-dom'
import { customersApi, invoicesApi } from '../api'
import { ApiError } from '../api/http/client'
import { formatCents } from '../lib/money'
import StatusBadge from '../components/StatusBadge'
import { EmptyState, ListSkeleton, LoadError } from '../components/ListStates'
import { INVOICE_TONE } from '../lib/statusBadge'
import { localDay } from '../lib/plan'
import type { InvoiceStatus } from '../api/types'

export const INVOICE_STATUS_LABEL: Record<InvoiceStatus, string> = {
  draft: 'Entwurf', issued: 'Gestellt', paid: 'Bezahlt', cancelled: 'Storniert',
}

function formatDate(iso: string | null): string {
  return iso ? new Date(iso).toLocaleDateString('de-DE') : '—'
}

export default function Rechnungen() {
  const q = useQuery({ queryKey: ['invoices'], queryFn: () => invoicesApi.list(1, 50) })
  const [neu, setNeu] = useState(false)
  const heute = localDay(new Date())   // FE-2: lokaler Tag, nicht UTC (Überfällig-Markierung)

  return (
    <section className="mx-auto max-w-4xl">
      <div className="flex flex-wrap items-center justify-between gap-2">
        <h1 className="text-xl font-semibold">Rechnungen</h1>
        <button onClick={() => setNeu(true)}
          className="rounded bg-(--color-accent) px-3 py-1.5 text-sm font-medium text-(--color-accent-ink)">
          Freie Rechnung
        </button>
      </div>
      <p className="mt-1 text-sm text-(--color-ink-muted)">
        Rechnungen entstehen aus angenommenen Angeboten (Seite „Angebote") oder frei für einen Kunden.
      </p>

      {neu && <FreieRechnung onClose={() => setNeu(false)} />}

      {q.isPending && <ListSkeleton rows={5} label="Rechnungen werden geladen …" />}
      {q.isError && (
        <LoadError message="Rechnungen konnten nicht geladen werden." onRetry={() => void q.refetch()} />
      )}
      {q.isSuccess && q.data.items.length === 0 && (
        // P-06: eigenständige Beschriftung. Zwei Knöpfe mit identischem Namen ("Freie Rechnung") auf
        // einer Seite sind für Screenreader mehrdeutig und hatten den E2E-Test zerbrochen.
        // WICHTIG: Der Text darf weder "Freie Rechnung" noch "Rechnung anlegen" als TEILSTRING
        // enthalten — Playwrights getByRole(name:…) matcht per Default als Teilstring, sonst fängt
        // dieser Knopf die Klicks ab, die dem Kopfzeilen- bzw. dem Kunden-Knopf gelten.
        <EmptyState
          title="Noch keine Rechnungen."
          hint="Rechnungen entstehen aus angenommenen Angeboten oder frei für einen Kunden."
          action={{ label: 'Rechnung erfassen', onClick: () => setNeu(true) }} />
      )}

      {q.isSuccess && q.data.items.length > 0 && (
        <div className="mt-4 overflow-x-auto rounded-lg border border-(--color-line)">
          <table className="w-full text-sm">
            <thead>
              <tr className="border-b border-(--color-line) text-left text-(--color-ink-muted)">
                <th className="p-2 font-medium">Nr.</th>
                <th className="p-2 font-medium">Kunde</th>
                <th className="p-2 font-medium">Status</th>
                <th className="p-2 font-medium">Fällig</th>
                <th className="p-2 text-right font-medium">Summe (brutto)</th>
              </tr>
            </thead>
            <tbody>
              {q.data.items.map((inv) => {
                const overdue = inv.status === 'issued' && inv.dueOn !== null && inv.dueOn < heute
                return (
                  <tr key={inv.id} className="border-b border-(--color-line) last:border-0 hover:bg-(--color-surface-raised)">
                    <td className="p-2">
                      <Link to={`/rechnungen/${inv.id}`} className="font-medium text-(--color-accent) hover:underline">
                        {inv.number === null ? '(Entwurf)' : `#${inv.number}`}
                      </Link>
                    </td>
                    <td className="p-2">{inv.customerName}</td>
                    <td className="p-2">
                      <StatusBadge tone={INVOICE_TONE[inv.status]} label={INVOICE_STATUS_LABEL[inv.status]}
                        testid="rechnungen-status" />
                    </td>
                    <td className={`p-2 ${overdue ? 'font-medium text-(--color-overdue)' : ''}`}>
                      {formatDate(inv.dueOn)}{overdue ? ' · überfällig' : ''}
                    </td>
                    <td className="p-2 text-right tabular-nums">{formatCents(inv.grossCents)}</td>
                  </tr>
                )
              })}
            </tbody>
          </table>
        </div>
      )}
    </section>
  )
}

// Freie Rechnung für einen Kunden anlegen (ohne vorheriges Angebot).
function FreieRechnung({ onClose }: { onClose: () => void }) {
  const qc = useQueryClient()
  const navigate = useNavigate()
  const [search, setSearch] = useState('')
  const kunden = useQuery({
    queryKey: ['customers', search], queryFn: () => customersApi.list(search, 1, 10),
  })
  const create = useMutation({
    mutationFn: (customerId: string) => invoicesApi.create({ customerId }),
    onSuccess: (inv) => {
      qc.invalidateQueries({ queryKey: ['invoices'] })
      navigate(`/rechnungen/${inv.id}`)
    },
  })

  return (
    <div className="mt-3 rounded-lg border border-(--color-accent) bg-(--color-surface-raised) p-3">
      <div className="flex items-center justify-between gap-2">
        <p className="text-sm font-medium">Freie Rechnung — Kunde wählen</p>
        <button onClick={onClose} className="text-sm text-(--color-ink-muted) hover:underline">Abbrechen</button>
      </div>
      <input value={search} onChange={(e) => setSearch(e.target.value)} placeholder="Kunde suchen …" autoFocus
        className="mt-2 w-full rounded border border-(--color-line) bg-(--color-surface) px-3 py-2 text-sm" />
      {create.isError && (
        <p role="alert" className="mt-2 text-sm text-(--color-overdue)">
          {create.error instanceof ApiError ? create.error.message : 'Anlegen fehlgeschlagen.'}
        </p>
      )}
      <ul className="mt-2 divide-y divide-(--color-line)">
        {kunden.data?.items.map((c) => (
          <li key={c.id} className="flex items-center justify-between gap-2 py-2 text-sm">
            <span>{c.displayName}</span>
            <button disabled={create.isPending} onClick={() => create.mutate(c.id)}
              className="rounded border border-(--color-accent) px-2.5 py-1 text-sm font-medium text-(--color-accent) disabled:opacity-40">
              Rechnung anlegen
            </button>
          </li>
        ))}
        {kunden.isError && (
          <li role="alert" className="py-2 text-sm text-(--color-warn)">Kundensuche fehlgeschlagen.</li>
        )}
        {kunden.isSuccess && kunden.data.items.length === 0 && (
          <li className="py-2 text-sm text-(--color-ink-muted)">Keine Treffer.</li>
        )}
      </ul>
    </div>
  )
}
