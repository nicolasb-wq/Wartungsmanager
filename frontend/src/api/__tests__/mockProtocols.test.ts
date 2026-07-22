import { describe, expect, it } from 'vitest'
import { createMockProtocols, mockHash } from '../mockProtocols'
import { computeImageTarget, computeProgress, parseMeasurementInput } from '../../lib/protokoll'

const api = () => createMockProtocols(() => ({ assetLabel: 'Gastherme', customerName: 'Petersen' }))

describe('Protokoll-Verträge (AP 7.2/7.3) — spiegeln Backend + DB-Trigger', () => {
  it('Start ist idempotent per Client-UUID: Wiederholung liefert DASSELBE Protokoll', async () => {
    const a = api()
    const clientId = crypto.randomUUID()
    const p1 = await a.start('task-1', clientId)
    await a.patchItem(p1.id, p1.items[0].id, { result: 'ok' })
    const p2 = await a.start('task-1', clientId)   // z. B. Netz-Retry nach Timeout
    expect(p2.id).toBe(p1.id)
    expect(p2.items[0].result).toBe('ok')          // kein frisches Duplikat!
  })

  it('patchItem ist idempotent: doppelter Autosave ändert nichts weiter', async () => {
    const a = api()
    const p = await a.start('t', crypto.randomUUID())
    await a.patchItem(p.id, p.items[3].id, { result: 'ok', measuredValue: '9.2' })
    const zweitesMal = await a.patchItem(p.id, p.items[3].id, { result: 'ok', measuredValue: '9.2' })
    expect(zweitesMal.measuredValue).toBe('9.2')
  })

  it('complete ist LESEND idempotent: zweiter Aufruf gibt identischen Zustand, Hash stabil', async () => {
    const a = api()
    const p = await a.start('t', crypto.randomUUID())
    const first = await a.complete(p.id, { signerName: 'M. P.', customerAbsent: false, signatureDataUrl: 'data:x' })
    const second = await a.complete(p.id, { signerName: 'ANDERS', customerAbsent: true, signatureDataUrl: null })
    expect(second.contentHash).toBe(first.contentHash)
    expect(second.signerName).toBe('M. P.')   // zweiter Aufruf überschreibt NICHTS
  })

  it('Freeze: patchItem nach complete wirft "eingefroren" (wie DB-Trigger 008/009)', async () => {
    const a = api()
    const p = await a.start('t', crypto.randomUUID())
    await a.complete(p.id, { signerName: null, customerAbsent: true, signatureDataUrl: null })
    await expect(a.patchItem(p.id, p.items[0].id, { result: 'ok' }))
      .rejects.toThrow(/eingefroren/)
  })

  it('Kunde nicht anwesend ⇒ Unterschriftsbild wird verworfen (wie im PDF-Renderer)', async () => {
    const a = api()
    const p = await a.start('t', crypto.randomUUID())
    const done = await a.complete(p.id, { signerName: null, customerAbsent: true, signatureDataUrl: 'data:trotzdem' })
    expect(done.signatureDataUrl).toBeNull()
  })

  it('Mangelfotos (025, 1→N): mehrere hochladen, auflisten, ausliefern, löschen', async () => {
    const a = api()
    const p = await a.start('t', crypto.randomUUID())
    const itemId = p.items[2].id
    await a.patchItem(p.id, itemId, {
      result: 'defect', defect: { description: 'Riss', severity: 'high', repairRecommended: true },
    })
    const blob1 = new Blob([new Uint8Array([1, 2, 3])], { type: 'image/jpeg' })
    const blob2 = new Blob([new Uint8Array([4, 5])], { type: 'image/jpeg' })
    const id1 = await a.uploadPhoto(p.id, itemId, blob1)
    const id2 = await a.uploadPhoto(p.id, itemId, blob2)

    expect(await a.listPhotos(p.id, itemId)).toEqual([id1, id2])
    expect(await a.getPhoto(p.id, itemId, id2)).toBe(blob2)
    const got = await a.get(p.id)
    expect(got!.items.find((i) => i.id === itemId)!.defect!.photoIds).toEqual([id1, id2])

    // Ein Foto löschen ⇒ Liste nur noch eins.
    await a.deletePhoto(p.id, itemId, id1)
    expect(await a.listPhotos(p.id, itemId)).toEqual([id2])
    expect(await a.getPhoto(p.id, itemId, id1)).toBeNull()
  })

  it('Mangel am Prüfpunkt erzeugt beim Abschluss eine offene Verkaufschance (AP 7.4)', async () => {
    const a = api()
    const p = await a.start('t', crypto.randomUUID())
    await a.patchItem(p.id, p.items[6].id, {
      result: 'defect',
      defect: { description: 'Vordruck zu niedrig', severity: 'high', repairRecommended: true },
    })
    await a.complete(p.id, { signerName: null, customerAbsent: true, signatureDataUrl: null })
    const defects = await a.listDefects()
    expect(defects).toHaveLength(1)
    expect(defects[0]).toMatchObject({ status: 'open', repairRecommended: true, assetLabel: 'Gastherme' })
    const quoted = await a.setDefectStatus(defects[0].id, 'quoted')
    expect(quoted.status).toBe('quoted')
  })

  it('listDefects priorisiert wie Backend: Schweregrad, dann Reparatur (nicht nur Status)', async () => {
    const a = api()
    // Drei offene Mängel über drei Protokolle erzeugen, absichtlich in „falscher" Reihenfolge:
    const mk = async (sev: 'low' | 'medium' | 'high', repair: boolean, desc: string) => {
      const p = await a.start(crypto.randomUUID(), crypto.randomUUID())
      await a.patchItem(p.id, p.items[6].id, {
        result: 'defect',
        defect: { description: desc, severity: sev, repairRecommended: repair },
      })
      await a.complete(p.id, { signerName: null, customerAbsent: true, signatureDataUrl: null })
    }
    await mk('low', false, 'A-niedrig')
    await mk('high', false, 'B-hoch')
    await mk('high', true, 'C-hoch-reparatur')

    const reihenfolge = (await a.listDefects()).map((d) => d.description)
    // hoch+Reparatur vor hoch vor niedrig — identisch zu DefectService (Backend)
    expect(reihenfolge).toEqual(['C-hoch-reparatur', 'B-hoch', 'A-niedrig'])
  })

  it('listDefects: aktive Chancen (open/quoted) stehen vor erledigten (done/dismissed)', async () => {
    const a = api()
    const mk = async (sev: 'low' | 'high', desc: string) => {
      const p = await a.start(crypto.randomUUID(), crypto.randomUUID())
      await a.patchItem(p.id, p.items[6].id, {
        result: 'defect',
        defect: { description: desc, severity: sev, repairRecommended: false },
      })
      await a.complete(p.id, { signerName: null, customerAbsent: true, signatureDataUrl: null })
      return (await a.listDefects()).find((d) => d.description === desc)!.id
    }
    const niedrigId = await mk('low', 'niedrig-offen')
    await mk('high', 'hoch-offen')
    // niedrigen auf 'done' setzen (raus aus aktiver Pipeline über quoted):
    await a.setDefectStatus(niedrigId, 'dismissed')

    const reihenfolge = (await a.listDefects()).map((d) => d.description)
    expect(reihenfolge[0]).toBe('hoch-offen')          // aktiv, trotz später erzeugt
    expect(reihenfolge[reihenfolge.length - 1]).toBe('niedrig-offen')  // dismissed ans Ende
  })

  it('mockHash ist inhaltsstabil und reihenfolge-unabhängig (Position zählt)', async () => {
    const a = api()
    const p = await a.start('t', crypto.randomUUID())
    const h1 = mockHash(p.items)
    const h2 = mockHash([...p.items].reverse())
    expect(h1).toBe(h2)
    expect(h1).toMatch(/^mock-/)   // ausdrücklich als Mock markiert, NICHT SHA-256
  })
})

