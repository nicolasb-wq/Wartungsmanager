// WM-02 — Ansichtszustand in der URL (Design-Regel 3 im CLAUDE.md:
// „Jeder Zustand hat eine URL: Filter, Sortierung, geöffnetes Objekt, aktiver Tab.")
//
// Was hier hineingehört: Zustand, der eine ANSICHT beschreibt und aus dem Server
// reproduzierbar ist — Filter, Monat, Jahr, Seitenzahl, Tag/Woche, aktiver Tab,
// geöffnetes Objekt.
// Was NICHT: unbestätigte Eingaben, Lade-/Fehlerflags, Ergebnisberichte einer
// gerade ausgeführten Aktion, Passwörter. Eine URL soll eine Ansicht wiederherstellen,
// keine halbe Eingabe — und nichts davon darf im Browser-Verlauf landen.
//
// ZWEI ENTSCHEIDUNGEN, die den Rest erklären:
//
// 1) STANDARDWERT ⇒ KEIN PARAMETER. Wer die Seite unverändert öffnet, sieht eine
//    saubere URL; `?status=offen` steht nur da, wenn „offen" NICHT der Standard ist.
//    Folge: „Parameter fehlt" und „Parameter hat Standardwert" sind dasselbe, und
//    ein Filter-Reset entfernt die Parameter statt sie auf Leerwerte zu setzen.
//
// 2) SCHREIBEN GEHT IMMER ÜBER EINEN PATCH auf die aktuelle URL, niemals über ein
//    neu gebautes Querystring. Sonst passiert genau der Fehler, den der alte Code
//    schon vorzeichnete: `setSearch(x); setPage(1)` sind zwei Schreibvorgänge in
//    EINEM Tick — zwei unabhängige Hooks würden beide denselben veralteten Stand
//    lesen und der zweite den ersten verwerfen (die Seitenzahl bliebe stehen).
//    Deshalb gibt `useUrlPatch` einen Setter, der mehrere Schlüssel GEMEINSAM
//    ändert, und `useUrlZustand` baut darauf auf.
import { useCallback, useMemo } from 'react'
import { useSearchParams } from 'react-router-dom'

/**
 * Übersetzt zwischen URL-Text und getipptem Wert.
 * `lese(null)` heißt „Parameter steht nicht in der URL" ⇒ Standardwert.
 * `schreibe()` gibt `null` zurück, wenn der Wert der Standard ist ⇒ Parameter weg.
 */
export interface UrlCodec<T> {
  lese: (roh: string | null) => T
  schreibe: (wert: T) => string | null
}

/** Freitext (Suchfeld, PLZ-Prefix). Leerer Text ist der Standard. */
export function urlText(standard = ''): UrlCodec<string> {
  return {
    lese: (roh) => roh ?? standard,
    schreibe: (wert) => (wert === standard ? null : wert),
  }
}

/**
 * Ganze Zahl mit Grenzen (Seitenzahl, Jahr). Unsinn in der URL — `?seite=abc`,
 * `?jahr=99999`, handgetippt oder aus einem alten Lesezeichen — fällt auf den
 * Standard zurück, statt als Müll an die API zu gehen.
 */
export function urlZahl(
  standard: number,
  grenzen?: { min?: number; max?: number },
): UrlCodec<number> {
  const halten = (n: number) => {
    if (grenzen?.min !== undefined && n < grenzen.min) return standard
    if (grenzen?.max !== undefined && n > grenzen.max) return standard
    return n
  }
  return {
    lese: (roh) => {
      if (roh === null || roh.trim() === '') return standard
      // Number() statt parseInt: "12abc" soll NICHT als 12 durchgehen.
      const n = Number(roh)
      if (!Number.isInteger(n)) return standard
      return halten(n)
    },
    schreibe: (wert) => (wert === standard ? null : String(wert)),
  }
}

