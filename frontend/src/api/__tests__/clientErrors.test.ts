import { afterEach, describe, expect, it, vi } from 'vitest'
import { reportClientError } from '../clientErrors'

describe('reportClientError (FE-L15)', () => {
  afterEach(() => vi.restoreAllMocks())

  it('POSTet Meldung + Stack best-effort an /client-errors', async () => {
    const fetchMock = vi.fn().mockResolvedValue(new Response(null, { status: 204 }))
    vi.stubGlobal('fetch', fetchMock)

    reportClientError(new Error('kaputt'), 'in Foo\n in App')

    expect(fetchMock).toHaveBeenCalledTimes(1)
    const [url, init] = fetchMock.mock.calls[0]
    expect(String(url)).toMatch(/\/client-errors$/)
    expect(init.method).toBe('POST')
    expect(init.keepalive).toBe(true)
    const body = JSON.parse(init.body as string)
    expect(body.message).toBe('kaputt')
    expect(body.componentStack).toBe('in Foo\n in App')
    expect(typeof body.stack).toBe('string')
    vi.unstubAllGlobals()
  })

  it('wirft NIE — ein Fetch-Fehler darf den Boundary nicht stören', () => {
    vi.stubGlobal('fetch', vi.fn().mockImplementation(() => { throw new Error('offline') }))
    expect(() => reportClientError(new Error('x'), null)).not.toThrow()
    vi.unstubAllGlobals()
  })
})
