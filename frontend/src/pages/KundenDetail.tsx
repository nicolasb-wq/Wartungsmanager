// AP 3.1 Schritt 4 (Detailseite) + AP 3.2 (Objekte/Räume) + AP 3.3 (Anlagenkatalog).
// Bewusst eine Seite statt Tabs-Overengineering fürs MVP — die Anlagenakte selbst
// (Verlauf/Dokumente) bleibt laut Plan bis Phase 7/9 ein leeres Grundgerüst.
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { useState } from 'react'
import { Link, useNavigate, useParams } from 'react-router-dom'
import { assetsApi, customersApi, invoicesApi } from '../api'
import { formatCents } from '../lib/money'
import StatusBadge from '../components/StatusBadge'
import { ListSkeleton, LoadError } from '../components/ListStates'
import { INVOICE_TONE } from '../lib/statusBadge'
import { useUrlZustand, urlText } from '../lib/urlZustand'
import { INVOICE_STATUS_LABEL } from './Rechnungen'
import { offlineAssets } from '../api/offline'
import { cachedRead, useOnline } from '../api/offlineReads'
import { diffAssetToMerge } from '../api/types'
import { useAuth } from '../auth/AuthContext'
import { ApiError } from '../api/http/client'
import type { Asset, AssetCategory, MaintenancePlan, Property } from '../api/types'