/**
 * Fester Wertevorrat (Statusfilter, Tag/Woche). Ein unbekannter Wert fällt auf
 * den Standard zurück — wichtig, weil diese Werte in Abfragen und queryKeys
 * weiterwandern.
 */
export function urlAuswahl<T extends string>(
  erlaubt: readonly T[],
  standard: T,
): UrlCodec<T> {
  return {
    lese: (roh) => (roh !== null && (erlaubt as readonly string[]).includes(roh) ? (roh as T) : standard),
    schreibe: (wert) => (wert === standard ? null : wert),
  }
}

/** Ja/Nein (aufgeklappter Abschnitt, geöffneter Dialog). */
export function urlFlag(standard = false): UrlCodec<boolean> {
  return {
    lese: (roh) => (roh === null ? standard : roh === '1' || roh === 'true'),
    schreibe: (wert) => (wert === standard ? null : wert ? '1' : '0'),
  }
}

/**
 * Kalendertag als `yyyy-mm-dd`. Bewusst streng: ein ungültiges Datum in der URL
 * würde sonst als `Invalid Date` in die Terminberechnung wandern.
 * Der Standard ist eine Funktion, weil „heute" sich während der Sitzung ändert.
 */
export function urlTag(standard: () => string): UrlCodec<string> {
  const gueltig = (s: string) => /^\d{4}-\d{2}-\d{2}$/.test(s) && !Number.isNaN(Date.parse(s))
  return {
    lese: (roh) => (roh !== null && gueltig(roh) ? roh : standard()),
    schreibe: (wert) => (wert === standard() ? null : wert),
  }
}

/** Wie sich eine Änderung zum Browser-Verlauf verhält. */
export type Verlauf =
  /** Ersetzt den Eintrag: Filtern und Blättern soll den Zurück-Knopf nicht zumüllen. */
  | 'ersetzen'
  /** Neuer Eintrag: „Zurück" schließt den Dialog — auf dem Handy die erwartete Geste. */
  | 'anfuegen'

export type UrlPatch = Record<string, string | null>

/**
 * Der einzige Schreibweg. Ändert mehrere Parameter GEMEINSAM; `null` entfernt
 * einen. Der Patch setzt auf dem jeweils aktuellen Stand auf (funktionale Form
 * von `setSearchParams`), damit zwei Änderungen im selben Tick sich nicht
 * gegenseitig verwerfen.
 */
export function useUrlPatch() {
  const [, setParams] = useSearchParams()
  return useCallback(
    (patch: UrlPatch, verlauf: Verlauf = 'ersetzen') => {
      setParams(
        (vorher) => {
          const neu = new URLSearchParams(vorher)
          for (const [schluessel, wert] of Object.entries(patch)) {
            if (wert === null) neu.delete(schluessel)
            else neu.set(schluessel, wert)
          }
          return neu
        },
        { replace: verlauf === 'ersetzen' },
      )
    },
    [setParams],
  )
}

/**
 * Ein Stück Ansichtszustand in der URL — Ersatz für `useState`.
 * Rückgabe wie `useState`: aktueller Wert und Setter.
 *
 * Für Zustand, der GEMEINSAM mit anderem geändert wird (Suche setzt Seite auf 1),
 * nicht zwei Setter hintereinander aufrufen, sondern `useUrlPatch` benutzen —
 * siehe Begründung im Dateikopf.
 */
export function useUrlZustand<T>(
  schluessel: string,
  codec: UrlCodec<T>,
  verlauf: Verlauf = 'ersetzen',
): [T, (wert: T) => void] {
  const [params] = useSearchParams()
  const patch = useUrlPatch()
  const roh = params.get(schluessel)
  const wert = useMemo(() => codec.lese(roh), [roh, codec])
  const setze = useCallback(
    (neu: T) => patch({ [schluessel]: codec.schreibe(neu) }, verlauf),
    [patch, schluessel, codec, verlauf],
  )
  return [wert, setze]
}