describe('Review-Befund: Resume-Flow (Heute → laufendes Protokoll fortsetzen)', () => {
  it('findDraftByTask liefert das laufende Protokoll — Fortsetzen erzeugt KEIN Duplikat', async () => {
    const a = api()
    const p1 = await a.start('task-1', crypto.randomUUID())
    await a.patchItem(p1.id, p1.items[0].id, { result: 'ok' })
    // Techniker verlässt die Seite, kommt über "Heute" zurück:
    const wieder = await a.findDraftByTask('task-1')
    expect(wieder?.id).toBe(p1.id)
    expect(wieder?.items[0].result).toBe('ok')
  })

  it('findDraftByTask ignoriert abgeschlossene Protokolle (Fehlversuch → Neuanlauf)', async () => {
    const a = api()
    const p = await a.start('task-2', crypto.randomUUID())
    await a.complete(p.id, { signerName: null, customerAbsent: true, signatureDataUrl: null })
    expect(await a.findDraftByTask('task-2')).toBeNull()
  })
})

describe('Protokoll-Hilfslogik (AP 7.2)', () => {
  it('Messwert-Eingabe: Komma und Punkt äquivalent, Mehrdeutiges abgelehnt (C#-Parität)', () => {
    expect(parseMeasurementInput('1,8')).toBe('1.8')
    expect(parseMeasurementInput('1.8')).toBe('1.8')
    expect(parseMeasurementInput(' -0,5 ')).toBe('-0.5')
    expect(parseMeasurementInput('1.234,5')).toBeNull()
    expect(parseMeasurementInput('1,2,3')).toBeNull()
    expect(parseMeasurementInput('abc')).toBeNull()
    expect(parseMeasurementInput('')).toBeNull()
  })

  it('Fortschritt: note-Punkte zählen nicht in den Nenner', async () => {
    const p = await api().start('t', crypto.randomUUID())   // 12 Punkte, davon 1 note
    expect(computeProgress(p.items)).toEqual({ done: 0, total: 11 })
    p.items[0].result = 'ok'
    p.items[1].result = 'na'
    expect(computeProgress(p.items)).toEqual({ done: 2, total: 11 })
  })

  it('Bildmaße: 4000×3000 → 1600×1200; kleine Bilder werden NIE hochskaliert', () => {
    expect(computeImageTarget(4000, 3000)).toEqual({ width: 1600, height: 1200 })
    expect(computeImageTarget(3000, 4000)).toEqual({ width: 1200, height: 1600 })
    expect(computeImageTarget(800, 600)).toEqual({ width: 800, height: 600 })
    expect(() => computeImageTarget(0, 100)).toThrow()
  })
})

