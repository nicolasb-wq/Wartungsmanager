// AP 7.2 (Wireframe 13.5) + 7.3: Checklisten-Durchführung mobil.
// Autosave nach JEDEM Punkt (kleiner idempotenter PATCH) — ein Akku-Tod auf der
// Leiter kostet maximal einen Prüfpunkt; zugleich Vorarbeit für die Offline-
// Outbox in V1.1 (gleiche kleine Writes). Reload-Sicherheit: die Protokoll-Id
// steht in der URL, get() lädt den Serverstand.
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { useEffect, useRef, useState } from 'react'
import { Link, useNavigate, useParams } from 'react-router-dom'
import { offlineProtocols, useProtocolSync } from '../api/offline'
import { ApiError } from '../api/http/client'
import type { SyncStatus } from '../lib/offlineProtocol'
import type { DefectDraft, DefectSeverity, ItemResult, Protocol, ProtocolItem } from '../api/types'
import { compressPhoto, computeProgress, parseMeasurementInput } from '../lib/protokoll'
import { useModalA11y } from '../lib/useModalA11y'
import UnterschriftCanvas from '../components/UnterschriftCanvas'
import { ListSkeleton } from '../components/ListStates'
import { WartungsFotos } from '../components/WartungsFotos'
import { DiktierButton } from '../components/DiktierButton'
import { appendTranscript } from '../lib/speech'

