// D1 (ADR-0060) — Angebote-Übersicht (Büro-only). Reine Liste mit Link ins Detail;
// neue Angebote entstehen aus Mängeln (Seite „Chancen").
import { useQuery } from '@tanstack/react-query'
import { Link } from 'react-router-dom'
import { quotesApi } from '../api'
import { formatCents } from '../lib/money'
import StatusBadge from '../components/StatusBadge'
import { QUOTE_TONE } from '../lib/statusBadge'
import type { QuoteStatus } from '../api/types'

export const QUOTE_STATUS_LABEL: Record<QuoteStatus, string> = {
  draft: 'Entwurf', sent: 'Gesendet', accepted: 'Angenommen', rejected: 'Abgelehnt',
}

export default function Angebote() {
  const q = useQuery({ queryKey: ['quotes'], queryFn: () => quotesApi.list(1, 50) })

  return (
    <section className="mx-auto max-w-3xl">
      <h1 className="text-xl font-semibold">Angebote</h1>
      <p className="mt-1 text-sm text-(--color-ink-muted)">
        Neue Angebote entstehen aus offenen Mängeln (Seite „Chancen").
      </p>

      {q.isPending && <p role="status" className="mt-4 text-(--color-ink-muted)">Lädt …</p>}
      {q.isError && <p role="alert" className="mt-4 text-sm text-(--color-warn)">Angebote konnten nicht geladen werden.</p>}
      {q.isSuccess && q.data.items.length === 0 && (
        <p className="mt-4 text-sm text-(--color-ink-muted)">Noch keine Angebote.</p>
      )}

      {q.isSuccess && q.data.items.length > 0 && (
        <div className="mt-4 overflow-x-auto rounded-lg border border-(--color-line)">
          <table className="w-full text-sm">
            <thead>
              <tr className="border-b border-(--color-line) text-left text-(--color-ink-muted)">
                <th className="p-2 font-medium">Nr.</th>
                <th className="p-2 font-medium">Kunde</th>
                <th className="p-2 font-medium">Status</th>
                <th className="p-2 text-right font-medium">Summe (brutto)</th>
              </tr>
            </thead>
            <tbody>
              {q.data.items.map((quote) => (
                <tr key={quote.id} className="border-b border-(--color-line) last:border-0 hover:bg-(--color-surface-raised)">
                  <td className="p-2">
                    <Link to={`/angebote/${quote.id}`} className="font-medium text-(--color-accent) hover:underline">
                      #{quote.number}
                    </Link>
                  </td>
                  <td className="p-2">{quote.customerName}</td>
                  <td className="p-2">
                    <StatusBadge tone={QUOTE_TONE[quote.status]} label={QUOTE_STATUS_LABEL[quote.status]}
                      testid="angebote-status" />
                  </td>
                  <td className="p-2 text-right tabular-nums">{formatCents(quote.grossCents)}</td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}
    </section>
  )
}
