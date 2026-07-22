// AP 7.2/7.3/7.4: Protokoll-Mock. Die drei Verträge (Start-Idempotenz per Client-
// UUID, idempotente Item-PATCHes, lesend-idempotentes complete mit Freeze) sind
// exakt die des späteren Backends — inkl. der Fehlermeldung des DB-Triggers.
import type {
  DefectRow, DefectStatus, Protocol, ProtocolItem, ProtocolsApi,
} from './types'
import { canDefectTransition } from '../lib/defectTransitions'

/**
 * ⚠️ TECHNISCHE SCHULD wie in mockAssets.ts: Handkopie der Gastherme-Systemvorlage
 * aus db/migrations/006_checklists.sql — entfällt mit echtem Backend-Endpoint.
 */
const GASTHERME_TEMPLATE: Array<[string, ProtocolItem['itemType'], string | null]> = [
  ['Sichtprüfung Gerät, Abgasweg und Aufstellraum', 'check', null],
  ['Brenner und Wärmetauscher reinigen', 'check', null],
  ['Zünd- und Ionisationselektrode prüfen/einstellen', 'check', null],
  ['Abgasmessung CO2', 'measurement', '%'],
  ['Abgastemperatur', 'measurement', '°C'],
  ['Anlagendruck prüfen/nachfüllen', 'measurement', 'bar'],
  ['Vordruck Ausdehnungsgefäß', 'measurement', 'bar'],
  ['Gas-Dichtheitsprüfung aller lösbaren Verbindungen', 'check', null],
  ['Sicherheitsventil auf Funktion prüfen', 'check', null],
  ['Kondensatablauf und Siphon reinigen', 'check', null],
  ['Funktionstest Heizbetrieb und Warmwasser', 'check', null],
  ['Bemerkungen', 'note', null],
]

const FROZEN_ERROR = 'Prüfpunkte des abgeschlossenen Protokolls sind eingefroren.'

/** MOCK-Hash: stabil je Inhalt, aber ausdrücklich KEINE Reimplementierung der
 * C#-Kanonisierung (ProtocolHash) — sicherheitskritische Logik wird nicht in
 * einer zweiten Sprache dupliziert (Drift-Gefahr). FNV-1a, als 'mock-…' markiert. */
export function mockHash(items: ProtocolItem[]): string {
  const canonicalIsh = [...items]
    .sort((a, b) => a.position - b.position)
    .map((i) => `${i.position}|${i.label}|${i.result ?? ''}|${i.measuredValue ?? ''}|${i.note ?? ''}`)
    .join('\n')
  let h = 0x811c9dc5
  for (let i = 0; i < canonicalIsh.length; i++) {
    h ^= canonicalIsh.charCodeAt(i)
    h = Math.imul(h, 0x01000193) >>> 0
  }
  return 'mock-' + h.toString(16).padStart(8, '0')
}

interface TaskInfoForDefects { assetLabel: string; customerName: string }

