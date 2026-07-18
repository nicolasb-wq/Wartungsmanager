// AP 7.2 (Wireframe 13.5) + 7.3: Checklisten-Durchführung mobil.
// Autosave nach JEDEM Punkt (kleiner idempotenter PATCH) — ein Akku-Tod auf der
// Leiter kostet maximal einen Prüfpunkt; zugleich Vorarbeit für die Offline-
// Outbox in V1.1 (gleiche kleine Writes). Reload-Sicherheit: die Protokoll-Id
// steht in der URL, get() lädt den Serverstand.
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { useState } from 'react'
import { Link, useNavigate, useParams } from 'react-router-dom'
import { protocolsApi } from '../api'
import { ApiError } from '../api/http/client'
import type { DefectSeverity, ItemResult, Protocol, ProtocolItem } from '../api/types'
import { compressPhoto, computeProgress, parseMeasurementInput } from '../lib/protokoll'
import UnterschriftCanvas from '../components/UnterschriftCanvas'

export default function Protokoll() {
  const { protocolId = '' } = useParams()
  const qc = useQueryClient()
  const { data: protokoll } = useQuery({
    queryKey: ['protocol', protocolId],
    queryFn: () => protocolsApi.get(protocolId),
  })
  const [mangelItem, setMangelItem] = useState<ProtocolItem | null>(null)
  const [abschluss, setAbschluss] = useState(false)

  const patch = useMutation({
    mutationFn: (p: { itemId: string; patch: Parameters<typeof protocolsApi.patchItem>[2] }) =>
      protocolsApi.patchItem(protocolId, p.itemId, p.patch),
    onSuccess: () => qc.invalidateQueries({ queryKey: ['protocol', protocolId] }),
  })

  if (protokoll === undefined) return <p className="text-(--color-ink-muted)">Lädt …</p>
  if (protokoll === null) return <p className="text-(--color-overdue)">Protokoll nicht gefunden.</p>
  if (protokoll.status === 'completed') return <Abgeschlossen protokoll={protokoll} />

  const { done, total } = computeProgress(protokoll.items)

  return (
    <section className="mx-auto max-w-xl">
      <Link to="/heute" className="text-sm text-(--color-ink-muted) hover:underline">← Heute</Link>
      <h1 className="mt-1 text-xl font-semibold">Wartungsprotokoll</h1>

      {/* Fortschrittsbalken */}
      <div className="sticky top-0 z-10 -mx-1 mt-2 bg-(--color-surface) px-1 py-2">
        <div className="h-2 overflow-hidden rounded-full bg-(--color-line)">
          <div className="h-full bg-(--color-accent) transition-all"
            style={{ width: `${total === 0 ? 0 : (done / total) * 100}%` }} />
        </div>
        <p className="mt-1 text-xs text-(--color-ink-muted)">{done} von {total} Punkten erfasst</p>
        {patch.isError && (
          // Autosave scheitert im Feld sonst STILL (Funkloch/409) → Datenverlust.
          // Sichtbar machen + zum erneuten Antippen auffordern.
          <p role="alert" className="mt-1 rounded bg-(--color-overdue) px-2 py-1 text-xs font-medium text-white">
            Nicht gespeichert: {patch.error instanceof ApiError ? patch.error.message : 'Verbindungsproblem'}
            {' '}— den Punkt bitte erneut antippen.
          </p>
        )}
      </div>

      <div className="mt-2 space-y-3">
        {protokoll.items.map((item) => (
          <PruefpunktKarte key={item.id} item={item}
            busy={patch.isPending}
            onResult={(result) => {
              if (result === 'defect') setMangelItem(item)
              else patch.mutate({ itemId: item.id, patch: { result, defect: null } })
            }}
            onMeasured={(canonical) => patch.mutate({ itemId: item.id, patch: { measuredValue: canonical } })}
            onNote={(note) => patch.mutate({ itemId: item.id, patch: { note } })}
          />
        ))}
      </div>

      <button
        disabled={done < total}
        onClick={() => setAbschluss(true)}
        className="mt-6 w-full rounded-lg bg-(--color-accent) py-3 text-base font-semibold text-(--color-accent-ink) disabled:opacity-40">
        {done < total ? `Noch ${total - done} Punkte offen` : 'Wartung abschließen'}
      </button>

      {mangelItem && (
        <MangelDialog
          item={mangelItem}
          onClose={() => setMangelItem(null)}
          onSave={(defect) => {
            patch.mutate({ itemId: mangelItem.id, patch: { result: 'defect', defect } })
            setMangelItem(null)
          }}
        />
      )}
      {abschluss && (
        <AbschlussDialog protokoll={protokoll} onClose={() => setAbschluss(false)} />
      )}
    </section>
  )
}

