// @vitest-environment jsdom
// ZWEITPRÜFUNG Etappe 6 (Z-29) — Der Offline-Start darf nicht daran scheitern, WARUM der
// Checklisten-Abruf gescheitert ist. Er darf nur daran scheitern, dass keine Vorlage im
// Cache liegt.
//
// Vorher stand in `starten()` ein leeres `catch {}`. `getCachedChecklist` zieht den Cache
// ausschließlich bei ApiError(0); jeder andere Fehler wurde dort wortlos verschluckt, die
// Vorlage blieb leer, und der Monteur bekam „diese Aufgabe wurde offline noch nie geöffnet"
// zu lesen — auch wenn die Vorlage im Cache lag. Im Feld heißt das: er kann die Wartung
// nicht anfangen, obwohl alles Nötige auf dem Gerät ist.
import { describe, expect, it, vi, beforeEach } from 'vitest'
import { act } from 'react'
import { createRoot } from 'react-dom/client'
import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { MemoryRouter } from 'react-router-dom'
import { OfflineChecklistMissingError } from '../../lib/offlineProtocol'
import type { ChecklistItemTemplate, MaintenanceTask } from '../../api/types'

// React verlangt diese Marke, sonst warnt act() bei jedem Aufruf.
;(globalThis as unknown as { IS_REACT_ACT_ENVIRONMENT: boolean }).IS_REACT_ACT_ENVIRONMENT = true

const HEUTE_ISO = new Date(new Date().setHours(9, 0, 0, 0)).toISOString()
const AUFGABE = {
  id: 'task-1', assetId: 'a-1', assetLabel: 'Therme', propertyLabel: 'Objekt',
  customerName: 'Kunde', technicianId: 'tech-1', status: 'scheduled',
  scheduledStart: HEUTE_ISO, scheduledEnd: HEUTE_ISO, dueOn: null, priority: 'normal',
} as unknown as MaintenanceTask

const VORLAGE: ChecklistItemTemplate[] = [
  { position: 1, label: 'Sichtprüfung', itemType: 'check', unit: null },
  { position: 2, label: 'Abgaswert', itemType: 'measurement', unit: 'ppm' },
]

const getCachedChecklist = vi.fn()
const gecachteCheckliste = vi.fn()
const startOrResume = vi.fn()

vi.mock('../../api/offline', () => ({
  getCachedChecklist: (...a: unknown[]) => getCachedChecklist(...a),
  gecachteCheckliste: (...a: unknown[]) => gecachteCheckliste(...a),
  offlineProtocols: { startOrResume: (...a: unknown[]) => startOrResume(...a) },
}))
vi.mock('../../api/offlineReads', () => ({
  cachedTaskList: () => Promise.resolve([AUFGABE]),
  cachedTechnicians: () => Promise.resolve([{ id: 'tech-1', name: 'Monteur' }]),
  useOnline: () => false,   // im Funkloch — genau der Fall aus dem E2E
}))
vi.mock('../../auth/AuthContext', () => ({
  useAuth: () => ({ me: { id: 'tech-1', displayName: 'Monteur', role: 'technician' } }),
}))

const { default: Heute } = await import('../Heute')

async function render() {
  const qc = new QueryClient({ defaultOptions: { queries: { retry: false } } })
  const container = document.createElement('div')
  document.body.appendChild(container)
  const root = createRoot(container)
  await act(async () => {
    root.render(
      <QueryClientProvider client={qc}>
        <MemoryRouter><Heute /></MemoryRouter>
      </QueryClientProvider>,
    )
  })
  return { container, cleanup: async () => { await act(async () => { root.unmount() }); container.remove() } }
}

// WICHTIG: eine Runde MAKRO-Task (setTimeout 0) durchlaufen lassen, nicht nur Mikrotasks
// (Promise.resolve()). React Query löst seine Queries über die Makrotask-/Timer-Schleife auf;
// ein reiner Mikrotask-Flush ließ 'Therme' unter CI-Last gelegentlich noch nicht gerendert sein
// (flaky, Z-29). Ein Timer-Tick pro Iteration flusht beides und macht das Warten deterministisch.
async function tick() {
  await act(async () => { await new Promise((r) => setTimeout(r, 0)) })
}

async function warteAuf(container: HTMLElement, text: string, tries = 60) {
  for (let i = 0; i < tries; i++) {
    if (container.textContent?.includes(text)) return true
    await tick()
  }
  return false
}

async function klickeStart(container: HTMLElement) {
  const knopf = [...container.querySelectorAll('button')]
    .find((b) => (b.textContent ?? '').includes('starten'))
  expect(knopf, 'Start-Knopf muss sichtbar sein').toBeTruthy()
  await act(async () => { knopf!.click() })
  for (let i = 0; i < 40; i++) await tick()
}

describe('Heute — Offline-Start und der Checklisten-Cache', () => {
  beforeEach(() => {
    getCachedChecklist.mockReset(); gecachteCheckliste.mockReset(); startOrResume.mockReset()
    vi.spyOn(console, 'warn').mockImplementation(() => {})
    startOrResume.mockImplementation((_id: string, checklist: ChecklistItemTemplate[]) =>
      checklist.length === 0
        ? Promise.reject(new OfflineChecklistMissingError())
        : Promise.resolve({ id: 'p-1' }))
  })

  it('scheitert der Abruf mit einem NICHT-Netzfehler, wird trotzdem die gecachte Vorlage genommen', async () => {
    // Genau die Lage aus dem roten E2E-Lauf: Vorlage liegt im Cache (dort: 12 Positionen),
    // der Abrufweg liefert sie aber nicht.
    getCachedChecklist.mockRejectedValue(new Error('InvalidStateError: Verbindung ist geschlossen'))
    gecachteCheckliste.mockResolvedValue(VORLAGE)

    const { container, cleanup } = await render()
    expect(await warteAuf(container, 'Therme')).toBe(true)
    await klickeStart(container)

    expect(gecachteCheckliste).toHaveBeenCalledWith('task-1')
    expect(startOrResume).toHaveBeenCalledWith('task-1', VORLAGE)
    expect(container.textContent).not.toContain('noch nie geöffnet')
    await cleanup()
  })

  it('ohne Vorlage im Cache bleibt die ehrliche Meldung stehen', async () => {
    getCachedChecklist.mockRejectedValue(new Error('InvalidStateError'))
    gecachteCheckliste.mockResolvedValue([])   // wirklich nichts da

    const { container, cleanup } = await render()
    expect(await warteAuf(container, 'Therme')).toBe(true)
    await klickeStart(container)

    expect(startOrResume).toHaveBeenCalledWith('task-1', [])
    expect(await warteAuf(container, 'noch nie geöffnet')).toBe(true)
    await cleanup()
  })
})
