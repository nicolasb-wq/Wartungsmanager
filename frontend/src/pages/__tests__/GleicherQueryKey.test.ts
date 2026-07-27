// @vitest-environment node
// ZWEITPRÜFUNG Etappe 6 (Z-34) — Gleicher queryKey ⇒ gleiche Abruffunktion.
//
// React Query schlüsselt seinen Cache ALLEIN über den queryKey. Teilen sich mehrere
// Seiten einen Schlüssel, aber mit verschiedenen queryFn, dann entscheidet der Zufall
// (wer zuerst lädt), welche Funktion je Sitzung tatsächlich läuft — die anderen bekommen
// die Daten, ohne ihre eigene je auszuführen.
//
// Genau das war Z-34: `Dashboard` und `Plan` holten ['tasks'] mit `tasksApi.list`,
// `Heute`, `Aufgaben` und `Einsatzplan` mit `cachedTaskList` (das die Liste zusätzlich in
// den Offline-Speicher spiegelt). Wer über die Übersicht einstieg — die Startseite! — und
// dann auf „Heute" ging, bekam die Aufgabenliste NIE gespiegelt. Der Monteur fuhr ohne
// Daten los, und nichts wies darauf hin. Im Testlauf äußerte sich derselbe Fehler als
// sporadisch roter `offline-browse-e2e`.
//
// Statisch geprüft, weil der Fehler genau dann unsichtbar ist, wenn man ihn zur Laufzeit
// sucht: er hängt an der Reihenfolge der Seitenaufrufe.
import { describe, expect, it } from 'vitest'
import { readdirSync, readFileSync } from 'node:fs'
import { join } from 'node:path'

const SEITEN = new URL('../', import.meta.url).pathname

/** Alle `useQuery({ queryKey: [...], queryFn: X })` einer Datei als (Schlüssel, Funktion). */
function abfragen(quelle: string): { key: string; fn: string }[] {
  const treffer: { key: string; fn: string }[] = []
  for (const m of quelle.matchAll(/useQuery\(\{([\s\S]{0,400}?)\}\)/g)) {
    const block = m[1]
    const key = /queryKey:\s*(\[[^\]]*\])/.exec(block)?.[1]
    // Früher fing das nur einen NACKTEN Bezeichner (`queryFn: cachedTaskList`). Eine
    // Pfeilfunktion (`queryFn: () => cachedTaskList().then(overlay)`) wurde übersprungen — genau
    // dadurch blieb FE-1 (dateiübergreifende Divergenz auf ['tasks']) unentdeckt. Jetzt: entweder
    // der Bezeichner ODER ein eigener Fingerabdruck `<arrow-fn>`. Teilen sich zwei Seiten einen
    // KONSTANTEN Schlüssel, aber die eine nutzt `cachedTaskList` und die andere eine Pfeilfunktion,
    // fällt das jetzt auf.
    const id = /queryFn:\s*([A-Za-z0-9_.]+)\s*[,}]/.exec(block)?.[1]
    const arrow = /queryFn:\s*(?:async\s*)?(?:\([^)]*\)|\w+)\s*=>/.test(block)
    const fn = id ?? (arrow ? '<arrow-fn>' : undefined)
    if (key && fn) treffer.push({ key: key.replace(/\s+/g, ''), fn })
  }
  return treffer
}

const alle = readdirSync(SEITEN)
  .filter((f) => f.endsWith('.tsx'))
  .flatMap((datei) => abfragen(readFileSync(join(SEITEN, datei), 'utf8'))
    .map((a) => ({ ...a, datei })))

describe('React Query: gleicher Schlüssel, gleiche Abruffunktion', () => {
  it('findet überhaupt Abfragen zum Prüfen', () => {
    expect(alle.length).toBeGreaterThan(10)
  })

  // Nur KONSTANTE Schlüssel prüfen: solche mit Variablen (['kunde', id]) sind je Wert
  // eigene Einträge und teilen sich nichts.
  const konstante = alle.filter((a) => !a.key.includes('$') && !/,\s*[a-z]/i.test(a.key))
  const gruppen = new Map<string, { fn: string; datei: string }[]>()
  for (const a of konstante) gruppen.set(a.key, [...(gruppen.get(a.key) ?? []), a])

  for (const [key, eintraege] of gruppen) {
    if (eintraege.length < 2) continue
    it(`${key}: alle Seiten nutzen dieselbe Abruffunktion`, () => {
      const fns = [...new Set(eintraege.map((e) => e.fn))]
      expect(fns, `Schlüssel ${key} wird mit ${fns.length} verschiedenen Abruffunktionen `
        + `benutzt: ${eintraege.map((e) => `${e.datei} → ${e.fn}`).join(', ')}. `
        + 'Welche läuft, entscheidet dann die Reihenfolge der Seitenaufrufe.').toHaveLength(1)
    })
  }
})
