// AP 3.1 Schritt 4: Kundenliste (Suche, Pagination) + Anlege-/Bearbeiten-Formular.
// Bewusst MVP-schlicht (Plan-Stolperfalle: UI-Perfektionismus) — Modal, Tabelle, fertig.
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { useEffect, useId, useRef, useState } from 'react'
import { useModalA11y } from '../lib/useModalA11y'
import { useUrlZustand, useUrlPatch, urlText, urlZahl } from '../lib/urlZustand'
import { Link } from 'react-router-dom'
import { customersApi } from '../api'
import { ApiError } from '../api/http/client'
import { cachedRead, useOnline } from '../api/offlineReads'
import { EmptyState, ListSkeleton, LoadError } from '../components/ListStates'
import { useAuth } from '../auth/AuthContext'
import type { Customer, CustomerInput, ImportResult } from '../api/types'

/** Server-Meldung eines Mutationsfehlers (ApiError trägt den 422-/409-Text),
 *  sonst null — der Aufrufer setzt einen Standardtext. null ⇒ kein Fehler. */
function fehlerText(e: unknown): string | null {
  if (e == null) return null
  return e instanceof ApiError ? e.message : 'Es ist ein Fehler aufgetreten.'
}

const PAGE_SIZE = 10

const leer: CustomerInput = {
  displayName: '', email: null, phone: null, street: null,
  postalCode: null, city: null, emailConsent: false, notes: null,
}

