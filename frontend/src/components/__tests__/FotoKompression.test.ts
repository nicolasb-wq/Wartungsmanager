// @vitest-environment node
// WÄCHTER — Jeder Foto-Upload aus der Oberfläche MUSS vorher komprimieren.
//
// Der Befund: Der Mangelfoto-Pfad (Protokoll.tsx) rief `compressPhoto` auf, der
// Wartungsfoto-Pfad (WartungsFotos.tsx) lud die ROHE Kameradatei hoch. Solange der Server
// großzügig war (5 MB, jedes image/*), fiel das nur beim PDF-Rendern auf — der Renderer
// akzeptiert seit jeher NUR JPEG/PNG bis 2 MB und warf sonst. Nachdem die Upload-Grenzen an
// den Render-Vertrag angeglichen wurden, wurde daraus eine echte Feldblockade: Handykameras
// liefern 2–8 MB, iPhones zusätzlich HEIC ⇒ JEDER Wartungsfoto-Upload vom Telefon scheiterte.
//
// Die Regel ist eine Ein-Zeilen-Regel, die man beim nächsten Foto-Feature wieder vergisst,
// und ihr Bruch zeigt sich erst auf einem echten Gerät (in jsdom gibt es weder Canvas noch
// createImageBitmap, ein Laufzeittest ist also nicht möglich). Deshalb statisch geprüft.
import { describe, expect, it } from 'vitest'
import { readdirSync, readFileSync } from 'node:fs'
import { join } from 'node:path'

const UI_ORDNER = [
  new URL('../', import.meta.url).pathname,          // components/
  new URL('../../pages/', import.meta.url).pathname, // pages/
]

/** Alle .tsx-Dateien der Oberflächen-Ordner mit ihrem Quelltext. */
function uiDateien(): { datei: string; quelle: string }[] {
  return UI_ORDNER.flatMap((ordner) =>
    readdirSync(ordner)
      .filter((f) => f.endsWith('.tsx'))
      .map((f) => ({ datei: f, quelle: readFileSync(join(ordner, f), 'utf8') })))
}

// Aufrufe, die eine vom Nutzer gewählte Datei an die Foto-Pipeline geben.
const UPLOAD_AUFRUF = /\.(uploadPhoto|uploadWartungsPhoto)\s*\(/

describe('Foto-Upload: nur komprimiert (JPEG ≤ 2 MB, Render-Vertrag)', () => {
  const dateien = uiDateien()

  it('findet überhaupt Oberflächen-Dateien zum Prüfen', () => {
    expect(dateien.length).toBeGreaterThan(5)
  })

  const hochladende = dateien.filter((d) => UPLOAD_AUFRUF.test(d.quelle))

  it('findet die bekannten Foto-Pfade (Mangelfoto + Wartungsfoto)', () => {
    // Schlägt fehl, wenn ein Pfad wegfällt oder umbenannt wird — dann muss dieser
    // Wächter angepasst werden, statt still nichts mehr zu prüfen.
    expect(hochladende.map((d) => d.datei).sort()).toEqual(['Protokoll.tsx', 'WartungsFotos.tsx'])
  })

  for (const { datei, quelle } of hochladende) {
    it(`${datei}: komprimiert vor dem Hochladen`, () => {
      expect(quelle.includes('compressPhoto'),
        `${datei} lädt ein Foto hoch, ohne compressPhoto zu benutzen. Die Kamera liefert `
        + '2–8 MB (iPhone: HEIC); Server und PDF-Renderer nehmen nur JPEG/PNG bis 2 MB. '
        + 'Ohne Kompression scheitert der Upload auf echten Geräten.').toBe(true)
    })
  }
})
