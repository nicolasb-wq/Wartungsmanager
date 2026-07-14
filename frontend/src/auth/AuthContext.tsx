// C5 (AP 2.1): Auth-Zustand der App. Der Access-Token lebt NUR im RAM (im
// HTTP-Client, via setAuthToken) — der Refresh-Token im HttpOnly-Cookie. Beim
// Laden wird EINMAL still refresht (restore): besteht eine Sitzung, springt die
// App direkt in die Shell; sonst erscheint die Anmeldeseite. Ein Timer erneuert
// den kurzlebigen Access-Token (15 min) rechtzeitig, damit lange Sitzungen nicht
// mitten in der Arbeit 401 laufen.
import {
  createContext, useCallback, useContext, useEffect, useRef, useState,
  type ReactNode,
} from 'react'
import { authApi } from '../api'

interface AuthState {
  status: 'loading' | 'anonymous' | 'authenticated'
  register(orgName: string, email: string, password: string): Promise<void>
  login(email: string, password: string): Promise<void>
  logout(): Promise<void>
}

const AuthContext = createContext<AuthState | null>(null)

// Access-Token lebt 15 min (TokenService); früh genug erneuern, mit Puffer.
const REFRESH_INTERVAL_MS = 12 * 60 * 1000

export function AuthProvider({ children }: { children: ReactNode }) {
  const [status, setStatus] = useState<AuthState['status']>('loading')
  const timer = useRef<ReturnType<typeof setInterval> | null>(null)

  const stopTimer = useCallback(() => {
    if (timer.current) { clearInterval(timer.current); timer.current = null }
  }, [])
  const startTimer = useCallback(() => {
    stopTimer()
    timer.current = setInterval(() => { void authApi.restore() }, REFRESH_INTERVAL_MS)
  }, [stopTimer])

  // Stiller Wiedereinstieg beim ersten Laden.
  useEffect(() => {
    let cancelled = false
    void authApi.restore().then((session) => {
      if (cancelled) return
      if (session) { setStatus('authenticated'); startTimer() }
      else setStatus('anonymous')
    })
    return () => { cancelled = true; stopTimer() }
  }, [startTimer, stopTimer])

  const register = useCallback(async (orgName: string, email: string, password: string) => {
    await authApi.register(orgName, email, password)
    setStatus('authenticated'); startTimer()
  }, [startTimer])

  const login = useCallback(async (email: string, password: string) => {
    await authApi.login(email, password)
    setStatus('authenticated'); startTimer()
  }, [startTimer])

  const logout = useCallback(async () => {
    stopTimer()
    await authApi.logout()
    setStatus('anonymous')
  }, [stopTimer])

  return (
    <AuthContext.Provider value={{ status, register, login, logout }}>
      {children}
    </AuthContext.Provider>
  )
}

export function useAuth(): AuthState {
  const ctx = useContext(AuthContext)
  if (!ctx) throw new Error('useAuth muss innerhalb von <AuthProvider> stehen.')
  return ctx
}
