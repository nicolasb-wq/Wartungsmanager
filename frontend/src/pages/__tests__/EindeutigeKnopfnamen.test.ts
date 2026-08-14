// @vitest-environment node
// ZWEITPRÜFUNG Etappe 6 (Z-30) — Ein Leerzustands-Knopf darf nicht so heißen wie ein anderer
// Knopf derselben Seite.
//
// Dieser Fehler ist jetzt ZWEIMAL aufgetreten:
//   * Erstprüfung P-06: „Freie Rechnung" doppelt ⇒ `material-rechnung-e2e` war seither
//     wirkungslos, der Gesamtlauf wurde aber weiter als grün geführt.
//   * Etappe 6, Befund Z-30: „Artikel anlegen" doppelt ⇒ `lager-e2e` kippte je nachdem, ob der
//     Leerzustand im Moment des Klicks gerendert war. Dazu latent dasselbe in `Vertraege`.
//
// Zweimal derselbe Fehler heißt: eine Prüfung gehört her, nicht nur eine Korrektur. Bewusst
// STATISCH über den Quelltext statt im Browser — im Browser sind Dubletten oft legitim (jede
// Tabellenzeile hat ihr „Bearbeiten"), und eine Prüfung, die ständig falsch anschlägt, wird
// früher oder später aufgeweicht. Das hier schlägt nur bei genau dem schädlichen Muster an.
//
// Nebenwirkung, die genauso zählt: zwei Knöpfe mit identischem zugänglichem Namen sind für
// Screenreader-Nutzer nicht unterscheidbar.
import { describe, expect, it } from 'vitest'
import { readdirSync, readFileSync } from 'node:fs'
import { join } from 'node:path'

const SEITEN = join(new URL('../', import.meta.url).pathname)

/** Beschriftungen aus `action={{ label: '…' }}` (EmptyState/LoadError) — inklusive der
 *  Ternary-Form `action={cond ? { label: '…' } : …}`. Ohne den Ternary-Zweig blieb ein
 *  Leerzustands-Knopf wie Kunden `action={isOffice ? { label: 'Kunde anlegen' }}` unsichtbar,
 *  und die Dubletten-Prüfung lief für diese Seite faktisch leer. `[^{}]*` überspringt eine
 *  etwaige Bedingung, ohne über einen Objekt-/Ausdrucks-Block hinauszulaufen. */
function leerzustandsLabels(quelle: string): string[] {
  return [...quelle.matchAll(/action=\{[^{}]*\{\s*label:\s*'([^']+)'/g)].map((m) => m[1])
}

/** Ende des öffnenden Tags ab `von` — mit Klammer- und Anführungszeichen-Tiefe.
 *  Ein simples `[\s\S]*?>` scheitert hier: `onClick={() => …}` enthält selbst ein `>`. */
function tagEnde(quelle: string, von: number): number {
  let tiefe = 0, quote = ''
  for (let i = von; i < quelle.length; i++) {
    const c = quelle[i]
    if (quote) { if (c === quote && quelle[i - 1] !== '\\') quote = ''; continue }
    if (c === '"' || c === "'" || c === '`') { quote = c; continue }
    if (c === '{') tiefe++
    else if (c === '}') tiefe--
    else if (c === '>' && tiefe === 0) return i
  }
  return -1
}

/** Sichtbare Knopftexte je <button>-Block, plus die Zweige eines Ternary darin. */
function knopfTexte(quelle: string): string[] {
  const treffer: string[] = []
  let i = 0
  for (;;) {
    const start = quelle.indexOf('<button', i)
    if (start < 0) break
    const offen = tagEnde(quelle, start)
    if (offen < 0) break
    const zu = quelle.indexOf('</button>', offen)
    if (zu < 0) break
    const innen = quelle.slice(offen + 1, zu)
    // Reiner Text (kein JSX-Ausdruck) — der Regelfall.
    const text = innen.replace(/\{[\s\S]*?\}/g, ' ').replace(/<[^>]*>/g, ' ')
      .replace(/\s+/g, ' ').trim()
    if (text) treffer.push(text)
    // Zweige eines Ternary im Knopf, z. B. {editing ? 'Speichern' : 'Anlegen'}
    for (const s of innen.matchAll(/'([^']{3,})'/g)) treffer.push(s[1])
    i = zu + 9
  }
  return treffer
}

const dateien = readdirSync(SEITEN).filter((f) => f.endsWith('.tsx'))

describe('Seiten: eindeutige Knopfbeschriftungen', () => {
  it('findet überhaupt Seiten zum Prüfen', () => {
    expect(dateien.length).toBeGreaterThan(10)
  })

  for (const datei of dateien) {
    const quelle = readFileSync(join(SEITEN, datei), 'utf8')
    const labels = leerzustandsLabels(quelle)
    if (labels.length === 0) continue

    it(`${datei}: Leerzustands-Knopf heißt anders als die übrigen Knöpfe`, () => {
      const knoepfe = knopfTexte(quelle)
      const kollisionen = labels.filter((l) => knoepfe.includes(l))
      expect(kollisionen, `Doppelte Knopfbeschriftung in ${datei}: ${kollisionen.join(', ')}. `
        + 'Der Leerzustand braucht eine eigene Beschriftung (z. B. „Ersten … anlegen"), sonst ist '
        + 'sie für Screenreader und für jeden Test mehrdeutig.').toEqual([])
    })
  }
})