export function createMockProtocols(
  taskInfo: (taskId: string) => TaskInfoForDefects | undefined,
  onTaskStatus?: (taskId: string, status: 'in_progress' | 'completed') => void,
): ProtocolsApi {
  const protocols = new Map<string, Protocol>()
  const byClientId = new Map<string, string>()   // Idempotenz-Schlüssel → Protokoll-Id
  const defects: DefectRow[] = []
  // 025 (1→N): mehrere Mangelfotos je (Protokoll,Punkt), in Aufnahmereihenfolge.
  const photos = new Map<string, { id: string; blob: Blob }[]>()
  const photoKey = (protocolId: string, itemId: string) => `${protocolId}:${itemId}`
  const photoIdsOf = (protocolId: string, itemId: string) =>
    (photos.get(photoKey(protocolId, itemId)) ?? []).map((p) => p.id)
  // ADR-0053 (⑤): Wartungs-Dokumentationsfotos je Protokoll (optionaler Teil-Bezug).
  const wphotos = new Map<string, {
    id: string; blob: Blob; itemId: string | null; partLabel: string | null; createdAt: string
  }[]>()

  const requireDraft = (p: Protocol) => {
    if (p.status === 'completed') throw new Error(FROZEN_ERROR)
  }

  return {
    async start(taskId, clientProtocolId) {
      const existingId = byClientId.get(clientProtocolId)
      if (existingId) return structuredClone(protocols.get(existingId)!)   // idempotent

      const p: Protocol = {
        id: clientProtocolId,   // Client-UUID IST die Id (AP 7.2 Schritt 2)
        taskId,
        status: 'draft',
        items: GASTHERME_TEMPLATE.map(([label, itemType, unit], idx) => ({
          id: crypto.randomUUID(), position: (idx + 1) * 10, label, itemType, unit,
          result: null, measuredValue: null, note: null, defect: null,
        })),
        contentHash: null, signerName: null, customerAbsent: false, signatureDataUrl: null,
      }
      protocols.set(p.id, p)
      byClientId.set(clientProtocolId, p.id)
      onTaskStatus?.(taskId, 'in_progress')
      return structuredClone(p)
    },

    async getChecklist() {
      // Offline-Start: dieselbe Vorlage wie start() — nur ohne Item-Ids.
      return GASTHERME_TEMPLATE.map(([label, itemType, unit], idx) => ({
        position: (idx + 1) * 10, label, itemType, unit,
      }))
    },

    async get(protocolId) {
      const p = protocols.get(protocolId)
      return p ? structuredClone(p) : null
    },

    async findDraftByTask(taskId) {
      for (const p of protocols.values())
        if (p.taskId === taskId && p.status === 'draft') return structuredClone(p)
      return null
    },

    async patchItem(protocolId, itemId, patch) {
      const p = protocols.get(protocolId)
      if (!p) throw new Error('Protokoll nicht gefunden.')
      requireDraft(p)
      const item = p.items.find((i) => i.id === itemId)
      if (!item) throw new Error('Prüfpunkt nicht gefunden.')
      const { defect, ...rest } = patch
      Object.assign(item, rest)   // result/measuredValue/note idempotent setzen
      if ('defect' in patch) {
        if (defect) {
          // Fotos reisen separat (Upload) — die Sicht trägt nur die Foto-Ids bei.
          item.defect = { ...defect, photoIds: photoIdsOf(protocolId, itemId) }
        } else {
          item.defect = null
          // Mangel weg: Fotos bleiben am Prüfpunkt (Parität zum Backend, 025).
        }
      }
      return structuredClone(item)
    },

    async uploadPhoto(protocolId, itemId, photo) {
      const p = protocols.get(protocolId)
      if (!p) throw new Error('Protokoll nicht gefunden.')
      requireDraft(p)
      const id = crypto.randomUUID()
      const list = photos.get(photoKey(protocolId, itemId)) ?? []
      list.push({ id, blob: photo })
      photos.set(photoKey(protocolId, itemId), list)
      const item = p.items.find((i) => i.id === itemId)
      if (item?.defect) item.defect.photoIds = list.map((x) => x.id)
      return id
    },

    async listPhotos(protocolId, itemId) {
      return photoIdsOf(protocolId, itemId)
    },

    async getPhoto(protocolId, itemId, photoId) {
      return (photos.get(photoKey(protocolId, itemId)) ?? []).find((x) => x.id === photoId)?.blob ?? null
    },

    async deletePhoto(protocolId, itemId, photoId) {
      const p = protocols.get(protocolId)
      if (!p) throw new Error('Protokoll nicht gefunden.')
      requireDraft(p)
      const list = (photos.get(photoKey(protocolId, itemId)) ?? []).filter((x) => x.id !== photoId)
      photos.set(photoKey(protocolId, itemId), list)
      const item = p.items.find((i) => i.id === itemId)
      if (item?.defect) item.defect.photoIds = list.map((x) => x.id)
    },

    // ADR-0053 (⑤): Wartungs-Dokumentationsfotos.
    async listWartungsPhotos(protocolId) {
      const p = protocols.get(protocolId)
      return (wphotos.get(protocolId) ?? []).map((x) => ({
        id: x.id,
        itemId: x.itemId,
        itemLabel: x.itemId ? p?.items.find((i) => i.id === x.itemId)?.label ?? null : null,
        partLabel: x.partLabel,
        createdAt: x.createdAt,
      }))
    },
    async uploadWartungsPhoto(protocolId, photo, opts) {
      const p = protocols.get(protocolId)
      if (!p) throw new Error('Protokoll nicht gefunden.')
      requireDraft(p)
      const id = crypto.randomUUID()
      const list = wphotos.get(protocolId) ?? []
      list.push({
        id, blob: photo, itemId: opts?.itemId ?? null,
        partLabel: opts?.partLabel?.trim() || null, createdAt: new Date().toISOString(),
      })
      wphotos.set(protocolId, list)
      return id
    },
    async getWartungsPhoto(protocolId, photoId) {
      return (wphotos.get(protocolId) ?? []).find((x) => x.id === photoId)?.blob ?? null
    },
    async deleteWartungsPhoto(protocolId, photoId) {
      const p = protocols.get(protocolId)
      if (!p) throw new Error('Protokoll nicht gefunden.')
      requireDraft(p)
      wphotos.set(protocolId, (wphotos.get(protocolId) ?? []).filter((x) => x.id !== photoId))
    },

    async complete(protocolId, abschluss) {
      const p = protocols.get(protocolId)
      if (!p) throw new Error('Protokoll nicht gefunden.')
      if (p.status === 'completed') return structuredClone(p)   // LESEND idempotent

      p.status = 'completed'
      p.signerName = abschluss.signerName
      p.customerAbsent = abschluss.customerAbsent
      p.signatureDataUrl = abschluss.customerAbsent ? null : abschluss.signatureDataUrl
      p.contentHash = mockHash(p.items)

      const info = taskInfo(p.taskId)
      for (const item of p.items) {
        if (item.defect) {
          defects.push({
            id: crypto.randomUUID(), protocolId: p.id,
            assetLabel: info?.assetLabel ?? 'Anlage',
            customerName: info?.customerName ?? 'Kunde',
            description: item.defect.description, severity: item.defect.severity,
            repairRecommended: item.defect.repairRecommended, status: 'open',
            hasPhoto: photoIdsOf(p.id, item.id).length > 0,
          })
        }
      }
      onTaskStatus?.(p.taskId, 'completed')
      return structuredClone(p)
    },

    async listDefects() {
      // Reihenfolge identisch zu DefectService.GetOpenPipelineAsync (Backend):
      // erst nach Status-Aktivität (offen vor erledigt), dann INNERHALB der
      // aktiven Chancen nach Schweregrad und Reparaturempfehlung — die
      // lukrativsten zuerst. Zuvor sortierte diese Methode NUR nach Status
      // und divergierte damit von der getesteten Backend-Priorisierung.
      const statusRang: Record<string, number> = { open: 0, quoted: 1, done: 2, dismissed: 3 }
      const sevRang: Record<string, number> = { high: 3, medium: 2, low: 1 }
      return structuredClone([...defects].sort((a, b) =>
        statusRang[a.status] - statusRang[b.status]
        || sevRang[b.severity] - sevRang[a.severity]
        || Number(b.repairRecommended) - Number(a.repairRecommended)
        // Codepoint-Vergleich statt localeCompare: das Backend sortiert mit
        // StringComparer.Ordinal — locale-abhängige Umlaut-Reihenfolge würde
        // hier still divergieren (Review-Befund, Paritätsregel).
        || (a.description < b.description ? -1 : a.description > b.description ? 1 : 0)))
    },

    async setDefectStatus(defectId, status: DefectStatus) {
      const d = defects.find((x) => x.id === defectId)
      if (!d) throw new Error('Mangel nicht gefunden.')
      // Paritätsregel: identisch zu DefectService.ChangeStatusAsync (Backend
      // antwortet dort 409) — der Mock darf nicht toleranter sein als die API.
      if (!canDefectTransition(d.status, status))
        throw new Error(`Mangel-Statusübergang ${d.status} → ${status} ist nicht erlaubt.`)
      d.status = status
      return structuredClone(d)
    },

    async downloadPdf(protocolId) {
      // Mock rendert kein echtes PDF (das echte Chromium-Rendering steckt im
      // Backend, C2). Im Demo-/Mock-Modus liefert der „Download" einen kurzen
      // Platzhalter — der echte Kernpfad (inkl. PDF) läuft im Real-Modus (C5).
      const p = protocols.get(protocolId)
      if (!p) throw new Error('Protokoll nicht gefunden.')
      if (p.status !== 'completed') throw new Error('Protokoll ist noch nicht abgeschlossen.')
      return new Blob(
        [`Demo-Modus: Das echte PDF entsteht im Real-Betrieb (Backend/Chromium).\n`
          + `Protokoll ${protocolId}, Prüfsumme ${p.contentHash}.`],
        { type: 'text/plain' })
    },
  }
}
