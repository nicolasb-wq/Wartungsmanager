// Technikerkalender — Tages- und Wochenansicht („wer hat wann was"). Nutzt die
// jetzt im TaskDto sichtbaren Slots (scheduledStart/End). Umterminieren geht aus
// BEIDEN Ansichten per Klick (dieselbe Konfliktprüfung wie die Batch-Terminierung;
// Migration 017 blockt Überlappungen hart, kein Override). Auslastung je Techniker
// gegen einen 8-h-Richttag (Indikator, kein Limit).
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { useMemo, useState } from 'react'
import { tasksApi } from '../api'
import { cachedTaskList, cachedTechnicians } from '../api/offlineReads'
import { useAuth } from '../auth/AuthContext'
import type { BulkScheduleOutcome, Technician } from '../api/types'
import { statusLabel } from '../lib/ampel'
import { ListSkeleton, LoadError } from '../components/ListStates'
import { useUrlZustand, useUrlPatch, urlAuswahl, urlTag } from '../lib/urlZustand'
import {
  bookedMinutes, durationMinutes, formatHours, localDay, localTime, shiftDay, slotIso,
  termineFor, utilizationPct, weekDays, weekdayLabel, type Termin,
} from '../lib/plan'

const SEL = 'rounded border border-(--color-line) bg-(--color-surface-raised) px-2 py-2 text-sm'

interface EditState {
  taskId: string
  datum: string
  startzeit: string
  dauer: number
  technicianId: string
  fehler: string | null
}

// Auslastungsbalken: Anteil belegter Zeit am 8-h-Richttag. > 100 % = Überbuchung
// (rot), knapp voll = warn, sonst Akzent. Nur ein Indikator, kein hartes Limit.
function Auslastung({ min, className = '' }: { min: number; className?: string }) {
  const pct = utilizationPct(min)
  const farbe = pct > 100 ? 'var(--color-overdue)' : pct > 85 ? 'var(--color-warn)' : 'var(--color-accent)'
  return (
    <div className={`h-1.5 rounded bg-(--color-line) ${className}`}
      title={`${pct} % von 8 h (${formatHours(min)})`}
      role="progressbar" aria-valuenow={pct} aria-valuemin={0} aria-valuemax={100}
      aria-label={`Auslastung ${pct} Prozent (${formatHours(min)})`}>
      <div className="h-full rounded" style={{ width: `${Math.min(100, pct)}%`, background: farbe }} />
    </div>
  )
}

// Umterminieren-Formular — von Tages- und Wochenansicht geteilt (kein Duplikat).
function Umterminieren({ edit, setEdit, techniker, onSave, pending }: {
  edit: EditState
  setEdit: (e: EditState | null) => void
  techniker: Technician[]
  onSave: () => void
  pending: boolean
}) {
  return (
    <div className="mt-2 space-y-2 border-t border-(--color-line) pt-2">
      <div className="flex flex-wrap gap-2">
        <input type="date" className={SEL} value={edit.datum}
          onChange={(e) => setEdit({ ...edit, datum: e.target.value, fehler: null })}
          aria-label="Neues Datum" />
        <input type="time" className={SEL} value={edit.startzeit}
          onChange={(e) => setEdit({ ...edit, startzeit: e.target.value, fehler: null })}
          aria-label="Neue Startzeit" />
        <select className={SEL} value={edit.dauer}
          onChange={(e) => setEdit({ ...edit, dauer: Number(e.target.value), fehler: null })}
          aria-label="Dauer">
          <option value={60}>60 Min</option>
          <option value={90}>90 Min</option>
          <option value={120}>120 Min</option>
        </select>
        <select className={SEL} value={edit.technicianId}
          onChange={(e) => setEdit({ ...edit, technicianId: e.target.value, fehler: null })}
          aria-label="Techniker">
          {techniker.map((x) => <option key={x.id} value={x.id}>{x.name}</option>)}
        </select>
      </div>
      {edit.fehler && <p className="text-xs text-(--color-overdue)">{edit.fehler}</p>}
      <div className="flex gap-2">
        <button disabled={pending} onClick={onSave}
          className="rounded bg-(--color-accent) px-3 py-1.5 text-xs font-semibold text-(--color-accent-ink) disabled:opacity-40">
          Speichern
        </button>
        <button onClick={() => setEdit(null)}
          className="rounded border border-(--color-line) px-3 py-1.5 text-xs">
          Abbrechen
        </button>
      </div>
    </div>
  )
}

