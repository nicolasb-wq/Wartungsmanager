// ADR-0048 — Staffel-Vorlauf im Frontend. Parsen/Normalisieren der vom Büro
// eingegebenen Vorlauf-Tage (z. B. „7, 2, 1"). Spiegelt die Backend-Regel
// (OrgSettingsService.NormalizeLeadDays): 1..5 Stufen, jede 1..90 Tage, eindeutig,
// absteigend. Rein (unit-getestet).

/** Parst freien Text zu einer normalisierten Vorlauf-Liste — null, wenn ungültig. */
export function parseLeadDays(text: string): number[] | null {
  const parts = text.split(/[,;\s]+/).map((s) => s.trim()).filter(Boolean)
  if (parts.length === 0) return null
  // Nur reine Dezimalziffern zulassen: `Number` würde sonst „0x10"→16 oder „1e1"→10
  // als gültige Stufe durchwinken, obwohl das Feld ganze Tageszahlen erwartet.
  if (parts.some((p) => !/^\d+$/.test(p))) return null
  const nums = parts.map(Number)
  if (nums.some((n) => !Number.isInteger(n) || n < 1 || n > 90)) return null
  const uniq = [...new Set(nums)].sort((a, b) => b - a)
  return uniq.length >= 1 && uniq.length <= 5 ? uniq : null
}

/** Anzeige-Text einer Vorlauf-Liste (für das Eingabefeld). */
export const formatLeadDays = (list: number[]): string => list.join(', ')

/** Wert-Gleichheit zweier Listen (Reihenfolge egal — beide sind normalisiert). */
export const sameLeadDays = (a: number[], b: number[]): boolean =>
  a.length === b.length && a.every((n, i) => n === b[i])
