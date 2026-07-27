import { describe, expect, it } from 'vitest'
import { MemoryStore, clearAllOfflineData } from './idb'

// Tenant-Isolation (Totalprüfung v4, Frontend-Audit KRITISCH): beim Identitätswechsel
// müssen ALLE Offline-Daten der Vorsitzung verschwinden (Read-Caches, Entwürfe,
// Fotos, Outboxen) — nur der extern verwaltete 'session'-Store (Token DIESER
// Anmeldung) bleibt. Sonst läse der nächste Nutzer am selben Gerät die Kunden-/
// Aufgabenliste + Rolle der Vorsitzung, oder deren Outbox flushte unter seiner Sitzung.
describe('clearAllOfflineData', () => {
  async function seed(store: MemoryStore) {
    await store.set('reads', 'me', { role: 'admin', orgName: 'Betrieb A' })
    await store.set('reads', 'tasks', [{ id: 't1' }])
    await store.set('assets', 'obj:1', [{ id: 'a1' }])
    await store.set('protocols', 'p1', { draft: true })
    await store.set('photos', 'ph1', { blob: 'x' })
    await store.set('outbox', 'o1', { op: 'complete' })
    await store.set('assetOutbox', 'ao1', { op: 'create' })
    await store.set('taskOutbox', 'to1', { op: 'reschedule' })
    await store.set('session', 'wm.session.web', { access: 'new-user-token' })
  }

  it('verwirft alle Vorsitzungs-Stores, behält aber die aktuelle Session', async () => {
    const store = new MemoryStore()
    await seed(store)

    await clearAllOfflineData({ store, keep: ['session'] })

    for (const s of ['reads', 'assets', 'protocols', 'photos', 'outbox', 'assetOutbox', 'taskOutbox']) {
      expect(await store.all(s), `${s} muss leer sein`).toEqual([])
    }
    // Der Token DIESER Anmeldung darf nicht mitgelöscht werden.
    expect(await store.get('session', 'wm.session.web')).toEqual({ access: 'new-user-token' })
  })

  it('leert ohne keep wirklich alles (voller Wipe)', async () => {
    const store = new MemoryStore()
    await seed(store)

    await clearAllOfflineData({ store })

    expect(await store.all('session')).toEqual([])
    expect(await store.all('reads')).toEqual([])
  })
})
