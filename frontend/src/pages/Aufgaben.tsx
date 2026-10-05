// AP 4.4 (Liste "Fällige Wartungen") + AP 5.2 (Filter, Mehrfachauswahl, Zuweisen).
// AP 5.3 Terminierung mit Datum: die ausgewählten Wartungen werden dem Techniker
// als Anschlusstermine (halboffen [Start,Ende), back-to-back) in den Tag gelegt.
// Terminkonflikte beim Techniker BLOCKIEREN hart (Migration 017 verbietet
// Doppelbuchung physisch — kein Override); der Report zeigt die Kollision.
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { Fragment, useMemo, useState } from 'react'
import { useNavigate } from 'react-router-dom'
import { protocolsApi, tasksApi } from '../api'
import { offlineTasks, useTaskSync } from '../api/offline'
import { cachedTaskList, cachedTechnicians, useOnline } from '../api/offlineReads'
import { useAuth } from '../auth/AuthContext'
import { ApiError } from '../api/http/client'
import type {
  BulkItemOutcome, BulkScheduleItem, BulkScheduleOutcome, MaintenanceTask,
} from '../api/types'
import { ampelClass, ampelFor, statusLabel, type TaskStatus } from '../lib/ampel'
import { useUrlZustand, useUrlPatch, urlText, urlAuswahl } from '../lib/urlZustand'
import { localDay, localTime, slotIso } from '../lib/plan'

const OFFEN: TaskStatus[] = ['due', 'scheduled', 'confirmed', 'in_progress', 'postponed']

const fmtSlot = (iso: string) =>
  new Date(iso).toLocaleString('de-DE',
    { day: '2-digit', month: '2-digit', hour: '2-digit', minute: '2-digit' })

// Deutsche Datumsformate (Design-Regel 8: nie ISO/US im UI). Kompakt „08.26" für die
// Plakette, ausgeschrieben „August 2026" für die Monats-Filteroptionen.
const monatKurz = (iso: string) =>
  new Date(iso + 'T00:00:00').toLocaleDateString('de-DE', { month: '2-digit', year: '2-digit' })
const monatLang = (yyyyMm: string) =>
  new Date(yyyyMm + '-01T00:00:00').toLocaleDateString('de-DE', { month: 'long', year: 'numeric' })

/** WM-02: erlaubte Werte des Statusfilters — 'offen'/'alle' plus jeder echte
 *  Status. Ein unbekannter Wert in der URL faellt auf 'offen' zurueck, statt als
 *  Filter durchzugehen, der nie etwas trifft. */
const STATUS_FILTER_WERTE: readonly ('alle' | 'offen' | TaskStatus)[] =
  ['offen', 'alle', ...(Object.keys(statusLabel) as TaskStatus[])]
const STATUS_CODEC = urlAuswahl(STATUS_FILTER_WERTE, 'offen')
/** Monat als `YYYY-MM` oder 'alle'. Nicht gegen die Monatsliste pruefbar, weil die
 *  aus den geladenen Daten entsteht — ein Monat ohne Treffer landet im
 *  Leerzustand „Keine Aufgabe passt zu diesen Filtern" samt Reset-Knopf. */
const MONAT_CODEC = urlText('alle')
const PLZ_CODEC = urlText('')

