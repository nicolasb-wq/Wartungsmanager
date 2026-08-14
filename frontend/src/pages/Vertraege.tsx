// ADR-0076 — Wartungsverträge (Büro-only): Liste + Anlegen. Detail/Lebenszyklus in VertragDetail.
import { useMutation, useQuery } from '@tanstack/react-query'
import { useId, useState } from 'react'
import { Link, useNavigate } from 'react-router-dom'
import { contractsApi, customersApi } from '../api'
import { ApiError } from '../api/http/client'
import { formatCents, parseEuroToCents } from '../lib/money'
import StatusBadge from '../components/StatusBadge'
import { EmptyState, ListSkeleton, LoadError } from '../components/ListStates'
import { useModalA11y } from '../lib/useModalA11y'
import { CONTRACT_STATUS_LABEL, CONTRACT_STATUS_TONE, INTERVAL_LABEL } from '../lib/contracts'
import type { BillingInterval, ContractDetail, ContractInput } from '../api/types'

function formatDate(iso: string | null): string {
  return iso ? new Date(iso).toLocaleDateString('de-DE') : '—'
}

export default function Vertraege() {
  const q = useQuery({ queryKey: ['contracts'], queryFn: () => contractsApi.list(1, 50) })
  const [neu, setNeu] = useState(false)

  return (
    <section className="mx-auto max-w-4xl">
      <div className="flex flex-wrap items-center justify-between gap-2">
        <h1 className="text-xl font-semibold">Wartungsverträge</h1>
        <button onClick={() => setNeu(true)} data-testid="vertrag-anlegen"
          className="rounded bg-(--color-accent) px-3 py-1.5 text-sm font-medium text-(--color-accent-ink)">
          Vertrag anlegen
        </button>
      </div>
      <p className="mt-1 text-sm text-(--color-ink-muted)">
        Wiederkehrende Wartung gegen festen Preis. Ein aktiver Vertrag rechnet automatisch ab.
      </p>

      {neu && <VertragForm onClose={() => setNeu(false)} />}

      {q.isPending && <ListSkeleton rows={5} label="Verträge werden geladen …" />}
      {q.isError && <LoadError message="Verträge konnten nicht geladen werden." onRetry={() => void q.refetch()} />}
      {q.data && q.data.items.length === 0 && (
        <EmptyState title="Noch keine Wartungsverträge."
          hint="Lege den ersten Vertrag an (Laufzeit, Preis, Abrechnungsintervall)."
          // Zweitprüfung Etappe 6 (Z-30): EIGENE Beschriftung, nicht dieselbe wie oben in der
          // Kopfzeile. Zwei Knöpfe mit identischem zugänglichem Namen auf einer Seite sind
          // (a) für Screenreader nicht unterscheidbar und (b) für jeden Test mehrdeutig — der
          // Lauf kippt dann je nachdem, ob der Leerzustand gerade gerendert ist oder nicht.
          // Genau dieser Fehler ist in der Erstprüfung schon einmal aufgetreten (P-06).
          action={{ label: 'Ersten Vertrag anlegen', onClick: () => setNeu(true) }} />
      )}

      {q.data && q.data.items.length > 0 && (
        <div className="mt-4 overflow-x-auto rounded-lg border border-(--color-line) bg-(--color-surface-raised)">
          <table className="w-full text-sm">
            <thead>
              <tr className="border-b border-(--color-line) text-left text-(--color-ink-muted)">
                <th className="p-2 font-medium">Nr.</th>
                <th className="p-2 font-medium">Kunde</th>
                <th className="p-2 font-medium">Titel</th>
                <th className="p-2 font-medium">Status</th>
                <th className="p-2 text-right font-medium">Preis</th>
                <th className="p-2 font-medium">Nächste Abrechnung</th>
              </tr>
            </thead>
            <tbody>
              {q.data.items.map((c) => (
                <tr key={c.id} className="border-b border-(--color-line) last:border-0">
                  <td className="p-2 font-mono">
                    <Link to={`/vertraege/${c.id}`} className="text-(--color-accent) hover:underline">
                      {c.number === null ? '(Entwurf)' : `#${c.number}`}
                    </Link>
                  </td>
                  <td className="p-2">{c.customerName}</td>
                  <td className="p-2">{c.title}</td>
                  <td className="p-2"><StatusBadge tone={CONTRACT_STATUS_TONE[c.status]} label={CONTRACT_STATUS_LABEL[c.status]} /></td>
                  <td className="p-2 text-right tabular-nums whitespace-nowrap">
                    {formatCents(c.priceCents)}<span className="text-xs text-(--color-ink-muted)"> / {INTERVAL_LABEL[c.billingInterval]}</span>
                  </td>
                  <td className="p-2 whitespace-nowrap">{formatDate(c.nextInvoiceOn)}</td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}
    </section>
  )
}

/** Formular zum Anlegen (und Bearbeiten) eines Vertrags-Entwurfs. */
export function VertragForm({ initial, onClose, onSaved }: {
  initial?: ContractDetail
  onClose: () => void
  onSaved?: () => void
}) {
  const navigate = useNavigate()
  const editing = !!initial
  // A11y (ADR-0027): echter Dialog — Fokus-Falle, Escape schließt, Fokus-Rückgabe, aria-labelledby.
  const dialogRef = useModalA11y<HTMLDivElement>(onClose)
  const titleId = useId()
  const [search, setSearch] = useState('')
  const [customerId, setCustomerId] = useState<string | null>(initial?.customerId ?? null)
  const [customerName, setCustomerName] = useState(initial?.customerName ?? '')
  const [title, setTitle] = useState(initial?.title ?? '')
  const [jahre, setJahre] = useState(String(Math.floor((initial?.termMonths ?? 12) / 12)))
  const [monate, setMonate] = useState(String((initial?.termMonths ?? 12) % 12))
  const [preis, setPreis] = useState(initial ? (initial.priceCents / 100).toFixed(2).replace('.', ',') : '')
  const [interval, setInterval] = useState<BillingInterval>(initial?.billingInterval ?? 'yearly')
  const [rabatt, setRabatt] = useState(String(initial?.discountPercent ?? 0))
  const [indexProzent, setIndexProzent] = useState(String(initial?.priceIndexPercent ?? 0))
  const [autoRenew, setAutoRenew] = useState(initial?.autoRenew ?? false)
  const [verlaengerung, setVerlaengerung] = useState(initial?.renewTermMonths != null ? String(initial.renewTermMonths) : '')
  const [kuendigung, setKuendigung] = useState(String(initial?.noticePeriodDays ?? 90))
  const [notiz, setNotiz] = useState(initial?.notes ?? '')

  const kunden = useQuery({
    queryKey: ['customers', search], queryFn: () => customersApi.list(search, 1, 10),
    enabled: !editing && customerId === null,
  })

  const termMonths = (Number(jahre) || 0) * 12 + (Number(monate) || 0)
  const priceCents = parseEuroToCents(preis)
  const discountPercent = Math.min(100, Math.max(0, Number(rabatt) || 0))
  const priceIndexPercent = Math.min(100, Math.max(0, Number(indexProzent) || 0))
  // F9: Laufzeit muss zum Abrechnungsintervall passen (quartalsweise: volle Quartale, jährlich: volle Jahre).
  const intervalMonate = interval === 'monthly' ? 1 : interval === 'quarterly' ? 3 : 12
  const laufzeitPasst = termMonths % intervalMonate === 0
  // F16: Verlängerungslaufzeit (nur bei Auto-Verlängerung; leer = wie Laufzeit) — muss ebenfalls passen.
  const renewMonths = verlaengerung.trim() ? Number(verlaengerung) || 0 : null
  const verlaengerungOk = !autoRenew || renewMonths === null
    || (renewMonths >= 1 && renewMonths <= 600 && renewMonths % intervalMonate === 0)
  // F15: Preis-Obergrenze (1 Mio. €) — verhindert Unsinnswerte und Überlauf bei Indexierung.
  const gueltig = customerId !== null && title.trim() !== '' && termMonths >= 1 && termMonths <= 600
    && priceCents !== null && priceCents >= 0 && priceCents <= 100_000_000 && laufzeitPasst && verlaengerungOk

  const save = useMutation({
    mutationFn: () => {
      const input: ContractInput = {
        customerId: customerId ?? undefined, title: title.trim(), notes: notiz.trim() || null,
        termMonths, priceCents: priceCents ?? 0, discountPercent, priceIndexPercent,
        billingInterval: interval, autoRenew,
        renewTermMonths: autoRenew ? renewMonths : null, noticePeriodDays: Number(kuendigung) || 0,
      }
      return editing ? contractsApi.update(initial!.id, input) : contractsApi.create(input)
    },
    onSuccess: (c) => { onClose(); if (onSaved) onSaved(); else navigate(`/vertraege/${c.id}`) },
  })

  const feld = 'mt-1 w-full rounded border border-(--color-line) bg-(--color-surface) px-3 py-2 text-sm'
  const label = 'mt-3 block text-sm text-(--color-ink-muted)'

  return (
    <div className="fixed inset-0 z-10 flex items-center justify-center bg-black/40 p-4" onClick={onClose}>
      <div ref={dialogRef} role="dialog" aria-modal="true" aria-labelledby={titleId}
        className="max-h-[90vh] w-full max-w-lg overflow-y-auto rounded-lg bg-(--color-surface-raised) p-5"
        onClick={(e) => e.stopPropagation()}>
        <h2 id={titleId} className="text-lg font-semibold">{editing ? 'Vertrag bearbeiten' : 'Vertrag anlegen'}</h2>

        {/* Kunde: bei neuem Vertrag suchen/wählen; beim Bearbeiten fest. */}
        {customerId && (editing || customerName) ? (
          <p className="mt-2 text-sm">Kunde: <span className="font-medium">{customerName}</span>
            {!editing && <button onClick={() => { setCustomerId(null); setCustomerName('') }}
              className="ml-2 text-xs text-(--color-accent) hover:underline">ändern</button>}
          </p>
        ) : (
          <div>
            <label className={label}>Kunde
              <input value={search} onChange={(e) => setSearch(e.target.value)} autoFocus
                placeholder="Kunde suchen …" className={feld} />
            </label>
            <ul className="mt-1 max-h-40 overflow-y-auto rounded border border-(--color-line)">
              {kunden.data?.items.map((k) => (
                <li key={k.id}>
                  <button onClick={() => { setCustomerId(k.id); setCustomerName(k.displayName) }}
                    className="block w-full px-3 py-1.5 text-left text-sm hover:bg-(--color-surface)">
                    {k.displayName}
                  </button>
                </li>
              ))}
              {kunden.isError && (
                <li role="alert" className="px-3 py-1.5 text-sm text-(--color-warn)">Kundensuche fehlgeschlagen.</li>
              )}
              {kunden.data && kunden.data.items.length === 0 && (
                <li className="px-3 py-1.5 text-sm text-(--color-ink-muted)">Kein Kunde gefunden.</li>
              )}
            </ul>
          </div>
        )}

        <label className={label}>Titel *
          <input value={title} onChange={(e) => setTitle(e.target.value)}
            placeholder="z. B. Wartung Heizung + Gastherme" className={feld} data-testid="vertrag-titel" />
        </label>

        <div className="mt-3 grid grid-cols-2 gap-3">
          <label className="block text-sm text-(--color-ink-muted)">Laufzeit — Jahre
            <input type="number" min={0} max={50} value={jahre} onChange={(e) => setJahre(e.target.value)} className={feld} />
          </label>
          <label className="block text-sm text-(--color-ink-muted)">Monate
            <input type="number" min={0} max={11} value={monate} onChange={(e) => setMonate(e.target.value)} className={feld} />
          </label>
        </div>

        <div className="mt-3 grid grid-cols-2 gap-3">
          <label className="block text-sm text-(--color-ink-muted)">Preis (€)
            <input inputMode="decimal" value={preis} onChange={(e) => setPreis(e.target.value)}
              placeholder="z. B. 300,00" className={feld} data-testid="vertrag-preis" />
          </label>
          <label className="block text-sm text-(--color-ink-muted)">Abrechnung
            <select value={interval} onChange={(e) => setInterval(e.target.value as BillingInterval)} className={feld}>
              <option value="yearly">jährlich</option>
              <option value="quarterly">quartalsweise</option>
              <option value="monthly">monatlich</option>
            </select>
          </label>
        </div>
        <p className="mt-1 text-xs text-(--color-ink-muted)">Der Preis gilt je Abrechnung ({INTERVAL_LABEL[interval]}).</p>
        {termMonths >= 1 && !laufzeitPasst && (
          <p role="alert" className="mt-1 text-xs text-(--color-warn)">
            Laufzeit ({termMonths} Monate) passt nicht zu {INTERVAL_LABEL[interval]} — bitte ein Vielfaches
            von {intervalMonate} Monaten wählen.
          </p>
        )}

        <label className="mt-3 block text-sm text-(--color-ink-muted)">Rabatt (%)
          <input inputMode="numeric" value={rabatt} onChange={(e) => setRabatt(e.target.value)}
            placeholder="0" className={feld} data-testid="vertrag-rabatt" />
        </label>
        {discountPercent > 0 && priceCents !== null && (
          <p className="mt-1 text-xs text-(--color-ink-muted)">
            Effektiv {formatCents(priceCents - Math.round((priceCents * discountPercent) / 100))} / {INTERVAL_LABEL[interval]}
          </p>
        )}

        <label className="mt-3 flex items-center gap-2 text-sm">
          <input type="checkbox" checked={autoRenew} onChange={(e) => setAutoRenew(e.target.checked)} />
          Automatisch verlängern (am Laufzeitende)
        </label>

        {autoRenew && (
          <label className={label}>Verlängerung um (Monate, leer = wie Laufzeit)
            <input inputMode="numeric" value={verlaengerung} onChange={(e) => setVerlaengerung(e.target.value)}
              placeholder={`${termMonths || intervalMonate}`} data-testid="vertrag-verlaengerung"
              className="mt-1 block w-28 rounded border border-(--color-line) bg-(--color-surface) px-3 py-2 text-sm" />
            {!verlaengerungOk && (
              <span role="alert" className="mt-1 block text-xs text-(--color-warn)">
                Verlängerung muss 1–600 Monate und ein Vielfaches von {intervalMonate} sein.
              </span>
            )}
          </label>
        )}

        {autoRenew && (
          <label className={label}>Preisanpassung je Verlängerung (%)
            <input inputMode="numeric" value={indexProzent} onChange={(e) => setIndexProzent(e.target.value)}
              placeholder="z. B. 3" data-testid="vertrag-index"
              className="mt-1 block w-28 rounded border border-(--color-line) bg-(--color-surface) px-3 py-2 text-sm" />
          </label>
        )}

        <label className={label}>Kündigungsfrist (Tage)
          <input type="number" min={0} max={365} value={kuendigung} onChange={(e) => setKuendigung(e.target.value)}
            className="mt-1 block w-28 rounded border border-(--color-line) bg-(--color-surface) px-3 py-2 text-sm" />
        </label>

        <label className={label}>Notiz
          <textarea value={notiz} onChange={(e) => setNotiz(e.target.value)} rows={2} className={feld} />
        </label>

        <p className="mt-2 text-xs text-(--color-ink-muted)">
          Ich bin kein Anwalt: automatische Verlängerung/Kündigungsfrist bitte fachlich absichern.
        </p>

        <div className="mt-4 flex items-center gap-3">
          <button disabled={!gueltig || save.isPending} onClick={() => save.mutate()} data-testid="vertrag-speichern"
            className="rounded bg-(--color-accent) px-3 py-2 text-sm font-medium text-(--color-accent-ink) disabled:opacity-40">
            {/* Z-30: „Anlegen" statt „Vertrag anlegen" — sonst trägt dieser Knopf denselben
                Namen wie der in der Kopfzeile, der bei offenem Formular sichtbar bleibt. */}
            {save.isPending ? 'Speichert …' : editing ? 'Speichern' : 'Anlegen'}
          </button>
          <button onClick={onClose} className="rounded border border-(--color-line) px-3 py-2 text-sm">Abbrechen</button>
          {save.isError && (
            <span role="alert" className="text-sm text-(--color-overdue)">
              {save.error instanceof ApiError ? save.error.message : 'Speichern fehlgeschlagen.'}
            </span>
          )}
        </div>
      </div>
    </div>
  )
}