describe('Review-Befund: Defect-Übergangsregeln (Parität zur Backend-DefectStateMachine)', () => {
  const mkDefect = async () => {
    const a = createMockProtocols(() => ({ assetLabel: 'Gastherme', customerName: 'Petersen' }))
    const p = await a.start('t', crypto.randomUUID())
    await a.patchItem(p.id, p.items[6].id, {
      result: 'defect',
      defect: { description: 'Defekt', severity: 'high', repairRecommended: true },
    })
    await a.complete(p.id, { signerName: null, customerAbsent: true, signatureDataUrl: null })
    const [d] = await a.listDefects()
    return { a, id: d.id }
  }

  it('open → done DIREKT ist verboten (muss über quoted gehen) — Backend antwortet 409', async () => {
    const { a, id } = await mkDefect()
    await expect(a.setDefectStatus(id, 'done')).rejects.toThrow(/nicht erlaubt/)
  })

  it('open → quoted → done ist der erlaubte Pfad', async () => {
    const { a, id } = await mkDefect()
    await a.setDefectStatus(id, 'quoted')
    const done = await a.setDefectStatus(id, 'done')
    expect(done.status).toBe('done')
  })

  it('done ist terminal: keine Reaktivierung (kein Zombie-Zyklus)', async () => {
    const { a, id } = await mkDefect()
    await a.setDefectStatus(id, 'quoted')
    await a.setDefectStatus(id, 'done')
    await expect(a.setDefectStatus(id, 'open')).rejects.toThrow(/nicht erlaubt/)
  })

  it('quoted → open (Angebot zurückziehen) ist erlaubt', async () => {
    const { a, id } = await mkDefect()
    await a.setDefectStatus(id, 'quoted')
    const back = await a.setDefectStatus(id, 'open')
    expect(back.status).toBe('open')
  })
})

describe('⑤ Wartungs-Dokumentationsfotos (Mock-Parität)', () => {
  const blob = () => new Blob([new Uint8Array([1, 2, 3])], { type: 'image/jpeg' })

  it('ordnet Foto keinem/einem Prüfpunkt/freien Teil zu und liefert es aus', async () => {
    const a = api()
    const p = await a.start('t', crypto.randomUUID())
    const item = p.items[0]

    const pOhne = await a.uploadWartungsPhoto(p.id, blob())
    const pItem = await a.uploadWartungsPhoto(p.id, blob(), { itemId: item.id })
    const pFrei = await a.uploadWartungsPhoto(p.id, blob(), { partLabel: 'Umwälzpumpe UPS2' })

    const list = await a.listWartungsPhotos(p.id)
    expect(list.length).toBe(3)
    const byId = Object.fromEntries(list.map((x) => [x.id, x]))
    expect(byId[pOhne].itemId).toBeNull()
    expect(byId[pOhne].partLabel).toBeNull()
    expect(byId[pItem].itemId).toBe(item.id)
    expect(byId[pItem].itemLabel).toBe(item.label)
    expect(byId[pFrei].partLabel).toBe('Umwälzpumpe UPS2')

    expect(await a.getWartungsPhoto(p.id, pOhne)).not.toBeNull()
    await a.deleteWartungsPhoto(p.id, pItem)
    expect((await a.listWartungsPhotos(p.id)).length).toBe(2)
  })

  it('nach Abschluss ist die Wartung eingefroren (Upload wirft)', async () => {
    const a = api()
    const p = await a.start('t', crypto.randomUUID())
    await a.complete(p.id, { signerName: 'M', customerAbsent: false, signatureDataUrl: null })
    await expect(a.uploadWartungsPhoto(p.id, blob())).rejects.toThrow()
  })
})