export default function Kunden() {
  const qc = useQueryClient()
  const { isOffice } = useAuth()   // Schreibaktionen sind Büro/Dispo (ADR-0014)
  const online = useOnline()
  // WM-02 (Design-Regel 3): Suche und Seite stehen in der URL — eine gefilterte
  // Kundenliste ist damit teilbar und ueberlebt den Reload.
  const [search] = useUrlZustand('suche', urlText())
  const [page, setPage] = useUrlZustand('seite', urlZahl(1, { min: 1, max: 9999 }))
  // Suche und Seite aendern sich GEMEINSAM (neue Suche ⇒ zurueck auf Seite 1).
  // Zwei Setter im selben Tick wuerden den ersten verwerfen — empirisch belegt in
  // lib/__tests__/urlZustand.test.tsx. Deshalb hier der gemeinsame Patch.
  const urlPatch = useUrlPatch()
  const setzeSuche = (wert: string) =>
    urlPatch({ suche: wert === '' ? null : wert, seite: null })
  const [editing, setEditing] = useState<Customer | 'neu' | null>(null)

  // networkMode 'always' + Read-Cache je (Suche, Seite): der zuletzt geladene
  // Ausschnitt bleibt offline einsehbar (kein leerer Bildschirm im Funkloch).
  const { data, isPending, isError, refetch } = useQuery({
    queryKey: ['customers', search, page], networkMode: 'always',
    queryFn: () => cachedRead(`customers:${search}:${page}`, () => customersApi.list(search, page, PAGE_SIZE)),
  })

  const invalidate = () => qc.invalidateQueries({ queryKey: ['customers'] })
  const create = useMutation({ mutationFn: customersApi.create, onSuccess: invalidate })

  // §9 CSV: Export (Download) + Import (Datei-Upload mit Ergebnisbericht).
  const fileRef = useRef<HTMLInputElement>(null)
  const [importReport, setImportReport] = useState<ImportResult | null>(null)
  const [csvBusy, setCsvBusy] = useState(false)
  const [csvFehler, setCsvFehler] = useState<string | null>(null)

  // Z-07: vorher try/finally OHNE catch — ein 403 (Techniker) oder 503 endete als
  // unbehandelte Rejection: keine Datei, keine Meldung, der Knopf sprang einfach zurück.
  async function exportieren() {
    setCsvBusy(true)
    setCsvFehler(null)
    try {
      const blob = await customersApi.exportCsv()
      const url = URL.createObjectURL(blob)
      const a = document.createElement('a')
      a.href = url; a.download = 'kunden.csv'
      document.body.appendChild(a); a.click(); a.remove()
      setTimeout(() => URL.revokeObjectURL(url), 10_000)
    } catch (e) {
      setCsvFehler(e instanceof ApiError ? e.message : 'Der CSV-Export ist fehlgeschlagen.')
    } finally { setCsvBusy(false) }
  }

  const importieren = useMutation({
    mutationFn: (file: File) => customersApi.importCsv(file),
    onSuccess: (report) => { setImportReport(report); invalidate() },
    onSettled: () => { if (fileRef.current) fileRef.current.value = '' },
  })
  const update = useMutation({
    mutationFn: (p: { id: string; input: CustomerInput }) => customersApi.update(p.id, p.input),
    onSuccess: invalidate,
  })
  const remove = useMutation({ mutationFn: customersApi.remove, onSuccess: invalidate })

  const totalPages = data ? Math.max(1, Math.ceil(data.total / PAGE_SIZE)) : 1
  // Nach Löschen des letzten Eintrags einer Seite zeigt die Seitenzahl ins Leere —
  // zurückklemmen. In useEffect (nicht während des Renders) → kein Doppel-Render-Smell.
  useEffect(() => {
    if (data && page > totalPages) setPage(totalPages)
  }, [data, page, totalPages, setPage])

  return (
    <section>
      {!online && (
        <p className="mb-3 rounded-lg border border-(--color-line) bg-(--color-surface-raised) px-3 py-2 text-sm text-(--color-ink-muted)">
          📴 Offline — zwischengespeicherter Ausschnitt. Suche/Anlegen brauchen wieder Verbindung.
        </p>
      )}
      <div className="flex flex-wrap items-center justify-between gap-3">
        <h1 className="text-xl font-semibold">Kunden</h1>
        <div className="flex flex-wrap items-center gap-2">
          <button
            onClick={exportieren} disabled={csvBusy}
            className="rounded border border-(--color-line) px-3 py-2 text-sm disabled:opacity-40">
            {csvBusy ? 'Export …' : 'CSV-Export'}
          </button>
          {isOffice && (
            <button
              onClick={() => fileRef.current?.click()} disabled={importieren.isPending}
              className="rounded border border-(--color-line) px-3 py-2 text-sm disabled:opacity-40">
              {importieren.isPending ? 'Import …' : 'CSV-Import'}
            </button>
          )}
          <input
            ref={fileRef} type="file" accept=".csv,text/csv" className="hidden"
            onChange={(e) => { const f = e.target.files?.[0]; if (f) importieren.mutate(f) }} />
          {isOffice && (
            <button
              onClick={() => setEditing('neu')}
              className="rounded bg-(--color-accent) px-3 py-2 text-sm font-medium text-(--color-accent-ink)">
              Kunde anlegen
            </button>
          )}
        </div>
      </div>

      {/* Z-07: Import und Export meldeten Fehlschläge NICHT. Beim Import ist das besonders
          irreführend: onSettled leert das Datei-Feld, der Knopf springt zurück — der Nutzer
          wählt dieselbe Datei erneut und bekommt wieder nichts. Häufigster Auslöser ist eine
          Datei ohne Datenzeilen oder ohne erkennbare Namensspalte, also 422 mit gutem Text. */}
      {(importieren.isError || csvFehler !== null) && (
        <p role="alert" className="mt-3 text-sm text-(--color-overdue)">
          {csvFehler ?? (importieren.error instanceof ApiError
            ? importieren.error.message
            : 'Der CSV-Import ist fehlgeschlagen.')}
        </p>
      )}
      {/* Löschen kann am Server scheitern (z. B. 409: Kunde hat Rechnungen/Aufträge) —
          das darf nicht stumm bleiben. */}
      {remove.isError && (
        <p role="alert" className="mt-3 text-sm text-(--color-overdue)">
          {fehlerText(remove.error) ?? 'Der Kunde konnte nicht gelöscht werden.'}
        </p>
      )}

      {importReport && (
        <div className="mt-3 rounded-lg border border-(--color-line) bg-(--color-surface-raised) p-3 text-sm">
          <p className="font-medium">
            {importReport.imported} importiert, {importReport.skipped} übersprungen.
          </p>
          {importReport.errors.length > 0 && (
            <ul className="mt-1 max-h-40 overflow-y-auto text-(--color-ink-muted)">
              {importReport.errors.map((e, i) => <li key={i}>• {e}</li>)}
            </ul>
          )}
          <button onClick={() => setImportReport(null)}
            className="mt-2 text-(--color-ink-muted) hover:underline">Ausblenden</button>
        </div>
      )}

      <input
        value={search}
        onChange={(e) => setzeSuche(e.target.value)}
        placeholder="Suchen: Name, Ort oder PLZ"
        className="mt-4 w-full rounded border border-(--color-line) bg-(--color-surface-raised) px-3 py-2 text-sm md:max-w-sm"
      />

      {isPending && <ListSkeleton rows={6} label="Kunden werden geladen …" />}
      {isError && (
        <LoadError message="Kunden konnten nicht geladen werden." onRetry={() => void refetch()} />
      )}
      {data && data.items.length === 0 && (
        search.trim()
          ? <EmptyState
              title={`Kein Kunde passt zu „${search.trim()}".`}
              hint="Suchbegriff prüfen oder die Suche zurücksetzen."
              action={{ label: 'Suche zurücksetzen', onClick: () => setzeSuche('') }} />
          : <EmptyState
              title="Noch keine Kunden."
              hint="Lege den ersten Kunden an oder importiere die Kunden per CSV."
              action={isOffice ? { label: 'Ersten Kunden anlegen', onClick: () => setEditing('neu') } : undefined} />
      )}

      {data && data.items.length > 0 && (
      <div className="mt-4 overflow-x-auto rounded-lg border border-(--color-line) bg-(--color-surface-raised)">
        <table className="w-full text-sm">
          <thead>
            <tr className="border-b border-(--color-line) text-left text-(--color-ink-muted)">
              <th className="p-3 font-medium">Name</th>
              <th className="p-3 font-medium">Ort</th>
              <th className="hidden p-3 font-medium md:table-cell">E-Mail</th>
              <th className="p-3" />
            </tr>
          </thead>
          <tbody>
            {data.items.map((c) => (
              <tr key={c.id} className="border-b border-(--color-line) last:border-0">
                <td className="p-3 font-medium">
                  <Link to={`/kunden/${c.id}`} className="hover:text-(--color-accent) hover:underline">
                    {c.displayName}
                  </Link>
                </td>
                <td className="p-3 text-(--color-ink-muted)">
                  {[c.postalCode, c.city].filter(Boolean).join(' ')}
                </td>
                <td className="hidden p-3 text-(--color-ink-muted) md:table-cell">
                  {c.email ?? '—'}
                </td>
                <td className="p-3 text-right whitespace-nowrap">
                  {isOffice ? (
                    <>
                      <button onClick={() => setEditing(c)}
                        className="text-(--color-accent) hover:underline">Bearbeiten</button>
                      <button
                        onClick={() => {
                          if (window.confirm(`„${c.displayName}" wirklich löschen?`))
                            remove.mutate(c.id)
                        }}
                        className="ml-3 text-(--color-overdue) hover:underline">Löschen</button>
                    </>
                  ) : (
                    <Link to={`/kunden/${c.id}`}
                      className="text-(--color-accent) hover:underline">Ansehen</Link>
                  )}
                </td>
              </tr>
            ))}
          </tbody>
        </table>
      </div>
      )}

      <div className="mt-3 flex items-center justify-between text-sm text-(--color-ink-muted)">
        <span>{data?.total ?? 0} Kunden</span>
        <span className="flex items-center gap-2">
          <button disabled={page <= 1} onClick={() => setPage(page - 1)}
            className="rounded border border-(--color-line) px-2 py-1 disabled:opacity-40">Zurück</button>
          Seite {page} / {totalPages}
          <button disabled={page >= totalPages} onClick={() => setPage(page + 1)}
            className="rounded border border-(--color-line) px-2 py-1 disabled:opacity-40">Weiter</button>
        </span>
      </div>

      {editing !== null && (
        <KundenFormular
          initial={editing === 'neu' ? leer : editing}
          titel={editing === 'neu' ? 'Kunde anlegen' : 'Kunde bearbeiten'}
          busy={create.isPending || update.isPending}
          fehler={fehlerText(create.error) ?? fehlerText(update.error)}
          onClose={() => { create.reset(); update.reset(); setEditing(null) }}
          onSave={(input) => {
            const done = { onSuccess: () => { create.reset(); update.reset(); setEditing(null) } }
            if (editing === 'neu') create.mutate(input, done)
            else update.mutate({ id: editing.id, input }, done)
          }}
        />
      )}
    </section>
  )
}

