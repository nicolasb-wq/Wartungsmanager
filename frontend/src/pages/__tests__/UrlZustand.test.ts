// WM-02 — Konventions-Wächter zu Design-Regel 3 im CLAUDE.md:
// „Jeder Zustand hat eine URL: Filter, Sortierung, geöffnetes Objekt, aktiver Tab."
//
// Dieselbe Bauart wie EindeutigeKnopfnamen.test.ts und GleicherQueryKey.test.ts:
// eine statische Prüfung über die Seitenquellen. Der Zweck ist nicht, den Umbau
// zu wiederholen, sondern seinen RÜCKFALL zu verhindern — ein `useState` ist beim
// Schreiben immer bequemer als ein URL-Parameter, und ohne Wächter wandert der
// nächste neue Filter wieder in den Komponentenzustand.
import { describe, expect, it } from 'vitest'
import { readFileSync, readdirSync } from 'node:fs'
import { fileURLToPath } from 'node:url'
import { join } from 'node:path'

const SEITEN = fileURLToPath(new URL('..', import.meta.url))
const quelle = (datei: string) => readFileSync(join(SEITEN, datei), 'utf8')
const alleSeiten = readdirSync(SEITEN).filter((d) => d.endsWith('.tsx'))

/**
 * Welche Ansicht welchen Zustand in der URL führen MUSS.
 * Jeder Eintrag ist ein Stück Ansichtszustand, das vorher in `useState` lag.
 */
const ERWARTETE_PARAMETER: Record<string, readonly string[]> = {
  'Aufgaben.tsx': ['status', 'monat', 'plz'],
  'Kunden.tsx': ['suche', 'seite'],
  'Auswertungen.tsx': ['jahr'],
  'Plan.tsx': ['ansicht', 'tag'],
  'Einsatzplan.tsx': ['ansicht', 'tag'],
  'Heute.tsx': ['techniker'],
  'Einstellungen.tsx': ['protokollSeite'],
  'UiPreview.tsx': ['tab'],
  // Reines Aufklappen / „welcher Abschnitt ist offen" — kein Entwurf dahinter.
  'Techniker.tsx': ['chat'],
  'KundenDetail.tsx': ['anlage'],
}

/**
 * ABSICHTLICH NICHT in der URL — und warum. Diese Liste ist Teil der Antwort auf
 * Design-Regel 3, nicht eine Luecke darin.
 *
 * 1. `.claude/rules/ui-design.md` verlangt: „Nach Mandantenwechsel offene
 *    Entwuerfe verwerfen." Eine URL ueberlebt einen Mandantenwechsel aber — nach
 *    dem erneuten Anmelden steht dieselbe Adresse noch da. Jeder Dialog, der ein
 *    UNGESENDETES Formular hostet, wuerde dadurch wieder aufgehen.
 * 2. Regel 3 nennt „geoeffnetes Objekt", und das fuehrt die App bereits ueber
 *    Pfad-Parameter: /kunden/:id, /angebote/:id, /rechnungen/:id, /vertraege/:id,
 *    /lager/:id, /protokoll/:protocolId. Ein Deep-Link auf einen Datensatz
 *    funktioniert also, lange bevor ein Dialog-Parameter ins Spiel kaeme.
 * 3. Ein Deep-Link auf ein LEERES Anlege-Formular stellt nichts wieder her.
 *
 * Darunter fallen: Kunden.editing (Anlegen/Bearbeiten-Dialog), KundenDetail
 * .bearbeiten (Objekt und Anlage), Plan.edit und Aufgaben.umtermin
 * (Umterminier-Entwurf: Datum/Zeit/Dauer/Techniker), VertragDetail.bearbeiten
 * und .kuendigenOffen, Protokoll.mangelItem und .abschluss (Mangel- und
 * Abschluss-Entwurf samt Foto-Outbox und Unterschrift), sowie die reinen
 * Anlege-/Versand-Dialoge in Lager, Vertraege, Rechnungen, AngebotDetail,
 * RechnungDetail und Einstellungen.
 */
const BEWUSST_LOKAL = [
  'Kunden.tsx', 'KundenDetail.tsx', 'Plan.tsx', 'Aufgaben.tsx',
  'VertragDetail.tsx', 'Protokoll.tsx',
] as const

describe('WM-02 Design-Regel 3: Ansichtszustand steht in der URL', () => {
  for (const [datei, parameter] of Object.entries(ERWARTETE_PARAMETER)) {
    it(`${datei} fuehrt ${parameter.join(', ')} in der URL`, () => {
      const text = quelle(datei)
      expect(text, `${datei} benutzt useUrlZustand nicht mehr`).toContain('useUrlZustand')
      for (const p of parameter) {
        expect(text, `${datei}: Parameter '${p}' fehlt`).toContain(`'${p}'`)
      }
    })
  }

  it('kein Filter liegt in useState — ueber ALLE Seiten', () => {
    // Greift auch auf kuenftige Seiten, die es heute noch nicht gibt.
    const treffer: string[] = []
    for (const datei of alleSeiten) {
      const zeilen = quelle(datei).split('\n')
      zeilen.forEach((zeile, i) => {
        if (/const \[\s*\w*[Ff]ilter\b[^\]]*\]\s*=\s*useState/.test(zeile)) {
          treffer.push(`${datei}:${i + 1} ${zeile.trim()}`)
        }
      })
    }
    expect(treffer, 'Filter gehoeren in die URL (useUrlZustand), nicht in useState').toEqual([])
  })

  it('keine Seitenzahl liegt in useState — ueber ALLE Seiten', () => {
    const treffer: string[] = []
    for (const datei of alleSeiten) {
      const zeilen = quelle(datei).split('\n')
      zeilen.forEach((zeile, i) => {
        // `const [page, setPage] = useState(1)` und Varianten wie `seite`.
        if (/const \[\s*(page|seite)\s*,[^\]]*\]\s*=\s*useState/.test(zeile)) {
          treffer.push(`${datei}:${i + 1} ${zeile.trim()}`)
        }
      })
    }
    expect(treffer, 'Seitenzahlen gehoeren in die URL (useUrlZustand)').toEqual([])
  })

  it('Entwurfs-Dialoge bleiben bewusst lokal (Mandantenwechsel verwirft Entwuerfe)', () => {
    // Kein Verbotstest, sondern ein Anker fuer die Begruendung: diese Seiten
    // HALTEN weiterhin Zustand in useState, und das ist richtig so. Faellt der
    // Test um, weil eine Datei verschwindet, soll die Begruendung oben mitwandern.
    for (const datei of BEWUSST_LOKAL) {
      expect(alleSeiten, `${datei} fehlt — Begruendung in BEWUSST_LOKAL pruefen`).toContain(datei)
      expect(quelle(datei)).toContain('useState')
    }
  })

  it('der Hook bietet keinen Updater-Setter an (stiller Veraltungs-Fallstrick)', () => {
    // `setWert(v => v + 1)` sieht aus wie useState, liest aber einen Stand, der
    // im selben Tick schon ueberholt sein kann. Der Hook nimmt deshalb nur Werte;
    // dieser Test haelt fest, dass niemand das „nachruestet".
    const hook = readFileSync(fileURLToPath(new URL('../../lib/urlZustand.ts', import.meta.url)), 'utf8')
    expect(hook).not.toContain('(vorher: T)')
    expect(hook).toContain('setze = useCallback(')
  })
})
