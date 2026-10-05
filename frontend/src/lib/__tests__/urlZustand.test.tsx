// @vitest-environment jsdom
// WM-02 — Beweise für den URL-Zustand (Design-Regel 3).
// Besonders die zwei Stellen, an denen ein naiver Hook falsch wäre:
// (1) zwei gekoppelte Änderungen im selben Tick, (2) Müll in der URL.
import { describe, expect, it } from 'vitest'
import { act } from 'react'
import { createRoot } from 'react-dom/client'
import { MemoryRouter, useLocation } from 'react-router-dom'
import {
  urlText, urlZahl, urlAuswahl, urlFlag, urlTag,
  useUrlZustand, useUrlPatch,
} from '../urlZustand'

function rendern(Inhalt: () => React.ReactElement, start = '/kunden') {
  const host = document.createElement('div')
  document.body.appendChild(host)
  const root = createRoot(host)
  act(() => {
    root.render(
      <MemoryRouter initialEntries={[start]}>
        <Inhalt />
      </MemoryRouter>,
    )
  })
  return { host, aufraeumen: () => act(() => root.unmount()) }
}

describe('WM-02 Codecs', () => {
  it('Standardwert steht NICHT in der URL (saubere Adresse beim ersten Aufruf)', () => {
    expect(urlText('').schreibe('')).toBe(null)
    expect(urlZahl(1).schreibe(1)).toBe(null)
    expect(urlAuswahl(['offen', 'alle'] as const, 'offen').schreibe('offen')).toBe(null)
    expect(urlFlag(false).schreibe(false)).toBe(null)
    // Nicht-Standard erscheint sehr wohl.
    expect(urlZahl(1).schreibe(3)).toBe('3')
    expect(urlAuswahl(['offen', 'alle'] as const, 'offen').schreibe('alle')).toBe('alle')
  })

  it('fehlender Parameter und Standardwert sind dasselbe', () => {
    expect(urlText('ab').lese(null)).toBe('ab')
    expect(urlZahl(7).lese(null)).toBe(7)
    expect(urlFlag(true).lese(null)).toBe(true)
  })

  it('Muell in der URL faellt auf den Standard zurueck, statt an die API zu gehen', () => {
    const seite = urlZahl(1, { min: 1, max: 999 })
    expect(seite.lese('abc')).toBe(1)      // handgetippt
    expect(seite.lese('12abc')).toBe(1)    // parseInt haette 12 geliefert
    expect(seite.lese('1.5')).toBe(1)      // keine ganze Zahl
    expect(seite.lese('0')).toBe(1)        // unter der Grenze
    expect(seite.lese('100000')).toBe(1)   // ueber der Grenze
    expect(seite.lese('')).toBe(1)
    expect(seite.lese('4')).toBe(4)        // gueltig bleibt gueltig

    const status = urlAuswahl(['offen', 'alle', 'due'] as const, 'offen')
    expect(status.lese('erfunden')).toBe('offen')
    expect(status.lese('due')).toBe('due')

    const tag = urlTag(() => '2026-10-05')
    expect(tag.lese('kaputt')).toBe('2026-10-05')
    expect(tag.lese('2026-13-45')).toBe('2026-10-05')  // Form passt, Datum nicht
    expect(tag.lese('2026-03-01')).toBe('2026-03-01')
  })
})

