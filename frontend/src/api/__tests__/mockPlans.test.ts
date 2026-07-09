import { describe, expect, it } from 'vitest'
import { createMockAssets } from '../mockAssets'

const basisPlan = (assetId: string) => ({
  assetId, intervalMonths: 12, preferredMonth: null, isActive: true, lastCompletedOn: null,
})

describe('Wartungspläne (AP 4.1): Mock-Invarianten spiegeln DB-Constraints', () => {
  it('höchstens ein aktiver Plan je Anlage — savePlan aktualisiert statt zu duplizieren', async () => {
    const api = createMockAssets()
    await api.savePlan(basisPlan('a1'))
    await api.savePlan({ ...basisPlan('a1'), intervalMonths: 6 })
    const p = await api.planByAsset('a1')
    expect(p?.intervalMonths).toBe(6)   // aktualisiert, nicht zweiter Plan
  })

  it('Intervall außerhalb 1..120 wird abgelehnt (DB-CHECK interval_months)', async () => {
    const api = createMockAssets()
    await expect(api.savePlan({ ...basisPlan('a1'), intervalMonths: 0 })).rejects.toThrow()
    await expect(api.savePlan({ ...basisPlan('a1'), intervalMonths: 121 })).rejects.toThrow()
  })

  it('bevorzugter Monat außerhalb 1..12 wird abgelehnt (DB-CHECK preferred_month)', async () => {
    const api = createMockAssets()
    await expect(api.savePlan({ ...basisPlan('a1'), preferredMonth: 0 })).rejects.toThrow()
    await expect(api.savePlan({ ...basisPlan('a1'), preferredMonth: 13 })).rejects.toThrow()
    // gültige Grenzwerte akzeptiert:
    expect((await api.savePlan({ ...basisPlan('a2'), preferredMonth: 1 })).preferredMonth).toBe(1)
    expect((await api.savePlan({ ...basisPlan('a3'), preferredMonth: 12 })).preferredMonth).toBe(12)
  })

  it('deactivatePlan macht den Plan für planByAsset unsichtbar', async () => {
    const api = createMockAssets()
    await api.savePlan(basisPlan('a1'))
    await api.deactivatePlan('a1')
    expect(await api.planByAsset('a1')).toBeNull()
  })

  it('Anlage ohne Plan liefert null (kein Fehler)', async () => {
    const api = createMockAssets()
    expect(await api.planByAsset('unbekannt')).toBeNull()
  })
})
