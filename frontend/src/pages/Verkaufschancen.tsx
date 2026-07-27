// AP 7.4: bewusst NUR eine Liste — kein Board, kein Drag & Drop (Plan-Disziplin).
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { useNavigate } from 'react-router-dom'
import { protocolsApi, quotesApi } from '../api'
import { useAuth } from '../auth/AuthContext'
import { ListSkeleton, LoadError } from '../components/ListStates'
import { ApiError } from '../api/http/client'
import type { DefectStatus , DefectSeverity} from '../api/types'
import { DEFECT_TRANSITIONS } from '../lib/defectTransitions'
import StatusBadge from '../components/StatusBadge'
import { DEFECT_TONE } from '../lib/statusBadge'

const SEVERITY_LABEL: Record<DefectSeverity, { text: string; cls: string }> = {
  high: { text: 'Hoch', cls: 'text-(--color-overdue) border-(--color-overdue)' },
  medium: { text: 'Mittel', cls: 'text-(--color-warn) border-(--color-warn)' },
  low: { text: 'Gering', cls: 'text-(--color-ink-muted) border-(--color-line)' },
}
const STATUS_LABEL: Record<DefectStatus, string> = {
  open: 'Offen', quoted: 'Angeboten', done: 'Erledigt', dismissed: 'Verworfen',
}

export default function Verkaufschancen() {
  const qc = useQueryClient()
  const navigate = useNavigate()
  const { isOffice } = useAuth()   // Status-Nachverfolgung ist Büro/Dispo (ADR-0014)
  const maengelQ = useQuery({ queryKey: ['defects'], queryFn: protocolsApi.listDefects })
  const defects = maengelQ.data
  const setStatus = useMutation({
    mutationFn: (p: { id: string; status: DefectStatus }) =>
      protocolsApi.setDefectStatus(p.id, p.status),
    onSuccess: () => qc.invalidateQueries({ queryKey: ['defects'] }),
  })
  // D1 (ADR-0060): aus einem offenen Mangel ein Angebot erzeugen (Mangel → „angeboten").
  const createQuote = useMutation({
    mutationFn: (defectId: string) => quotesApi.create({ defectIds: [defectId] }),
    onSuccess: (quote) => {
      qc.invalidateQueries({ queryKey: ['defects'] })
      qc.invalidateQueries({ queryKey: ['quotes'] })
      navigate(`/angebote/${quote.id}`)
    },
  })

  return (
    <section>
      <h1 className="text-xl font-semibold">Verkaufschancen</h1>
      <p className="mt-1 text-sm text-(--color-ink-muted)">
        Alle bei Wartungen dokumentierten Mängel (offen, angeboten, erledigt).
      </p>
      {defects?.length === 0 && (
        <p className="mt-4 text-(--color-ink-muted)">Noch keine Mängel erfasst.</p>
      )}
      {/* Zweitprüfung Etappe 2 (Z-18): Ohne Lade- und Fehlerzustand erschien ein Ladefehler als
          „Noch keine Mängel erfasst." — offene Verkaufschancen wären unsichtbar geblieben, und
          zwar so, dass niemand sie vermisst. */}
      {maengelQ.isPending && <ListSkeleton rows={3} label="Mängel werden geladen …" />}
      {maengelQ.isError && (
        <LoadError message="Die Mängel konnten nicht geladen werden."
          onRetry={() => void maengelQ.refetch()} />
      )}
      {setStatus.isError && (
        <p role="alert" className="mt-3 rounded-lg border border-(--color-overdue) bg-(--color-surface-raised) p-3 text-sm text-(--color-overdue)">
          Status nicht geändert: {setStatus.error instanceof ApiError ? setStatus.error.message : 'Verbindungsproblem'}.
        </p>
      )}
      {createQuote.isError && (
        <p role="alert" className="mt-3 rounded-lg border border-(--color-overdue) bg-(--color-surface-raised) p-3 text-sm text-(--color-overdue)">
          Angebot nicht erstellt: {createQuote.error instanceof ApiError ? createQuote.error.message : 'Verbindungsproblem'}.
        </p>
      )}
      <div className="mt-3 space-y-2">
        {defects?.map((d) => (
          <div key={d.id}
            className="flex flex-wrap items-center gap-2 rounded-lg border border-(--color-line) bg-(--color-surface-raised) p-3">
            <div className="min-w-0 flex-1">
              <p className="font-medium">{d.assetLabel} · {d.customerName}</p>
              <p className="truncate text-sm text-(--color-ink-muted)">{d.description}</p>
            </div>
            <span className={`shrink-0 rounded-full border px-2 py-0.5 text-xs font-medium ${SEVERITY_LABEL[d.severity].cls}`}>
              {SEVERITY_LABEL[d.severity].text}
            </span>
            {d.repairRecommended && (
              <span className="rounded-full bg-(--color-accent) px-2 py-0.5 text-xs font-medium text-(--color-accent-ink)">
                Reparatur empfohlen
              </span>
            )}
            {d.hasPhoto && (
              <span title="Mangelfoto im Protokoll/PDF hinterlegt"
                className="shrink-0 rounded-full border border-(--color-line) px-2 py-0.5 text-xs text-(--color-ink-muted)">
                📷 Foto
              </span>
            )}
            {isOffice && d.status === 'open' && (
              <button onClick={() => createQuote.mutate(d.id)} disabled={createQuote.isPending}
                className="shrink-0 rounded border border-(--color-accent) px-2.5 py-1 text-sm font-medium text-(--color-accent) disabled:opacity-40">
                {createQuote.isPending ? 'Erstellt …' : 'Angebot erstellen'}
              </button>
            )}
            {!isOffice || DEFECT_TRANSITIONS[d.status].length === 0 ? (
              /* Techniker (nur Lesen) ODER terminal (done/dismissed, DefectStateMachine)
                 — Status nur als Anzeige, keine Auswahl. */
              <StatusBadge tone={DEFECT_TONE[d.status]} label={STATUS_LABEL[d.status]} testid="chance-status" />
            ) : (
              <select value={d.status} aria-label="Status der Verkaufschance ändern"
                disabled={setStatus.isPending}
                onChange={(e) => setStatus.mutate({ id: d.id, status: e.target.value as DefectStatus })}
                className="rounded border border-(--color-line) bg-(--color-surface) px-2 py-1 text-sm disabled:opacity-50">
                {/* aktueller Status + NUR erlaubte Ziele — verbotene Übergänge
                    (z. B. open→done ohne Angebot) liefe gegen das echte Backend
                    auf 409; die UI bietet sie gar nicht erst an. */}
                <option value={d.status}>{STATUS_LABEL[d.status]}</option>
                {DEFECT_TRANSITIONS[d.status].map((s) => (
                  <option key={s} value={s}>{STATUS_LABEL[s]}</option>
                ))}
              </select>
            )}
          </div>
        ))}
      </div>
    </section>
  )
}
