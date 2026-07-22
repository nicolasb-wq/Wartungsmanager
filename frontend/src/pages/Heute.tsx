// AP 7.2 Schritt 1: "Heute"-Liste des Technikers (Wireframe 13.4).
// Default ist der eingeloggte Nutzer (falls Techniker); das Dropdown erlaubt dem
// Büro, den Tagesplan eines anderen Technikers einzusehen.
import { useQuery } from '@tanstack/react-query'
import { useEffect, useState } from 'react'
import { useNavigate } from 'react-router-dom'
import { protocolsApi } from '../api'
import { cachedTaskList, cachedTechnicians, useOnline } from '../api/offlineReads'
import { useAuth } from '../auth/AuthContext'
import { localDay } from '../lib/plan'
import type { MaintenanceTask } from '../api/types'

const AKTIV = ['scheduled', 'confirmed', 'in_progress'] as const

export default function Heute() {
  const navigate = useNavigate()
  const { me } = useAuth()
  const online = useOnline()
  // networkMode 'always': sonst PAUSIERT React Query die Query offline und der
  // Read-Cache käme nie zum Zug. queryFn liefert offline den letzten Stand.
  const { data: techniker } = useQuery({
    queryKey: ['technicians'], queryFn: cachedTechnicians, networkMode: 'always',
  })
  const { data: tasks } = useQuery({
    queryKey: ['tasks'], queryFn: cachedTaskList, networkMode: 'always',
  })
  const [wer, setWer] = useState('')
  const [starting, setStarting] = useState<string | null>(null)

  // Sinnvoller Default statt eines fest verdrahteten Mock-Technikers: der
  // eingeloggte Nutzer, falls er selbst Techniker ist — sonst der erste in der
  // Liste. Erst setzen, wenn die Technikerliste geladen ist (leer im Real-Modus,
  // bis unter „Einstellungen → Benutzer" Techniker angelegt wurden).
  useEffect(() => {
    if (wer !== '' || !techniker?.length) return
    setWer(techniker.some((t) => t.id === me?.id) ? me!.id : techniker[0].id)
  }, [techniker, me, wer])

  // „Heute" = die aktuelle Arbeit des Technikers: heute (oder früher, verpasst)
  // terminierte Slots, laufende Wartungen (immer sichtbar) sowie zugewiesene, aber
  // noch undatierte Aufgaben. Nur KÜNFTIG terminierte Termine bleiben ausgeblendet
  // (die gehören in „Plan"). HEUTE lokal im Render (kein Modul-Konstant, das über
  // Mitternacht veraltet). Nach Startzeit sortiert (undatiert zuletzt).
  const HEUTE = localDay(new Date())
  const meine = (tasks ?? [])
    .filter((t) => t.technicianId === wer && (AKTIV as readonly string[]).includes(t.status)
      && (t.status === 'in_progress' || t.scheduledStart == null
          || localDay(new Date(t.scheduledStart)) <= HEUTE))
    .sort((a, b) => (a.scheduledStart ?? '9999').localeCompare(b.scheduledStart ?? '9999'))

  async function starten(task: MaintenanceTask) {
    setStarting(task.id)
    try {
      // Resume-Flow (Review-Befund): erst nach laufendem Entwurf suchen —
      // die Client-UUID schützt nur Netz-Retries, nicht den Wiedereinstieg.
      const laufend = await protocolsApi.findDraftByTask(task.id)
      if (laufend) { navigate(`/protokoll/${laufend.id}`); return }
      const p = await protocolsApi.start(task.id, crypto.randomUUID())
      navigate(`/protokoll/${p.id}`)
    } finally {
      setStarting(null)
    }
  }

  return (
    <section className="mx-auto max-w-xl">
      <div className="flex items-center justify-between">
        <h1 className="text-xl font-semibold">Heute</h1>
        <select value={wer} onChange={(e) => setWer(e.target.value)} aria-label="Techniker"
          className="rounded border border-(--color-line) bg-(--color-surface-raised) px-2 py-1.5 text-sm">
          {techniker?.map((t) => <option key={t.id} value={t.id}>{t.name}</option>)}
        </select>
      </div>

      {!online && (
        <p className="mt-3 rounded-lg border border-(--color-line) bg-(--color-surface-raised) px-3 py-2 text-sm text-(--color-ink-muted)">
          📴 Offline — zwischengespeicherter Stand. Neue Wartungen starten geht nur mit Verbindung.
        </p>
      )}

      {meine.length === 0 && (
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
              disabled={starting === t.id || !online}
              onClick={() => starten(t)}
              title={!online ? 'Für Start/Fortsetzen ist eine Verbindung nötig' : undefined}
              className="mt-3 min-h-11 w-full rounded-lg bg-(--color-accent) text-sm font-semibold text-(--color-accent-ink) disabled:opacity-40">
              {!online ? 'Offline — Einsicht'
                : t.status === 'in_progress' ? 'Wartung läuft — hier fortsetzen' : 'Wartung starten'}
            </button>
          </div>
        ))}
      </div>
    </section>
  )
}
