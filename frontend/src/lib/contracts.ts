// ADR-0076 — Anzeige-Helfer für Wartungsverträge (Labels + Laufzeit-Text). Spiegelt die Backend-Werte.
import type { BillingInterval, ContractStatus } from '../api/types'
import type { StatusTone } from '../components/StatusBadge'

export const CONTRACT_STATUS_LABEL: Record<ContractStatus, string> = {
  draft: 'Entwurf', active: 'Aktiv', cancelled: 'Gekündigt', expired: 'Ausgelaufen',
}

export const CONTRACT_STATUS_TONE: Record<ContractStatus, StatusTone> = {
  draft: 'idle', active: 'ok', cancelled: 'over', expired: 'idle',
}

export const INTERVAL_LABEL: Record<BillingInterval, string> = {
  monthly: 'monatlich', quarterly: 'quartalsweise', yearly: 'jährlich',
}

/** „2 Jahre 6 Monate" / „1 Jahr" / „6 Monate" aus Monaten (wie ContractMath.TermLabel). */
export function termLabel(months: number): string {
  const y = Math.floor(months / 12)
  const m = months % 12
  const parts: string[] = []
  if (y > 0) parts.push(`${y} ${y === 1 ? 'Jahr' : 'Jahre'}`)
  if (m > 0) parts.push(`${m} ${m === 1 ? 'Monat' : 'Monate'}`)
  return parts.length === 0 ? '0 Monate' : parts.join(' ')
}
