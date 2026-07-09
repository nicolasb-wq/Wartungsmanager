// In-Memory-Implementierung der CustomersApi — exakt dieselbe Schnittstelle wie
// später das echte Backend, damit der Austausch (api/index.ts) ein Einzeiler ist.
// Suche/Pagination/Soft-Delete hier implementiert = per Vitest testbar.
import type { Customer, CustomerInput, CustomersApi, Paged } from './types'

export function createMockStore(seed: Customer[] = defaultSeed()): CustomersApi & {
  _all(): Customer[]
} {
  let data = [...seed]
  const deleted = new Set<string>()

  return {
    async get(id) {
      return data.find((c) => c.id === id && !deleted.has(id)) ?? null
    },
    async list(search, page, pageSize = 10): Promise<Paged<Customer>> {
      const q = search.trim().toLowerCase()
      const filtered = data
        .filter((c) => !deleted.has(c.id))
        .filter(
          (c) =>
            q === '' ||
            c.displayName.toLowerCase().includes(q) ||
            (c.city ?? '').toLowerCase().includes(q) ||
            (c.postalCode ?? '').startsWith(q),
        )
        .sort((a, b) => a.displayName.localeCompare(b.displayName, 'de'))
      const start = (page - 1) * pageSize
      return {
        items: filtered.slice(start, start + pageSize),
        page,
        pageSize,
        total: filtered.length,
      }
    },
    async create(input: CustomerInput) {
      const c: Customer = { id: crypto.randomUUID(), ...input }
      data.push(c)
      return c
    },
    async update(id, input) {
      const idx = data.findIndex((c) => c.id === id && !deleted.has(id))
      if (idx < 0) throw new Error('Kunde nicht gefunden.')
      data[idx] = { id, ...input }
      return data[idx]
    },
    async remove(id) {
      if (!data.some((c) => c.id === id)) throw new Error('Kunde nicht gefunden.')
      deleted.add(id)   // Soft-Delete: bleibt im Store, verschwindet aus Listen
    },
    _all: () => data,
  }
}

function defaultSeed(): Customer[] {
  const mk = (n: string, plz: string, ort: string, mail: string | null = null): Customer => ({
    id: crypto.randomUUID(),
    displayName: n,
    email: mail,
    phone: null,
    street: null,
    postalCode: plz,
    city: ort,
    emailConsent: mail !== null,
    notes: null,
  })
  return [
    mk('Bäckerei Petersen', '20095', 'Hamburg', 'info@petersen-hh.de'),
    mk('WEG Elbchaussee 12', '22763', 'Hamburg'),
    mk('Familie Yilmaz', '21073', 'Hamburg', 'yilmaz@mail.de'),
    mk('Gasthof Alte Mühle', '21335', 'Lüneburg'),
    mk('Dr. Krüger Zahnarztpraxis', '20144', 'Hamburg', 'praxis@krueger.de'),
    mk('Hansen Immobilien GmbH', '22765', 'Hamburg'),
    mk('Familie Öztürk', '21029', 'Hamburg'),
    mk('Kita Sonnenblume', '22111', 'Hamburg', 'leitung@kita-sonnenblume.de'),
    mk('Autohaus Brandt', '21337', 'Lüneburg'),
    mk('Familie Schmidt-Weber', '20535', 'Hamburg'),
    mk('Pension Seeblick', '23570', 'Lübeck'),
    mk('Malermeister Johannsen', '22587', 'Hamburg', 'kontakt@johannsen.de'),
  ]
}