export default function Protokoll() {
  const { protocolId = '' } = useParams()
  const qc = useQueryClient()
  const sync = useProtocolSync()
  // Offline-fähig: get() liefert online den Serverstand, offline den lokalen
  // Entwurf (inkl. ausstehender Änderungen). Netzabbruch wirft hier NICHT.
  const { data: protokoll } = useQuery({
    queryKey: ['protocol', protocolId],
    queryFn: () => offlineProtocols.get(protocolId),
    // networkMode 'always': NICHT von React Query pausieren lassen, wenn offline —
    // die Offline-Schicht (get) liefert dann den lokalen Stand.
    networkMode: 'always',
  })
  // Offline abgeschlossen? Dann wartet der Abschluss in der Outbox auf Verbindung.
  const { data: pendingComplete } = useQuery({
    queryKey: ['pendingComplete', protocolId, sync.pending],
    queryFn: () => offlineProtocols.hasPendingComplete(protocolId),
    networkMode: 'always',
  })
  const [mangelItem, setMangelItem] = useState<ProtocolItem | null>(null)
  const [abschluss, setAbschluss] = useState(false)

  const patch = useMutation({
    // patchItem schreibt ZUERST lokal (IndexedDB) + Outbox und synchronisiert
    // best-effort — im Funkloch geht damit kein Prüfpunkt mehr verloren.
    mutationFn: (p: { itemId: string; patch: Parameters<typeof offlineProtocols.patchItem>[2] }) =>
      offlineProtocols.patchItem(protocolId, p.itemId, p.patch),
    // Fire-and-forget: die Mutation NICHT auf den Refetch warten lassen (im Funkloch
    // wäre get() langsam) — der lokale Optimist reicht, der Balken aktualisiert per Refetch.
    onSuccess: () => { void qc.invalidateQueries({ queryKey: ['protocol', protocolId] }) },
    // networkMode 'always': offline NICHT pausieren — die Offline-Schicht schreibt
    // in die Outbox (kein Datenverlust) statt auf Online zu warten.
    networkMode: 'always',
  })

  if (protokoll === undefined) return <div className="mt-4"><ListSkeleton rows={5} label="Protokoll wird geladen …" /></div>
  if (protokoll === null) return <p className="text-(--color-overdue)">Protokoll nicht gefunden.</p>
  if (protokoll.status === 'completed') return <Abgeschlossen protokoll={protokoll} />
  if (pendingComplete) return <AbschlussWartet sync={sync} />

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
        <SyncBanner sync={sync} />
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

      {/* ADR-0053 (⑤): Fotos zur Wartung, zuordenbar zu einem Teil. */}
      <WartungsFotos protocolId={protokoll.id} items={protokoll.items} />

      <button
        disabled={done < total}
        onClick={() => setAbschluss(true)}
        className="mt-6 w-full rounded-lg bg-(--color-accent) py-3 text-base font-semibold text-(--color-accent-ink) disabled:opacity-40">
        {done < total ? `Noch ${total - done} Punkte offen` : 'Wartung abschließen'}
      </button>

      {mangelItem && (
        <MangelDialog
          item={mangelItem}
          protocolId={protocolId}
          onClose={() => setMangelItem(null)}
          onSave={(draft) => {
            // 025: Fotos werden im Dialog LIVE hoch-/weggeladen (mehrere je Mangel);
            // hier bleibt nur der Mangel-Text zu speichern.
            patch.mutate({ itemId: mangelItem.id, patch: { result: 'defect', defect: draft } })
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

// Sync-Status während der Erfassung: offline / offene Änderungen / Konflikt.
// Kernbotschaft im Funkloch: „deine Eingaben sind lokal gesichert" (kein Verlust).
function SyncBanner({ sync }: { sync: SyncStatus }) {
  if (sync.error) {
    return (
      <p role="alert" className="mt-1 rounded bg-(--color-overdue) px-2 py-1 text-xs font-medium text-(--color-on-strong)">
        {sync.error}
      </p>
    )
  }
  if (!sync.online) {
    return (
      <p role="status" className="mt-1 rounded bg-(--color-warn) px-2 py-1 text-xs font-medium text-(--color-on-strong)">
        ○ Offline — {sync.pending} Änderung(en) lokal gesichert, werden bei Verbindung gesendet.
      </p>
    )
  }
  if (sync.pending > 0) {
    return (
      <p role="status" className="mt-1 text-xs text-(--color-ink-muted)">
        ↑ Synchronisiere {sync.pending} Änderung(en) …
      </p>
    )
  }
  return null
}

// Offline abgeschlossen: der Abschluss liegt sicher in der Outbox und wird beim
// nächsten Netz gesendet. Erst danach erscheint das eingefrorene Protokoll + PDF.
function AbschlussWartet({ sync }: { sync: SyncStatus }) {
  return (
    <section className="mx-auto max-w-xl">
      <Link to="/heute" className="text-sm text-(--color-ink-muted) hover:underline">← Heute</Link>
      <div className="mt-3 rounded-lg border border-(--color-warn) bg-(--color-surface-raised) p-4">
        <p className="font-semibold text-(--color-warn)">⏳ Abschluss wartet auf Verbindung</p>
        <p className="mt-1 text-sm text-(--color-ink-muted)">
          Unterschrift und alle Eingaben sind lokal auf diesem Gerät gesichert. Sobald du
          wieder online bist, wird das Protokoll abgeschlossen, eingefroren und das PDF
          verfügbar. Du kannst die App bedenkenlos schließen.
        </p>
        <div className="mt-2"><SyncBanner sync={sync} /></div>
      </div>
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
  const noteRef = useRef<HTMLTextAreaElement>(null)   // ⑥: Ziel fürs Diktat der Bemerkung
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
      ? `${farbe} text-(--color-on-strong) border-transparent`
      : 'border-(--color-line) text-(--color-ink-muted)'}`

  return (
    <div className={`rounded-lg border p-3 ${item.result === 'defect'
      ? 'border-(--color-overdue) bg-(--color-surface-raised)'
      : 'border-(--color-line) bg-(--color-surface-raised)'}`}>
      <p className="font-medium">{item.label}</p>

      {item.itemType === 'note' ? (
        <>
          <textarea
            ref={noteRef}
            defaultValue={item.note ?? ''}
            onBlur={(e) => props.onNote(e.target.value)}
            placeholder="Optionale Bemerkungen …"
            className="mt-2 w-full rounded border border-(--color-line) bg-(--color-surface) px-3 py-2 text-sm"
            rows={2} />
          {/* ADR-0054 (⑥): Bemerkung diktieren; hängt an und speichert (onNote). */}
          <DiktierButton onText={(t) => {
            const el = noteRef.current
            if (!el) return
            el.value = appendTranscript(el.value, t)
            props.onNote(el.value)
          }} />
        </>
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
          {/* Ergebnis = Auswahl aus 3 Zuständen. aria-pressed macht die (visuell per
              Farbe gezeigte) Auswahl auch für Screenreader hörbar. */}
          <div className="mt-2 flex gap-2" role="group" aria-label={`Ergebnis für ${item.label}`}>
            <button disabled={props.busy || okGesperrt} onClick={() => props.onResult('ok')}
              aria-pressed={item.result === 'ok'}
              title={okGesperrt ? 'Erst einen gültigen Messwert eintragen' : undefined}
              className={btn(item.result === 'ok', 'bg-(--color-ok)')}>✓ OK</button>
            <button disabled={props.busy} onClick={() => props.onResult('defect')}
              aria-pressed={item.result === 'defect'}
              className={btn(item.result === 'defect', 'bg-(--color-overdue)')}>! Mangel</button>
            <button disabled={props.busy} onClick={() => props.onResult('na')}
              aria-pressed={item.result === 'na'}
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
  protocolId: string
  onClose: () => void
  onSave: (draft: DefectDraft) => void
}) {
  const qc = useQueryClient()
  const [description, setDescription] = useState(props.item.defect?.description ?? '')
  const [severity, setSeverity] = useState<DefectSeverity>(props.item.defect?.severity ?? 'medium')
  const [repair, setRepair] = useState(props.item.defect?.repairRecommended ?? false)
  // 025 (1→N): mehrere Fotos je Prüfpunkt. Jedes wird SOFORT hoch-/weggeladen (der
  // Prüfpunkt existiert bereits als Entwurf) — offline landet es in der Outbox.
  const [photos, setPhotos] = useState<{ id: string; url: string }[]>([])
  const [photoBusy, setPhotoBusy] = useState(false)
  const [photoFehler, setPhotoFehler] = useState<string | null>(null)
  const urlsRef = useRef<{ id: string; url: string }[]>([])
  urlsRef.current = photos

  // Bestehende Fotos (Server + offline ausstehende) laden und als Object-URLs zeigen.
  useEffect(() => {
    let cancelled = false
    void offlineProtocols.listPhotos(props.protocolId, props.item.id).then(async (ids) => {
      for (const id of ids) {
        const b = await offlineProtocols.getPhoto(props.protocolId, props.item.id, id)
        if (b && !cancelled) setPhotos((ps) => ps.some((p) => p.id === id)
          ? ps : [...ps, { id, url: URL.createObjectURL(b) }])
      }
    })
    // Alle Object-URLs beim Schließen freigeben (aus der Ref, nicht dem stale State).
    return () => { cancelled = true; urlsRef.current.forEach((p) => URL.revokeObjectURL(p.url)) }
  }, [props.protocolId, props.item.id])

  const dialogRef = useModalA11y<HTMLDivElement>(props.onClose)
  const invalidate = () => qc.invalidateQueries({ queryKey: ['protocol', props.protocolId] })

  const addPhoto = async (file: File) => {
    setPhotoBusy(true)
    setPhotoFehler(null)
    try {
      const blob = await compressPhoto(file)
      const id = await offlineProtocols.uploadPhoto(props.protocolId, props.item.id, blob)
      setPhotos((ps) => [...ps, { id, url: URL.createObjectURL(blob) }])
      invalidate()
    } catch {
      // compress/upload schlug fehl (defektes Bild, Speicher, nach Abschluss
      // eingefroren) — der Monteur muss das sehen, nicht ein stiller Nicht-Effekt.
      setPhotoFehler('Das Foto konnte nicht hinzugefügt werden. Bitte erneut versuchen.')
    } finally { setPhotoBusy(false) }
  }
  const removePhoto = async (id: string) => {
    await offlineProtocols.deletePhoto(props.protocolId, props.item.id, id)
    setPhotos((ps) => {
      const gone = ps.find((p) => p.id === id)
      if (gone) URL.revokeObjectURL(gone.url)
      return ps.filter((p) => p.id !== id)
    })
    invalidate()
  }

  return (
    <div className="fixed inset-0 z-20 flex items-end justify-center bg-black/40 sm:items-center"
      onClick={props.onClose}>
      <div ref={dialogRef} role="dialog" aria-modal="true" aria-labelledby="mangel-dialog-title"
        className="w-full max-w-md rounded-t-lg bg-(--color-surface-raised) p-4 sm:rounded-lg"
        onClick={(e) => e.stopPropagation()}>
        <h2 id="mangel-dialog-title" className="font-semibold">Mangel: {props.item.label}</h2>
        <textarea autoFocus value={description} onChange={(e) => setDescription(e.target.value)}
          aria-label="Mangelbeschreibung"
          placeholder="Was wurde festgestellt? *" rows={3}
          className="mt-2 w-full rounded border border-(--color-line) bg-(--color-surface) px-3 py-2 text-sm" />
        {/* ADR-0054 (⑥): Beschreibung diktieren statt tippen (Web Speech API). */}
        <DiktierButton onText={(t) => setDescription((d) => appendTranscript(d, t))} />
        <div className="mt-2 flex gap-2" role="group" aria-label="Schweregrad">
          {(['low', 'medium', 'high'] as const).map((s) => (
            <button key={s} onClick={() => setSeverity(s)} aria-pressed={severity === s}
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
          Fotos hinzufügen (je auf max. 1600 px komprimiert)
          <input type="file" accept="image/*" capture="environment" className="mt-1 block text-sm"
            onChange={async (e) => {
              const file = e.target.files?.[0]
              if (file) await addPhoto(file)
              e.target.value = ''   // gleiches Bild erneut wählbar / nächstes Foto
            }} />
        </label>
        {photoFehler !== null && (
          <p role="alert" className="mt-1 text-sm text-(--color-warn)">{photoFehler}</p>
        )}
        {photos.length > 0 && (
          <div className="mt-2 flex flex-wrap gap-2">
            {photos.map((p) => (
              <div key={p.id} className="relative">
                <img src={p.url} alt="Mangelfoto" className="h-20 w-20 rounded border border-(--color-line) object-cover" />
                <button aria-label="Foto entfernen" onClick={() => removePhoto(p.id)}
                  className="absolute -right-1.5 -top-1.5 flex h-5 w-5 items-center justify-center rounded-full bg-(--color-overdue) text-xs font-bold text-(--color-on-strong)">
                  ×
                </button>
              </div>
            ))}
          </div>
        )}
        <div className="mt-4 flex gap-2">
          <button onClick={props.onClose}
            className="min-h-11 flex-1 rounded border border-(--color-line) text-sm">Abbrechen</button>
          <button
            disabled={description.trim() === '' || photoBusy}
            onClick={() => props.onSave({ description: description.trim(), severity, repairRecommended: repair })}
            className="min-h-11 flex-1 rounded bg-(--color-overdue) text-sm font-semibold text-(--color-on-strong) disabled:opacity-40">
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
    // Offline: der Abschluss (inkl. Unterschrift) wandert sicher in die Outbox und
    // wird beim nächsten Netz gesendet; die Seite zeigt dann „Abschluss wartet".
    mutationFn: () => offlineProtocols.complete(props.protokoll.id, {
      signerName: absent ? null : signerName.trim() || null,
      customerAbsent: absent,
      signatureDataUrl: signature,
    }),
    onSuccess: () => {
      void qc.invalidateQueries({ queryKey: ['protocol', props.protokoll.id] })
      void qc.invalidateQueries({ queryKey: ['pendingComplete', props.protokoll.id] })
      void qc.invalidateQueries({ queryKey: ['tasks'] })
      navigate(`/protokoll/${props.protokoll.id}`)
      props.onClose()
    },
    networkMode: 'always',   // offline: Abschluss wandert in die Outbox, kein Pausieren
  })
  const bereit = absent || (signature !== null && signerName.trim() !== '')
  const dialogRef = useModalA11y<HTMLDivElement>(props.onClose)

  return (
    <div className="fixed inset-0 z-20 flex items-end justify-center bg-black/40 sm:items-center"
      onClick={props.onClose}>
      <div ref={dialogRef} role="dialog" aria-modal="true" aria-labelledby="abschluss-dialog-title"
        className="w-full max-w-md rounded-t-lg bg-(--color-surface-raised) p-4 sm:rounded-lg"
        onClick={(e) => e.stopPropagation()}>
        <h2 id="abschluss-dialog-title" className="font-semibold">Wartung abschließen</h2>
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

        {/* Zweitprüfung Etappe 1 (Z-08): Dieser Zweig fehlte — und das an der wichtigsten Stelle
            der Technikerarbeit. offlineProtocols.complete legt nur ECHTE Netzfehler in die Outbox,
            alles andere wirft durch: 422 (Protokoll unvollständig — eine Position ohne Ergebnis)
            oder 409 (schon abgeschlossen / nebenläufig geändert). Ohne Anzeige passierte beim Tippen
            auf „Abschließen & einfrieren" schlicht NICHTS: Dialog blieb stehen, Knopf wurde wieder
            aktiv. Der Techniker steht beim Kunden, versucht es erneut, gibt auf und fährt weg —
            die Wartung gilt als nicht abgeschlossen. */}
        {complete.isError && (
          <p role="alert" className="mt-3 text-sm text-(--color-overdue)">
            {complete.error instanceof ApiError
              ? complete.error.message
              : 'Der Abschluss ist fehlgeschlagen. Bitte die Positionen prüfen und erneut versuchen.'}
          </p>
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
      const blob = await offlineProtocols.downloadPdf(protokoll.id)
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
