// Interne Vorschau-Seite der Design-Phase-0-Primitive (Route /ui-preview, NICHT in der Navigation).
// Dient dem visuellen Abnehmen; kein Produktfeature. Kann später entfernt werden.
import { useState } from 'react'
import { Search, Plus, Trash2 } from 'lucide-react'
import {
  Button, Field, Input, Select, Textarea, Card, CardKicker, CardTitle, CardBody, CardMeta,
  Metric, Tabs, TabPanel, Dialog, DataTable,
} from '../ui'
import StatusBadge from '../components/StatusBadge'
import { useUrlZustand, urlAuswahl } from '../lib/urlZustand'

function Block({ title, children }: { title: string; children: React.ReactNode }) {
  return (
    <section className="space-y-3">
      <h2 className="text-lg font-semibold text-(--color-ink)">{title}</h2>
      <div className="flex flex-wrap items-start gap-3">{children}</div>
    </section>
  )
}

const ROWS = [
  { id: '1', nr: 'WA-1042', kunde: 'Müller GmbH', ort: '50667 Köln', betrag: '412,80 €' },
  { id: '2', nr: 'WA-1043', kunde: 'Bauer Wohnbau', ort: '40210 Düsseldorf', betrag: '1.190,00 €' },
  { id: '3', nr: 'WA-1044', kunde: 'Stadtwerke', ort: '53111 Bonn', betrag: '96,50 €' },
]

/** Die Tab-Kennungen der Vorschau. Tabs.onChange liefert `string`; der Codec
 *  validiert beim Lesen, ein unbekannter Wert landet also wieder auf 'a'. */
const VORSCHAU_TABS = ['a', 'b', 'c'] as const
type VorschauTab = (typeof VORSCHAU_TABS)[number]

export default function UiPreview() {
  // WM-02 (Design-Regel 3): „aktiver Tab" ist in der Regel ausdruecklich genannt.
  // Tabs.tsx ist von aussen kontrolliert, also wechselt nur der Besitzer des Wertes.
  const [tab, setTab] = useUrlZustand('tab', urlAuswahl(VORSCHAU_TABS, 'a'))
  const [dlg, setDlg] = useState(false)
  return (
    <div className="mx-auto max-w-4xl space-y-8">
      <div>
        <h1 className="text-2xl font-semibold text-(--color-ink)">Design-Phase 0 — Primitive</h1>
        <p className="text-sm text-(--color-ink-muted)">Überschriften in Archivo · Petrol-Akzent · Tokens aus tokens.css. Nur Vorschau.</p>
      </div>

      <Block title="Button">
        <Button>Primär</Button>
        <Button variant="secondary">Sekundär</Button>
        <Button variant="ghost">Ghost</Button>
        <Button variant="danger" leadingIcon={<Trash2 size={16} />}>Löschen</Button>
        <Button loading>Speichert…</Button>
        <Button disabled>Deaktiviert</Button>
        <Button leadingIcon={<Plus size={16} />}>Neuer Auftrag</Button>
        <Button iconOnly aria-label="Suchen" variant="secondary"><Search size={18} /></Button>
        <Button size="sm">Klein</Button>
        <Button size="lg">Groß</Button>
      </Block>

      <Block title="Status">
        <StatusBadge tone="ok" label="Im Plan" />
        <StatusBadge tone="due" label="Fällig" />
        <StatusBadge tone="over" label="Überfällig" />
        <StatusBadge tone="info" label="Offen" />
        <StatusBadge tone="active" label="In Arbeit" />
        <StatusBadge tone="idle" label="Archiviert" />
      </Block>

      <Block title="Metric (KPI)">
        <Card className="w-56"><Metric value="18" label="Aufträge" sub="12 Wartungen, 6 Störungen" /></Card>
        <Card className="w-56"><Metric value="21.940 €" label="Überfällig" sub="6 Rechnungen > 30 Tage" tone="over" /></Card>
        <Card className="w-56"><Metric value="94 %" label="Termingerecht" sub="letzte 90 Tage" tone="ok" /></Card>
      </Block>

      <Block title="Card">
        <Card elevation="sm" className="w-64">
          <CardKicker>Wartungsvertrag</CardKicker>
          <CardTitle>Müller GmbH</CardTitle>
          <CardBody>Jahreswartung Heizzentrale · VDI 6022</CardBody>
          <CardMeta>Fällig 31.07.2026</CardMeta>
        </Card>
      </Block>

      <Block title="Formularfelder">
        <div className="w-full max-w-sm space-y-3">
          <Field label="Kunde" hint="Firmenname oder Nummer">
            {({ id, describedBy }) => <Input id={id} aria-describedby={describedBy} placeholder="z. B. Müller GmbH" />}
          </Field>
          <Field label="Priorität">
            {({ id }) => <Select id={id}><option>Normal</option><option>Hoch</option></Select>}
          </Field>
          <Field label="Notiz" error="Bitte ausfüllen">
            {({ id, describedBy, invalid }) => <Textarea id={id} aria-describedby={describedBy} aria-invalid={invalid} />}
          </Field>
        </div>
      </Block>

      <Block title="Tabs">
        <div className="w-full">
          <Tabs value={tab} onChange={(id) => setTab(id as VorschauTab)} aria-label="Beispiel"
            tabs={[{ id: 'a', label: 'Übersicht' }, { id: 'b', label: 'Checkliste' }, { id: 'c', label: 'Material' }]} />
          <div className="pt-3">
            {tab === 'a' && <TabPanel id="a"><p className="text-sm text-(--color-ink-muted)">Übersicht-Inhalt.</p></TabPanel>}
            {tab === 'b' && <TabPanel id="b"><p className="text-sm text-(--color-ink-muted)">Checklisten-Inhalt.</p></TabPanel>}
            {tab === 'c' && <TabPanel id="c"><p className="text-sm text-(--color-ink-muted)">Material-Inhalt.</p></TabPanel>}
          </div>
        </div>
      </Block>

      <Block title="DataTable (breit: Tabelle · schmal: Karten)">
        <div className="w-full">
          <DataTable rows={ROWS} keyOf={(r) => r.id}
            columns={[
              { key: 'nr', header: 'Nr.', render: (r) => r.nr, mono: true },
              { key: 'kunde', header: 'Kunde', render: (r) => r.kunde },
              { key: 'ort', header: 'PLZ / Ort', render: (r) => r.ort, mono: true },
              { key: 'betrag', header: 'Betrag', render: (r) => r.betrag, align: 'right', mono: true },
            ]} />
        </div>
      </Block>

      <Block title="Dialog">
        <Button onClick={() => setDlg(true)}>Dialog öffnen</Button>
        <Dialog open={dlg} onClose={() => setDlg(false)} title="Auftrag löschen?"
          actions={<>
            <Button variant="secondary" onClick={() => setDlg(false)}>Abbrechen</Button>
            <Button variant="danger" onClick={() => setDlg(false)}>Löschen</Button>
          </>}>
          Dieser Vorgang kann nicht rückgängig gemacht werden.
        </Dialog>
      </Block>
    </div>
  )
}