function PruefpunktKarte(props: {
  item: ProtocolItem
  busy: boolean
  onResult: (r: ItemResult) => void
  onMeasured: (canonical: string | null) => void
  onNote: (note: string) => void
}) {
  const { item } = props
  const [messEingabe, setMessEingabe] = useState(
    item.measuredValue?.replace('.', ',') ?? '')
  const messUngueltig = messEingabe !== '' && parseMeasurementInput(messEingabe) === null
  // Ein Messpunkt darf NICHT als „OK" abgehakt werden, ohne dass ein gültiger
  // Messwert erfasst ist (sonst „grüner Haken" ohne Beleg). „Mangel"/„n. a."
  // bleiben ohne Wert erlaubt (Problem notiert bzw. nicht gemessen).
  const okGesperrt = item.itemType === 'measurement'
    && parseMeasurementInput(messEingabe) === null

  // Große Touch-Ziele (AP 7.2 Schritt 3) — min. 44px Höhe
  const btn = (aktiv: boolean, farbe: string) =>
    `min-h-11 flex-1 rounded-lg border text-sm font-semibold ${aktiv
      ? `${farbe} text-white border-transparent`
      : 'border-(--color-line) text-(--color-ink-muted)'}`

  return (
    <div className={`rounded-lg border p-3 ${item.result === 'defect'
      ? 'border-(--color-overdue) bg-(--color-surface-raised)'
      : 'border-(--color-line) bg-(--color-surface-raised)'}`}>
      <p className="font-medium">{item.label}</p>

      {item.itemType === 'note' ? (
        <textarea
          defaultValue={item.note ?? ''}
          onBlur={(e) => props.onNote(e.target.value)}
          placeholder="Optionale Bemerkungen …"
          className="mt-2 w-full rounded border border-(--color-line) bg-(--color-surface) px-3 py-2 text-sm"
          rows={2} />
      ) : (
        <>
          {item.itemType === 'measurement' && (
            <div className="mt-2 flex items-center gap-2">
              <input
                inputMode="decimal"
                value={messEingabe}
                onChange={(e) => setMessEingabe(e.target.value)}
                onBlur={() => {
                  const canonical = parseMeasurementInput(messEingabe)
                  if (canonical !== null || messEingabe === '') props.onMeasured(canonical)
                }}
                placeholder="Messwert"
                className={`w-32 rounded border px-3 py-2 text-sm ${messUngueltig
                  ? 'border-(--color-overdue)' : 'border-(--color-line)'} bg-(--color-surface)`} />
              <span className="text-sm text-(--color-ink-muted)">{item.unit}</span>
              {messUngueltig && (
                <span className="text-xs text-(--color-overdue)">Ungültige Zahl</span>
              )}
            </div>
          )}
          <div className="mt-2 flex gap-2">
            <button disabled={props.busy || okGesperrt} onClick={() => props.onResult('ok')}
              title={okGesperrt ? 'Erst einen gültigen Messwert eintragen' : undefined}
              className={btn(item.result === 'ok', 'bg-(--color-ok)')}>✓ OK</button>
            <button disabled={props.busy} onClick={() => props.onResult('defect')}
              className={btn(item.result === 'defect', 'bg-(--color-overdue)')}>! Mangel</button>
            <button disabled={props.busy} onClick={() => props.onResult('na')}
              className={btn(item.result === 'na', 'bg-(--color-ink-muted)')}>n. a.</button>
          </div>
          {item.defect && (
            <p className="mt-2 text-sm text-(--color-overdue)">
              {item.defect.description}
              {item.defect.repairRecommended && ' · Reparatur empfohlen'}
            </p>
          )}
        </>
      )}
    </div>
  )
}

