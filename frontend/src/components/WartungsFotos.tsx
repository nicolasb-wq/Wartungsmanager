// ADR-0053 (⑤) — Fotos zur Wartung. Der Techniker fotografiert vor Ort und ordnet jedes
// Foto zu: einem Prüfpunkt (Teil aus der Liste) ODER einem freien Teil ODER gar nichts
// (nur die Wartung). Kunde/Wartung ergeben sich aus dem Protokoll. Reine Online-Ablage
// (Blob-Pipeline wie die Mangelfotos); Offline-Sync ist Folgearbeit (⑤b).
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { useEffect, useRef, useState } from 'react'
import { protocolsApi } from '../api'
import type { ProtocolItem } from '../api/types'

export function WartungsFotos({ protocolId, items }: { protocolId: string; items: ProtocolItem[] }) {
  const qc = useQueryClient()
  const key = ['protocols', protocolId, 'wphotos']
  const list = useQuery({ queryKey: key, queryFn: () => protocolsApi.listWartungsPhotos(protocolId) })

  const [itemId, setItemId] = useState('')
  const [partLabel, setPartLabel] = useState('')
  const fileRef = useRef<HTMLInputElement>(null)

  const upload = useMutation({
    mutationFn: (file: Blob) =>
      protocolsApi.uploadWartungsPhoto(protocolId, file, {
        itemId: itemId || undefined,
        partLabel: partLabel.trim() || undefined,
      }),
    onSuccess: () => {
      setPartLabel('')
      if (fileRef.current) fileRef.current.value = ''
      void qc.invalidateQueries({ queryKey: key })
    },
  })
  const del = useMutation({
    mutationFn: (photoId: string) => protocolsApi.deleteWartungsPhoto(protocolId, photoId),
    onSuccess: () => void qc.invalidateQueries({ queryKey: key }),
  })

  return (
    <section className="mt-6 rounded-lg border border-(--color-line) bg-(--color-surface-raised) p-4">
      <h2 className="font-semibold">Fotos zur Wartung</h2>
      <p className="mt-1 text-sm text-(--color-ink-muted)">
        Foto aufnehmen und optional einem Teil zuordnen.
      </p>

      <div className="mt-3 space-y-2">
        <select value={itemId} onChange={(e) => { setItemId(e.target.value); if (e.target.value) setPartLabel('') }}
          aria-label="Teil (Prüfpunkt)"
          className="w-full rounded border border-(--color-line) bg-(--color-surface) px-2 py-1.5 text-sm">
          <option value="">Teil aus der Checkliste wählen …</option>
          {items.map((i) => <option key={i.id} value={i.id}>{i.label}</option>)}
        </select>
        <input value={partLabel} onChange={(e) => { setPartLabel(e.target.value); if (e.target.value) setItemId('') }}
          placeholder="… oder freies Teil (z. B. Umwälzpumpe UPS2)" aria-label="Freies Teil"
          className="w-full rounded border border-(--color-line) bg-(--color-surface) px-3 py-1.5 text-sm" />
        <input ref={fileRef} type="file" accept="image/*" capture="environment"
          aria-label="Foto aufnehmen"
          onChange={(e) => { const f = e.target.files?.[0]; if (f) upload.mutate(f) }}
          className="block w-full text-sm text-(--color-ink-muted) file:mr-3 file:rounded file:border-0 file:bg-(--color-accent) file:px-3 file:py-1.5 file:text-sm file:font-medium file:text-(--color-accent-ink)" />
        {upload.isPending && <p className="text-sm text-(--color-ink-muted)">Wird hochgeladen …</p>}
        {upload.isError && (
          <p role="alert" className="text-sm text-(--color-warn)">
            Foto konnte nicht gespeichert werden (nach Abschluss ist die Wartung eingefroren).
          </p>
        )}
      </div>

      {list.isSuccess && list.data.length > 0 && (
        <ul className="mt-4 grid grid-cols-2 gap-3 sm:grid-cols-3">
          {list.data.map((ph) => (
            <li key={ph.id} className="rounded-lg border border-(--color-line) p-2">
              <Thumb protocolId={protocolId} photoId={ph.id} />
              <div className="mt-1 text-xs text-(--color-ink-muted)">
                {ph.itemLabel ?? ph.partLabel ?? 'Ohne Teil'}
              </div>
              <button onClick={() => del.mutate(ph.id)} disabled={del.isPending}
                className="mt-1 text-xs text-(--color-warn) hover:underline">Entfernen</button>
            </li>
          ))}
        </ul>
      )}
      {list.isSuccess && list.data.length === 0 && (
        <p className="mt-3 text-sm text-(--color-ink-muted)">Noch keine Fotos.</p>
      )}
    </section>
  )
}

function Thumb({ protocolId, photoId }: { protocolId: string; photoId: string }) {
  const [url, setUrl] = useState<string | null>(null)
  useEffect(() => {
    let revoked = false
    let objectUrl: string | null = null
    void protocolsApi.getWartungsPhoto(protocolId, photoId).then((blob) => {
      if (!blob || revoked) return
      objectUrl = URL.createObjectURL(blob)
      setUrl(objectUrl)
    })
    return () => { revoked = true; if (objectUrl) URL.revokeObjectURL(objectUrl) }
  }, [protocolId, photoId])
  return url
    ? <img src={url} alt="Wartungsfoto" className="aspect-square w-full rounded object-cover" />
    : <div className="aspect-square w-full animate-pulse rounded bg-(--color-line)" />
}
