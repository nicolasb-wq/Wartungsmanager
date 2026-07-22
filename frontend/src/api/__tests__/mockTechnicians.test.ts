import { describe, expect, it } from 'vitest'
import { createMockTechnicians } from '../mockTechnicians'

describe('mockTechnicians (④a Demo-Parität)', () => {
  it('liefert Techniker mit Auslastung, Kunden und Terminen', async () => {
    const list = await createMockTechnicians().overview()
    expect(list.length).toBeGreaterThan(0)
    for (const t of list) {
      expect(t.name).toBeTruthy()
      // Zähler sind konsistent (nicht negativ), Termine tragen Pflichtfelder.
      expect(t.upcomingCount).toBeGreaterThanOrEqual(0)
      expect(t.openCount).toBeGreaterThanOrEqual(t.customers.length === 0 ? 0 : 0)
      for (const a of [...t.upcoming, ...t.recentPast]) {
        expect(a.customerName).toBeTruthy()
        expect(() => new Date(a.start).toISOString()).not.toThrow()
      }
    }
    // Der erste Techniker ist stärker ausgelastet als der zweite (für die Balken-Demo).
    expect(list[0].upcomingCount).toBeGreaterThanOrEqual(list[1].upcomingCount)
  })

  it('④b Nachrichten: beide Richtungen, Lese-Quittung + ungelesen-Zähler', async () => {
    const api = createMockTechnicians()

    const unread1 = () => (async () => (await api.overview()).find((t) => t.id === 'tech-1')!.unreadCount)()

    // Startzustand: Büro→Techniker (ungelesen beim Techniker) + Techniker→Büro (ungelesen beim Büro).
    expect(await api.myUnreadCount()).toBe(1)
    expect(await unread1()).toBe(1)

    // Techniker liest (quittiert die Büro-Nachricht) und antwortet.
    const myThread = await api.myThread()
    expect(myThread.length).toBe(2)
    expect(await api.myUnreadCount()).toBe(0)
    const reply = await api.reply('Erledigt')
    expect(reply.fromTechnician).toBe(true)

    // Büro hat jetzt 2 ungelesene VOM Techniker (Start-Antwort + neue); thread() quittiert alle.
    expect(await unread1()).toBe(2)
    const officeThread = await api.thread('tech-1')
    expect(officeThread.length).toBe(3)
    expect(await unread1()).toBe(0)

    // Büro sendet mit Termin-Bezug.
    const withTask = await api.send('tech-1', 'Ersatzteil mitnehmen', 't-Familie Meier-1')
    expect(withTask.fromTechnician).toBe(false)
    expect(withTask.relatedTaskId).toBe('t-Familie Meier-1')
  })
})
