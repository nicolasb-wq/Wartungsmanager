// Design-System §9.2 — zentrale, feste Zuordnung „fachlicher Status → Design-Ton".
// Eine einzige Quelle, damit derselbe Status in Liste, Detail und überall sonst denselben
// Ton trägt. Rot (--status-over) bleibt echten Negativsignalen vorbehalten.
import type { InvoiceStatus, QuoteStatus } from '../api/types'
import type { StatusTone } from '../components/StatusBadge'

// Angebot: grau = Entwurf (nichts zu tun) · blau = gesendet/wartet · grün = angenommen ·
// rot = abgelehnt (verlorener Auftrag, soll auffallen).
export const QUOTE_TONE: Record<QuoteStatus, StatusTone> = {
  draft: 'idle',
  sent: 'info',
  accepted: 'ok',
  rejected: 'over',
}

// Rechnung: grau = Entwurf UND storniert (bewusst neutral, kein Alarm) · blau = gestellt/
// offen · grün = bezahlt.
export const INVOICE_TONE: Record<InvoiceStatus, StatusTone> = {
  draft: 'idle',
  issued: 'info',
  paid: 'ok',
  cancelled: 'idle',
}
