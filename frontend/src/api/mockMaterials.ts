// D3 (ADR-0066) — Lager-Mock (Demo). In-Memory; Bestand ändert sich nur über Bewegungen,
// ein Abgang unter 0 wird abgewiesen (wie das echte Backend).
import { ApiError } from './http/client'
import type {
  MaterialDetail, MaterialInput, MaterialRow, MaterialsApi, MovementReason, MovementView,
} from './types'

interface Stored {
  id: string; name: string; unit: string; stock: number; minStock: number
  purchasePriceCents: number; salePriceCents: number; active: boolean
  movements: MovementView[]
}

export function createMockMaterials(): { api: MaterialsApi; consume: (materialId: string, qty: number) => void } {
  const items: Stored[] = []

  // Verbrauch beim Stellen einer Rechnung (D3b): darf — wie das echte Backend — unter 0 gehen.
  const consume = (materialId: string, qty: number) => {
    const m = items.find((x) => x.id === materialId)
    if (!m) return
    m.stock -= qty
    m.movements.unshift({
      id: crypto.randomUUID(), delta: -qty, reason: 'consumption', note: 'Rechnung', createdAt: new Date().toISOString(),
    })
  }

  const row = (m: Stored): MaterialRow => ({
    id: m.id, name: m.name, unit: m.unit, stock: m.stock, minStock: m.minStock,
    purchasePriceCents: m.purchasePriceCents, salePriceCents: m.salePriceCents,
    active: m.active, isLow: m.active && m.stock < m.minStock,
  })
  const detail = (m: Stored): MaterialDetail => ({ ...row(m), movements: [...m.movements] })

  const api: MaterialsApi = {
    async list() {
      return [...items]
        .sort((a, b) => (a.active === b.active ? a.name.localeCompare(b.name) : a.active ? -1 : 1))
        .map(row)
    },
    async get(id) {
      const m = items.find((x) => x.id === id)
      if (!m) throw new ApiError(404, 'Artikel nicht gefunden.')
      return detail(m)
    },
    async create(input: MaterialInput) {
      const m: Stored = {
        id: crypto.randomUUID(), name: input.name.trim(), unit: input.unit.trim() || 'Stk',
        stock: 0, minStock: input.minStock, purchasePriceCents: input.purchasePriceCents,
        salePriceCents: input.salePriceCents, active: input.active, movements: [],
      }
      items.push(m)
      return detail(m)
    },
    async update(id, input: MaterialInput) {
      const m = items.find((x) => x.id === id)
      if (!m) throw new ApiError(404, 'Artikel nicht gefunden.')
      m.name = input.name.trim(); m.unit = input.unit.trim() || 'Stk'; m.minStock = input.minStock
      m.purchasePriceCents = input.purchasePriceCents; m.salePriceCents = input.salePriceCents
      m.active = input.active
      return detail(m)
    },
    async addMovement(id, mv: { delta: number; reason: MovementReason; note?: string }) {
      const m = items.find((x) => x.id === id)
      if (!m) throw new ApiError(404, 'Artikel nicht gefunden.')
      if (mv.delta === 0) throw new ApiError(422, 'Die Menge darf nicht 0 sein.')
      if (m.stock + mv.delta < 0) throw new ApiError(422, 'Der Bestand würde negativ — so viel ist nicht vorhanden.')
      m.stock += mv.delta
      m.movements.unshift({
        id: crypto.randomUUID(), delta: mv.delta, reason: mv.reason,
        note: mv.note?.trim() || null, createdAt: new Date().toISOString(),
      })
      return detail(m)
    },
  }

  return { api, consume }
}