export default function Aufgaben() {
  const TODAY = localDay(new Date())   // lokaler Tag im Render (kein Modul-Konstant, das über Mitternacht veraltet)
  const qc = useQueryClient()
  const { isOffice } = useAuth()   // Zuweisen/Terminieren ist Büro/Dispo (ADR-0014); „Wartung starten" bleibt Feldarbeit
  const navigate = useNavigate()
  const online = useOnline()
  const taskSync = useTaskSync()
  // Offline-fähig (ADR-0033): Liste aus dem Read-Cache + ausstehende Umterminierungen
  // als Overlay, damit die Aufgaben im Funkloch sichtbar UND umterminierbar sind.
  // FE-1 (v2, Z-34-Familie, dateiübergreifend): Diese Seite legt den Offline-Outbox-Overlay
  // über die Liste — die anderen Seiten (Dashboard/Plan/Heute/Einsatzplan) holen ['tasks'] ROH.
  // Bei GLEICHEM Schlüssel entschied früher die Reihenfolge der Seitenaufrufe, ob der Overlay im
  // geteilten Cache landete: entweder sahen die Board-Seiten noch nicht synchronisierte
  // Phantom-Buchungen, oder diese Seite verlor ihren Overlay bis zum nächsten Refetch. Deshalb
  // ein EIGENER Schlüssel (mit `pending`, damit der Overlay bei Outbox-Änderung neu rechnet).
  // `['tasks', …]` bleibt Präfix ⇒ `invalidateQueries(['tasks'])` frischt beides.
  const aufgabenQ = useQuery({
    queryKey: ['tasks', 'overlay', taskSync.pending], networkMode: 'always',
    queryFn: () => cachedTaskList().then(offlineTasks.overlay),
  })
  const tasks = aufgabenQ.data
  // Ids mit ausstehender Umterminierung (für die „wird synchronisiert"-Markierung).
  const { data: pendingIds } = useQuery({
    queryKey: ['taskPending', taskSync.pending], networkMode: 'always',
    queryFn: () => offlineTasks.pendingIds(),
  })
  // Offline-lesbar (ADR-0037): der Techniker-Auswahl muss auch im Funkloch stehen,
  // sonst ist die Terminierung dort nicht bedienbar.
  const { data: techniker } = useQuery({
    queryKey: ['technicians'], networkMode: 'always',
    queryFn: cachedTechnicians,
  })
  const [starting, setStarting] = useState<string | null>(null)
  // Z-5: Widerruf der Verschiebe-Links. Bewusst OHNE Rückfrage-Dialog: die Handlung ist
  // nicht zerstörerisch (es entstehen einfach neue Links bei der nächsten Erinnerung),
  // und im Zweifel soll sie schnell gehen. Der Zustand bleibt bis zum Neuladen sichtbar.
  const [widerrufeLaeuft, setWiderrufeLaeuft] = useState<string | null>(null)
  const [widerrufen, setWiderrufen] = useState<Set<string>>(() => new Set())
  async function linkWiderrufen(t: MaintenanceTask) {
    setWiderrufeLaeuft(t.id)
    setAktionsFehler(null)
    try {
      await tasksApi.revokeRescheduleLink(t.id)
      setWiderrufen((s) => new Set(s).add(t.id))
    } catch (e) {
      setAktionsFehler(e instanceof ApiError ? e.message : 'Der Verschiebe-Link konnte nicht widerrufen werden.')
    } finally {
      setWiderrufeLaeuft(null)
    }
  }

  // Direktstart (Ein-Personen-Betrieb): Wartung ohne Techniker-Umweg aus der
  // Aufgabenliste beginnen. Wiedereinstieg zuerst (laufender Entwurf), sonst neu.
  async function starten(task: MaintenanceTask) {
    setStarting(task.id)
    setAktionsFehler(null)
    try {
      const laufend = await protocolsApi.findDraftByTask(task.id)
      const p = laufend ?? await protocolsApi.start(task.id, crypto.randomUUID())
      navigate(`/protokoll/${p.id}`)
    } catch (e) {
      setAktionsFehler(e instanceof ApiError ? e.message : 'Die Wartung konnte nicht gestartet werden.')
    } finally {
      setStarting(null)
    }
  }

  // WM-02 (Design-Regel 3): die drei Filter stehen in der URL. Damit ist eine
  // Dispo-Sicht („alle Ueberfaelligen in 20xxx") teilbar und ueberlebt den Reload.
  const [statusFilter, setStatusFilter] = useUrlZustand('status', STATUS_CODEC)
  const [monatFilter, setMonatFilter] = useUrlZustand('monat', MONAT_CODEC)
  const [plzFilter, setPlzFilter] = useUrlZustand('plz', PLZ_CODEC)
  const urlPatch = useUrlPatch()
  const [selected, setSelected] = useState<Set<string>>(new Set())
  const [zielTechniker, setZielTechniker] = useState('')
  const [report, setReport] = useState<BulkItemOutcome[] | null>(null)
  const [aktionsFehler, setAktionsFehler] = useState<string | null>(null)

  // Terminierung mit Datum
  const [datum, setDatum] = useState(TODAY)
  const [startzeit, setStartzeit] = useState('08:00')
  const [dauer, setDauer] = useState(60)
  const [schedReport, setSchedReport] = useState<BulkScheduleOutcome[] | null>(null)

  // Umterminieren per Klick (ADR-0026): genau EINE bereits terminierte Aufgabe.
  const [umtermin, setUmtermin] = useState<null | {
    taskId: string; datum: string; zeit: string; dauer: number; technicianId: string
  }>(null)
  const [umterminFehler, setUmterminFehler] = useState<string | null>(null)

  const monate = useMemo(
    () => [...new Set((tasks ?? []).map((t) => t.dueFrom.slice(0, 7)))].sort(),
    [tasks],
  )

  const gefiltert = useMemo(() => (tasks ?? []).filter((t) =>
    (statusFilter === 'alle' || (statusFilter === 'offen'
      ? OFFEN.includes(t.status) : t.status === statusFilter))
    && (monatFilter === 'alle' || t.dueFrom.startsWith(monatFilter))
    && (plzFilter === '' || t.postalCode.startsWith(plzFilter.trim())),
  ), [tasks, statusFilter, monatFilter, plzFilter])

  // Reihenfolge der Slot-Vergabe = Anzeigereihenfolge der Auswahl (stabil).
  const ausgewaehlt = useMemo(
    () => gefiltert.filter((t) => selected.has(t.id)),
    [gefiltert, selected],
  )

  // Gesamt-Fehler (Netz/500) einer Aktion — sonst scheiterten sie STILL
  // (die Reports zeigen nur Teilfehler pro Position).
  const fehlschlag = (e: unknown) =>
    setAktionsFehler(e instanceof ApiError ? e.message : 'Aktion fehlgeschlagen (Verbindungsproblem).')

  const zuweisen = useMutation({
    networkMode: 'always',   // offline: die Zuweisungen wandern in die Task-Outbox (ADR-0044)
    // Dieselbe Menge wie „Terminieren": nur die aktuell sichtbaren Ausgewählten
    // (sonst betrifft „Zuweisen" auch ausgeblendete Aufgaben — divergenter Umfang).
    mutationFn: () => offlineTasks.bulkAssign(ausgewaehlt.map((t) => t.id), zielTechniker),
    onSuccess: (r) => {
      setSchedReport(null); setAktionsFehler(null)
      setReport(r)
      setSelected(new Set(r.filter((i) => !i.success).map((i) => i.taskId)))
      qc.invalidateQueries({ queryKey: ['tasks'] })
    },
    onError: fehlschlag,
  })

  const terminieren = useMutation({
    networkMode: 'always',   // offline: die Positionen wandern in die Task-Outbox (ADR-0040)
    mutationFn: () => {
      const items: BulkScheduleItem[] = ausgewaehlt.map((t, i) => {
        const { start, end } = slotIso(datum, startzeit, i * dauer, dauer)
        return { taskId: t.id, technicianId: zielTechniker, start, end }
      })
      return offlineTasks.bulkSchedule(items)
    },
    onSuccess: (r) => {
      setReport(null); setAktionsFehler(null)
      setSchedReport(r)
      setSelected(new Set(r.filter((i) => !i.success).map((i) => i.taskId)))
      qc.invalidateQueries({ queryKey: ['tasks'] })
    },
    onError: fehlschlag,
  })

  // Editor aus dem aktuellen Termin der Aufgabe vorbelegen (Datum/Zeit/Dauer/Techniker).
  function umterminOeffnen(t: MaintenanceTask) {
    setUmterminFehler(null)
    const s = t.scheduledStart ? new Date(t.scheduledStart) : new Date()
    const dauerMin = t.scheduledStart && t.scheduledEnd
      ? Math.round((new Date(t.scheduledEnd).getTime() - new Date(t.scheduledStart).getTime()) / 60000)
      : 60
    setUmtermin({
      taskId: t.id, datum: localDay(s), zeit: localTime(s),
      dauer: [60, 90, 120].includes(dauerMin) ? dauerMin : 60,
      technicianId: t.technicianId ?? '',
    })
  }

  const umterminieren = useMutation({
    networkMode: 'always',   // offline: der Reschedule wandert in die Task-Outbox (ADR-0033)
    mutationFn: async () => {
      const u = umtermin!
      const { start, end } = slotIso(u.datum, u.zeit, 0, u.dauer)
      return offlineTasks.reschedule({ taskId: u.taskId, technicianId: u.technicianId, start, end })
    },
    onSuccess: (outcome) => {
      if (!outcome.success) {
        // Harter Terminkonflikt (Migration 017): der alte Slot bleibt, Editor offen.
        // (Offline gibt es diesen Sofort-Konflikt nicht — der Nachlauf kommt beim Sync.)
        const kollision = outcome.conflicts
          .map((c) => (tasks ?? []).find((t) => t.id === c.existingTaskId)?.assetLabel ?? c.existingTaskId)
          .join(', ')
        setUmterminFehler((outcome.error ?? 'Terminkonflikt beim Techniker.')
          + (kollision ? ` (kollidiert mit: ${kollision})` : ''))
        return
      }
      setUmtermin(null); setUmterminFehler(null)
      qc.invalidateQueries({ queryKey: ['tasks'] })
    },
    onError: () => setUmterminFehler('Umterminieren fehlgeschlagen (Verbindungsproblem).'),
  })

  const toggle = (id: string) => {
    const next = new Set(selected)
    if (next.has(id)) next.delete(id); else next.add(id)
    setSelected(next)
  }
  const alleSichtbaren = () =>
    setSelected(ausgewaehlt.length === gefiltert.length
      ? new Set() : new Set(gefiltert.map((t) => t.id)))

  const techName = (id: string | null) =>
    techniker?.find((t) => t.id === id)?.name ?? '—'
  const sel = 'rounded border border-(--color-line) bg-(--color-surface-raised) px-2 py-2 text-sm'
  const laufend = zuweisen.isPending || terminieren.isPending

  // §5 / ui-design.md „Leer nach Filterung": auf die weiteste Sicht zurücksetzen,
  // damit garantiert wieder etwas erscheint (Status offen ist selbst ein Filter).
  // Drei Setter hintereinander wuerden sich gegenseitig verwerfen (belegt in
  // lib/__tests__/urlZustand.test.tsx) — hier zaehlt genau der gemeinsame Patch.
  // `status: 'alle'` muss ausgeschrieben werden, weil 'offen' der Standard ist:
  // das Entfernen des Parameters wuerde auf „offen" zuruecksetzen, und „offen"
  // ist selbst ein Filter — der Leerzustand soll auf die WEITESTE Sicht zuruecksetzen.
  const filterZuruecksetzen = () =>
    urlPatch({ status: 'alle', monat: null, plz: null })

  return (
    <section>
      <h1 className="text-xl font-semibold">Aufgaben</h1>

      {!online && (
        <p className="mt-2 rounded-lg border border-(--color-line) bg-(--color-surface-raised) px-3 py-2 text-sm text-(--color-ink-muted)">
          📴 Offline — zwischengespeicherter Stand. Terminierungen und Zuweisungen werden bei Verbindung synchronisiert.
        </p>
      )}
      {taskSync.pending > 0 && (
        <p role="status" className="mt-2 rounded-lg border border-(--color-accent) bg-(--color-surface-raised) px-3 py-2 text-sm">
          {taskSync.pending} Aufgaben-Änderung{taskSync.pending === 1 ? '' : 'en'} warten auf Synchronisierung.
        </p>
      )}
      {taskSync.error && (
        <p role="alert" className="mt-2 rounded-lg border border-(--color-overdue) bg-(--color-surface-raised) px-3 py-2 text-sm text-(--color-overdue)">
          {taskSync.error}
        </p>
      )}

      <div className="mt-4 flex flex-wrap gap-2">
        <select className={sel} value={statusFilter} aria-label="Nach Status filtern"
          onChange={(e) => setStatusFilter(e.target.value as typeof statusFilter)}>
          <option value="offen">Status: offen</option>
          <option value="alle">Status: alle</option>
          {(Object.keys(statusLabel) as TaskStatus[]).map((s) => (
            <option key={s} value={s}>{statusLabel[s]}</option>
          ))}
        </select>
        <select className={sel} value={monatFilter} aria-label="Nach Monat filtern"
          onChange={(e) => setMonatFilter(e.target.value)}>
          <option value="alle">Monat: alle</option>
          {monate.map((m) => <option key={m} value={m}>{monatLang(m)}</option>)}
        </select>
        <input className={sel} placeholder="PLZ beginnt mit …" value={plzFilter}
          aria-label="Nach PLZ filtern" onChange={(e) => setPlzFilter(e.target.value)} />
      </div>

      {/* Ehrliche Aussage statt stiller Lücke: die Liste führt offene Wartungen
          VOLLSTÄNDIG (auch lange überfällige), erledigte und abgesagte aber nur ein
          Jahr zurück. Ohne diesen Satz sähe die Historie bei „Erledigt" schlicht
          unvollständig aus, ohne dass irgendetwas darauf hinweist. Die vollständige
          Historie einer Anlage steht an der Anlage selbst. */}
      {(statusFilter === 'completed' || statusFilter === 'cancelled' || statusFilter === 'alle') && (
        <p className="mt-2 text-sm text-(--color-ink-muted)">
          Offene Wartungen stehen vollständig in der Liste — auch lange überfällige.
          Erledigte und abgesagte reichen zwölf Monate zurück, gerechnet nach ihrem
          Fälligkeitsmonat; ältere finden Sie in der Anlagenakte.
        </p>
      )}

      {isOffice && ausgewaehlt.length > 0 && (
        <div className="mt-3 space-y-3 rounded-lg border border-(--color-accent) bg-(--color-surface-raised) p-3 text-sm">
          <div className="flex flex-wrap items-center gap-2">
            {/* Zähler = sichtbare Ausgewählte (= worauf beide Aktionen wirken). */}
            <span className="font-medium">{ausgewaehlt.length} ausgewählt</span>
            <select className={sel} value={zielTechniker} aria-label="Techniker für die Auswahl"
              onChange={(e) => setZielTechniker(e.target.value)}>
              <option value="">Techniker wählen …</option>
              {techniker?.map((t) => <option key={t.id} value={t.id}>{t.name}</option>)}
            </select>
            <button
              disabled={zielTechniker === '' || laufend}
              onClick={() => zuweisen.mutate()}
              className="rounded border border-(--color-line) px-3 py-2 font-medium disabled:opacity-40">
              Nur zuweisen
            </button>
          </div>

          {/* Terminierung mit Datum: Slots werden ab Startzeit lückenlos gelegt. */}
          <div className="flex flex-wrap items-center gap-2 border-t border-(--color-line) pt-3">
            <span className="text-(--color-ink-muted)">Termin:</span>
            <input type="date" className={sel} value={datum}
              onChange={(e) => setDatum(e.target.value)} aria-label="Datum" />
            <input type="time" className={sel} value={startzeit}
              onChange={(e) => setStartzeit(e.target.value)} aria-label="Startzeit" />
            <select className={sel} value={dauer}
              onChange={(e) => setDauer(Number(e.target.value))} aria-label="Dauer je Wartung">
              <option value={60}>60 Min</option>
              <option value={90}>90 Min</option>
              <option value={120}>120 Min</option>
            </select>
            <button
              disabled={zielTechniker === '' || laufend}
              onClick={() => terminieren.mutate()}
              className="rounded bg-(--color-accent) px-3 py-2 font-medium text-(--color-accent-ink) disabled:opacity-40">
              Terminieren
            </button>
          </div>
          {ausgewaehlt.length > 1 && zielTechniker !== '' && (
            <p className="text-xs text-(--color-ink-muted)">
              {ausgewaehlt.length} Wartungen als Anschlusstermine ab {startzeit} Uhr
              ({dauer} Min je Wartung) für {techName(zielTechniker)}.
            </p>
          )}
        </div>
      )}

      {aktionsFehler && (
        <p role="alert" className="mt-3 rounded-lg border border-(--color-overdue) bg-(--color-surface-raised) p-3 text-sm text-(--color-overdue)">
          {aktionsFehler}
        </p>
      )}

      {report && (
        <div className="mt-3 rounded-lg border border-(--color-line) bg-(--color-surface-raised) p-3 text-sm">
          <p className="font-medium">
            {report.filter((i) => i.success).length} zugewiesen,{' '}
            {report.filter((i) => !i.success).length} fehlgeschlagen.
          </p>
          {report.filter((i) => !i.success).map((i) => (
            <p key={i.taskId} className="mt-1 text-(--color-overdue)">
              {(tasks ?? []).find((t) => t.id === i.taskId)?.assetLabel ?? i.taskId}: {i.error}
            </p>
          ))}
          <button onClick={() => setReport(null)}
            className="mt-2 text-(--color-ink-muted) hover:underline">Ausblenden</button>
        </div>
      )}

      {schedReport && (
        <div className="mt-3 rounded-lg border border-(--color-line) bg-(--color-surface-raised) p-3 text-sm">
          <p className="font-medium">
            {schedReport.filter((i) => i.success).length} terminiert,{' '}
            {schedReport.filter((i) => !i.success).length} fehlgeschlagen.
          </p>
          {schedReport.filter((i) => !i.success).map((i) => {
            const name = (tasks ?? []).find((t) => t.id === i.taskId)?.assetLabel ?? i.taskId
            const konflikte = i.conflicts.map((c) =>
              (tasks ?? []).find((t) => t.id === c.existingTaskId)?.assetLabel
              ?? c.existingTaskId).join(', ')
            return (
              <p key={i.taskId} className="mt-1 text-(--color-overdue)">
                {name}: {i.error}
                {konflikte && <span className="text-(--color-ink-muted)"> (kollidiert mit: {konflikte})</span>}
              </p>
            )
          })}
          <button onClick={() => setSchedReport(null)}
            className="mt-2 text-(--color-ink-muted) hover:underline">Ausblenden</button>
        </div>
      )}

      <div className="mt-4 overflow-x-auto rounded-lg border border-(--color-line) bg-(--color-surface-raised)">
        <table className="w-full text-sm">
          <thead>
            <tr className="border-b border-(--color-line) text-left text-(--color-ink-muted)">
              <th className="p-3">
                {isOffice && (
                  <input type="checkbox" aria-label="Alle sichtbaren auswählen"
                    checked={gefiltert.length > 0 && ausgewaehlt.length === gefiltert.length}
                    onChange={alleSichtbaren} />
                )}
              </th>
              <th className="p-3 font-medium">Anlage / Kunde</th>
              <th className="p-3 font-medium">Fällig</th>
              <th className="hidden p-3 font-medium md:table-cell">PLZ / Ort</th>
              <th className="p-3 font-medium">Status</th>
              <th className="hidden p-3 font-medium md:table-cell">Techniker / Termin</th>
              <th className="p-3" />
            </tr>
          </thead>
          <tbody>
            {/* Zweitprüfung Etappe 2 (Z-18): Es gab nur diesen einen Zustand. Ein Ladefehler
                erschien als „Keine Aufgaben für diese Filter." — die Dispo hätte geglaubt, es
                stehe nichts an. Jetzt sind Laden, Fehler und die beiden Leerfälle
                (gar keine Daten vs. keine Treffer für die Filter) unterscheidbar. */}
            {/* §5 / ui-design.md „Laden": Skelett in endgültiger Zeilenhöhe statt
                Klartext — kein Layoutsprung. sr-only-Status meldet es Screenreadern. */}
            {aufgabenQ.isPending && (
              <>
                <tr className="sr-only"><td colSpan={7} role="status">Aufgaben werden geladen …</td></tr>
                {Array.from({ length: 5 }).map((_, i) => (
                  <tr key={`skeleton-${i}`} aria-hidden="true"
                    className="border-b border-(--color-line) last:border-0" style={{ height: 'var(--row-h)' }}>
                    <td className="p-3"><div className="h-3 w-4 animate-pulse rounded bg-(--color-line)" /></td>
                    <td className="p-3"><div className="h-3 w-40 max-w-full animate-pulse rounded bg-(--color-line)" /></td>
                    <td className="p-3"><div className="h-3 w-12 animate-pulse rounded bg-(--color-line)" /></td>
                    <td className="hidden p-3 md:table-cell"><div className="h-3 w-24 animate-pulse rounded bg-(--color-line)" /></td>
                    <td className="p-3"><div className="h-3 w-16 animate-pulse rounded bg-(--color-line)" /></td>
                    <td className="hidden p-3 md:table-cell"><div className="h-3 w-28 animate-pulse rounded bg-(--color-line)" /></td>
                    <td className="p-3" />
                  </tr>
                ))}
              </>
            )}
            {aufgabenQ.isError && (
              <tr><td className="p-3" colSpan={7}>
                <span role="alert" className="text-sm text-(--color-warn)">
                  {online
                    ? 'Die Aufgaben konnten nicht geladen werden — diese Liste ist unvollständig.'
                    : 'Offline und noch kein gespeicherter Stand vorhanden.'}{' '}
                </span>
                <button onClick={() => void aufgabenQ.refetch()}
                  className="rounded border border-(--color-line) px-2 py-1 text-sm font-medium hover:border-(--color-accent)">
                  Erneut versuchen
                </button>
              </td></tr>
            )}
            {aufgabenQ.isSuccess && gefiltert.length === 0 && (
              <tr><td className="p-3 text-(--color-ink-muted)" colSpan={7}>
                {(tasks ?? []).length === 0
                  ? 'Noch keine Aufgaben vorhanden. Sie entstehen aus den Wartungsplänen der Anlagen.'
                  : (
                    <span className="flex flex-wrap items-center gap-2">
                      Keine Aufgabe passt zu diesen Filtern.
                      <button type="button" onClick={filterZuruecksetzen}
                        data-testid="aufgaben-filter-reset"
                        className="rounded border border-(--color-line) px-2 py-1 text-sm font-medium hover:border-(--color-accent)">
                        Filter zurücksetzen
                      </button>
                    </span>
                  )}
              </td></tr>
            )}
            {gefiltert.map((t) => {
              const a = ampelFor(t.status, t.dueUntil, t.dueFrom, TODAY)
              // Einzel-Terminieren (ADR-0037): terminierbar sind fällige/verschobene
              // (noch ohne Slot) UND bereits terminierte (Slot ändern) Aufgaben — beides
              // offline-fähig über dieselbe Task-Outbox.
              const planbar = t.status !== 'completed' && t.status !== 'cancelled'
                && (t.scheduledStart != null || t.status === 'due' || t.status === 'postponed')
              return (
                <Fragment key={t.id}>
                <tr className="border-b border-(--color-line) last:border-0">
                  <td className="p-3">
                    {isOffice && (
                      <input type="checkbox" checked={selected.has(t.id)}
                        onChange={() => toggle(t.id)} aria-label={`${t.assetLabel} auswählen`} />
                    )}
                  </td>
                  <td className="p-3">
                    <span className="font-medium">{t.assetLabel}</span>
                    <span className="block text-(--color-ink-muted)">{t.customerName}</span>
                  </td>
                  <td className="p-3">
                    <span className={`plakette ${ampelClass[a]}`}>
                      {monatKurz(t.dueFrom)}
                    </span>
                  </td>
                  <td className="hidden p-3 text-(--color-ink-muted) md:table-cell">
                    {t.postalCode} {t.city}
                  </td>
                  <td className={`p-3 ${a === 'overdue' ? 'font-medium text-(--color-overdue)' : ''}`}>
                    {a === 'overdue' ? 'Überfällig' : statusLabel[t.status]}
                    {/* ADR-0049: Wunschtermin des Kunden (login-los per Mail-Link).
                        Das Büro bestätigt ihn über „Umterminieren". */}
                    {t.customerRequestedDate && (
                      <span className="mt-1 block text-xs font-medium text-(--color-accent)">
                        📅 Kundenwunsch: {new Date(t.customerRequestedDate + 'T00:00:00')
                          .toLocaleDateString('de-DE', { day: '2-digit', month: '2-digit', year: 'numeric' })}
                      </span>
                    )}
                    {/* Z-5: Der Verschiebe-Link aus der Erinnerungs-Mail läuft von selbst ab
                        (90 Tage). Hier lässt er sich SOFORT abschalten — nötig, wenn die Mail
                        an die falsche Adresse ging oder der Kunde meldet, dass jemand Fremdes
                        den Link hat. Vorher gab es dafür überhaupt keinen Weg.
                        Nur für Büro/Admin und nur, solange die Aufgabe verschiebbar ist. */}
                    {isOffice && planbar && (
                      widerrufen.has(t.id) ? (
                        <span className="mt-1 block text-xs text-(--color-ink-muted)">
                          🔒 Verschiebe-Links widerrufen
                        </span>
                      ) : (
                        <button type="button" onClick={() => void linkWiderrufen(t)}
                          disabled={widerrufeLaeuft === t.id}
                          data-testid="aufgabe-link-widerrufen"
                          className="mt-1 block text-xs text-(--color-ink-muted) underline disabled:opacity-40">
                          {widerrufeLaeuft === t.id ? 'wird widerrufen …' : 'Verschiebe-Link widerrufen'}
                        </button>
                      )
                    )}
                  </td>
                  <td className="hidden p-3 text-(--color-ink-muted) md:table-cell">
                    {techName(t.technicianId)}
                    {t.scheduledStart && (
                      <span className="block text-xs">{fmtSlot(t.scheduledStart)} Uhr</span>
                    )}
                    {pendingIds?.has(t.id) && (
                      <span className="block text-xs text-(--color-accent)">⏳ wird synchronisiert</span>
                    )}
                  </td>
                  <td className="p-3 text-right whitespace-nowrap">
                    {isOffice && planbar && (
                      <button
                        onClick={() => umtermin?.taskId === t.id ? setUmtermin(null) : umterminOeffnen(t)}
                        aria-expanded={umtermin?.taskId === t.id}
                        className="mr-2 rounded border border-(--color-line) px-3 py-1.5 text-xs font-medium">
                        {t.scheduledStart != null ? 'Umterminieren' : 'Terminieren'}
                      </button>
                    )}
                    {t.status !== 'completed' && (
                      <button disabled={starting === t.id} onClick={() => starten(t)}
                        className="rounded bg-(--color-accent) px-3 py-1.5 text-xs font-semibold text-(--color-accent-ink) disabled:opacity-40">
                        {t.status === 'in_progress' ? 'Fortsetzen' : 'Wartung starten'}
                      </button>
                    )}
                  </td>
                </tr>
                {umtermin?.taskId === t.id && (
                  <tr className="border-b border-(--color-line) bg-(--color-surface)">
                    <td />
                    <td colSpan={6} className="p-3">
                      <div className="flex flex-wrap items-center gap-2 text-sm">
                        <span className="text-(--color-ink-muted)">Neuer Termin:</span>
                        <input type="date" className={sel} value={umtermin.datum}
                          onChange={(e) => setUmtermin({ ...umtermin, datum: e.target.value })}
                          aria-label="Neues Datum" />
                        <input type="time" className={sel} value={umtermin.zeit}
                          onChange={(e) => setUmtermin({ ...umtermin, zeit: e.target.value })}
                          aria-label="Neue Startzeit" />
                        <select className={sel} value={umtermin.dauer}
                          onChange={(e) => setUmtermin({ ...umtermin, dauer: Number(e.target.value) })}
                          aria-label="Dauer">
                          <option value={60}>60 Min</option>
                          <option value={90}>90 Min</option>
                          <option value={120}>120 Min</option>
                        </select>
                        <select className={sel} value={umtermin.technicianId}
                          onChange={(e) => setUmtermin({ ...umtermin, technicianId: e.target.value })}
                          aria-label="Techniker">
                          <option value="">Techniker wählen …</option>
                          {techniker?.map((tech) => <option key={tech.id} value={tech.id}>{tech.name}</option>)}
                        </select>
                        <button
                          disabled={umtermin.technicianId === '' || umterminieren.isPending}
                          onClick={() => umterminieren.mutate()}
                          className="rounded bg-(--color-accent) px-3 py-2 font-medium text-(--color-accent-ink) disabled:opacity-40">
                          {umterminieren.isPending ? 'Speichere …' : 'Speichern'}
                        </button>
                        <button onClick={() => { setUmtermin(null); setUmterminFehler(null) }}
                          className="rounded border border-(--color-line) px-3 py-2">Abbrechen</button>
                      </div>
                      {umterminFehler && (
                        <p role="alert" className="mt-2 text-(--color-overdue)">{umterminFehler}</p>
                      )}
                    </td>
                  </tr>
                )}
                </Fragment>
              )
            })}
          </tbody>
        </table>
      </div>
    </section>
  )
}