/** WM-02: Ansicht und Tag stehen in der URL — ein Tagesplan ist damit teilbar
 *  („schau dir Dienstag an") und ueberlebt den Reload. */
const ANSICHT_CODEC = urlAuswahl(['tag', 'woche'] as const, 'tag')

export default function Plan() {
  const qc = useQueryClient()
  const { isOffice } = useAuth()   // Umterminieren ist Büro/Dispo (ADR-0014); Techniker sieht den Kalender nur lesend
  const HEUTE = localDay(new Date())   // lokaler Tag im Render (kein Modul-Konstant, das über Mitternacht veraltet)
  // Zweitprüfung Etappe 6 (Z-34): MUSS `cachedTaskList` sein, nicht `tasksApi.list`.
  // React Query schlüsselt seinen Cache allein über den queryKey. Fünf Seiten teilen sich
  // ['tasks']; wer den Abruf ZUERST auslöst, bestimmt die Abruffunktion, alle anderen
  // bekommen die Daten, ohne ihre eigene je auszuführen. Mit der ungecachten Variante hier
  // hiess das: wer über die Übersicht einsteigt (die Startseite!) und dann auf „Heute" geht,
  // bekommt die Aufgabenliste NIE in den Offline-Speicher gespiegelt — der Monteur fährt
  // ohne Daten los, ohne dass irgendetwas darauf hinweist.
  const aufgabenQ = useQuery({
    queryKey: ['tasks'], queryFn: cachedTaskList, networkMode: 'always',
  })
  const tasks = aufgabenQ.data
  // Z-34, zweite Fundstelle: auch hier muss die GECACHTE Variante stehen — sonst hängt es
  // an der Reihenfolge der Seitenaufrufe, ob die Technikerliste offline verfügbar ist.
  const technikerQ = useQuery({
    queryKey: ['technicians'], queryFn: cachedTechnicians, networkMode: 'always',
  })
  const techniker = technikerQ.data
  const [ansicht, setAnsicht] = useUrlZustand('ansicht', ANSICHT_CODEC)
  // Der Tages-Codec haengt an HEUTE, das bewusst IM Render entsteht (Zeile 93:
  // ein Modul-Konstant veraltete ueber Mitternacht). useMemo haelt die Identitaet
  // stabil, solange HEUTE gleich bleibt — der Hook memoisiert darueber.
  const tagCodec = useMemo(() => urlTag(() => HEUTE), [HEUTE])
  const [tag, setTag] = useUrlZustand('tag', tagCodec)
  const urlPatch = useUrlPatch()
  const [edit, setEdit] = useState<EditState | null>(null)

  const verschieben = useMutation({
    mutationFn: (e: EditState) => {
      const { start, end } = slotIso(e.datum, e.startzeit, 0, e.dauer)
      return tasksApi.bulkSchedule([
        { taskId: e.taskId, technicianId: e.technicianId, start, end }])
    },
    onSuccess: (r: BulkScheduleOutcome[], e) => {
      const o = r[0]
      if (o?.success) {
        setEdit(null)
        qc.invalidateQueries({ queryKey: ['tasks'] })
      } else {
        const kollidiert = (o?.conflicts ?? [])
          .map((c) => (tasks ?? []).find((t) => t.id === c.existingTaskId)?.assetLabel ?? '')
          .filter(Boolean).join(', ')
        setEdit({ ...e, fehler: (o?.error ?? 'Terminierung fehlgeschlagen.')
          + (kollidiert ? ` (kollidiert mit: ${kollidiert})` : '') })
      }
    },
    // Netz-/Serverfehler (kein Teilfehler-Report) sonst still → im Formular zeigen.
    onError: (_err, e) => setEdit({ ...e, fehler: 'Terminierung fehlgeschlagen (Verbindungsproblem).' }),
  })

  const startEdit = (t: Termin, technicianId: string) => setEdit({
    taskId: t.task.id, datum: localDay(t.start), startzeit: localTime(t.start),
    dauer: durationMinutes(t), technicianId, fehler: null,
  })
  // Tag UND Ansicht aendern sich gemeinsam ⇒ Patch (zwei Setter im selben Tick
  // verwerfen den ersten, belegt in lib/__tests__/urlZustand.test.tsx).
  // 'tag' ist der Standard der Ansicht, deshalb entfernt `null` den Parameter.
  const springeZuTag = (d: string) => {
    setEdit(null)
    urlPatch({ tag: d === HEUTE ? null : d, ansicht: null })
  }
  const formularProps = {
    setEdit, techniker: techniker ?? [], pending: verschieben.isPending,
    onSave: () => edit && verschieben.mutate(edit),
  }

  const schritt = ansicht === 'woche' ? 7 : 1
  const tage = ansicht === 'woche' ? weekDays(tag) : [tag]
  const alleTermine = (techniker ?? []).reduce((n, tk) =>
    n + tage.reduce((s, d) => s + termineFor(tasks ?? [], tk.id, d).length, 0), 0)

  const toggle = (v: 'tag' | 'woche', label: string) => (
    <button onClick={() => setAnsicht(v)}
      className={`rounded px-3 py-1.5 text-sm ${ansicht === v
        ? 'bg-(--color-accent) font-medium text-(--color-accent-ink)'
        : 'border border-(--color-line) text-(--color-ink-muted)'}`}>
      {label}
    </button>
  )

  return (
    <section>
      <div className="flex flex-wrap items-center justify-between gap-2">
        <div className="flex items-center gap-2">
          <h1 className="text-xl font-semibold">Plan</h1>
          <div className="flex gap-1">{toggle('tag', 'Tag')}{toggle('woche', 'Woche')}</div>
        </div>
        <div className="flex items-center gap-2">
          <button onClick={() => setTag(shiftDay(tag, -schritt))} aria-label="Zurück"
            className="rounded border border-(--color-line) px-2 py-1.5 text-sm">‹</button>
          <input type="date" className={SEL} value={tag}
            onChange={(e) => setTag(e.target.value)} aria-label="Tag" />
          <button onClick={() => setTag(shiftDay(tag, schritt))} aria-label="Vor"
            className="rounded border border-(--color-line) px-2 py-1.5 text-sm">›</button>
          <button onClick={() => setTag(HEUTE)}
            className="rounded border border-(--color-line) px-3 py-1.5 text-sm">Heute</button>
        </div>
      </div>

      {/* Zweitprüfung Etappe 2 (Z-18): Der Einsatzplan hatte nur Leerzustände. Ein Ladefehler
          erschien als „Keine Termine in dieser Woche." — die Dispo hätte einen leeren Kalender
          geglaubt und Termine doppelt vergeben. */}
      {aufgabenQ.isPending && <ListSkeleton rows={4} label="Termine werden geladen …" />}
      {aufgabenQ.isError && (
        <LoadError message="Die Termine konnten nicht geladen werden — dieser Plan ist unvollständig."
          onRetry={() => void aufgabenQ.refetch()} />
      )}

      {technikerQ.isError && (
        <div className="mt-4">
          <LoadError message="Die Technikerliste konnte nicht geladen werden."
            onRetry={() => void technikerQ.refetch()} />
        </div>
      )}
      {!technikerQ.isError && !technikerQ.isPending && (techniker ?? []).length === 0 && (
        <p className="mt-4 text-(--color-ink-muted)">
          Noch keine Techniker. Unter „Einstellungen → Benutzer" anlegen.
        </p>
      )}
      {aufgabenQ.isSuccess && (techniker ?? []).length > 0 && alleTermine === 0 && (
        <p className="mt-4 text-(--color-ink-muted)">
          Keine Termine in {ansicht === 'woche' ? 'dieser Woche' : 'an diesem Tag'}.
        </p>
      )}

      {ansicht === 'tag' ? (
        <div className="mt-4 grid gap-4 md:grid-cols-2 xl:grid-cols-3">
          {(techniker ?? []).map((tk) => {
            const termine = termineFor(tasks ?? [], tk.id, tag)
            const belegt = bookedMinutes(termine)
            return (
              <div key={tk.id}
                className="rounded-lg border border-(--color-line) bg-(--color-surface-raised) p-3">
                <div className="border-b border-(--color-line) pb-2">
                  <div className="flex items-center justify-between">
                    <span className="font-medium">{tk.name}</span>
                    <span className="text-xs text-(--color-ink-muted)">
                      {termine.length === 0 ? 'frei'
                        : `${termine.length} Termin${termine.length > 1 ? 'e' : ''} · ${formatHours(belegt)}`}
                    </span>
                  </div>
                  {termine.length > 0 && <Auslastung min={belegt} className="mt-2" />}
                </div>
                <div className="mt-2 space-y-2">
                  {termine.length === 0 && <p className="text-sm text-(--color-ink-muted)">—</p>}
                  {termine.map((t) => (
                    <div key={t.task.id} className="rounded border border-(--color-line) p-2 text-sm">
                      <div className="flex items-baseline justify-between gap-2">
                        <span className="font-medium tabular-nums">
                          {localTime(t.start)}–{localTime(t.end)}
                        </span>
                        <span className="text-xs text-(--color-ink-muted)">{statusLabel[t.task.status]}</span>
                      </div>
                      <span className="block">{t.task.assetLabel}</span>
                      <span className="block text-(--color-ink-muted)">
                        {t.task.customerName} · {t.task.postalCode} {t.task.city}
                      </span>
                      {isOffice && edit?.taskId === t.task.id ? (
                        <Umterminieren edit={edit} {...formularProps} />
                      ) : (
                        isOffice && t.task.status !== 'completed' && (
                          <button onClick={() => startEdit(t, tk.id)}
                            className="mt-2 text-xs text-(--color-accent) hover:underline">
                            Verschieben
                          </button>
                        )
                      )}
                    </div>
                  ))}
                </div>
              </div>
            )
          })}
        </div>
      ) : (
        <div className="mt-4 space-y-4">
          {(techniker ?? []).map((tk) => {
            const woche = weekDays(tag)
            const wocheMin = woche.reduce(
              (s, d) => s + bookedMinutes(termineFor(tasks ?? [], tk.id, d)), 0)
            const editHier = edit != null
              && woche.some((d) => termineFor(tasks ?? [], tk.id, d).some((t) => t.task.id === edit.taskId))
            return (
              <div key={tk.id}
                className="rounded-lg border border-(--color-line) bg-(--color-surface-raised) p-3">
                <div className="flex items-center justify-between">
                  <span className="font-medium">{tk.name}</span>
                  <span className="text-xs text-(--color-ink-muted)">{formatHours(wocheMin)} / Woche</span>
                </div>
                <div className="mt-2 grid grid-cols-2 gap-2 sm:grid-cols-4 lg:grid-cols-7">
                  {woche.map((d) => {
                    const termine = termineFor(tasks ?? [], tk.id, d)
                    const belegt = bookedMinutes(termine)
                    return (
                      <div key={d}
                        className={`rounded border p-2 text-xs ${d === HEUTE
                          ? 'border-(--color-accent)' : 'border-(--color-line)'}`}>
                        <button onClick={() => springeZuTag(d)}
                          className="flex w-full items-baseline justify-between hover:underline"
                          title="Tag öffnen">
                          <span className="font-medium">{weekdayLabel(d)}</span>
                          <span className="text-(--color-ink-muted)">{d.slice(8, 10)}.{d.slice(5, 7)}.</span>
                        </button>
                        {termine.length > 0 && <Auslastung min={belegt} className="mt-1" />}
                        <div className="mt-1 space-y-1">
                          {termine.length === 0 && <span className="text-(--color-ink-muted)">—</span>}
                          {termine.map((t) => (
                            !isOffice || t.task.status === 'completed' ? (
                              <div key={t.task.id} className="truncate">
                                <span className="tabular-nums text-(--color-ink-muted)">{localTime(t.start)}</span>{' '}
                                {t.task.assetLabel}
                              </div>
                            ) : (
                              <button key={t.task.id} onClick={() => startEdit(t, tk.id)}
                                className={`block w-full truncate text-left hover:text-(--color-accent) ${
                                  edit?.taskId === t.task.id ? 'text-(--color-accent)' : ''}`}
                                title="Umterminieren">
                                <span className="tabular-nums text-(--color-ink-muted)">{localTime(t.start)}</span>{' '}
                                {t.task.assetLabel}
                              </button>
                            )
                          ))}
                        </div>
                      </div>
                    )
                  })}
                </div>
                {/* Umterminieren-Formular in voller Breite unter der Wochenzeile,
                    sobald ein Termin DIESES Technikers in der Woche bearbeitet wird. */}
                {editHier && edit && <Umterminieren edit={edit} {...formularProps} />}
              </div>
            )
          })}
        </div>
      )}
    </section>
  )
}
