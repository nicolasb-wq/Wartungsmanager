// In-Memory-Implementierung der CustomersApi — exakt dieselbe Schnittstelle wie
// später das echte Backend, damit der Austausch (api/index.ts) ein Einzeiler ist.
// Suche/Pagination/Soft-Delete hier implementiert = per Vitest testbar.
import type { Customer, CustomerInput, CustomersApi, ImportResult, Paged, RetentionInfo } from './types'

export function createMockStore(seed: Customer[] = defaultSeed()): CustomersApi & {
  _all(): Customer[]
} {
  let data = [...seed]
  const deleted = new Set<string>()

  return {
    async get(id) {
      return data.find((c) => c.id === id && !deleted.has(id)) ?? null
    },
    async list(search, page, pageSize = 20): Promise<Paged<Customer>> {   // Default wie HTTP-Client (20)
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
    async anonymize(id) {
      // DSGVO (ADR-0025): PII überschreiben + soft-deleten. Demo-Parität zum Backend:
      // Name maskiert, Kontaktdaten weg, Kunde verschwindet aus den Listen.
      const idx = data.findIndex((c) => c.id === id)
      if (idx < 0) throw new Error('Kunde nicht gefunden.')
      data[idx] = {
        id, displayName: 'Gelöschter Kunde', email: null, phone: null,
        street: null, postalCode: null, city: null, emailConsent: false, notes: null,
      }
      deleted.add(id)
    },
    async exportData(id) {
      // DSGVO-Auskunft (ADR-0029): Demo-Parität — Stammdaten des Kunden als JSON.
      // Objekte/Historie/Versand kennt der Store nicht; das prüft der Real-Modus.
      const c = data.find((x) => x.id === id)
      if (!c) throw new Error('Kunde nicht gefunden.')
      const doc = {
        exportedAt: new Date().toISOString(),
        customer: c,
        properties: [],
        maintenanceHistory: [],
        notifications: [],
      }
      return new Blob([JSON.stringify(doc, null, 2)], { type: 'application/json' })
    },
    async exportPdf(id) {
      // DSGVO-Auskunft als PDF (ADR-0042): Demo-Parität — das echte HTML→PDF-Rendering
      // (Chromium) prüft der Real-Modus/Backend-Test; hier nur ein PDF-Blob mit Magic.
      const c = data.find((x) => x.id === id)
      if (!c) throw new Error('Kunde nicht gefunden.')
      return new Blob([`%PDF-1.4 DSGVO-Auskunft ${c.displayName}`], { type: 'application/pdf' })
    },
    async retentionCandidates(): Promise<RetentionInfo> {
      // Demo: soft-gelöschte, noch nicht anonymisierte Kunden. Der Fristen-Vergleich
      // (deleted_at älter als N Jahre) sitzt im Backend; der Mock kennt keine Zeitstempel.
      const customers = data
        .filter((c) => deleted.has(c.id) && c.displayName !== 'Gelöschter Kunde')
        .map((c) => ({ id: c.id, displayName: c.displayName, deletedAt: null }))
      return { retentionYears: 10, cutoff: new Date().toISOString(), customers }
    },

    async exportCsv() {
      // Demo-CSV (Name;PLZ;Ort;E-Mail), UTF-8-BOM + CRLF wie das Backend. Die
      // exakte Spalten-/Quoting-Parität prüft der Durchstich im Real-Modus.
      const esc = (v: string) =>
        /[;"\n\r]/.test(v) ? '"' + v.replace(/"/g, '""') + '"' : v
      const lines = ['Name;PLZ;Ort;E-Mail']
      for (const c of data.filter((x) => !deleted.has(x.id)))
        lines.push([c.displayName, c.postalCode ?? '', c.city ?? '', c.email ?? '']
          .map((v) => esc(v)).join(';'))
      return new Blob(['﻿' + lines.join('\r\n') + '\r\n'], { type: 'text/csv;charset=utf-8' })
    },

    async importCsv(file: File): Promise<ImportResult> {
      // Minimaler Parser mit der Backend-Semantik: Header mit Name/PLZ/Ort,
      // leerer Name = Fehler, Duplikat (Name+PLZ) = übersprungen.
      const text = (await file.text()).replace(/^﻿/, '')
      const rows = text.split(/\r?\n/).filter((l) => l.trim() !== '')
      if (rows.length === 0) return { imported: 0, skipped: 0, errors: [] }
      const header = rows[0].split(';').map((h) => h.trim().toLowerCase())
      const col = (name: string) => header.findIndex((h) => h.startsWith(name))
      const iName = col('name') >= 0 ? col('name') : col('kunde')
      const iPlz = col('plz'), iOrt = col('ort'), iMail = col('mail') >= 0 ? col('mail') : col('e-mail')

      let imported = 0, skipped = 0
      const errors: string[] = []
      const key = (n: string, p: string) => `${n.toLowerCase()}|${p}`
      const seen = new Set(data.filter((c) => !deleted.has(c.id))
        .map((c) => key(c.displayName, c.postalCode ?? '')))

      for (let r = 1; r < rows.length; r++) {
        const cells = rows[r].split(';')
        const name = (iName >= 0 ? cells[iName] ?? '' : '').trim()
        const plz = (iPlz >= 0 ? cells[iPlz] ?? '' : '').trim()
        if (name === '') { skipped++; errors.push(`Zeile ${r + 1} (Name): Der Name darf nicht leer sein.`); continue }
        if (seen.has(key(name, plz))) { skipped++; continue }
        seen.add(key(name, plz))
        data.push({
          id: crypto.randomUUID(), displayName: name,
          email: iMail >= 0 ? (cells[iMail]?.trim() || null) : null, phone: null,
          street: null, postalCode: plz || null,
          city: iOrt >= 0 ? (cells[iOrt]?.trim() || null) : null,
          emailConsent: false, notes: null,
        })
        imported++
      }
      return { imported, skipped, errors }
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
