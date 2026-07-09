import { describe, expect, it } from 'vitest'
import { createMockTasks } from '../mockTasks'
import type { MaintenanceTask } from '../types'

const mk = (status: MaintenanceTask['status']): MaintenanceTask => ({
  id: crypto.randomUUID(), assetLabel: 'Gastherme', customerName: 'K', postalCode: '20095',
  city: 'HH', status, dueFrom: '2026-07-01', dueUntil: '2026-07-31', technicianId: null,
})

describe('Task-Mock: Teilfehler-Vertrag wie BulkScheduler', () => {
  it('due wird zugewiesen und wechselt zu scheduled', async () => {
    const t = mk('due')
    const api = createMockTasks([t])
    const r = await api.bulkAssign([t.id], 't-meyer')
    expect(r[0].success).toBe(true)
    expect((await api.list())[0]).toMatchObject({ status: 'scheduled', technicianId: 't-meyer' })
  })
  it('completed liefert Teilfehler, Batch läuft weiter', async () => {
    const fertig = mk('completed'); const offen = mk('due')
    const api = createMockTasks([fertig, offen])
    const r = await api.bulkAssign([fertig.id, offen.id], 't-meyer')
    expect(r[0].success).toBe(false)
    expect(r[0].error).toContain('Erledigt')
    expect(r[1].success).toBe(true)
  })
  it('unbekannte ID liefert Teilfehler statt Exception', async () => {
    const api = createMockTasks([])
    const r = await api.bulkAssign(['gibt-es-nicht'], 't-meyer')
    expect(r[0]).toMatchObject({ success: false })
  })
})
