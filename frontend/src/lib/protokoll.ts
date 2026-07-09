import type { ProtocolItem } from '../api/types'

/** Eingabe-Parser: akzeptiert deutsches Komma UND Punkt, lehnt Mehrdeutiges ab.
 * Spiegelt die SEMANTIK von Wm.Domain MeasurementParser (dort verbindlich getestet);
 * hier nur Eingabe-Validierung — der kanonische Wert fürs Backend ist der Rückgabewert. */
export function parseMeasurementInput(input: string): string | null {
  const s = input.trim().replace(/\s/g, '')
  if (s === '') return null
  const seps = (s.match(/[.,]/g) ?? []).length
  if (seps > 1) return null
  const norm = s.replace(',', '.')
  if (!/^-?\d+(\.\d+)?$/.test(norm)) return null
  return norm
}

/** Fortschritt über beantwortbare Punkte; 'note'-Punkte sind optional und zählen
 * nicht in den Nenner (Bemerkungsfeld darf leer bleiben). */
export function computeProgress(items: ProtocolItem[]): { done: number; total: number } {
  const relevant = items.filter((i) => i.itemType !== 'note')
  return {
    done: relevant.filter((i) => i.result !== null).length,
    total: relevant.length,
  }
}

/** Zielmaße für die Foto-Kompression (AP 7.2 Schritt 6): längste Kante max. 1600 px,
 * Seitenverhältnis erhalten, nie hochskalieren. */
export function computeImageTarget(
  w: number, h: number, maxEdge = 1600,
): { width: number; height: number } {
  if (w <= 0 || h <= 0) throw new Error('Ungültige Bildmaße.')
  const scale = Math.min(1, maxEdge / Math.max(w, h))
  return { width: Math.round(w * scale), height: Math.round(h * scale) }
}

/** Canvas-Kompression fürs Foto — im Browser nutzbar, in Vitest nur die reine
 * Größenlogik oben testbar (kein DOM-Image in Node). EXIF-Rotation: moderne
 * Browser liefern createImageBitmap mit imageOrientation:'from-image' korrekt
 * gedreht (Plan-Stolperfalle iOS; auf echtem iPhone testen — AP 7.2 DoD). */
export async function compressPhoto(file: File, maxEdge = 1600, quality = 0.8): Promise<string> {
  const bitmap = await createImageBitmap(file, { imageOrientation: 'from-image' })
  const { width, height } = computeImageTarget(bitmap.width, bitmap.height, maxEdge)
  const canvas = document.createElement('canvas')
  canvas.width = width
  canvas.height = height
  canvas.getContext('2d')!.drawImage(bitmap, 0, 0, width, height)
  bitmap.close()
  return canvas.toDataURL('image/jpeg', quality)
}