function MangelDialog(props: {
  item: ProtocolItem
  onClose: () => void
  onSave: (defect: NonNullable<ProtocolItem['defect']>) => void
}) {
  const [description, setDescription] = useState(props.item.defect?.description ?? '')
  const [severity, setSeverity] = useState<DefectSeverity>(props.item.defect?.severity ?? 'medium')
  const [repair, setRepair] = useState(props.item.defect?.repairRecommended ?? false)
  const [photo, setPhoto] = useState<string | null>(props.item.defect?.photoDataUrl ?? null)
  const [photoBusy, setPhotoBusy] = useState(false)

  return (
    <div className="fixed inset-0 z-20 flex items-end justify-center bg-black/40 sm:items-center"
      onClick={props.onClose}>
      <div className="w-full max-w-md rounded-t-lg bg-(--color-surface-raised) p-4 sm:rounded-lg"
        onClick={(e) => e.stopPropagation()}>
        <h2 className="font-semibold">Mangel: {props.item.label}</h2>
        <textarea autoFocus value={description} onChange={(e) => setDescription(e.target.value)}
          placeholder="Was wurde festgestellt? *" rows={3}
          className="mt-2 w-full rounded border border-(--color-line) bg-(--color-surface) px-3 py-2 text-sm" />
        <div className="mt-2 flex gap-2">
          {(['low', 'medium', 'high'] as const).map((s) => (
            <button key={s} onClick={() => setSeverity(s)}
              className={`min-h-10 flex-1 rounded border text-sm ${severity === s
                ? 'border-(--color-accent) font-semibold text-(--color-accent)'
                : 'border-(--color-line) text-(--color-ink-muted)'}`}>
              {s === 'low' ? 'gering' : s === 'medium' ? 'mittel' : 'hoch'}
            </button>
          ))}
        </div>
        <label className="mt-3 flex min-h-11 items-center gap-2 text-sm">
          <input type="checkbox" checked={repair} onChange={(e) => setRepair(e.target.checked)} />
          Reparatur empfehlen (erscheint in Verkaufschancen)
        </label>
        <label className="mt-1 block text-sm text-(--color-ink-muted)">
          Foto (wird auf max. 1600 px komprimiert)
          <input type="file" accept="image/*" capture="environment" className="mt-1 block text-sm"
            onChange={async (e) => {
              const file = e.target.files?.[0]
              if (!file) return
              setPhotoBusy(true)
              try { setPhoto(await compressPhoto(file)) }
              finally { setPhotoBusy(false) }
            }} />
        </label>
        {photo && <img src={photo} alt="Mangelfoto" className="mt-2 max-h-32 rounded border border-(--color-line)" />}
        <div className="mt-4 flex gap-2">
          <button onClick={props.onClose}
            className="min-h-11 flex-1 rounded border border-(--color-line) text-sm">Abbrechen</button>
          <button
            disabled={description.trim() === '' || photoBusy}
            onClick={() => props.onSave({ description: description.trim(), severity,
              repairRecommended: repair, photoDataUrl: photo })}
            className="min-h-11 flex-1 rounded bg-(--color-overdue) text-sm font-semibold text-white disabled:opacity-40">
            Mangel speichern
          </button>
        </div>
      </div>
    </div>
  )
}

