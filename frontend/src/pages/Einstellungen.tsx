// C3 (AP 5.3): Einstellungen — vorerst das Kalender-Abo (ICS-Feed pro Nutzer).
// Zeigt die persönliche Feed-URL zum Abonnieren in Google/Outlook/Apple Kalender,
// mit Kopieren und Rotieren (macht alte URLs ungültig). Weitere Bereiche (z. B.
// Benutzerverwaltung) kommen hier dazu.
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { useState } from 'react'
import { feedApi, usersApi } from '../api'
import { useAuth } from '../auth/AuthContext'
import { ApiError } from '../api/http/client'
import type { UserRole } from '../api/types'

const ROLLEN: { value: UserRole; label: string }[] = [
  { value: 'admin', label: 'Administrator' },
  { value: 'office', label: 'Büro' },
  { value: 'technician', label: 'Techniker' },
]

export default function Einstellungen() {
  const { isAdmin } = useAuth()
  return (
    <section className="mx-auto max-w-2xl">
      <h1 className="text-xl font-semibold">Einstellungen</h1>
      <KalenderAbo />
      {isAdmin && <Benutzerverwaltung />}
    </section>
  )
}

function Benutzerverwaltung() {
  const { me } = useAuth()
  const qc = useQueryClient()
  const { data: users, isPending } = useQuery({ queryKey: ['users'], queryFn: usersApi.list })
  const [anlegen, setAnlegen] = useState(false)
  const invalidate = () => {
    qc.invalidateQueries({ queryKey: ['users'] })
    qc.invalidateQueries({ queryKey: ['technicians'] })   // Techniker-Dropdowns aktualisieren
  }

  const update = useMutation({
    mutationFn: (p: { id: string; displayName: string; role: UserRole; isActive: boolean }) =>
      usersApi.update(p.id, { displayName: p.displayName, role: p.role, isActive: p.isActive }),
    onSuccess: invalidate,
  })

  return (
    <div className="mt-6 rounded-lg border border-(--color-line) bg-(--color-surface-raised) p-4">
      <div className="flex items-center justify-between gap-3">
        <h2 className="font-semibold">Benutzer</h2>
        <button onClick={() => setAnlegen(true)}
          className="rounded bg-(--color-accent) px-3 py-1.5 text-sm font-medium text-(--color-accent-ink)">
          Benutzer anlegen
        </button>
      </div>
      <p className="mt-1 text-sm text-(--color-ink-muted)">
        Techniker erscheinen zur Zuweisung in „Aufgaben" und „Heute". Deaktivierte
        Benutzer können sich nicht mehr anmelden.
      </p>

      {anlegen && <BenutzerAnlegen onClose={() => setAnlegen(false)} onSaved={() => { invalidate(); setAnlegen(false) }} />}

      <div className="mt-3 overflow-x-auto rounded border border-(--color-line)">
        <table className="w-full text-sm">
          <thead>
            <tr className="border-b border-(--color-line) text-left text-(--color-ink-muted)">
              <th className="p-2 font-medium">Name / E-Mail</th>
              <th className="p-2 font-medium">Rolle</th>
              <th className="p-2 font-medium">Aktiv</th>
            </tr>
          </thead>
          <tbody>
            {isPending && <tr><td className="p-2 text-(--color-ink-muted)" colSpan={3}>Lädt …</td></tr>}
            {users?.map((u) => {
              const self = u.id === me?.id
              return (
                <tr key={u.id} className="border-b border-(--color-line) last:border-0">
                  <td className="p-2">
                    <span className="font-medium">{u.displayName}</span>
                    {self && <span className="ml-1 text-xs text-(--color-ink-muted)">(du)</span>}
                    <span className="block text-xs text-(--color-ink-muted)">{u.email}</span>
                  </td>
                  <td className="p-2">
                    <select
                      value={u.role} disabled={self || update.isPending}
                      onChange={(e) => update.mutate({
                        id: u.id, displayName: u.displayName,
                        role: e.target.value as UserRole, isActive: u.isActive,
                      })}
                      className="rounded border border-(--color-line) bg-(--color-surface) px-2 py-1 text-sm disabled:opacity-60">
                      {ROLLEN.map((r) => <option key={r.value} value={r.value}>{r.label}</option>)}
                    </select>
                  </td>
                  <td className="p-2">
                    <input
                      type="checkbox" checked={u.isActive} disabled={self || update.isPending}
                      aria-label={`${u.displayName} aktiv`}
                      onChange={(e) => update.mutate({
                        id: u.id, displayName: u.displayName, role: u.role, isActive: e.target.checked,
                      })} />
                  </td>
                </tr>
              )
            })}
          </tbody>
        </table>
      </div>
      {update.isError && (
        <p role="alert" className="mt-2 text-sm text-(--color-overdue)">
          {update.error instanceof ApiError ? update.error.message : 'Änderung fehlgeschlagen.'}
        </p>
      )}
    </div>
  )
}

function BenutzerAnlegen(props: { onClose: () => void; onSaved: () => void }) {
  const [email, setEmail] = useState('')
  const [displayName, setDisplayName] = useState('')
  const [role, setRole] = useState<UserRole>('technician')
  const [password, setPassword] = useState('')
  const [fehler, setFehler] = useState<string | null>(null)

  const create = useMutation({
    mutationFn: () => usersApi.create({ email: email.trim(), displayName: displayName.trim(), role, password }),
    onSuccess: props.onSaved,
    onError: (e) => setFehler(e instanceof ApiError ? e.message : 'Anlegen fehlgeschlagen.'),
  })
  const feld = 'mt-1 w-full rounded border border-(--color-line) bg-(--color-surface) px-3 py-2 text-sm'
  const label = 'mt-2 block text-sm text-(--color-ink-muted)'
  const bereit = displayName.trim() !== '' && email.trim() !== '' && password.length >= 10

  return (
    <div className="mt-3 rounded border border-(--color-accent) p-3">
      <p className="text-sm font-medium">Benutzer anlegen</p>
      <label className={label}>Name *
        <input className={feld} value={displayName} autoFocus onChange={(e) => setDisplayName(e.target.value)} />
      </label>
      <div className="grid grid-cols-2 gap-2">
        <label className={label}>E-Mail *
          <input className={feld} type="email" value={email} onChange={(e) => setEmail(e.target.value)} />
        </label>
        <label className={label}>Rolle
          <select className={feld} value={role} onChange={(e) => setRole(e.target.value as UserRole)}>
            {ROLLEN.map((r) => <option key={r.value} value={r.value}>{r.label}</option>)}
          </select>
        </label>
      </div>
      <label className={label}>Passwort * (mind. 10 Zeichen)
        <input className={feld} type="password" value={password}
          autoComplete="new-password" onChange={(e) => setPassword(e.target.value)} />
      </label>
      {fehler && <p role="alert" className="mt-2 text-sm text-(--color-overdue)">{fehler}</p>}
      <div className="mt-3 flex justify-end gap-2">
        <button onClick={props.onClose} className="rounded border border-(--color-line) px-3 py-2 text-sm">Abbrechen</button>
        <button disabled={!bereit || create.isPending} onClick={() => { setFehler(null); create.mutate() }}
          className="rounded bg-(--color-accent) px-3 py-2 text-sm font-medium text-(--color-accent-ink) disabled:opacity-40">
          Anlegen
        </button>
      </div>
    </div>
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
