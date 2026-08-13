// Kundenportal (Rollen-Etappe B). Eigene, schmale Oberfläche für die Rolle „kunde": zeigt
// AUSSCHLIESSLICH die eigenen Daten (Kontakt + Rechnungen), die der Server auf den eigenen
// Kunden begrenzt. Kein Zugriff auf Büro-/Faktura-/Admin-Flächen (serverseitig erzwungen).
import { useQuery } from '@tanstack/react-query'
import { LogOut } from 'lucide-react'
import { portalApi } from '../api'
import { useAuth } from '../auth/AuthContext'
import { Card, CardKicker, CardTitle, Metric, DataTable } from '../ui'
import StatusBadge, { type StatusTone } from '../components/StatusBadge'
import { LoadError, ListSkeleton } from '../components/ListStates'
import { formatCents } from '../lib/money'
import type { InvoiceStatus } from '../api/types'

const STATUS: Record<InvoiceStatus, { tone: StatusTone; label: string }> = {
  draft: { tone: 'idle', label: 'Entwurf' },
  issued: { tone: 'info', label: 'Offen' },
  paid: { tone: 'ok', label: 'Bezahlt' },
  cancelled: { tone: 'idle', label: 'Storniert' },
}

function datum(iso: string | null): string {
  if (!iso) return '—'
  return new Intl.DateTimeFormat('de-DE', { day: '2-digit', month: '2-digit', year: 'numeric', timeZone: 'Europe/Berlin' })
    .format(new Date(iso))
}

export default function KundePortal() {
  const { logout } = useAuth()
  const meQ = useQuery({ queryKey: ['portal', 'me'], queryFn: () => portalApi.me() })
  const invQ = useQuery({ queryKey: ['portal', 'invoices'], queryFn: () => portalApi.invoices() })
  const me = meQ.data

  return (
    <div className="min-h-dvh bg-(--color-surface) text-(--color-ink)">
      <header className="flex items-center gap-3 border-b border-(--color-line) bg-(--color-surface-raised) px-4 py-3 md:px-8">
        <span className="plakette text-(--color-accent)" aria-hidden="true">WM</span>
        <div className="min-w-0 flex-1">
          <div className="truncate font-semibold">{me?.orgName ?? 'Kundenportal'}</div>
          <div className="text-xs text-(--color-ink-muted)">Kundenportal</div>
        </div>
        <button
          onClick={() => void logout()}
          data-testid="portal-logout"
          className="flex items-center gap-2 rounded-(--radius-md) border border-(--color-line) px-3 py-2 text-sm text-(--color-ink-muted) hover:text-(--color-ink)"
        >
          <LogOut size={16} aria-hidden="true" /> Abmelden
        </button>
      </header>

      <main id="hauptinhalt" className="mx-auto max-w-3xl space-y-6 p-4 md:p-8">
        <h1 className="text-xl font-semibold">Willkommen{me ? `, ${me.displayName}` : ''}</h1>

        {/* Kontakt / eigener Datensatz */}
        <section aria-labelledby="portal-kontakt">
          <h2 id="portal-kontakt" className="sr-only">Ihre Kontaktdaten</h2>
          {meQ.isPending ? (
            <ListSkeleton rows={2} />
          ) : meQ.isError ? (
            <LoadError message="Ihre Daten konnten nicht geladen werden." onRetry={() => void meQ.refetch()} />
          ) : (
            <Card elevation="sm">
              <CardKicker>Kunde</CardKicker>
              <CardTitle>{me!.displayName}</CardTitle>
              <div className="mt-2 space-y-0.5 text-sm text-(--color-ink-muted)">
                {(me!.street || me!.postalCode || me!.city) && (
                  <p>{[me!.street, [me!.postalCode, me!.city].filter(Boolean).join(' ')].filter(Boolean).join(', ')}</p>
                )}
                {me!.email && <p>{me!.email}</p>}
                {me!.phone && <p className="font-mono">{me!.phone}</p>}
              </div>
            </Card>
          )}
        </section>

        {/* Eigene Rechnungen */}
        <section aria-labelledby="portal-rechnungen" className="space-y-3">
          <h2 id="portal-rechnungen" className="text-lg font-semibold">Meine Rechnungen</h2>
          {invQ.isPending ? (
            <ListSkeleton rows={3} />
          ) : invQ.isError ? (
            <LoadError message="Ihre Rechnungen konnten nicht geladen werden." onRetry={() => void invQ.refetch()} />
          ) : invQ.data!.items.length === 0 ? (
            <Card><p className="text-sm text-(--color-ink-muted)">Es liegen keine Rechnungen vor.</p></Card>
          ) : (<>
            {invQ.data!.openTotalCents > 0 && (
              <Card elevation="sm" className="w-full sm:w-64">
                <Metric tone="info" value={formatCents(invQ.data!.openTotalCents)} label="Offener Betrag" />
              </Card>
            )}
            <DataTable rows={invQ.data!.items} keyOf={(r) => r.id}
              columns={[
                { key: 'number', header: 'Nr.', render: (r) => (r.number != null ? String(r.number) : '—'), mono: true },
                { key: 'issuedOn', header: 'Datum', render: (r) => datum(r.issuedOn), mono: true },
                { key: 'status', header: 'Status', render: (r) => <StatusBadge tone={STATUS[r.status].tone} label={STATUS[r.status].label} /> },
                { key: 'gross', header: 'Betrag', render: (r) => formatCents(r.grossCents), align: 'right', mono: true },
                { key: 'open', header: 'Offen', render: (r) => (r.openCents > 0 ? formatCents(r.openCents) : '—'), align: 'right', mono: true },
              ]} />
          </>)}
        </section>
      </main>
    </div>
  )
}
