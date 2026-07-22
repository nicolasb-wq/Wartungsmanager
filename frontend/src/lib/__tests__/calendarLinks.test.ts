// @vitest-environment node
import { describe, expect, it } from 'vitest'
import { calendarSubscribeLinks } from '../calendarLinks'

describe('calendarSubscribeLinks (ADR-0047)', () => {
  const feed = 'https://wartung.example.de/feed/abc-123.ics'

  it('Apple: https → webcal-Schema (öffnet die Kalender-App)', () => {
    expect(calendarSubscribeLinks(feed).apple).toBe('webcal://wartung.example.de/feed/abc-123.ics')
  })

  it('Apple: auch http wird zu webcal (Dev/HTTP)', () => {
    expect(calendarSubscribeLinks('http://localhost:5173/feed/x.ics').apple)
      .toBe('webcal://localhost:5173/feed/x.ics')
  })

  it('Google: render?cid mit ENCODEDtem webcal-URL', () => {
    const g = calendarSubscribeLinks(feed).google
    expect(g.startsWith('https://calendar.google.com/calendar/render?cid=')).toBe(true)
    expect(g).toContain(encodeURIComponent('webcal://wartung.example.de/feed/abc-123.ics'))
  })

  it('Outlook: OWA-Abo-Dialog mit encodetem Feed-URL + Kalendername', () => {
    const o = calendarSubscribeLinks(feed, 'Meine Wartungen').outlook
    expect(o).toContain('outlook.live.com')
    expect(o).toContain('rru=addsubscription')
    expect(o).toContain(`url=${encodeURIComponent(feed)}`)
    expect(o).toContain(`name=${encodeURIComponent('Meine Wartungen')}`)
  })

  it('Kalendername hat einen sinnvollen Default', () => {
    expect(calendarSubscribeLinks(feed).outlook).toContain(encodeURIComponent('Wartungstermine'))
  })
})
