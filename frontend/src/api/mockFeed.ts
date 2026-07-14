// C3: Feed-Mock (Demo-/Mock-Modus). Erzeugt eine plausible ICS-Abo-URL mit
// Pseudo-Token; Rotieren liefert eine neue URL (alte „ungültig"). Der echte
// HMAC-Token + Widerruf steckt im Backend (§8) und wird im Real-Modus gefahren.
import type { FeedApi } from './types'

export function createMockFeed(): FeedApi {
  const origin = typeof window !== 'undefined' ? window.location.origin : 'http://localhost'
  let version = 1
  const make = () =>
    `${origin}/feed/demo-${version}-${Math.random().toString(36).slice(2, 10)}.ics`
  let current = make()
  return {
    async getUrl() { return current },
    async rotate() { version++; current = make(); return current },
  }
}
