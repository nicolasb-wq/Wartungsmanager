# ADR-0054: Sprache → Text beim Protokollieren (Etappe ⑥)

Status: akzeptiert (2026-07-22, Nutzerwahl aus der Vision „Browser-Spracherkennung").
Bezug: `frontend/src/lib/speech.ts`, `frontend/src/components/DiktierButton.tsx`,
`frontend/src/pages/Protokoll.tsx` (Mangelbeschreibung + Bemerkung). Rein Frontend —
kein Backend, kein Schema. Schließt die große Vision (① … ⑥) ab.

## Kontext
Der Techniker soll vor Ort die Beschreibung **ins Mikrofon sprechen** statt zu tippen, und
der Text landet im Feld. Gewünscht (Nutzerwahl): **Browser-Spracherkennung** — kostenlos,
keine Fremd-API, kein Server-Roundtrip für Audio.

## Entscheidung
Die **Web Speech API** (`SpeechRecognition` / `webkitSpeechRecognition`) hinter einem
schmalen, testbaren Vertrag (`lib/speech.ts`):
- `speechRecognitionFactory()` / `isSpeechSupported()` — Feature-Erkennung. Fehlt die API,
  wird der Knopf **gar nicht angezeigt** (der Techniker tippt wie gewohnt weiter).
- `createDictation({ onText, onError, onListeningChange, factory? })` — kapselt die
  untypisierte Browser-API: `lang = 'de-DE'`, `continuous`, `interimResults=false`; fügt die
  **Endergebnisse** zusammen und meldet sie via `onText`; meldet Start/Stopp + Fehler. Die
  `factory`-Einspeisung macht die Logik **ohne echte Browser-API unit-testbar**.
- `appendTranscript(current, chunk)` — rein: hängt mit genau einem Trennzeichen an (kein
  Doppel-Space, leeres Diktat ignoriert).
- `DiktierButton` — Mikrofon-Knopf (Toggle Aufnahme/Stopp), zeigt Fehlertexte
  (Mikrofon abgelehnt / nichts verstanden / kein Mikrofon).

Eingebaut an den zwei Freitext-Feldern des Protokolls: **Mangelbeschreibung** (kontrolliert,
`setDescription(appendTranscript(…))`) und **Bemerkung** (Textarea per Ref, hängt an +
speichert via `onNote`).

## Begründung
- **Browser-nativ = kostenlos + offline-tauglich am Gerät.** Kein Audio verlässt das Gerät
  über einen eigenen Server; keine Transkriptions-Fremdkosten. Genau die Nutzerwahl.
- **Feature-Erkennung mit sauberem Fallback.** Nicht jeder Browser/jede WebView kann die
  API (Firefox z. B. nicht, headless-Builds teils nicht). Statt eines toten Knopfes wird er
  ausgeblendet — die App bleibt überall bedienbar.
- **Dünner, injizierbarer Vertrag statt API im Component.** Die untypisierte, schwer testbare
  Browser-API steckt an EINER Stelle; die Logik (Zusammenfügen, Zustandswechsel, Fehler) ist
  mit einem Fake-Recognizer vollständig unit-getestet.

## Konsequenzen / Grenzen (ehrlich)
- **Verfügbarkeit browserabhängig.** Chrome/Edge/Chromium-WebView (Android) können es;
  Firefox nicht; iOS-Safari eingeschränkt. Wo es fehlt, ist der Knopf weg (kein Bruch).
- **Chrome nutzt für die Erkennung einen Google-Dienst** (die Audiodaten gehen dort durch) —
  das ist Verhalten der Plattform, nicht unserer App; wer das nicht will, tippt einfach.
  (Ich bin kein Anwalt — für den Produktivbetrieb mit Kundendaten diesen Punkt datenschutz-
  rechtlich prüfen; die Beschreibung enthält i. d. R. keine Personendaten, aber bewusst nennen.)
- **Kein Server-seitiges Speech-to-Text** — bewusst, um die frei/offline-Wahl zu treffen.

## Test-Nachweis
- Vitest (`lib/__tests__/speech.test.ts`, 5): `appendTranscript` (Trennzeichen/leer),
  `isSpeechSupported` (mit/ohne Factory), `createDictation` (de-DE, Zustand, Endergebnis,
  sauberes Stoppen, Fehlerpfad) — via Fake-Recognizer, ohne echte Browser-API. → 169 Vitest.
- Playwright-Smoke: im Chromium (API vorhanden) erscheint „🎤 Diktieren" im Mangel-Dialog;
  fehlt die API, bleibt er aus (Graceful-Hide, im Code + Test abgesichert). tsc+Build grün.