function KundenFormular(props: {
  initial: CustomerInput
  titel: string
  busy: boolean
  fehler?: string | null
  onClose: () => void
  onSave: (input: CustomerInput) => void
}) {
  const [form, setForm] = useState<CustomerInput>(props.initial)
  const set = (patch: Partial<CustomerInput>) => setForm({ ...form, ...patch })
  const str = (v: string) => (v.trim() === '' ? null : v)
  // A11y (ADR-0027): echter Dialog — Fokus-Falle, Escape schließt, Fokus kehrt zum Auslöser
  // zurück; betitelt via aria-labelledby. Nutzt die vorhandene Primitive statt eigenem Overlay.
  const dialogRef = useModalA11y<HTMLDivElement>(props.onClose)
  const titleId = useId()

  const feld = 'w-full rounded border border-(--color-line) bg-(--color-surface) px-3 py-2 text-sm'
  const label = 'mt-3 block text-sm text-(--color-ink-muted)'

  return (
    <div className="fixed inset-0 z-10 flex items-center justify-center bg-black/40 p-4"
         onClick={props.onClose}>
      <div ref={dialogRef} role="dialog" aria-modal="true" aria-labelledby={titleId}
           className="w-full max-w-md rounded-lg bg-(--color-surface-raised) p-5"
           onClick={(e) => e.stopPropagation()}>
        <h2 id={titleId} className="text-lg font-semibold">{props.titel}</h2>

        <label className={label}>Name *
          <input className={feld} value={form.displayName} autoFocus
            onChange={(e) => set({ displayName: e.target.value })} />
        </label>
        <div className="grid grid-cols-2 gap-3">
          <label className={label}>PLZ
            <input className={feld} value={form.postalCode ?? ''}
              onChange={(e) => set({ postalCode: str(e.target.value) })} />
          </label>
          <label className={label}>Ort
            <input className={feld} value={form.city ?? ''}
              onChange={(e) => set({ city: str(e.target.value) })} />
          </label>
        </div>
        <label className={label}>Straße
          <input className={feld} value={form.street ?? ''}
            onChange={(e) => set({ street: str(e.target.value) })} />
        </label>
        <label className={label}>E-Mail
          <input className={feld} type="email" value={form.email ?? ''}
            onChange={(e) => set({ email: str(e.target.value) })} />
        </label>
        <label className="mt-3 flex items-center gap-2 text-sm">
          <input type="checkbox" checked={form.emailConsent}
            onChange={(e) => set({ emailConsent: e.target.checked })} />
          Einwilligung für E-Mail-Erinnerungen liegt vor
        </label>

        {props.fehler != null && (
          <p role="alert" className="mt-4 text-sm text-(--color-overdue)">{props.fehler}</p>
        )}

        <div className="mt-5 flex justify-end gap-2">
          <button onClick={props.onClose}
            className="rounded border border-(--color-line) px-3 py-2 text-sm">Abbrechen</button>
          <button
            disabled={form.displayName.trim() === '' || props.busy}
            onClick={() => props.onSave(form)}
            className="rounded bg-(--color-accent) px-3 py-2 text-sm font-medium text-(--color-accent-ink) disabled:opacity-40">
            Speichern
          </button>
        </div>
      </div>
    </div>
  )
}
