// C5 (AP 2.1): Anmeldung & Registrierung. Ein Screen, zwei Modi — der Betrieb
// registriert sich (Betriebsname + E-Mail + Passwort) oder meldet sich an. Der
// Access-Token landet im RAM, der Refresh-Token im HttpOnly-Cookie (AuthContext).
// Fehler kommen als RFC-7807 aus dem Backend und werden deutsch angezeigt.
import { useState } from 'react'
import { useAuth } from '../auth/AuthContext'
import { ApiError } from '../api/http/client'

type Modus = 'login' | 'register'

export default function Anmelden() {
  const { login, register } = useAuth()
  const [modus, setModus] = useState<Modus>('register')
  const [orgName, setOrgName] = useState('')
  const [email, setEmail] = useState('')
  const [password, setPassword] = useState('')
  const [busy, setBusy] = useState(false)
  const [fehler, setFehler] = useState<string | null>(null)

  const feld = 'mt-1 w-full rounded border border-(--color-line) bg-(--color-surface) px-3 py-2 text-sm'
  const label = 'mt-3 block text-sm text-(--color-ink-muted)'

  async function absenden(e: React.FormEvent) {
    e.preventDefault()
    setBusy(true)
    setFehler(null)
    try {
      if (modus === 'register') await register(orgName.trim(), email.trim(), password)
      else await login(email.trim(), password)
    } catch (err) {
      setFehler(err instanceof ApiError
        ? err.message
        : 'Unerwarteter Fehler – bitte erneut versuchen.')
    } finally {
      setBusy(false)
    }
  }

  return (
    <div className="flex min-h-dvh items-center justify-center bg-(--color-surface) p-4">
      <div className="w-full max-w-sm rounded-lg border border-(--color-line) bg-(--color-surface-raised) p-6">
        <div className="mb-6 flex items-center gap-2">
          <span className="plakette text-(--color-accent)">WM</span>
          <span className="text-lg font-semibold">Wartungsmanager</span>
        </div>

        <div className="flex gap-1 rounded-lg bg-(--color-surface) p-1 text-sm">
          {(['register', 'login'] as const).map((m) => (
            <button key={m} type="button" onClick={() => { setModus(m); setFehler(null) }}
              className={`flex-1 rounded px-3 py-1.5 ${modus === m
                ? 'bg-(--color-accent) font-medium text-(--color-accent-ink)'
                : 'text-(--color-ink-muted)'}`}>
              {m === 'register' ? 'Registrieren' : 'Anmelden'}
            </button>
          ))}
        </div>

        <form onSubmit={absenden}>
          {modus === 'register' && (
            <label className={label}>Betrieb
              <input className={feld} value={orgName} autoFocus
                autoComplete="organization" placeholder="z. B. Heizung Petersen GmbH"
                onChange={(e) => setOrgName(e.target.value)} />
            </label>
          )}
          <label className={label}>E-Mail
            <input className={feld} type="email" value={email}
              autoComplete="email" placeholder="name@betrieb.de"
              onChange={(e) => setEmail(e.target.value)} />
          </label>
          <label className={label}>Passwort
            <input className={feld} type="password" value={password}
              autoComplete={modus === 'register' ? 'new-password' : 'current-password'}
              placeholder={modus === 'register' ? 'mindestens 10 Zeichen' : 'Passwort'}
              onChange={(e) => setPassword(e.target.value)} />
          </label>

          {fehler && (
            <p role="alert" className="mt-3 rounded border border-(--color-overdue) bg-(--color-surface) px-3 py-2 text-sm text-(--color-overdue)">
              {fehler}
            </p>
          )}

          <button type="submit" disabled={busy}
            className="mt-5 w-full rounded-lg bg-(--color-accent) py-2.5 text-sm font-semibold text-(--color-accent-ink) disabled:opacity-40">
            {busy ? 'Bitte warten …' : modus === 'register' ? 'Betrieb registrieren' : 'Anmelden'}
          </button>
        </form>

        <p className="mt-4 text-xs text-(--color-ink-muted)">
          {modus === 'register'
            ? 'Mit der Registrierung wird ein neuer Betrieb mit Ihnen als Administrator angelegt.'
            : 'Noch kein Konto? Oben auf „Registrieren" wechseln.'}
        </p>
      </div>
    </div>
  )
}
