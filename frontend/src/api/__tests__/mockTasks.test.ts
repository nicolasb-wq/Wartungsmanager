import { describe, expect, it } from 'vitest'
import { createMockTasks } from '../mockTasks'
import type { MaintenanceTask } from '../types'

const mk = (status: MaintenanceTask['status'],
  slot: { tech: string; start: string; end: string } | null = null): MaintenanceTask => ({
  id: crypto.randomUUID(), assetLabel: 'Gastherme', customerName: 'K', postalCode: '20095',
  city: 'HH', status, dueFrom: '2026-07-01', dueUntil: '2026-07-31',
  technicianId: slot?.tech ?? null,
  scheduledStart: slot?.start ?? null, scheduledEnd: slot?.end ?? null,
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

describe('Task-Mock: bulkSchedule spiegelt BulkScheduler', () => {
  const S = '2026-07-20T08:00:00Z', E = '2026-07-20T09:00:00Z'

  it('terminiert eine fällige Aufgabe und setzt Slot + scheduled', async () => {
    const t = mk('due')
    const api = createMockTasks([t])
    const r = await api.bulkSchedule([{ taskId: t.id, technicianId: 't-meyer', start: S, end: E }])
    expect(r[0]).toMatchObject({ success: true, error: null })
    expect((await api.list())[0]).toMatchObject({
      status: 'scheduled', technicianId: 't-meyer', scheduledStart: S, scheduledEnd: E })
  })

  it('Anschlusstermine [8-9),[9-10) beim selben Techniker kollidieren NICHT', async () => {
    const a = mk('due'), b = mk('due')
    const api = createMockTasks([a, b])
    const r = await api.bulkSchedule([
      { taskId: a.id, technicianId: 't-meyer', start: '2026-07-20T08:00:00Z', end: '2026-07-20T09:00:00Z' },
      { taskId: b.id, technicianId: 't-meyer', start: '2026-07-20T09:00:00Z', end: '2026-07-20T10:00:00Z' },
    ])
    expect(r.every((i) => i.success)).toBe(true)
  })

  it('überlappender Slot beim selben Techniker blockiert hart mit Konfliktdetail', async () => {
    const belegt = mk('scheduled', { tech: 't-meyer', start: S, end: E })
    const neu = mk('due')
    const api = createMockTasks([belegt, neu])
    const r = await api.bulkSchedule([
      { taskId: neu.id, technicianId: 't-meyer', start: '2026-07-20T08:30:00Z', end: '2026-07-20T09:30:00Z' },
    ])
    expect(r[0].success).toBe(false)
    expect(r[0].conflicts[0].existingTaskId).toBe(belegt.id)
    // Physisches DB-Netz (Migration 017): kein Override — die Aufgabe bleibt unbelegt.
    expect((await api.list()).find((x) => x.id === neu.id)?.scheduledStart).toBeNull()
  })

  it('anderer Techniker im selben Slot ist KEIN Konflikt', async () => {
    const belegt = mk('scheduled', { tech: 't-meyer', start: S, end: E })
    const neu = mk('due')
    const api = createMockTasks([belegt, neu])
    const r = await api.bulkSchedule([
      { taskId: neu.id, technicianId: 't-yildiz', start: S, end: E },
    ])
    expect(r[0].success).toBe(true)
  })

  it('erledigte Aufgabe ist nicht terminierbar (Teilfehler)', async () => {
    const fertig = mk('completed')
    const api = createMockTasks([fertig])
    const r = await api.bulkSchedule([{ taskId: fertig.id, technicianId: 't-meyer', start: S, end: E }])
    expect(r[0].success).toBe(false)
    expect(r[0].error).toContain('Erledigt')
  })

  it('Ende ≤ Beginn und Duplikat im Batch sind Teilfehler', async () => {
    const t = mk('due')
    const api = createMockTasks([t])
    const r = await api.bulkSchedule([
      { taskId: t.id, technicianId: 't-meyer', start: E, end: S },           // Ende vor Beginn
      { taskId: t.id, technicianId: 't-meyer', start: S, end: E },           // Duplikat
    ])
    expect(r[0].success).toBe(false)
    expect(r[1].error).toContain('doppelt')
  })
})

describe('Task-Mock: reschedule (Umterminieren per Klick, ADR-0026)', () => {
  const S = '2026-07-20T08:00:00Z', E = '2026-07-20T09:00:00Z'
  const N = '2026-07-20T10:00:00Z', NE = '2026-07-20T11:00:00Z'

  it('terminiert per reschedule auch eine FÄLLIGE Aufgabe (Erst-Terminierung, ADR-0037)', async () => {
    const t = mk('due')
    const api = createMockTasks([t])
    const r = await api.reschedule({ taskId: t.id, technicianId: 't-meyer', start: N, end: NE })
    expect(r).toMatchObject({ taskId: t.id, success: true, error: null })
    expect((await api.list())[0]).toMatchObject({
      status: 'scheduled', technicianId: 't-meyer', scheduledStart: N, scheduledEnd: NE })
  })

  it('verschiebt eine terminierte Aufgabe auf neuen Slot und wechselt den Techniker', async () => {
    const t = mk('scheduled', { tech: 't-meyer', start: S, end: E })
    const api = createMockTasks([t])
    const r = await api.reschedule({ taskId: t.id, technicianId: 't-yildiz', start: N, end: NE })
    expect(r).toMatchObject({ taskId: t.id, success: true, error: null })
    expect((await api.list())[0]).toMatchObject({
      status: 'scheduled', technicianId: 't-yildiz', scheduledStart: N, scheduledEnd: NE })
  })

  it('Umtermin auf belegten Techniker-Slot blockiert hart, alter Slot bleibt', async () => {
    const belegt = mk('scheduled', { tech: 't-meyer', start: S, end: E })
    const bewegt = mk('scheduled', { tech: 't-meyer', start: N, end: NE })
    const api = createMockTasks([belegt, bewegt])
    // bewegt auf 08:30–09:30 bei t-meyer ⇒ kollidiert mit belegt (08:00–09:00).
    const r = await api.reschedule({
      taskId: bewegt.id, technicianId: 't-meyer',
      start: '2026-07-20T08:30:00Z', end: '2026-07-20T09:30:00Z' })
    expect(r.success).toBe(false)
    expect(r.conflicts[0].existingTaskId).toBe(belegt.id)
    // Alter Slot (10:00) bleibt — der fehlgeschlagene Umtermin ändert nichts.
    expect((await api.list()).find((x) => x.id === bewegt.id)?.scheduledStart).toBe(N)
  })
})
