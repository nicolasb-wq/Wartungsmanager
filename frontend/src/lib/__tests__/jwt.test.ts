import { describe, expect, it } from 'vitest'
import { subjectFromJwt } from '../jwt'

// Base64URL-Encode (wie ein echtes JWT), damit der Test denselben Weg geht wie der Server.
function makeJwt(payload: Record<string, unknown>): string {
  const b64 = (o: unknown) =>
    btoa(JSON.stringify(o)).replace(/\+/g, '-').replace(/\//g, '_').replace(/=+$/, '')
  return `${b64({ alg: 'HS256', typ: 'JWT' })}.${b64(payload)}.signatur-egal`
}

describe('subjectFromJwt (autoritative Identität für Tenant-Isolation)', () => {
  it('liest den sub-Claim (User-Id)', () => {
    expect(subjectFromJwt(makeJwt({ sub: 'user-42', org: 'org-1' }))).toBe('user-42')
  })

  it('unterscheidet verschiedene Nutzer', () => {
    const a = subjectFromJwt(makeJwt({ sub: 'a' }))
    const b = subjectFromJwt(makeJwt({ sub: 'b' }))
    expect(a).toBe('a'); expect(b).toBe('b'); expect(a).not.toBe(b)
  })

  it('liefert null bei fehlendem/leerem/ungültigem Token', () => {
    expect(subjectFromJwt(null)).toBeNull()
    expect(subjectFromJwt(undefined)).toBeNull()
    expect(subjectFromJwt('')).toBeNull()
    expect(subjectFromJwt('kein.jwt')).toBeNull()          // kein Payload-Teil dekodierbar
    expect(subjectFromJwt('a.b.c')).toBeNull()             // b ist kein gültiges base64-JSON
    expect(subjectFromJwt(makeJwt({ org: 'x' }))).toBeNull() // kein sub
    expect(subjectFromJwt(makeJwt({ sub: 42 }))).toBeNull()  // sub kein String
    expect(subjectFromJwt(makeJwt({ sub: '' }))).toBeNull()  // leerer sub
  })
})
