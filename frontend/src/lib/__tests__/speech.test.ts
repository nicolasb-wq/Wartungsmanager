import { afterEach, describe, expect, it, vi } from 'vitest'
import {
  appendTranscript, createDictation, isSpeechSupported,
  type RecognitionFactory, type SpeechRecognitionLike, type SpeechResultEventLike,
} from '../speech'

// Ein steuerbarer Fake-Recognizer für die Tests (die echte Web Speech API gibt es in jsdom nicht).
class FakeRecognition implements SpeechRecognitionLike {
  lang = ''; continuous = false; interimResults = false
  started = false; stopped = false
  onresult: ((e: SpeechResultEventLike) => void) | null = null
  onerror: ((e: { error?: string }) => void) | null = null
  onend: (() => void) | null = null
  start() { this.started = true }
  stop() { this.stopped = true; this.onend?.() }
  // Testhelfer: ein Endergebnis einspeisen.
  emitFinal(transcript: string) {
    this.onresult?.({ resultIndex: 0, results: [Object.assign([{ transcript }], { isFinal: true })] })
  }
}

const factoryOf = (rec: FakeRecognition): RecognitionFactory => () => rec

afterEach(() => vi.restoreAllMocks())

describe('appendTranscript', () => {
  it('hängt mit genau einem Leerzeichen an, leer bleibt leer', () => {
    expect(appendTranscript('', 'Brenner rußt')).toBe('Brenner rußt')
    expect(appendTranscript('Brenner rußt', 'stark')).toBe('Brenner rußt stark')
    expect(appendTranscript('Brenner rußt ', 'stark')).toBe('Brenner rußt stark')   // kein Doppel-Space
    expect(appendTranscript('Text', '   ')).toBe('Text')                            // leeres Diktat ignoriert
  })
})

describe('isSpeechSupported', () => {
  it('false ohne API, true mit Factory', () => {
    expect(isSpeechSupported(null)).toBe(false)
    expect(isSpeechSupported(factoryOf(new FakeRecognition()))).toBe(true)
  })
})

describe('createDictation', () => {
  it('null, wenn die API fehlt', () => {
    expect(createDictation({ onText: () => {}, factory: null })).toBeNull()
  })

  it('konfiguriert de-DE, meldet Zustand, übergibt Endergebnisse, stoppt sauber', () => {
    const rec = new FakeRecognition()
    const texts: string[] = []
    const states: boolean[] = []
    const d = createDictation({
      onText: (t) => texts.push(t),
      onListeningChange: (l) => states.push(l),
      factory: factoryOf(rec),
    })!
    expect(d).not.toBeNull()
    expect(rec.lang).toBe('de-DE')
    expect(rec.continuous).toBe(true)

    d.start()
    expect(rec.started).toBe(true)
    expect(states).toEqual([true])

    rec.emitFinal('Wärmetauscher undicht')
    expect(texts).toEqual(['Wärmetauscher undicht'])

    d.stop()
    expect(rec.stopped).toBe(true)
    expect(states).toEqual([true, false])   // onend meldet Ende
  })

  it('meldet Fehler und beendet den Zustand', () => {
    const rec = new FakeRecognition()
    let err: string | null = null
    const states: boolean[] = []
    createDictation({
      onText: () => {}, onError: (c) => (err = c), onListeningChange: (l) => states.push(l),
      factory: factoryOf(rec),
    })
    rec.onerror?.({ error: 'not-allowed' })
    expect(err).toBe('not-allowed')
    expect(states).toEqual([false])
  })
})
