// AP 7.4: bewusst NUR eine Liste — kein Board, kein Drag & Drop (Plan-Disziplin).
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { protocolsApi } from '../api'
import type { DefectStatus , DefectSeverity} from '../api/types'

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
  const { data: defects } = useQuery({ queryKey: ['defects'], queryFn: protocolsApi.listDefects })
  const setStatus = useMutation({
    mutationFn: (p: { id: string; status: DefectStatus }) =>
      protocolsApi.setDefectStatus(p.id, p.status),
    onSuccess: () => qc.invalidateQueries({ queryKey: ['defects'] }),
  })

  return (
    <section>
      <h1 className="text-xl font-semibold">Verkaufschancen</h1>
      <p className="mt-1 text-sm text-(--color-ink-muted)">
        Mängel mit Reparatur-Empfehlung aus abgeschlossenen Protokollen.
      </p>
      {defects?.length === 0 && (
        <p className="mt-4 text-(--color-ink-muted)">Keine offenen Verkaufschancen.</p>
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
            <select value={d.status}
              onChange={(e) => setStatus.mutate({ id: d.id, status: e.target.value as DefectStatus })}
              className="rounded border border-(--color-line) bg-(--color-surface) px-2 py-1 text-sm">
              {(Object.keys(STATUS_LABEL) as DefectStatus[]).map((s) => (
                <option key={s} value={s}>{STATUS_LABEL[s]}</option>
              ))}
            </select>
          </div>
        ))}
      </div>
    </section>
  )
}
