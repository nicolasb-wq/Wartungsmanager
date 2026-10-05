// AP 7.2 Schritt 1: "Heute"-Liste des Technikers (Wireframe 13.4).
// Default ist der eingeloggte Nutzer (falls Techniker); das Dropdown erlaubt dem
// Büro, den Tagesplan eines anderen Technikers einzusehen.
import { useQuery } from '@tanstack/react-query'
import { useEffect, useMemo, useState } from 'react'
import { useNavigate } from 'react-router-dom'
import { gecachteCheckliste, getCachedChecklist, offlineProtocols } from '../api/offline'
import { cachedTaskList, cachedTechnicians, useOnline } from '../api/offlineReads'
import { useAuth } from '../auth/AuthContext'
import { ListSkeleton, LoadError } from '../components/ListStates'
import { localDay } from '../lib/plan'
import { useUrlZustand, urlText } from '../lib/urlZustand'
import { OfflineChecklistMissingError } from '../lib/offlineProtocol'
import type { ChecklistItemTemplate, MaintenanceTask } from '../api/types'

const AKTIV = ['scheduled', 'confirmed', 'in_progress'] as const

/** WM-02: leerer Wert = automatische Vorauswahl (siehe unten). */
const WER_CODEC = urlText('')

export default function Heute() {
  const navigate = useNavigate()
  const { me } = useAuth()
  const online = useOnline()
  // networkMode 'always': sonst PAUSIERT React Query die Query offline und der
  // Read-Cache käme nie zum Zug. queryFn liefert offline den letzten Stand.
  const { data: techniker } = useQuery({
    queryKey: ['technicians'], queryFn: cachedTechnicians, networkMode: 'always',
  })
  const aufgabenQ = useQuery({
    queryKey: ['tasks'], queryFn: cachedTaskList, networkMode: 'always',
  })
  const tasks = aufgabenQ.data
  // WM-02 (Design-Regel 3): die Technikerauswahl steht in der URL, damit das
  // Buero den Tagesplan eines Monteurs verlinken kann.
  //
  // Leer = „automatisch waehlen". Dadurch bleibt die URL beim ersten Aufruf
  // sauber, und der frueher noetige useEffect entfaellt: die Vorauswahl ist jetzt
  // ein abgeleiteter Wert statt eines zweiten Zustands, der dem ersten nachlaeuft.
  const [werGewaehlt, setWer] = useUrlZustand('techniker', WER_CODEC)
  const [starting, setStarting] = useState<string | null>(null)
  const [startFehler, setStartFehler] = useState<string | null>(null)

  // Sinnvolle Vorauswahl statt eines fest verdrahteten Mock-Technikers: der
  // eingeloggte Nutzer, falls er selbst Techniker ist — sonst der erste in der
  // Liste. Abgeleitet, nicht gesetzt: solange die Technikerliste noch nicht da
  // ist (leer im Real-Modus, bis unter „Einstellungen → Benutzer" Techniker
  // angelegt wurden), bleibt der Wert leer und die Liste zeigt ihren Leerzustand.
  //
  // Eine in der URL stehende, aber nicht (mehr) existierende Techniker-ID wird
  // NICHT uebernommen — ein altes Lesezeichen auf einen geloeschten Monteur
  // zeigte sonst dauerhaft eine leere Liste ohne erkennbaren Grund.
  const wer = useMemo(() => {
    if (!techniker?.length) return ''
    if (werGewaehlt !== '' && techniker.some((t) => t.id === werGewaehlt)) return werGewaehlt
    return techniker.some((t) => t.id === me?.id) ? me!.id : techniker[0].id
  }, [techniker, me, werGewaehlt])

  // „Heute" = die aktuelle Arbeit des Technikers: heute (oder früher, verpasst)
  // terminierte Slots, laufende Wartungen (immer sichtbar) sowie zugewiesene, aber
  // noch undatierte Aufgaben. Nur KÜNFTIG terminierte Termine bleiben ausgeblendet
  // (die gehören in „Plan"). HEUTE lokal im Render (kein Modul-Konstant, das über
  // Mitternacht veraltet). Nach Startzeit sortiert (undatiert zuletzt).
  const HEUTE = localDay(new Date())
  // Zweitprüfung Etappe 1 (Z-12): memoisiert. Vorher entstand diese Liste bei JEDEM Render neu,
  // und der Vorwärm-Effekt unten hing an ihrer Identität — er feuerte also nach jedem Render
  // erneut und stieß für jede sichtbare Aufgabe einen weiteren Checklisten-Abruf an. Auf einem
  // Tagesplan mit zehn Aufgaben sind das zehn Anfragen pro Render, dauerhaft im Hintergrund:
  // unnötige Last auf Mobilfunk (Datenvolumen, Akku) und auf dem Server.
  const meine = useMemo(() => (tasks ?? [])
    .filter((t) => t.technicianId === wer && (AKTIV as readonly string[]).includes(t.status)
      && (t.status === 'in_progress' || t.scheduledStart == null
          || localDay(new Date(t.scheduledStart)) <= HEUTE))
    .sort((a, b) => (a.scheduledStart ?? '9999').localeCompare(b.scheduledStart ?? '9999')),
    [tasks, wer, HEUTE])

  // Vorlagen der sichtbaren Aufgaben online vorwärmen ⇒ Offline-Start möglich,
  // ohne dass der Techniker die Aufgabe vorher einzeln geöffnet hat.
  // Abhängigkeit sind die IDs als STRING, nicht das Array: so wärmt der Effekt genau dann erneut,
  // wenn sich die sichtbaren Aufgaben wirklich geändert haben.
  const sichtbareIds = meine.map((t) => t.id).join(',')
  useEffect(() => {
    if (!online || sichtbareIds === '') return
    for (const id of sichtbareIds.split(',')) void getCachedChecklist(id).catch(() => {})
  }, [online, sichtbareIds])

  async function starten(task: MaintenanceTask) {
    setStarting(task.id); setStartFehler(null)
    try {
      // Vorlage (online frisch, offline aus dem Cache) für den Fall eines Offline-Starts.
      let checklist: ChecklistItemTemplate[] = []
      try {
        checklist = await getCachedChecklist(task.id)
      } catch (e) {
        // Zweitprüfung Etappe 6 (Z-29): Hier stand ein leeres `catch {}`. Der Grund wurde
        // wortlos verschluckt und die Vorlage blieb leer — der Monteur bekam dann
        // „diese Aufgabe wurde offline noch nie geöffnet" zu lesen, AUCH wenn die Vorlage
        // im Cache lag und nur der Lesepfad danebengegriffen hatte. Für die Frage, ob hier
        // offline gestartet werden kann, zählt einzig: liegt eine Vorlage vor. Warum der
        // Abruf scheiterte, ändert daran nichts — also direkt im Cache nachsehen.
        console.warn('Checklisten-Abruf gescheitert, weiche auf den Cache aus:', e)
        checklist = await gecachteCheckliste(task.id)
      }
      // startOrResume: online echter Start/Resume, offline lokales Gerüst + Queue.
      const p = await offlineProtocols.startOrResume(task.id, checklist)
      navigate(`/protokoll/${p.id}`)
    } catch (e) {
      setStartFehler(e instanceof OfflineChecklistMissingError
        ? 'Diese Aufgabe wurde offline noch nie geöffnet — einmal mit Verbindung starten, danach geht es auch im Funkloch.'
        : 'Start fehlgeschlagen. Bitte erneut versuchen.')
    } finally {
      setStarting(null)
    }
  }

  return (
    <section className="mx-auto max-w-xl">
      <div className="flex items-center justify-between">
        <h1 className="text-xl font-semibold">Heute</h1>
        {/* Z-19: gemessen 31 px hoch — zu klein für einen Finger, und das auf der Seite, die im
            Feld bedient wird. min-h-11 = 44 px (Apple HIG; Android nennt 48 dp). */}
        <select value={wer} onChange={(e) => setWer(e.target.value)} aria-label="Techniker"
          className="min-h-11 rounded border border-(--color-line) bg-(--color-surface-raised) px-2 py-1.5 text-sm">
          {techniker?.map((t) => <option key={t.id} value={t.id}>{t.name}</option>)}
        </select>
      </div>

      {!online && (
        <p className="mt-3 rounded-lg border border-(--color-line) bg-(--color-surface-raised) px-3 py-2 text-sm text-(--color-ink-muted)">
          📴 Offline — zwischengespeicherter Stand. Neue Wartungen mit vorgeladener Checkliste
          lassen sich starten; laufende fortsetzen geht nur mit Verbindung.
        </p>
      )}
      {startFehler && (
        <p className="mt-3 rounded-lg border border-(--color-warn) bg-(--color-surface-raised) px-3 py-2 text-sm text-(--color-warn)">
          {startFehler}
        </p>
      )}

      {/* Zweitprüfung Etappe 2 (Z-18): Diese Seite hatte NUR den Leerzustand. Bei einem
          Ladefehler stand hier „Keine zugewiesenen Aufgaben. 🎉" — ein Fehler wurde also als
          „alles erledigt" ausgegeben. Für den Techniker im Feld ist das die schädlichste
          Verwechslung im ganzen System: er fährt heim, obwohl Wartungen offen sind.
          Der Read-Cache wirft nur, wenn es AUCH keinen gespeicherten Stand gibt — die Meldung
          benennt darum genau diesen Fall. Regel „Zustände sind Pflicht" (ui-design.md). */}
      {aufgabenQ.isPending && <ListSkeleton rows={3} label="Aufgaben werden geladen …" />}
      {aufgabenQ.isError && (
        <LoadError
          message={online
            ? 'Die Aufgaben konnten nicht geladen werden. Es ist unklar, ob heute etwas ansteht.'
            : 'Offline und noch kein gespeicherter Stand vorhanden — die Aufgabenliste ist hier noch nie geladen worden.'}
          onRetry={() => void aufgabenQ.refetch()} />
      )}

      {aufgabenQ.isSuccess && meine.length === 0 && (
        <p className="mt-4 text-(--color-ink-muted)">Keine zugewiesenen Aufgaben. 🎉</p>
      )}

      <div className="mt-3 space-y-3">
        {meine.map((t) => (
          <div key={t.id}
            className="rounded-lg border border-(--color-line) bg-(--color-surface-raised) p-4">
            <p className="font-medium">{t.assetLabel}</p>
            <p className="text-sm text-(--color-ink-muted)">
              {t.customerName} · {t.postalCode} {t.city}
            </p>
            <button
              disabled={starting === t.id || (!online && t.status === 'in_progress')}
              onClick={() => starten(t)}
              title={!online && t.status === 'in_progress'
                ? 'Eine laufende Wartung fortzusetzen braucht eine Verbindung' : undefined}
              className="mt-3 min-h-11 w-full rounded-lg bg-(--color-accent) text-sm font-semibold text-(--color-accent-ink) disabled:opacity-40">
              {t.status === 'in_progress'
                ? (online ? 'Wartung läuft — hier fortsetzen' : 'Offline — fortsetzen braucht Verbindung')
                : (online ? 'Wartung starten' : 'Offline starten')}
            </button>
          </div>
        ))}
      </div>
    </section>
  )
}