export default function KundenDetail() {
  const { id = '' } = useParams()
  const online = useOnline()
  // networkMode 'always' + Read-Cache: die Kundenakte (Kunde, Objekte) bleibt im
  // Funkloch einsehbar (zwischengespeicherter Stand), statt leer zu laufen.
  const kundeQ = useQuery({
    queryKey: ['customer', id], networkMode: 'always',
    queryFn: () => cachedRead(`customer:${id}`, () => customersApi.get(id)),
  })
  const { data: kunde, isPending } = kundeQ
  const { data: properties } = useQuery({
    queryKey: ['properties', id], networkMode: 'always',
    queryFn: () => cachedRead(`properties:${id}`, () => assetsApi.propertiesByCustomer(id)),
  })
  const qc = useQueryClient()
  const navigate = useNavigate()
  const { isOffice, isAdmin } = useAuth()   // Stammdatenpflege ist Büro/Dispo (ADR-0014); Techniker sieht die Akte nur lesend
  // Finanzsicht der Akte (Büro): Rechnungen des Kunden + offener Saldo.
  const { data: rechnungen } = useQuery({
    queryKey: ['customer-invoices', id], queryFn: () => invoicesApi.byCustomer(id), enabled: isOffice,
  })
  const [neuesObjekt, setNeuesObjekt] = useState(false)
  const [auskunftBusy, setAuskunftBusy] = useState<null | 'json' | 'pdf'>(null)
  const [auskunftFehler, setAuskunftFehler] = useState(false)

  // DSGVO-Auskunft (Art. 15): lädt den PII-Datenbestand herunter — als maschinenlesbares
  // JSON (ADR-0029) ODER als ausdruckbares PDF (ADR-0042). Gleiche Datenbasis.
  async function auskunftLaden(format: 'json' | 'pdf') {
    setAuskunftBusy(format); setAuskunftFehler(false)
    try {
      const blob = format === 'pdf'
        ? await customersApi.exportPdf(id)
        : await customersApi.exportData(id)
      const url = URL.createObjectURL(blob)
      const a = document.createElement('a')
      a.href = url; a.download = `kunde-${id}-auskunft.${format}`
      document.body.appendChild(a); a.click(); a.remove()
      setTimeout(() => URL.revokeObjectURL(url), 10_000)
    } catch { setAuskunftFehler(true) } finally { setAuskunftBusy(null) }
  }

  const createProperty = useMutation({
    mutationFn: (label: string) => assetsApi.createProperty({
      customerId: id, label, street: null, postalCode: null, city: null, accessNotes: null,
    }),
    onSuccess: () => { qc.invalidateQueries({ queryKey: ['properties', id] }); setNeuesObjekt(false) },
  })

  // DSGVO-Anonymisierung (ADR-0025): unwiderruflich, admin-only. Nach Erfolg zurück
  // zur Liste — der Kunde ist dort weg (soft-deleted). Bewusst NICHT offline-fähig
  // (kein networkMode 'always'): ein so endgültiger Schritt braucht Online-Bestätigung.
  const anonymize = useMutation({
    mutationFn: () => customersApi.anonymize(id),
    onSuccess: () => { qc.invalidateQueries({ queryKey: ['customers'] }); navigate('/kunden') },
  })

  if (isPending) return <div className="mt-4"><ListSkeleton rows={4} label="Kundenakte wird geladen …" /></div>
  // Ladefehler (kein Cache vorhanden) nicht als „nicht gefunden" ausgeben — der
  // ist wiederholbar, ein echtes 404 nicht.
  if (kundeQ.isError) return (
    <div className="mt-4"><LoadError message="Kundenakte konnte nicht geladen werden." onRetry={() => void kundeQ.refetch()} /></div>
  )
  if (!kunde) return (
    <section>
      <p className="text-(--color-overdue)">Kunde nicht gefunden.</p>
      <Link to="/kunden" className="text-(--color-accent) hover:underline">Zurück zur Liste</Link>
    </section>
  )

  return (
    <section>
      <Link to="/kunden" className="text-sm text-(--color-ink-muted) hover:underline">← Kunden</Link>
      {!online && (
        <p className="mt-2 rounded-lg border border-(--color-line) bg-(--color-surface-raised) px-3 py-2 text-sm text-(--color-ink-muted)">
          📴 Offline — zwischengespeicherter Stand. Änderungen sind erst wieder mit Verbindung möglich.
        </p>
      )}
      <h1 className="mt-1 text-xl font-semibold">{kunde.displayName}</h1>
      <p className="text-(--color-ink-muted)">
        {[kunde.street, [kunde.postalCode, kunde.city].filter(Boolean).join(' ')]
          .filter(Boolean).join(', ') || 'Keine Adresse hinterlegt'}
        {kunde.email && <> · {kunde.email}</>}
      </p>

      <div className="mt-6 flex items-center justify-between">
        <h2 className="text-lg font-semibold">Objekte</h2>
        {isOffice && (
          <button onClick={() => setNeuesObjekt(true)}
            className="rounded bg-(--color-accent) px-3 py-1.5 text-sm font-medium text-(--color-accent-ink)">
            Objekt anlegen
          </button>
        )}
      </div>

      {neuesObjekt && (
        <NeuesObjektFormular
          busy={createProperty.isPending}
          onCancel={() => setNeuesObjekt(false)}
          onSave={(label) => createProperty.mutate(label)}
        />
      )}

      {properties?.length === 0 && !neuesObjekt && (
        <p className="mt-3 text-(--color-ink-muted)">Noch keine Objekte hinterlegt.</p>
      )}

      <div className="mt-3 space-y-4">
        {properties?.map((p) => <ObjektKarte key={p.id} property={p} />)}
      </div>

      {/* Rechnungen des Kunden + offener Saldo (Büro) */}
      {isOffice && rechnungen && rechnungen.items.length > 0 && (
        <div className="mt-8" data-testid="kunde-rechnungen">
          <div className="flex flex-wrap items-baseline justify-between gap-2">
            <h2 className="text-lg font-semibold">Rechnungen</h2>
            <span className="text-sm">
              Offener Saldo:{' '}
              <span className={`font-semibold tabular-nums ${
                rechnungen.openTotalCents > 0 ? 'text-(--color-overdue)' : 'text-(--color-ok)'}`}
                data-testid="kunde-saldo">{formatCents(rechnungen.openTotalCents)}</span>
              {rechnungen.overdueOpenCents > 0 && (
                <span className="text-(--color-ink-muted)"> · {formatCents(rechnungen.overdueOpenCents)} überfällig</span>
              )}
            </span>
          </div>
          <div className="mt-3 overflow-x-auto rounded-lg border border-(--color-line) bg-(--color-surface-raised)">
            <table className="w-full text-sm">
              <thead>
                <tr className="border-b border-(--color-line) text-left text-(--color-ink-muted)">
                  <th className="p-2 font-medium">Nr.</th>
                  <th className="p-2 font-medium">Datum</th>
                  <th className="p-2 font-medium">Status</th>
                  <th className="p-2 text-right font-medium">Brutto</th>
                  <th className="p-2 text-right font-medium">Offen</th>
                </tr>
              </thead>
              <tbody>
                {rechnungen.items.map((r) => (
                  <tr key={r.id} className="border-b border-(--color-line) last:border-0">
                    <td className="p-2 font-mono">
                      <Link to={`/rechnungen/${r.id}`} className="text-(--color-accent) hover:underline">
                        {r.number === null ? '(Entwurf)' : `#${r.number}`}
                      </Link>
                    </td>
                    <td className="p-2 whitespace-nowrap">
                      {r.issuedOn ? new Date(r.issuedOn + 'T00:00:00Z').toLocaleDateString('de-DE', { timeZone: 'UTC' }) : '—'}
                    </td>
                    <td className="p-2"><StatusBadge tone={INVOICE_TONE[r.status]} label={INVOICE_STATUS_LABEL[r.status]} /></td>
                    <td className="p-2 text-right tabular-nums">{formatCents(r.grossCents)}</td>
                    <td className="p-2 text-right tabular-nums">{r.openCents > 0 ? formatCents(r.openCents) : '—'}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        </div>
      )}

      {isAdmin && online && (
        <div className="mt-10 rounded-lg border border-(--color-line) bg-(--color-surface-raised) p-4">
          <h2 className="text-sm font-semibold">DSGVO-Auskunft (Art. 15)</h2>
          <p className="mt-1 text-sm text-(--color-ink-muted)">
            Lädt den vollständigen personenbezogenen Datenbestand dieses Kunden herunter —
            Stammdaten, Objekte, Wartungshistorie und Versandjournal. Als <strong>PDF</strong>
            {' '}zum Aushändigen oder als <strong>JSON</strong> zur Weiterverarbeitung. Der
            Vorgang wird protokolliert.
          </p>
          <div className="mt-3 flex flex-wrap gap-2">
            <button
              disabled={auskunftBusy !== null}
              onClick={() => auskunftLaden('pdf')}
              className="rounded bg-(--color-accent) px-3 py-1.5 text-sm font-medium text-(--color-accent-ink) disabled:opacity-40">
              {auskunftBusy === 'pdf' ? 'Erstelle PDF …' : 'Auskunft als PDF'}
            </button>
            <button
              disabled={auskunftBusy !== null}
              onClick={() => auskunftLaden('json')}
              className="rounded border border-(--color-line) px-3 py-1.5 text-sm font-medium disabled:opacity-40">
              {auskunftBusy === 'json' ? 'Erstelle JSON …' : 'Auskunft als JSON'}
            </button>
          </div>
          {auskunftFehler && (
            <p role="alert" className="mt-2 text-sm text-(--color-overdue)">
              Auskunft fehlgeschlagen. Bitte erneut versuchen.
            </p>
          )}
        </div>
      )}

      {isAdmin && online && (
        <div className="mt-4 rounded-lg border border-(--color-overdue)/40 bg-(--color-overdue)/5 p-4">
          <h2 className="text-sm font-semibold text-(--color-overdue)">DSGVO-Löschung</h2>
          <p className="mt-1 text-sm text-(--color-ink-muted)">
            Entfernt <strong>unwiderruflich</strong> alle personenbezogenen Daten dieses Kunden —
            auch Unterschrift, Fotos und Freitexte in bereits abgeschlossenen Protokollen. Die
            Protokoll-Struktur, Zeitpunkte und die Audit-Spur bleiben (Revisionssicherheit). Nicht
            rückgängig zu machen.
          </p>
          <button
            disabled={anonymize.isPending}
            onClick={() => {
              if (confirm(
                `„${kunde.displayName}" wirklich DSGVO-anonymisieren?\n\n` +
                'Alle personenbezogenen Daten werden unwiderruflich entfernt. ' +
                'Dieser Schritt kann NICHT rückgängig gemacht werden.'
              )) anonymize.mutate()
            }}
            className="mt-3 rounded border border-(--color-overdue) px-3 py-1.5 text-sm font-medium text-(--color-overdue) hover:bg-(--color-overdue) hover:text-(--color-on-strong) disabled:opacity-40">
            {anonymize.isPending ? 'Anonymisiere …' : 'Kunde DSGVO-anonymisieren'}
          </button>
          {anonymize.isError && (
            <p role="alert" className="mt-2 text-sm text-(--color-overdue)">
              {anonymize.error instanceof ApiError && anonymize.error.status === 403
                ? 'Nur Administratoren dürfen anonymisieren.'
                : 'Anonymisierung fehlgeschlagen. Bitte erneut versuchen.'}
            </p>
          )}
        </div>
      )}
    </section>
  )
}

function NeuesObjektFormular(props: {
  busy: boolean; onCancel: () => void; onSave: (label: string) => void
}) {
  const [label, setLabel] = useState('')
  return (
    <div className="mt-3 flex gap-2 rounded-lg border border-(--color-line) bg-(--color-surface-raised) p-3">
      <input autoFocus value={label} onChange={(e) => setLabel(e.target.value)}
        placeholder="z. B. Hauptgebäude, Musterweg 1"
        className="flex-1 rounded border border-(--color-line) bg-(--color-surface) px-3 py-2 text-sm" />
      <button disabled={label.trim() === '' || props.busy}
        onClick={() => props.onSave(label.trim())}
        className="rounded bg-(--color-accent) px-3 py-2 text-sm font-medium text-(--color-accent-ink) disabled:opacity-40">
        Speichern
      </button>
      <button onClick={props.onCancel}
        className="rounded border border-(--color-line) px-3 py-2 text-sm">Abbrechen</button>
    </div>
  )
}

function ObjektKarte({ property }: { property: Property }) {
  const qc = useQueryClient()
  const { isOffice } = useAuth()
  const { data: rooms } = useQuery({
    queryKey: ['rooms', property.id], networkMode: 'always',
    queryFn: () => cachedRead(`rooms:${property.id}`, () => assetsApi.roomsByProperty(property.id)),
  })
  const { data: assets } = useQuery({
    queryKey: ['assets', property.id], networkMode: 'always',
    // ADR-0023: offline-schreibfähig — der Dekorator cacht die Liste, überlagert
    // ausstehende Offline-Schreibvorgänge (create/update/delete) und synct beim Netz.
    queryFn: () => offlineAssets.assetsByProperty(property.id),
  })
  const { data: categories } = useQuery({
    queryKey: ['categories'], networkMode: 'always',
    queryFn: () => cachedRead('categories', () => assetsApi.categories()),
  })
  const [neuerRaum, setNeuerRaum] = useState('')
  const [neueAnlage, setNeueAnlage] = useState(false)
  const [bearbeiten, setBearbeiten] = useState(false)

  const updateProperty = useMutation({
    // Das Formular liefert ALLE Felder (leere Felder als null). Direkt übernehmen —
    // ein `?? property.x` würde ein bewusstes Leeren still zurückdrehen (Datenverlust).
    mutationFn: (patch: Partial<Property>) => assetsApi.updateProperty(property.id, {
      customerId: property.customerId, label: patch.label ?? property.label,
      street: patch.street ?? null, postalCode: patch.postalCode ?? null,
      city: patch.city ?? null, accessNotes: patch.accessNotes ?? null,
    }),
    onSuccess: () => { qc.invalidateQueries({ queryKey: ['properties', property.customerId] }); setBearbeiten(false) },
  })

  const createRoom = useMutation({
    mutationFn: (name: string) => assetsApi.createRoom(property.id, name),
    onSuccess: () => { qc.invalidateQueries({ queryKey: ['rooms', property.id] }); setNeuerRaum('') },
  })

  return (
    <div className="rounded-lg border border-(--color-line) bg-(--color-surface-raised) p-4">
      <div className="flex items-start justify-between gap-3">
        <div>
          <h3 className="font-medium">{property.label}</h3>
          {property.accessNotes && (
            <p className="mt-0.5 text-sm text-(--color-warn)">⚑ {property.accessNotes}</p>
          )}
        </div>
        <div className="flex shrink-0 gap-2">
          {/* Objekt (Gebäude/Adresse) bearbeiten bleibt Büro; Anlage anlegen ist Feldarbeit. */}
          {isOffice && (
            <button onClick={() => setBearbeiten(!bearbeiten)}
              className="text-xs text-(--color-ink-muted) hover:underline">Bearbeiten</button>
          )}
          <button onClick={() => setNeueAnlage(true)}
            className="rounded border border-(--color-accent) px-2 py-1 text-xs font-medium text-(--color-accent)">
            + Anlage
          </button>
        </div>
      </div>

      {bearbeiten && (
        <ObjektFormular property={property} busy={updateProperty.isPending}
          onCancel={() => setBearbeiten(false)}
          onSave={(patch) => updateProperty.mutate(patch)} />
      )}

      {/* Räume: optionale einfache Liste (AP 3.2) */}
      <div className="mt-3 flex flex-wrap items-center gap-1.5">
        {rooms?.map((r) => (
          <span key={r.id} className="rounded-full border border-(--color-line) px-2 py-0.5 text-xs text-(--color-ink-muted)">
            {r.name}
          </span>
        ))}
        {/* Raum anlegen ist Feldarbeit (Anlage vor Ort platzieren, ADR-0014). */}
        <input value={neuerRaum} onChange={(e) => setNeuerRaum(e.target.value)}
          onKeyDown={(e) => {
            if (e.key === 'Enter' && neuerRaum.trim() !== '') createRoom.mutate(neuerRaum)
          }}
          placeholder="+ Raum (Enter)"
          className="w-28 rounded-full border border-dashed border-(--color-line) bg-transparent px-2 py-0.5 text-xs" />
      </div>

      {/* Anlagen */}
      <div className="mt-3 divide-y divide-(--color-line)">
        {assets?.length === 0 && (
          <p className="py-2 text-sm text-(--color-ink-muted)">Noch keine Anlagen.</p>
        )}
        {assets?.map((a) => <AnlagenZeile key={a.id} asset={a} rooms={rooms ?? []} categories={categories ?? []} />)}
      </div>

      {neueAnlage && (
        <AnlageFormular
          propertyId={property.id}
          rooms={rooms ?? []}
          onClose={() => setNeueAnlage(false)}
          onSaved={() => { qc.invalidateQueries({ queryKey: ['assets', property.id] }); setNeueAnlage(false) }}
        />
      )}
    </div>
  )
}

const MONATE = ['Januar', 'Februar', 'März', 'April', 'Mai', 'Juni',
  'Juli', 'August', 'September', 'Oktober', 'November', 'Dezember']

function ObjektFormular(props: {
  property: Property; busy: boolean
  onCancel: () => void; onSave: (patch: Partial<Property>) => void
}) {
  const [label, setLabel] = useState(props.property.label)
  const [street, setStreet] = useState(props.property.street ?? '')
  const [postalCode, setPostalCode] = useState(props.property.postalCode ?? '')
  const [city, setCity] = useState(props.property.city ?? '')
  const [accessNotes, setAccessNotes] = useState(props.property.accessNotes ?? '')
  const str = (v: string) => (v.trim() === '' ? null : v.trim())
  const feld = 'w-full rounded border border-(--color-line) bg-(--color-surface) px-2 py-1.5 text-sm'

  return (
    <div className="mt-2 rounded border border-(--color-line) bg-(--color-surface) p-3">
      <label className="block text-xs text-(--color-ink-muted)">Bezeichnung *
        <input className={feld} value={label} onChange={(e) => setLabel(e.target.value)} />
      </label>
      <label className="mt-2 block text-xs text-(--color-ink-muted)">Straße
        <input className={feld} value={street} onChange={(e) => setStreet(e.target.value)} />
      </label>
      <div className="mt-2 grid grid-cols-2 gap-2">
        <label className="block text-xs text-(--color-ink-muted)">PLZ
          <input className={feld} value={postalCode} onChange={(e) => setPostalCode(e.target.value)} />
        </label>
        <label className="block text-xs text-(--color-ink-muted)">Ort
          <input className={feld} value={city} onChange={(e) => setCity(e.target.value)} />
        </label>
      </div>
      <label className="mt-2 block text-xs text-(--color-ink-muted)">Zugangshinweis (Schlüssel, Hund, Klingel …)
        <input className={feld} value={accessNotes} onChange={(e) => setAccessNotes(e.target.value)} />
      </label>
      <div className="mt-3 flex justify-end gap-2">
        <button onClick={props.onCancel} className="rounded border border-(--color-line) px-3 py-1.5 text-sm">Abbrechen</button>
        <button disabled={label.trim() === '' || props.busy}
          onClick={() => props.onSave({ label: label.trim(), street: str(street),
            postalCode: str(postalCode), city: str(city), accessNotes: str(accessNotes) })}
          className="rounded bg-(--color-accent) px-3 py-1.5 text-sm font-medium text-(--color-accent-ink) disabled:opacity-40">
          Speichern
        </button>
      </div>
    </div>
  )
}

/** WM-02: Welche Anlage aufgeklappt ist, steht in der URL — damit ist „die
 *  Gastherme im Keller bei Kunde X" verlinkbar. Reines Aufklappen, kein Entwurf.
 *  Der Bearbeiten-Modus daneben bleibt lokal: er hostet ein ungesendetes
 *  Formular, und `.claude/rules/ui-design.md` verlangt, Entwuerfe beim
 *  Mandantenwechsel zu verwerfen — eine URL ueberlebt den aber. */
const ANLAGE_CODEC = urlText('')

function AnlagenZeile({ asset, rooms, categories }: {
  asset: Asset; rooms: { id: string; name: string }[]; categories: AssetCategory[]
}) {
  const qc = useQueryClient()
  const { isOffice } = useAuth()
  const raum = rooms.find((r) => r.id === asset.roomId)?.name
  const [offeneAnlage, setOffeneAnlage] = useUrlZustand('anlage', ANLAGE_CODEC, 'anfuegen')
  const offen = offeneAnlage === asset.id
  const [bearbeiten, setBearbeiten] = useState(false)
  const { data: plan } = useQuery({
    queryKey: ['plan', asset.id], queryFn: () => assetsApi.planByAsset(asset.id),
  })

  const [konflikt, setKonflikt] = useState<string[]>([])
  const updateAsset = useMutation({
    // ADR-0023: feldweiser Merge über den Offline-Dekorator. Der Diff (current→next)
    // schickt NUR geänderte Felder; der Server merged feldweise + löst Konflikte per LWW.
    networkMode: 'always',   // offline nicht pausieren — der Dekorator queued selbst
    mutationFn: async (patch: Partial<Asset>) => {
      const next = {
        propertyId: asset.propertyId, roomId: asset.roomId, categoryId: asset.categoryId,
        label: asset.label, manufacturer: asset.manufacturer, model: asset.model,
        serialNumber: asset.serialNumber, installedOn: asset.installedOn, ...patch,
      }
      const spec = diffAssetToMerge(asset, next, new Date().toISOString())
      return offlineAssets.updateAssetMerge(asset.id, asset.propertyId, spec)
    },
    onSuccess: (outcome) => {
      qc.invalidateQueries({ queryKey: ['assets', asset.propertyId] })
      if (outcome.conflicts.length > 0) setKonflikt(outcome.conflicts)
      else { setKonflikt([]); setBearbeiten(false) }
    },
  })
  const deleteAsset = useMutation({
    // ADR-0023: Tombstone-Löschung; baseUpdatedAt schützt vor Löschen einer
    // zwischenzeitlich geänderten Anlage (409). Offline ⇒ gequeued.
    networkMode: 'always',
    mutationFn: () => offlineAssets.deleteAsset(asset.id, asset.propertyId, asset.updatedAt),
    onSuccess: () => qc.invalidateQueries({ queryKey: ['assets', asset.propertyId] }),
  })

  return (
    <div className="py-2 text-sm">
      <div className="flex items-center justify-between">
        <div>
          <span className="font-medium">{asset.label}</span>
          {(asset.manufacturer || asset.model) && (
            <span className="text-(--color-ink-muted)"> · {[asset.manufacturer, asset.model].filter(Boolean).join(' ')}</span>
          )}
          {raum && <span className="text-(--color-ink-muted)"> · {raum}</span>}
        </div>
        <div className="flex shrink-0 items-center gap-3">
          {/* Anlage bearbeiten (Stammdaten wie Seriennummer) ist Feldarbeit (ADR-0014). */}
          <button onClick={() => { setBearbeiten(!bearbeiten); setOffeneAnlage('') }}
            className="text-xs text-(--color-ink-muted) hover:underline">Bearbeiten</button>
          {/* Löschen (Soft-Delete, ADR-0023) — Feldarbeit, offline-fähig, mit Rückfrage. */}
          <button disabled={deleteAsset.isPending}
            onClick={() => { if (confirm(`Anlage „${asset.label}" wirklich löschen?`)) deleteAsset.mutate() }}
            className="text-xs text-(--color-overdue) hover:underline disabled:opacity-40">Löschen</button>
          {/* Techniker sieht einen bestehenden Plan lesend; „Wartungsplan +" (Neuanlage) nur Büro. */}
          {(isOffice || plan) && (
            <button onClick={() => { setOffeneAnlage(offen ? '' : asset.id); setBearbeiten(false) }}
              className="text-xs text-(--color-accent) hover:underline">
              {plan ? `Wartung alle ${plan.intervalMonths} Mon.` : 'Wartungsplan +'}
            </button>
          )}
        </div>
      </div>
      {(konflikt.length > 0 || deleteAsset.error) && (
        <p role="alert" className="mt-1 text-xs text-(--color-warn)">
          {deleteAsset.error instanceof ApiError
            ? deleteAsset.error.message
            : `Zwischenzeitlich auch im Büro geändert (zusammengeführt): ${konflikt.join(', ')}.`}
        </p>
      )}
      {bearbeiten && (
        <AnlageBearbeitenFormular asset={asset} rooms={rooms} busy={updateAsset.isPending}
          onCancel={() => setBearbeiten(false)}
          onSave={(patch) => updateAsset.mutate(patch)} />
      )}
      {offen && (
        <WartungsplanKarte asset={asset} plan={plan ?? null} categories={categories}
          onSaved={() => { qc.invalidateQueries({ queryKey: ['plan', asset.id] }); setOffeneAnlage('') }} />
      )}
    </div>
  )
}

function AnlageBearbeitenFormular(props: {
  asset: Asset
  rooms: { id: string; name: string }[]
  busy: boolean
  onCancel: () => void
  onSave: (patch: Partial<Asset>) => void
}) {
  const [label, setLabel] = useState(props.asset.label)
  const [manufacturer, setManufacturer] = useState(props.asset.manufacturer ?? '')
  const [model, setModel] = useState(props.asset.model ?? '')
  const [serialNumber, setSerialNumber] = useState(props.asset.serialNumber ?? '')
  const [installedOn, setInstalledOn] = useState(props.asset.installedOn ?? '')
  const [roomId, setRoomId] = useState(props.asset.roomId ?? '')

  const feld = 'w-full rounded border border-(--color-line) bg-(--color-surface) px-3 py-2 text-sm'
  const norm = (s: string) => { const t = s.trim(); return t === '' ? null : t }

  return (
    <div className="mt-2 rounded border border-(--color-accent) p-3">
      <p className="text-sm font-medium">Anlage bearbeiten</p>
      <label className="mt-2 block text-sm text-(--color-ink-muted)">Bezeichnung *
        <input className={feld} value={label} onChange={(e) => setLabel(e.target.value)} />
      </label>
      <div className="grid grid-cols-2 gap-2">
        <label className="mt-2 block text-sm text-(--color-ink-muted)">Hersteller
          <input className={feld} value={manufacturer} onChange={(e) => setManufacturer(e.target.value)} />
        </label>
        <label className="mt-2 block text-sm text-(--color-ink-muted)">Modell
          <input className={feld} value={model} onChange={(e) => setModel(e.target.value)} />
        </label>
        <label className="mt-2 block text-sm text-(--color-ink-muted)">Seriennummer
          <input className={feld} value={serialNumber} onChange={(e) => setSerialNumber(e.target.value)} />
        </label>
        <label className="mt-2 block text-sm text-(--color-ink-muted)">Einbaudatum
          <input type="date" className={feld} value={installedOn}
            onChange={(e) => setInstalledOn(e.target.value)} />
        </label>
        <label className="mt-2 block text-sm text-(--color-ink-muted)">Raum
          <select className={feld} value={roomId} onChange={(e) => setRoomId(e.target.value)}>
            <option value="">– keiner –</option>
            {props.rooms.map((r) => <option key={r.id} value={r.id}>{r.name}</option>)}
          </select>
        </label>
      </div>
      <div className="mt-3 flex justify-end gap-2">
        <button onClick={props.onCancel}
          className="rounded border border-(--color-line) px-3 py-2 text-sm">Abbrechen</button>
        <button disabled={label.trim() === '' || props.busy}
          onClick={() => props.onSave({
            label: label.trim(),
            manufacturer: norm(manufacturer), model: norm(model),
            serialNumber: norm(serialNumber), installedOn: norm(installedOn),
            roomId: roomId || null,
          })}
          className="rounded bg-(--color-accent) px-3 py-2 text-sm font-medium text-(--color-accent-ink) disabled:opacity-40">
          Speichern
        </button>
      </div>
    </div>
  )
}

function WartungsplanKarte(props: {
  asset: Asset; plan: MaintenancePlan | null; categories: AssetCategory[]; onSaved: () => void
}) {
  const { isOffice } = useAuth()
  const kategorie = props.categories.find((c) => c.id === props.asset.categoryId)
  const [intervalMonths, setIntervalMonths] = useState(
    props.plan?.intervalMonths ?? kategorie?.defaultIntervalMonths ?? 12)
  const [monat, setMonat] = useState<number | null>(props.plan?.preferredMonth ?? null)
  const qc = useQueryClient()

  const save = useMutation({
    mutationFn: () => assetsApi.savePlan({
      assetId: props.asset.id, intervalMonths: intervalMonths, preferredMonth: monat,
      isActive: true, lastCompletedOn: props.plan?.lastCompletedOn ?? null,
    }),
    onSuccess: props.onSaved,
  })
  const deactivate = useMutation({
    mutationFn: () => assetsApi.deactivatePlan(props.asset.id),
    onSuccess: () => { qc.invalidateQueries({ queryKey: ['plan', props.asset.id] }); props.onSaved() },
  })
  const planFehler = save.error ?? deactivate.error   // Serverfehler sonst still

  // Techniker sehen den Plan nur lesend (Planpflege ist Büro/Dispo, ADR-0014);
  // erreichbar ist die Karte für sie ohnehin nur bei bestehendem Plan.
  if (!isOffice) {
    return (
      <div className="mt-2 rounded border border-(--color-line) bg-(--color-surface) p-3 text-sm text-(--color-ink-muted)">
        {props.plan
          ? <>Wartung alle {props.plan.intervalMonths} Monate{props.plan.preferredMonth
              ? ` · bevorzugt ${MONATE[props.plan.preferredMonth - 1]}` : ''}.</>
          : <>Kein aktiver Wartungsplan.</>}
      </div>
    )
  }

  const feld = 'rounded border border-(--color-line) bg-(--color-surface) px-2 py-1.5 text-sm'
  return (
    <div className="mt-2 rounded border border-(--color-line) bg-(--color-surface) p-3">
      {kategorie && !props.plan && (
        <p className="mb-2 text-xs text-(--color-ink-muted)">
          Vorschlag aus Katalog „{kategorie.name}": {kategorie.defaultIntervalMonths} Monate
        </p>
      )}
      <div className="flex flex-wrap items-end gap-2">
        <label className="text-xs text-(--color-ink-muted)">Intervall (Monate)
          <input type="number" min={1} max={120} value={intervalMonths}
            onChange={(e) => setIntervalMonths(Number(e.target.value))}
            className={`${feld} block w-24`} />
        </label>
        <label className="text-xs text-(--color-ink-muted)">Bevorzugter Monat
          <select value={monat ?? ''} onChange={(e) => setMonat(e.target.value ? Number(e.target.value) : null)}
            className={`${feld} block`}>
            <option value="">– egal –</option>
            {MONATE.map((m, i) => <option key={i} value={i + 1}>{m}</option>)}
          </select>
        </label>
        <button disabled={intervalMonths < 1 || intervalMonths > 120 || save.isPending}
          onClick={() => save.mutate()}
          className="rounded bg-(--color-accent) px-3 py-1.5 text-sm font-medium text-(--color-accent-ink) disabled:opacity-40">
          {props.plan ? 'Aktualisieren' : 'Plan aktivieren'}
        </button>
        {planFehler && (
          <p role="alert" className="w-full text-sm text-(--color-overdue)">
            {planFehler instanceof ApiError ? planFehler.message : 'Speichern fehlgeschlagen.'}
          </p>
        )}
        {props.plan && (
          <button onClick={() => deactivate.mutate()}
            className="text-xs text-(--color-overdue) hover:underline">Deaktivieren</button>
        )}
      </div>
    </div>
  )
}

function AnlageFormular(props: {
  propertyId: string
  rooms: { id: string; name: string }[]
  onClose: () => void
  onSaved: () => void
}) {
  const [suche, setSuche] = useState('')
  const [gewaehlt, setGewaehlt] = useState<AssetCategory | null>(null)
  const [label, setLabel] = useState('')
  const [roomId, setRoomId] = useState('')
  const [manufacturer, setManufacturer] = useState('')

  const { data: treffer } = useQuery({
    queryKey: ['categorySearch', suche],
    queryFn: () => assetsApi.searchCategories(suche),
    enabled: gewaehlt === null,
  })
  const create = useMutation({
    // ADR-0023: über den Offline-Dekorator — im Funkloch wird lokal angelegt + gequeued.
    // networkMode 'always': sonst PAUSIERT React Query die Mutation offline (Default
    // 'online'), und der Dekorator käme nie zum Queuen.
    networkMode: 'always',
    mutationFn: () => offlineAssets.createAsset({
      propertyId: props.propertyId, roomId: roomId || null,
      categoryId: gewaehlt?.id || null, label: label.trim(),
      manufacturer: manufacturer.trim() || null, model: null, serialNumber: null, installedOn: null,
    }),
    onSuccess: props.onSaved,
  })

  const feld = 'w-full rounded border border-(--color-line) bg-(--color-surface) px-3 py-2 text-sm'

  return (
    <div className="mt-4 rounded-lg border border-(--color-accent) p-3">
      <p className="text-sm font-medium">Anlage anlegen</p>

      {gewaehlt === null ? (
        <>
          <input autoFocus value={suche} onChange={(e) => setSuche(e.target.value)}
            placeholder='Anlagentyp suchen, z. B. "Gastherme" oder "waermepumpe"'
            className={`${feld} mt-2`} />
          <div className="mt-1 max-h-40 overflow-y-auto rounded border border-(--color-line)">
            {treffer?.map((c) => (
              <button key={c.id} onClick={() => { setGewaehlt(c); setLabel(c.name) }}
                className="block w-full px-3 py-1.5 text-left text-sm hover:bg-(--color-surface)">
                {c.name}
                <span className="ml-2 text-(--color-ink-muted)">Standardintervall: {c.defaultIntervalMonths} Monate</span>
              </button>
            ))}
            {treffer?.length === 0 && (
              <p className="px-3 py-1.5 text-sm text-(--color-ink-muted)">Kein Katalogtyp gefunden.</p>
            )}
          </div>
          <button onClick={() => setGewaehlt({ id: '', name: '', defaultIntervalMonths: 12, isSystem: false })}
            className="mt-1 text-xs text-(--color-ink-muted) hover:underline">
            Ohne Katalogtyp fortfahren
          </button>
          <button onClick={props.onClose} className="mt-2 block text-xs text-(--color-ink-muted) hover:underline">
            Abbrechen
          </button>
        </>
      ) : (
        <>
          {gewaehlt.id !== '' && (
            <p className="mt-2 rounded bg-(--color-surface) px-3 py-2 text-sm">
              Katalogtyp: <strong>{gewaehlt.name}</strong> · Standardintervall {gewaehlt.defaultIntervalMonths} Monate
              <button onClick={() => setGewaehlt(null)} className="ml-2 text-(--color-accent) hover:underline">ändern</button>
            </p>
          )}
          <label className="mt-2 block text-sm text-(--color-ink-muted)">Bezeichnung *
            <input className={feld} value={label} onChange={(e) => setLabel(e.target.value)} />
          </label>
          <div className="grid grid-cols-2 gap-2">
            <label className="mt-2 block text-sm text-(--color-ink-muted)">Hersteller
              <input className={feld} value={manufacturer} onChange={(e) => setManufacturer(e.target.value)} />
            </label>
            <label className="mt-2 block text-sm text-(--color-ink-muted)">Raum
              <select className={feld} value={roomId} onChange={(e) => setRoomId(e.target.value)}>
                <option value="">– keiner –</option>
                {props.rooms.map((r) => <option key={r.id} value={r.id}>{r.name}</option>)}
              </select>
            </label>
          </div>
          {create.isError && (
            <p role="alert" className="mt-2 text-sm text-(--color-overdue)">
              {create.error instanceof ApiError ? create.error.message : 'Anlegen fehlgeschlagen.'}
            </p>
          )}
          <div className="mt-3 flex justify-end gap-2">
            <button onClick={props.onClose} className="rounded border border-(--color-line) px-3 py-2 text-sm">Abbrechen</button>
            <button disabled={label.trim() === '' || create.isPending} onClick={() => create.mutate()}
              className="rounded bg-(--color-accent) px-3 py-2 text-sm font-medium text-(--color-accent-ink) disabled:opacity-40">
              Speichern
            </button>
          </div>
        </>
      )}
    </div>
  )
}
