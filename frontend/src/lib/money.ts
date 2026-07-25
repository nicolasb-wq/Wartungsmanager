// D1 (ADR-0060) — Geld in ganzzahligen Cent (kein Float-Fehler); spiegelt QuoteMath im
// Backend (kaufmännisch = für positive Beträge deckungsgleich mit Math.round). Rein, getestet.

export function lineCents(quantity: number, unitPriceCents: number): number {
  return Math.round(quantity * unitPriceCents)
}

export function subtotalCents(lines: { quantity: number; unitPriceCents: number }[]): number {
  return lines.reduce((s, l) => s + lineCents(l.quantity, l.unitPriceCents), 0)
}

export function taxCents(subtotal: number, taxRatePercent: number, smallBusiness: boolean): number {
  return smallBusiness ? 0 : Math.round((subtotal * taxRatePercent) / 100)
}

export function grossCents(subtotal: number, taxRatePercent: number, smallBusiness: boolean): number {
  return subtotal + taxCents(subtotal, taxRatePercent, smallBusiness)
}

/** Cent → „1.234,56 €" (de-DE). */
export function formatCents(cents: number): string {
  return (cents / 100).toLocaleString('de-DE', { style: 'currency', currency: 'EUR' })
}

/** Nutzereingabe „12,50" / „12.50" / „12" → Cent (1250); leer/ungültig/negativ ⇒ null. */
export function parseEuroToCents(input: string): number | null {
  const s = input.trim().replace(/[\s€]/g, '').replace(',', '.')
  if (s === '') return null
  const n = Number(s)
  if (!Number.isFinite(n) || n < 0) return null
  return Math.round(n * 100)
}