function AbschlussDialog(props: { protokoll: Protocol; onClose: () => void }) {
  const qc = useQueryClient()
  const navigate = useNavigate()
  const [signerName, setSignerName] = useState('')
  const [absent, setAbsent] = useState(false)
  const [signature, setSignature] = useState<string | null>(null)
  const maengel = props.protokoll.items.filter((i) => i.result === 'defect')

  const complete = useMutation({
    mutationFn: () => protocolsApi.complete(props.protokoll.id, {
      signerName: absent ? null : signerName.trim() || null,
      customerAbsent: absent,
      signatureDataUrl: signature,
    }),
    onSuccess: () => {
      qc.invalidateQueries({ queryKey: ['protocol', props.protokoll.id] })
      qc.invalidateQueries({ queryKey: ['tasks'] })
      navigate(`/protokoll/${props.protokoll.id}`)
      props.onClose()
    },
  })
  const bereit = absent || (signature !== null && signerName.trim() !== '')

  return (
    <div className="fixed inset-0 z-20 flex items-end justify-center bg-black/40 sm:items-center"
      onClick={props.onClose}>
      <div className="w-full max-w-md rounded-t-lg bg-(--color-surface-raised) p-4 sm:rounded-lg"
        onClick={(e) => e.stopPropagation()}>
        <h2 className="font-semibold">Wartung abschließen</h2>
        {maengel.length > 0 ? (
          <div className="mt-2 rounded border border-(--color-overdue) bg-(--color-surface) p-2 text-sm">
            <p className="font-medium text-(--color-overdue)">{maengel.length} Mangel/Mängel:</p>
            {maengel.map((m) => <p key={m.id} className="text-(--color-ink-muted)">• {m.label}</p>)}
          </div>
        ) : (
          <p className="mt-2 text-sm text-(--color-ok)">Keine Mängel festgestellt.</p>
        )}

        <label className="mt-3 flex min-h-11 items-center gap-2 text-sm">
          <input type="checkbox" checked={absent} onChange={(e) => setAbsent(e.target.checked)} />
          Kunde nicht anwesend
        </label>

        {!absent && (
          <>
            <input value={signerName} onChange={(e) => setSignerName(e.target.value)}
              placeholder="Name des Unterzeichners *"
              className="mt-2 w-full rounded border border-(--color-line) bg-(--color-surface) px-3 py-2 text-sm" />
            <p className="mt-3 text-sm text-(--color-ink-muted)">
              Unterschrift (Gerät ggf. quer halten):
            </p>
            <UnterschriftCanvas onChange={setSignature} />
          </>
        )}

        <div className="mt-4 flex gap-2">
          <button onClick={props.onClose}
            className="min-h-11 flex-1 rounded border border-(--color-line) text-sm">Zurück</button>
          <button disabled={!bereit || complete.isPending} onClick={() => complete.mutate()}
            className="min-h-11 flex-1 rounded bg-(--color-accent) text-sm font-semibold text-(--color-accent-ink) disabled:opacity-40">
            Abschließen & einfrieren
          </button>
        </div>
        <p className="mt-2 text-xs text-(--color-ink-muted)">
          Nach dem Abschluss ist das Protokoll unveränderbar (Revisionsschutz).
        </p>
      </div>
    </div>
  )
}

function Abgeschlossen({ protokoll }: { protokoll: Protocol }) {
  const maengel = protokoll.items.filter((i) => i.result === 'defect')
  const [pdfBusy, setPdfBusy] = useState(false)
  const [pdfFehler, setPdfFehler] = useState<string | null>(null)

  async function pdfLaden() {
    setPdfBusy(true)
    setPdfFehler(null)
    try {
      // AP 8: PDF mit Bearer-Header laden und als Datei anbieten (Object-URL).
      const blob = await protocolsApi.downloadPdf(protokoll.id)
      const url = URL.createObjectURL(blob)
      const a = document.createElement('a')
      a.href = url
      a.download = `protokoll-${protokoll.id}.pdf`
      document.body.appendChild(a)
      a.click()
      a.remove()
      // Kurz warten, bis der Download-Klick greift, dann den Speicher freigeben.
      setTimeout(() => URL.revokeObjectURL(url), 10_000)
    } catch {
      setPdfFehler('PDF konnte nicht geladen werden. Bitte erneut versuchen.')
    } finally {
      setPdfBusy(false)
    }
  }

  return (
    <section className="mx-auto max-w-xl">
      <Link to="/heute" className="text-sm text-(--color-ink-muted) hover:underline">← Heute</Link>
      <div className="mt-3 rounded-lg border border-(--color-ok) bg-(--color-surface-raised) p-4">
        <p className="font-semibold text-(--color-ok)">✓ Protokoll abgeschlossen und eingefroren</p>
        <p className="mt-1 text-sm text-(--color-ink-muted)">
          {protokoll.customerAbsent
            ? 'Kunde nicht anwesend — Unterschrift entfällt.'
            : `Unterschrieben von ${protokoll.signerName ?? '—'}.`}
          {maengel.length > 0 && ` ${maengel.length} Mangel/Mängel dokumentiert.`}
        </p>
        {protokoll.signatureDataUrl && (
          <img src={protokoll.signatureDataUrl} alt="Unterschrift"
            className="mt-2 max-h-20 rounded border border-(--color-line) bg-white" />
        )}
        <p className="mt-2 break-all text-xs text-(--color-ink-muted)">
          Prüfsumme: <code>{protokoll.contentHash}</code>
        </p>

        <button onClick={() => void pdfLaden()} disabled={pdfBusy}
          className="mt-4 w-full rounded-lg bg-(--color-accent) py-2.5 text-sm font-semibold text-(--color-accent-ink) disabled:opacity-40">
          {pdfBusy ? 'PDF wird erzeugt …' : 'PDF herunterladen'}
        </button>
        {pdfFehler && (
          <p role="alert" className="mt-2 text-sm text-(--color-overdue)">{pdfFehler}</p>
        )}
      </div>
    </section>
  )
}
