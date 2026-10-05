// WM-01 — Wächter über die Sicherheits-Header.
//
// Zweck 1: die Richtlinie darf nicht still aufgeweicht werden ('unsafe-inline'
//          oder 'unsafe-eval' bei script-src wäre das Ende des Schutzes).
// Zweck 2: deploy/Caddyfile ist eine HANDKOPIE der Werte aus
//          security-headers.mjs (Caddy kann kein JS lesen). Dieser Test schlägt
//          an, sobald beide auseinanderlaufen — der Fall, in dem Produktion
//          eine andere Richtlinie fährt als jeder Test.
import { describe, it, expect } from 'vitest'
import { readFileSync } from 'node:fs'
import { fileURLToPath } from 'node:url'
import {
  CSP_DIRECTIVES, PERMISSIONS_POLICY_FEATURES,
  cspValue, permissionsPolicyValue, securityHeaders,
} from '../../../security-headers.mjs'

const caddyfile = readFileSync(
  fileURLToPath(new URL('../../../../deploy/Caddyfile', import.meta.url)),
  'utf8',
)

describe('WM-01 Sicherheits-Header', () => {
  it('verbietet Inline-Script und eval — der Kern des Schutzes', () => {
    const scriptSrc = (CSP_DIRECTIVES as Record<string, string[]>)['script-src']
    expect(scriptSrc).toEqual(["'self'"])
    expect(cspValue()).not.toContain("'unsafe-eval'")
    // 'unsafe-inline' darf AUSSCHLIESSLICH bei style-src stehen.
    const mitUnsafeInline = Object.entries(CSP_DIRECTIVES as Record<string, string[]>)
      .filter(([, werte]) => werte.includes("'unsafe-inline'"))
      .map(([name]) => name)
    expect(mitUnsafeInline).toEqual(['style-src'])
  })

  it('erlaubt genau das, was die App nachweislich braucht', () => {
    const d = CSP_DIRECTIVES as Record<string, string[]>
    // Unterschrift als data:-URL, Mangel-/Wartungsfotos als blob:-Object-URL.
    expect(d['img-src']).toContain('data:')
    expect(d['img-src']).toContain('blob:')
    // Service Worker und Manifest explizit (Safari löste worker-src über child-src auf).
    expect(d['worker-src']).toEqual(["'self'"])
    expect(d['manifest-src']).toEqual(["'self'"])
    // Clickjacking- und base-Hijacking-Schutz.
    expect(d['frame-ancestors']).toEqual(["'none'"])
    expect(d['base-uri']).toEqual(["'self'"])
    expect(d['object-src']).toEqual(["'none'"])
  })

  it('setzt kein upgrade-insecure-requests (bricht WM_DOMAIN=:80 und vite preview)', () => {
    expect(cspValue()).not.toContain('upgrade-insecure-requests')
  })

  it('laesst Kamera und Mikrofon fuer den eigenen Origin zu', () => {
    const f = PERMISSIONS_POLICY_FEATURES as Record<string, string[]>
    // microphone=() wuerde den Diktier-Knopf (ADR-0054, Web-Speech-API) abschalten.
    expect(f['microphone']).toEqual(['self'])
    // camera=() koennte den <input capture>-Pfad auf Android still abschalten.
    expect(f['camera']).toEqual(['self'])
    // Ungenutzte Faehigkeiten bleiben komplett zu.
    expect(f['geolocation']).toEqual([])
    expect(f['payment']).toEqual([])
    expect(f['usb']).toEqual([])
  })

  it('report-only-Modus meldet statt zu blockieren', () => {
    expect(Object.keys(securityHeaders('report-only')))
      .toContain('Content-Security-Policy-Report-Only')
    expect(Object.keys(securityHeaders('enforce')))
      .toContain('Content-Security-Policy')
    // Gleiche Richtlinie, nur anderer Header-Name.
    expect(securityHeaders('report-only')['Content-Security-Policy-Report-Only'])
      .toBe(securityHeaders('enforce')['Content-Security-Policy'])
  })

  it('deploy/Caddyfile fuehrt WORTGLEICH dieselbe Richtlinie', () => {
    expect(caddyfile).toContain(`Content-Security-Policy "${cspValue()}"`)
    expect(caddyfile).toContain(`Permissions-Policy "${permissionsPolicyValue()}"`)
  })

  it('deploy/Caddyfile schaltet die CSP scharf, nicht nur report-only', () => {
    // Haengengebliebener Report-Only-Betrieb ist der wahrscheinlichste Weg,
    // wie dieser Punkt unbemerkt wieder zahnlos wird.
    expect(caddyfile).not.toContain('Content-Security-Policy-Report-Only')
  })
})