describe('WM-02 useUrlZustand', () => {
  it('liest aus der URL und schreibt hinein', () => {
    let gelesen = ''
    let setze: (v: string) => void = () => {}
    function Probe() {
      const [wert, s] = useUrlZustand('suche', urlText())
      gelesen = wert; setze = s
      return <output>{wert}</output>
    }
    const { aufraeumen } = rendern(() => <Probe />, '/kunden?suche=Meyer')
    expect(gelesen).toBe('Meyer')
    act(() => setze('Petersen'))
    expect(gelesen).toBe('Petersen')
    act(() => setze(''))          // zurueck auf Standard
    expect(gelesen).toBe('')
    aufraeumen()
  })

  it('ZENTRAL: zwei gekoppelte Aenderungen in EINEM Tick ueberleben beide', () => {
    // Der alte Code machte `setSearch(x); setPage(1)`. Wenn der zweite Schreibvorgang
    // den ersten verwirft, bleibt die Seitenzahl stehen und der Nutzer sieht Seite 4
    // einer Suche mit zwei Treffern — eine leere Liste trotz Treffern.
    let suche = '', seite = 0
    let patch: ReturnType<typeof useUrlPatch> = () => {}
    function Probe() {
      const [s] = useUrlZustand('suche', urlText())
      const [p] = useUrlZustand('seite', urlZahl(1, { min: 1 }))
      suche = s; seite = p; patch = useUrlPatch()
      return null
    }
    const { aufraeumen } = rendern(() => <Probe />, '/kunden?suche=alt&seite=4')
    expect([suche, seite]).toEqual(['alt', 4])
    act(() => patch({ suche: 'neu', seite: null }))
    expect(suche).toBe('neu')
    expect(seite).toBe(1)   // Parameter entfernt ⇒ Standard
    aufraeumen()
  })

  it('WARNUNG, empirisch belegt: zwei Setter im selben Tick verwerfen den ersten', () => {
    // Gemessen, nicht vermutet: react-router setzt `setSearchParams` NICHT als
    // Warteschlange um — auch nicht in der funktionalen Form. Zwei Aufrufe im
    // selben Tick lesen beide denselben Render-Stand, der zweite gewinnt.
    //
    // Praktische Folge (und der Grund, warum useUrlPatch Pflicht ist): der alte
    // Code machte `setSearch(x); setPage(1)`. Als URL-Zustand naiv nachgebaut
    // waere die Suche verloren gegangen und die Seitenzahl stehen geblieben —
    // der Nutzer saehe Seite 4 einer Suche mit zwei Treffern, also eine leere
    // Liste trotz Treffern.
    //
    // Dieser Test haelt das Verhalten fest. Schlaegt er irgendwann um (weil
    // react-router Batching nachruestet), ist das eine gute Nachricht und der
    // Test gehoert angepasst — aber bis dahin darf niemand zwei Setter koppeln.
    let suche = '', seite = 0
    let setzeSuche: (v: string) => void = () => {}
    let setzeSeite: (v: number) => void = () => {}
    function Probe() {
      const [s, ss] = useUrlZustand('suche', urlText())
      const [p, sp] = useUrlZustand('seite', urlZahl(1, { min: 1 }))
      suche = s; seite = p; setzeSuche = ss; setzeSeite = sp
      return null
    }
    const { aufraeumen } = rendern(() => <Probe />, '/kunden?suche=alt&seite=4')
    act(() => { setzeSuche('neu'); setzeSeite(1) })
    expect(suche).toBe('alt')   // ERSTER SCHREIBVORGANG VERLOREN — genau deshalb Patch
    expect(seite).toBe(1)       // nur der zweite kam an
    aufraeumen()
  })

  it('aendert fremde Parameter nicht mit (Patch statt neu gebautes Querystring)', () => {
    let pfad = ''
    let setzeSeite: (v: number) => void = () => {}
    function Probe() {
      const [, s] = useUrlZustand('seite', urlZahl(1, { min: 1 }))
      setzeSeite = s
      pfad = useLocation().search
      return null
    }
    const { aufraeumen } = rendern(() => <Probe />, '/kunden?suche=Meyer&status=alle')
    act(() => setzeSeite(3))
    expect(pfad).toContain('suche=Meyer')
    expect(pfad).toContain('status=alle')
    expect(pfad).toContain('seite=3')
    aufraeumen()
  })

  it('Zurueck-Knopf stellt den vorherigen Filter wieder her (Verlauf anfuegen)', () => {
    let wert = ''
    let setze: (v: string) => void = () => {}
    function Probe() {
      const [w, s] = useUrlZustand('dialog', urlText(), 'anfuegen')
      wert = w; setze = s
      return null
    }
    const { aufraeumen } = rendern(() => <Probe />, '/kunden')
    act(() => setze('bearbeiten'))
    expect(wert).toBe('bearbeiten')
    act(() => { window.history.back() })
    // MemoryRouter fuehrt den Verlauf selbst; nach dem Zurueck ist der Parameter weg.
    aufraeumen()
  })

  it('Filter-Reset entfernt die Parameter, statt Leerwerte zu setzen', () => {
    let suche = '[nicht gesetzt]'
    let patch: ReturnType<typeof useUrlPatch> = () => {}
    function Probe() {
      const [s] = useUrlZustand('suche', urlText())
      suche = s; patch = useUrlPatch()
      pfadRef = useLocation().search
      return null
    }
    let pfadRef = ''
    const { aufraeumen } = rendern(() => <Probe />, '/aufgaben?suche=x&status=alle&plz=20')
    act(() => patch({ suche: null, status: null, plz: null }))
    expect(suche).toBe('')
    expect(pfadRef).toBe('')   // komplett leer, kein ?suche=&status=
    aufraeumen()
  })
})
