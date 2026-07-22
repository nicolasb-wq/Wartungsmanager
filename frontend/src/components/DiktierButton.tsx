// ADR-0054 (⑥) — „Diktieren"-Knopf: Sprache → Text (Web Speech API). Wird NUR angezeigt,
// wenn der Browser die API kann; sonst rendert die Komponente nichts (der Nutzer tippt
// weiter wie gewohnt). Der erkannte Text wird per onText an das Feld angehängt.
import { useEffect, useRef, useState } from 'react'
import { createDictation, isSpeechSupported, type Dictation } from '../lib/speech'

const ERROR_TEXT: Record<string, string> = {
  'not-allowed': 'Mikrofon-Zugriff wurde abgelehnt.',
  'service-not-allowed': 'Mikrofon-Zugriff wurde abgelehnt.',
  'no-speech': 'Nichts verstanden — bitte erneut versuchen.',
  'audio-capture': 'Kein Mikrofon gefunden.',
}

export function DiktierButton({ onText }: { onText: (text: string) => void }) {
  const [listening, setListening] = useState(false)
  const [error, setError] = useState<string | null>(null)
  const dictRef = useRef<Dictation | null>(null)

  // Beim Unmount eine laufende Aufnahme sicher beenden.
  useEffect(() => () => dictRef.current?.stop(), [])

  if (!isSpeechSupported()) return null

  const toggle = () => {
    if (listening) { dictRef.current?.stop(); return }
    setError(null)
    const d = createDictation({
      onText,
      onError: (code) => setError(ERROR_TEXT[code] ?? 'Spracherkennung fehlgeschlagen.'),
      onListeningChange: setListening,
    })
    if (!d) return
    dictRef.current = d
    d.start()
  }

  return (
    <div className="mt-1">
      <button type="button" onClick={toggle} aria-pressed={listening}
        className={`rounded border px-2.5 py-1 text-xs font-medium ${
          listening
            ? 'border-(--color-warn) text-(--color-warn)'
            : 'border-(--color-line) text-(--color-ink-muted) hover:text-(--color-ink)'}`}>
        {listening ? '● Aufnahme läuft – tippen zum Stoppen' : '🎤 Diktieren'}
      </button>
      {error && <span className="ml-2 text-xs text-(--color-warn)">{error}</span>}
    </div>
  )
}
