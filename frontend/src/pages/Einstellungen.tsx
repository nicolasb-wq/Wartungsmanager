// C3 (AP 5.3): Einstellungen — vorerst das Kalender-Abo (ICS-Feed pro Nutzer).
// Zeigt die persönliche Feed-URL zum Abonnieren in Google/Outlook/Apple Kalender,
// mit Kopieren und Rotieren (macht alte URLs ungültig). Weitere Bereiche (z. B.
// Benutzerverwaltung) kommen hier dazu.
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { useState } from 'react'
import { feedApi } from '../api'

export default function Einstellungen() {
  return (
    <section className="mx-auto max-w-2xl">
      <h1 className="text-xl font-semibold">Einstellungen</h1>
      <KalenderAbo />
    </section>
  )
}

function KalenderAbo() {
  const qc = useQueryClient()
  const { data: url, isPending, isError } = useQuery({
    queryKey: ['feed-url'], queryFn: feedApi.getUrl,
  })
  const [kopiert, setKopiert] = useState(false)
  const rotate = useMutation({
    mutationFn: feedApi.rotate,
    onSuccess: (neu) => { qc.setQueryData(['feed-url'], neu); setKopiert(false) },
  })

  async function kopieren() {
    if (!url) return
    try {
      await navigator.clipboard.writeText(url)
      setKopiert(true)
      setTimeout(() => setKopiert(false), 2000)
    } catch { /* Clipboard verweigert (z. B. ohne HTTPS) — URL bleibt markierbar */ }
  }

  return (
    <div className="mt-4 rounded-lg border border-(--color-line) bg-(--color-surface-raised) p-4">
      <h2 className="font-semibold">Kalender-Abo</h2>
      <p className="mt-1 text-sm text-(--color-ink-muted)">
        Abonniere deine terminierten Wartungen in Google, Outlook oder Apple Kalender.
        Die Adresse ist persönlich — teile sie nicht. Bei Verdacht auf Missbrauch
        „Neue Adresse" erzeugen; die alte wird sofort ungültig.
      </p>

      {isPending && <p className="mt-3 text-sm text-(--color-ink-muted)">Lädt …</p>}
      {isError && <p className="mt-3 text-sm text-(--color-overdue)">Feed-URL konnte nicht geladen werden.</p>}

      {url && (
        <>
          <div className="mt-3 flex gap-2">
            <input
              readOnly value={url} aria-label="Kalender-Abo-URL"
              onFocus={(e) => e.target.select()}
              className="w-full rounded border border-(--color-line) bg-(--color-surface) px-3 py-2 font-mono text-xs" />
            <button onClick={kopieren}
              className="shrink-0 rounded bg-(--color-accent) px-3 py-2 text-sm font-medium text-(--color-accent-ink)">
              {kopiert ? 'Kopiert ✓' : 'Kopieren'}
            </button>
          </div>
          <button
            disabled={rotate.isPending}
            onClick={() => {
              if (window.confirm('Neue Abo-Adresse erzeugen? Bestehende Abos brechen ab und müssen neu eingerichtet werden.'))
                rotate.mutate()
            }}
            className="mt-3 text-sm text-(--color-overdue) hover:underline disabled:opacity-40">
            Neue Adresse erzeugen (alte ungültig machen)
          </button>
        </>
      )}
    </div>
  )
}
