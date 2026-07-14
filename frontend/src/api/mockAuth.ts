// C5: Auth-Mock für den Demo-/Mock-Modus (VITE_API_MODE≠real).
// Das echte Register/Login/Refresh steckt im Backend (B5); hier geht es nur
// darum, dass die App-Shell im Demo-Betrieb ohne laufendes Backend bedienbar
// bleibt. Bewusst zustandslos-simpel: eine In-Memory-Sitzung, die beim Laden
// als angemeldet gilt (die Shell war schon immer „offen"). Abmelden zeigt die
// Anmeldeseite, jede Eingabe meldet wieder an — so ist die Auth-UI auch im
// Mock-Modus sichtbar, ohne den Demo-Fluss zu bremsen.
import type { AuthApi, AuthSession } from './types'

const DEMO: AuthSession = { token: 'mock-session' }

export function createMockAuth(): AuthApi {
  let session: AuthSession | null = DEMO
  return {
    async register(_orgName, _email, _password) { session = DEMO; return session },
    async login(_email, _password) { session = DEMO; return session },
    async restore() { return session },
    async logout() { session = null },
  }
}
