// ADR-0054 (Etappe ⑥) — Sprache → Text über die Web Speech API (browser-nativ, kostenlos,
// keine Fremd-API). Der Techniker spricht die Beschreibung ins Mikrofon; die erkannten
// Endergebnisse werden ins Textfeld übernommen. Diese Datei kapselt die (untypisierte)
// Browser-API hinter einem schmalen, testbaren Vertrag.

/** Minimaler Ausschnitt der SpeechRecognition-Instanz, den wir nutzen. */
export interface SpeechRecognitionLike {
  lang: string
  continuous: boolean
  interimResults: boolean
  start(): void
  stop(): void
  onresult: ((e: SpeechResultEventLike) => void) | null
  onerror: ((e: { error?: string }) => void) | null
  onend: (() => void) | null
}
export interface SpeechResultEventLike {
  resultIndex: number
  results: ArrayLike<ArrayLike<{ transcript: string }> & { isFinal: boolean }>
}
export type RecognitionFactory = () => SpeechRecognitionLike

/** Liefert eine Factory, wenn der Browser die API kann — sonst null. */
export function speechRecognitionFactory(): RecognitionFactory | null {
  if (typeof window === 'undefined') return null
  const Ctor = (window as unknown as {
    SpeechRecognition?: new () => SpeechRecognitionLike
    webkitSpeechRecognition?: new () => SpeechRecognitionLike
  })
  const C = Ctor.SpeechRecognition ?? Ctor.webkitSpeechRecognition
  return C ? () => new C() : null
}

export function isSpeechSupported(factory: RecognitionFactory | null = speechRecognitionFactory()): boolean {
  return factory !== null
}

/**
 * Hängt einen erkannten Text-Abschnitt an einen bestehenden Wert an — mit genau einem
 * Trennzeichen, ohne führende/mehrfache Leerzeichen. Rein, damit unit-testbar.
 */
export function appendTranscript(current: string, chunk: string): string {
  const add = chunk.trim()
  if (!add) return current
  const base = current.trimEnd()
  return base ? `${base} ${add}` : add
}

export interface Dictation { start(): void; stop(): void }

export interface DictationOptions {
  lang?: string
  onText: (finalText: string) => void
  onError?: (code: string) => void
  onListeningChange?: (listening: boolean) => void
  /** Test-Einspeisung; sonst die Browser-Factory. */
  factory?: RecognitionFactory | null
}

/**
 * Baut eine Diktier-Sitzung. null, wenn die API fehlt (der Aufrufer blendet den Button aus).
 * Endergebnisse werden zusammengefügt und via onText gemeldet; Start/Stopp melden den Zustand.
 */
export function createDictation(opts: DictationOptions): Dictation | null {
  const make = opts.factory === undefined ? speechRecognitionFactory() : opts.factory
  if (!make) return null

  const rec = make()
  rec.lang = opts.lang ?? 'de-DE'
  rec.continuous = true
  rec.interimResults = false

  rec.onresult = (e) => {
    let text = ''
    for (let i = e.resultIndex; i < e.results.length; i++) {
      const r = e.results[i]
      if (r.isFinal && r[0]) text += r[0].transcript
    }
    if (text.trim()) opts.onText(text.trim())
  }
  rec.onerror = (e) => { opts.onError?.(e.error ?? 'error'); opts.onListeningChange?.(false) }
  rec.onend = () => opts.onListeningChange?.(false)

  return {
    start() {
      try { rec.start(); opts.onListeningChange?.(true) }
      catch { /* bereits gestartet — ignorieren */ }
    },
    stop() { rec.stop() },
  }
}
