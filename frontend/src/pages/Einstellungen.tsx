// C3 (AP 5.3): Einstellungen — vorerst das Kalender-Abo (ICS-Feed pro Nutzer).
// Zeigt die persönliche Feed-URL zum Abonnieren in Google/Outlook/Apple Kalender,
// mit Kopieren und Rotieren (macht alte URLs ungültig). Weitere Bereiche (z. B.
// Benutzerverwaltung) kommen hier dazu.
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { useEffect, useState } from 'react'
import { Link } from 'react-router-dom'
import { auditApi, companyProfileApi, customersApi, feedApi, jobsApi, legalApi, orgSettingsApi, usersApi } from '../api'
import { calendarSubscribeLinks } from '../lib/calendarLinks'
import { useUrlZustand, urlZahl } from '../lib/urlZustand'
import { formatLeadDays, parseLeadDays, sameLeadDays } from '../lib/reminderLeadDays'
import { parseEuroToCents } from '../lib/money'
import { buildAgb, buildDatenschutz, buildImpressum, type LegalTemplateData } from '../lib/legalTemplates'
import { useAuth } from '../auth/AuthContext'
import { ListSkeleton, LoadError } from '../components/ListStates'
import { ApiError } from '../api/http/client'
import type { CompanyProfile, DigestPreview, LegalTexts, OrgSettings, ReminderRun, UserRole, UserRow } from '../api/types'
import { ASSIGNABLE_ROLES, ROLE_LABEL } from '../lib/roles'

const PROTOKOLL_SEITE = 20

// Vergebbare Rollen (Konzept: 6, inkl. „Kunde" seit Etappe B — verlangt beim Anlegen eine
// Kundenauswahl, siehe unten). Labels/Reihenfolge zentral aus lib/roles, damit Shell und
// Verwaltung nie auseinanderlaufen.
const ROLLEN: { value: UserRole; label: string }[] =
  ASSIGNABLE_ROLES.map((value) => ({ value, label: ROLE_LABEL[value] }))

export default function Einstellungen() {
  const { isAdmin, isOffice } = useAuth()
  return (
    <section className="mx-auto max-w-2xl">
      <h1 className="text-xl font-semibold">Einstellungen</h1>
      <KalenderAbo />
      {isOffice && <TechnikerHinweis />}
      {isAdmin && <VersandEinstellungen />}
      {isAdmin && <BetriebsAngaben />}
      {isAdmin && <Rechtstexte />}
      {isAdmin && <AngebotEinstellungen />}
      {isAdmin && <Benutzerverwaltung />}
      {isAdmin && <Datenaufbewahrung />}
      {isAdmin && <Aktivitaetsprotokoll />}
      {isAdmin && <BetriebLoeschen />}
    </section>
  )
}

// Design-System Schritt 3: Die Techniker-Übersicht ist nicht mehr eigener Menüpunkt,
// sondern über die Einstellungen erreichbar (Büro/Admin).
function TechnikerHinweis() {
  return (
    <div className="mt-6 rounded-lg border border-(--color-line) bg-(--color-surface-raised) p-4">
      <h2 className="font-semibold">Techniker</h2>
      <p className="mt-1 text-sm text-(--color-ink-muted)">
        Auslastung und Wochenkapazität der Techniker ansehen und pflegen.
      </p>
      <Link to="/techniker" className="mt-2 inline-block text-sm text-(--color-accent) hover:underline">
        Techniker-Übersicht öffnen →
      </Link>
    </div>
  )
}

// ADR-0035: Datenaufbewahrung — Bericht über soft-gelöschte Kunden jenseits der
// Aufbewahrungsfrist; die Anonymisierung stößt der Admin je Kandidat bewusst an
// (unwiderruflich). Kein automatischer Massen-Löschlauf.
function Datenaufbewahrung() {
  const qc = useQueryClient()
  const retentionQ = useQuery({ queryKey: ['retention'], queryFn: customersApi.retentionCandidates })
  const { data, isPending } = retentionQ
  const anonymize = useMutation({
    mutationFn: (id: string) => customersApi.anonymize(id),
    onSuccess: () => qc.invalidateQueries({ queryKey: ['retention'] }),
  })

  return (
    <div className="mt-6 rounded-lg border border-(--color-line) bg-(--color-surface-raised) p-4">
      <h2 className="font-semibold">Datenaufbewahrung</h2>
      <p className="mt-1 text-sm text-(--color-ink-muted)">
        Gelöschte Kunden, deren Löschung länger als{' '}
        <strong>{data?.retentionYears ?? 10} Jahre</strong> zurückliegt, sollten anonymisiert
        werden (Datenminimierung). Die Anonymisierung ist <strong>unwiderruflich</strong> — bitte
        je Kunde bewusst bestätigen.
      </p>

      {isPending && <p role="status" className="mt-3 text-sm text-(--color-ink-muted)">Lädt …</p>}
      {retentionQ.isError && (
        <p role="alert" className="mt-3 text-sm text-(--color-overdue)">
          Die Aufbewahrungsliste konnte nicht geladen werden.{' '}
          <button type="button" onClick={() => void retentionQ.refetch()} className="underline">Erneut versuchen</button>
        </p>
      )}
      {data && data.customers.length === 0 && (
        <p className="mt-3 text-sm text-(--color-ink-muted)">Keine Kunden zur Anonymisierung fällig.</p>
      )}
      {anonymize.isError && (
        <p role="alert" className="mt-2 text-sm text-(--color-overdue)">Anonymisierung fehlgeschlagen.</p>
      )}

      <ul className="mt-3 divide-y divide-(--color-line)">
        {data?.customers.map((c) => (
          <li key={c.id} className="flex items-center justify-between gap-2 py-2 text-sm">
            <span>
              <span className="font-medium">{c.displayName}</span>
              {c.deletedAt && (
                <span className="block text-xs text-(--color-ink-muted)">
                  gelöscht am {new Date(c.deletedAt).toLocaleDateString('de-DE')}
                </span>
              )}
            </span>
            <button
              disabled={anonymize.isPending}
              onClick={() => {
                if (confirm(`„${c.displayName}" jetzt DSGVO-anonymisieren?\n\n`
                  + 'Alle personenbezogenen Daten werden unwiderruflich entfernt.'))
                  anonymize.mutate(c.id)
              }}
              className="rounded border border-(--color-overdue) px-2 py-1 text-xs font-medium text-(--color-overdue) hover:bg-(--color-overdue) hover:text-(--color-on-strong) disabled:opacity-40">
              Anonymisieren
            </button>
          </li>
        ))}
      </ul>
    </div>
  )
}

function Aktivitaetsprotokoll() {
  // WM-02 (Design-Regel 3): Seitenzahl in die URL. Eigener Schluessel
  // `protokollSeite`, weil die Einstellungsseite mehrere Abschnitte traegt und
  // ein generisches `seite` spaeter mit einem zweiten Abschnitt kollidieren wuerde.
  const [page, setPage] = useUrlZustand('protokollSeite', urlZahl(1, { min: 1, max: 9999 }))
  const auditQ = useQuery({
    queryKey: ['audit', page],
    queryFn: () => auditApi.list(page, PROTOKOLL_SEITE),
  })
  const { data, isPending, isError } = auditQ
  const totalPages = data ? Math.max(1, Math.ceil(data.total / PROTOKOLL_SEITE)) : 1

  return (
    <div className="mt-6 rounded-lg border border-(--color-line) bg-(--color-surface-raised) p-4">
      <h2 className="font-semibold">Aktivitätsprotokoll</h2>
      <p className="mt-1 text-sm text-(--color-ink-muted)">
        Revisionssicher (nur anfügen): wer hat wann was geändert — Scharfschalten,
        Benutzer, abgeschlossene Protokolle, Verkaufschancen.
      </p>

      {isPending && <p role="status" className="mt-3 text-sm text-(--color-ink-muted)">Lädt …</p>}
      {isError && (
        <p role="alert" className="mt-3 text-sm text-(--color-overdue)">
          Protokoll konnte nicht geladen werden.{' '}
          <button type="button" onClick={() => void auditQ.refetch()} className="underline">Erneut versuchen</button>
        </p>
      )}
      {data?.items.length === 0 && (
        <p className="mt-3 text-sm text-(--color-ink-muted)">Noch keine Einträge.</p>
      )}

      <ul className="mt-3 divide-y divide-(--color-line)">
        {data?.items.map((e) => (
          <li key={e.id} className="py-2 text-sm">
            <div className="flex flex-wrap items-baseline justify-between gap-x-2">
              <span className="font-medium">{e.summary}</span>
              <span className="text-xs text-(--color-ink-muted)">
                {new Date(e.createdAt).toLocaleString('de-DE')}
              </span>
            </div>
            <span className="text-xs text-(--color-ink-muted)">
              {e.actorName ?? 'System'} · {e.action}
            </span>
          </li>
        ))}
      </ul>

      {data && data.total > PROTOKOLL_SEITE && (
        <div className="mt-3 flex items-center justify-between text-sm text-(--color-ink-muted)">
          <span>{data.total} Einträge</span>
          <span className="flex items-center gap-2">
            <button disabled={page <= 1} onClick={() => setPage(page - 1)}
              className="rounded border border-(--color-line) px-2 py-1 disabled:opacity-40">Neuer</button>
            Seite {page} / {totalPages}
            <button disabled={page >= totalPages} onClick={() => setPage(page + 1)}
              className="rounded border border-(--color-line) px-2 py-1 disabled:opacity-40">Älter</button>
          </span>
        </div>
      )}
    </div>
  )
}

function VersandEinstellungen() {
  const { refreshMe } = useAuth()
  const qc = useQueryClient()
  const { data, isPending } = useQuery({ queryKey: ['org-settings'], queryFn: orgSettingsApi.get })
  const [form, setForm] = useState<OrgSettings | null>(null)
  const [leadText, setLeadText] = useState('')
  useEffect(() => { if (data) { setForm(data); setLeadText(formatLeadDays(data.reminderLeadDaysList)) } }, [data])

  const save = useMutation({
    mutationFn: (s: OrgSettings) => orgSettingsApi.update(s),
    // Cache aktualisieren, damit der Angebote-Abschnitt (gleiche Query) nicht mit
    // veralteten Feldern überschreibt. Banner via refreshMe.
    onSuccess: async (s) => { setForm(s); qc.setQueryData(['org-settings'], s); await refreshMe() },
  })
  const [lauf, setLauf] = useState<ReminderRun | null>(null)
  const senden = useMutation({
    mutationFn: () => jobsApi.runReminders(),
    onSuccess: (r) => setLauf(r),
  })
  const [vorschau, setVorschau] = useState<DigestPreview | null>(null)
  const digest = useMutation({
    mutationFn: () => jobsApi.previewDigest(),
    onSuccess: (r) => setVorschau(r),
  })

  if (isPending || !form) {
    return (
      <div className="mt-6 rounded-lg border border-(--color-line) bg-(--color-surface-raised) p-4">
        <h2 className="font-semibold">Versand</h2>
        <p role="status" className="mt-2 text-sm text-(--color-ink-muted)">Lädt …</p>
      </div>
    )
  }

  const leads = parseLeadDays(leadText)
  const leadUngueltig = leads === null
  const leadGeaendert = !data || leads === null || !sameLeadDays(leads, data.reminderLeadDaysList)
  // C2 (ADR-0057): Soll-Kapazität (Termine/Woche), 1..200.
  const kapUngueltig = !(Number.isInteger(form.defaultWeeklyCapacity)
    && form.defaultWeeklyCapacity >= 1 && form.defaultWeeklyCapacity <= 200)
  const kapGeaendert = !data || form.defaultWeeklyCapacity !== data.defaultWeeklyCapacity
  return (
    <div className="mt-6 rounded-lg border border-(--color-line) bg-(--color-surface-raised) p-4">
      <h2 className="font-semibold">Versand</h2>

      <label className="mt-3 flex items-start gap-2 text-sm">
        <input type="checkbox" checked={form.externalMailTestMode} className="mt-0.5"
          onChange={(e) => {
            const an = e.target.checked
            // Scharfschalten (Testmodus AUS) ist bewusst — echte Kunden-E-Mails.
            if (!an && !window.confirm(
              'Testmodus deaktivieren? Erinnerungen gehen danach an ECHTE Kunden. Nur bestätigen, wenn der Betrieb bereit ist.'))
              return
            setForm({ ...form, externalMailTestMode: an })
          }} />
        <span>
          <span className="font-medium">Testmodus</span>
          <span className="block text-(--color-ink-muted)">
            AN: externe Erinnerungen gehen an die Betriebsadresse statt an Kunden (empfohlen im Pilotbetrieb).
          </span>
        </span>
      </label>

      <label className="mt-3 flex items-start gap-2 text-sm">
        <input type="checkbox" checked={form.externalRemindersEnabled} className="mt-0.5"
          onChange={(e) => setForm({ ...form, externalRemindersEnabled: e.target.checked })} />
        <span>
          <span className="font-medium">Externe Erinnerungen aktiv</span>
          <span className="block text-(--color-ink-muted)">Aus: es werden gar keine Kunden-Erinnerungen versendet.</span>
        </span>
      </label>

      <label className="mt-3 block text-sm text-(--color-ink-muted)">
        Erinnerungs-Vorlauf (Tage vor dem Termin)
        <input type="text" inputMode="numeric" value={leadText}
          aria-label="Erinnerungs-Vorlauf in Tagen, mit Komma getrennt"
          onChange={(e) => setLeadText(e.target.value)}
          placeholder="z. B. 7, 2, 1"
          className={`mt-1 block w-48 rounded border px-3 py-2 text-sm bg-(--color-surface) ${
            leadUngueltig ? 'border-(--color-overdue)' : 'border-(--color-line)'}`} />
        <span className="mt-1 block text-xs text-(--color-ink-muted)">
          Je Zahl geht eine Erinnerung raus (1–5 Stufen, je 1–90 Tage). Standard: 7, 2, 1 —
          also eine Woche, zwei Tage und einen Tag vor dem Termin.
        </span>
      </label>

      <label className="mt-3 block text-sm text-(--color-ink-muted)">
        Soll-Kapazität je Techniker (Termine pro Woche)
        <input type="number" min={1} max={200} value={form.defaultWeeklyCapacity}
          aria-label="Standard-Soll-Kapazität in Terminen pro Woche"
          onChange={(e) => setForm({ ...form, defaultWeeklyCapacity: Math.trunc(Number(e.target.value)) || 0 })}
          className={`mt-1 block w-32 rounded border px-3 py-2 text-sm bg-(--color-surface) ${
            kapUngueltig ? 'border-(--color-overdue)' : 'border-(--color-line)'}`} />
        <span className="mt-1 block text-xs text-(--color-ink-muted)">
          Standard für die Auslastungsanzeige (1–200). Je Techniker unter „Benutzer" überschreibbar.
        </span>
      </label>

      <div className="mt-4 flex items-center gap-3">
        <button
          disabled={leadUngueltig || kapUngueltig || save.isPending
            || (data && form.externalMailTestMode === data.externalMailTestMode
              && form.externalRemindersEnabled === data.externalRemindersEnabled
              && !leadGeaendert && !kapGeaendert)}
          onClick={() => save.mutate({ ...form, reminderLeadDaysList: leads ?? form.reminderLeadDaysList })}
          className="rounded bg-(--color-accent) px-3 py-2 text-sm font-medium text-(--color-accent-ink) disabled:opacity-40">
          {save.isPending ? 'Speichert …' : 'Speichern'}
        </button>
        {save.isSuccess && !save.isPending && (
          <span role="status" className="text-sm text-(--color-ok)">Gespeichert ✓</span>
        )}
        {save.isError && (
          <span role="alert" className="text-sm text-(--color-overdue)">
            {save.error instanceof ApiError ? save.error.message : 'Speichern fehlgeschlagen.'}
          </span>
        )}
      </div>

      {/* Erinnerungen auf Knopfdruck: plant + sendet den Lauf sofort für DIESEN
          Betrieb (sonst nächtlich 03:00). Im Testmodus geht alles an die
          Betriebsadresse (Umleitung). */}
      <div className="mt-5 border-t border-(--color-line) pt-4">
        <div className="flex flex-wrap items-center gap-3">
          <button
            disabled={senden.isPending || !form.externalRemindersEnabled}
            onClick={() => { setLauf(null); senden.mutate() }}
            className="rounded border border-(--color-accent) px-3 py-2 text-sm font-medium text-(--color-accent) disabled:opacity-40">
            {senden.isPending ? 'Sende …' : 'Erinnerungen jetzt senden'}
          </button>
          {lauf && (
            // Z-05: `failed` muss sichtbar sein. Der Sendedienst überspringt seit Etappe 1 einzelne
            // Fehlschläge (eine kaputte Adresse blockiert nicht mehr alles dahinter) — dann liest
            // sich ein Lauf ohne diese Zahl wie ein Erfolg, obwohl nichts rausging.
            <span role={lauf.failed > 0 ? 'alert' : undefined}
              className={`text-sm ${lauf.failed > 0 ? 'text-(--color-overdue)' : 'text-(--color-ink-muted)'}`}>
              {lauf.planned} geplant · {lauf.sent} gesendet · {lauf.redirected} umgeleitet (Testmodus) · {lauf.blocked} blockiert
              {lauf.deferred > 0 && ` · ${lauf.deferred} verschoben (Tageslimit — gehen im nächsten Lauf raus)`}
              {lauf.failed > 0 && ` · ${lauf.failed} fehlgeschlagen (bleiben in der Warteschlange)`}
            </span>
          )}
          {senden.isError && (
            <span role="alert" className="text-sm text-(--color-overdue)">
              {senden.error instanceof ApiError ? senden.error.message : 'Senden fehlgeschlagen.'}
            </span>
          )}
        </div>
        {!form.externalRemindersEnabled && (
          <p className="mt-1 text-xs text-(--color-ink-muted)">
            Externe Erinnerungen sind deaktiviert — zum Senden oben aktivieren und speichern.
          </p>
        )}
      </div>

      {/* Wochen-Digest-Vorschau (ADR-0043): zeigt den internen Montags-Überblick der
          eigenen Org auf Knopfdruck — OHNE zu senden. */}
      <div className="mt-5 border-t border-(--color-line) pt-4">
        <div className="flex flex-wrap items-center gap-3">
          <button
            disabled={digest.isPending}
            onClick={() => { setVorschau(null); digest.mutate() }}
            className="rounded border border-(--color-line) px-3 py-2 text-sm font-medium disabled:opacity-40">
            {digest.isPending ? 'Erstelle Vorschau …' : 'Wochen-Digest-Vorschau'}
          </button>
          <span className="text-xs text-(--color-ink-muted)">Nur Vorschau — es wird nichts gesendet.</span>
          {digest.isError && (
            <span role="alert" className="text-sm text-(--color-overdue)">
              {digest.error instanceof ApiError ? digest.error.message : 'Vorschau fehlgeschlagen.'}
            </span>
          )}
        </div>
        {vorschau && (
          vorschau.skippedReason
            ? <p role="status" className="mt-2 text-sm text-(--color-ink-muted)">{vorschau.skippedReason}</p>
            : (
              <div role="status" className="mt-2 rounded-lg border border-(--color-line) bg-(--color-surface) p-3 text-sm">
                <p className="font-medium">{vorschau.subject}</p>
                <pre className="mt-1 whitespace-pre-wrap font-sans text-(--color-ink-muted)">{vorschau.body}</pre>
              </div>
            )
        )}
      </div>
    </div>
  )
}

// D1c (ADR-0062): Betriebsangaben (Absender) — Anschrift, Kontakt, Steuer-Identität.
// Erscheinen im Angebots-PDF (Kopf/Fuß). Alle Felder optional; leer bleibt leer.
// Nur die Text-Felder; das Zahlungsziel (Zahl) wird separat behandelt.
type CompanyTextKey = Exclude<keyof CompanyProfile, 'defaultPaymentTermDays' | 'reminderFeeCents'>
const COMPANY_FIELDS: { key: CompanyTextKey; label: string; placeholder: string }[] = [
  { key: 'street', label: 'Straße & Hausnr.', placeholder: 'z. B. Handwerkerweg 5' },
  { key: 'postalCode', label: 'PLZ', placeholder: 'z. B. 20095' },
  { key: 'city', label: 'Ort', placeholder: 'z. B. Hamburg' },
  { key: 'phone', label: 'Telefon', placeholder: 'z. B. 040 1234567' },
  { key: 'email', label: 'E-Mail', placeholder: 'z. B. info@betrieb.de' },
  { key: 'vatId', label: 'USt-IdNr.', placeholder: 'z. B. DE123456789' },
  { key: 'taxNumber', label: 'Steuernummer', placeholder: 'z. B. 12/345/67890' },
  { key: 'iban', label: 'IBAN', placeholder: 'z. B. DE02 1203 0000 0000 2020 51' },
  { key: 'bic', label: 'BIC', placeholder: 'z. B. BYLADEM1001' },
  { key: 'bankName', label: 'Bank', placeholder: 'z. B. Sparkasse Musterstadt' },
]

function BetriebsAngaben() {
  const { data, isPending } = useQuery({ queryKey: ['company-profile'], queryFn: companyProfileApi.get })
  const qc = useQueryClient()
  const [form, setForm] = useState<CompanyProfile | null>(null)
  // Mahngebühr wird in Euro getippt, im Modell in Cent gehalten.
  const [feeInput, setFeeInput] = useState('')
  useEffect(() => {
    if (data) { setForm(data); setFeeInput((data.reminderFeeCents / 100).toFixed(2).replace('.', ',')) }
  }, [data])

  const save = useMutation({
    mutationFn: (p: CompanyProfile) => companyProfileApi.update(p),
    onSuccess: (p) => { setForm(p); qc.setQueryData(['company-profile'], p) },
  })

  if (isPending || !form) {
    return (
      <div className="mt-6 rounded-lg border border-(--color-line) bg-(--color-surface-raised) p-4">
        <h2 className="font-semibold">Betriebsangaben (Absender)</h2>
        <p role="status" className="mt-2 text-sm text-(--color-ink-muted)">Lädt …</p>
      </div>
    )
  }

  const emailUngueltig = !!form.email?.trim() && !/^[^\s@]+@[^\s@]+$/.test(form.email.trim())
  const termUngueltig = !(Number.isInteger(form.defaultPaymentTermDays)
    && form.defaultPaymentTermDays >= 0 && form.defaultPaymentTermDays <= 365)
  const feeCents = parseEuroToCents(feeInput)
  const feeUngueltig = feeCents === null || feeCents > 100_000
  const geaendert = !data
    || COMPANY_FIELDS.some((f) => (form[f.key] ?? '') !== (data[f.key] ?? ''))
    || form.defaultPaymentTermDays !== data.defaultPaymentTermDays
    || form.reminderFeeCents !== data.reminderFeeCents
  const set = (key: CompanyTextKey, value: string) =>
    setForm({ ...form, [key]: value })

  return (
    <div className="mt-6 rounded-lg border border-(--color-line) bg-(--color-surface-raised) p-4">
      <h2 className="font-semibold">Betriebsangaben (Absender &amp; Bank)</h2>
      <p className="mt-1 text-sm text-(--color-ink-muted)">
        Erscheinen als Absender/Zahlungsangaben im Angebots- und Rechnungs-PDF. Alles optional —
        leere Felder werden nicht gedruckt.
      </p>

      <div className="mt-3 grid grid-cols-1 gap-3 sm:grid-cols-2">
        {COMPANY_FIELDS.map((f) => (
          <label key={f.key} className="block text-sm text-(--color-ink-muted)">
            {f.label}
            <input
              value={form[f.key] ?? ''} placeholder={f.placeholder}
              onChange={(e) => set(f.key, e.target.value)}
              aria-invalid={f.key === 'email' && emailUngueltig}
              className={`mt-1 w-full rounded border px-3 py-2 text-sm bg-(--color-surface) ${
                f.key === 'email' && emailUngueltig ? 'border-(--color-overdue)' : 'border-(--color-line)'}`} />
          </label>
        ))}
      </div>

      <label className="mt-3 block text-sm text-(--color-ink-muted)">
        Standard-Zahlungsziel (Tage)
        <input type="number" min={0} max={365} value={form.defaultPaymentTermDays}
          aria-label="Standard-Zahlungsziel in Tagen"
          onChange={(e) => setForm({ ...form, defaultPaymentTermDays: Math.trunc(Number(e.target.value)) || 0 })}
          className={`mt-1 block w-32 rounded border px-3 py-2 text-sm bg-(--color-surface) ${
            termUngueltig ? 'border-(--color-overdue)' : 'border-(--color-line)'}`} />
        <span className="mt-1 block text-xs text-(--color-ink-muted)">
          Fälligkeit einer Rechnung = Rechnungsdatum + Zahlungsziel (0–365). Standard: 14 Tage.
        </span>
      </label>

      <label className="mt-3 block text-sm text-(--color-ink-muted)">
        Mahngebühr je Mahnstufe (€)
        <input inputMode="decimal" value={feeInput}
          aria-label="Mahngebühr je Mahnstufe in Euro" placeholder="5,00"
          onChange={(e) => {
            setFeeInput(e.target.value)
            const c = parseEuroToCents(e.target.value)
            if (c !== null) setForm({ ...form, reminderFeeCents: c })
          }}
          className={`mt-1 block w-32 rounded border px-3 py-2 text-sm bg-(--color-surface) ${
            feeUngueltig ? 'border-(--color-overdue)' : 'border-(--color-line)'}`} />
        <span className="mt-1 block text-xs text-(--color-ink-muted)">
          Fällt ab der 1. Mahnung an; die Zahlungserinnerung bleibt gebührenfrei. 0 € = gebührenfrei mahnen.
          Ich bin kein Anwalt — die zulässige Höhe bitte fachlich prüfen.
        </span>
      </label>

      <div className="mt-4 flex items-center gap-3">
        <button
          disabled={emailUngueltig || termUngueltig || feeUngueltig || save.isPending || !geaendert}
          onClick={() => save.mutate(form)}
          className="rounded bg-(--color-accent) px-3 py-2 text-sm font-medium text-(--color-accent-ink) disabled:opacity-40">
          {save.isPending ? 'Speichert …' : 'Speichern'}
        </button>
        {save.isSuccess && !save.isPending && (
          <span role="status" className="text-sm text-(--color-ok)">Gespeichert ✓</span>
        )}
        {emailUngueltig && <span className="text-sm text-(--color-warn)">Bitte eine gültige E-Mail angeben.</span>}
        {save.isError && (
          <span role="alert" className="text-sm text-(--color-overdue)">
            {save.error instanceof ApiError ? save.error.message : 'Speichern fehlgeschlagen.'}
          </span>
        )}
      </div>
    </div>
  )
}

// A3 (ADR-0068): Rechtstexte — Impressum, Datenschutzerklärung, AGB. Frei bearbeitbare
// Langtexte (admin-only). „Vorlage einfügen" befüllt ein leeres Feld mit einem
// Baustein, vorbelegt aus den Betriebsangaben; der Betrieb passt ihn an. Impressum +
// Datenschutz erscheinen auch auf der login-losen Kunden-Portalseite (Terminverschiebung).
type LegalKey = keyof LegalTexts   // 'impressum' | 'datenschutz' | 'agb'
const LEGAL_FIELDS: {
  key: LegalKey; label: string; hint: string; build: (d: LegalTemplateData) => string
}[] = [
  { key: 'impressum', label: 'Impressum', build: buildImpressum,
    hint: 'Pflichtangaben nach § 5 DDG. Erscheint auch auf der Kunden-Portalseite.' },
  { key: 'datenschutz', label: 'Datenschutzerklärung', build: buildDatenschutz,
    hint: 'Informationen nach DSGVO. Erscheint auch auf der Kunden-Portalseite.' },
  { key: 'agb', label: 'AGB', build: buildAgb,
    hint: 'Allgemeine Geschäftsbedingungen (optional). Nur intern hinterlegt.' },
]

function Rechtstexte() {
  const { me } = useAuth()
  const { data, isPending } = useQuery({ queryKey: ['legal-texts'], queryFn: legalApi.get })
  const company = useQuery({ queryKey: ['company-profile'], queryFn: companyProfileApi.get })
  const qc = useQueryClient()
  const [form, setForm] = useState<LegalTexts | null>(null)
  useEffect(() => { if (data) setForm(data) }, [data])

  const save = useMutation({
    mutationFn: (t: LegalTexts) => legalApi.update(t),
    onSuccess: (t) => { setForm(t); qc.setQueryData(['legal-texts'], t) },
  })

  if (isPending || !form) {
    return (
      <div className="mt-6 rounded-lg border border-(--color-line) bg-(--color-surface-raised) p-4">
        <h2 className="font-semibold">Rechtstexte</h2>
        <p role="status" className="mt-2 text-sm text-(--color-ink-muted)">Lädt …</p>
      </div>
    )
  }

  // Vorbelegung der Vorlagen aus Org-Name + Betriebsangaben (Lücken bleiben [Platzhalter]).
  const templateData: LegalTemplateData = {
    orgName: me?.orgName,
    street: company.data?.street, postalCode: company.data?.postalCode, city: company.data?.city,
    phone: company.data?.phone, email: company.data?.email, vatId: company.data?.vatId,
  }
  const geaendert = LEGAL_FIELDS.some((f) => (form[f.key] ?? '') !== (data?.[f.key] ?? ''))
  const set = (key: LegalKey, value: string) => setForm({ ...form, [key]: value })

  return (
    <div className="mt-6 rounded-lg border border-(--color-line) bg-(--color-surface-raised) p-4">
      <h2 className="font-semibold">Rechtstexte</h2>
      <p className="mt-1 text-sm text-(--color-ink-muted)">
        Impressum, Datenschutzerklärung und AGB Ihres Betriebs. Impressum und Datenschutz zeigt
        auch die Terminseite, die Ihre Kundschaft ohne Login öffnet. Alles optional.
      </p>
      <p className="mt-2 rounded border border-(--color-warn) bg-(--color-surface) p-2 text-xs text-(--color-ink-muted)">
        <strong>Hinweis:</strong> Ich bin kein Anwalt. Die Vorlagen sind eine Starthilfe und ersetzen
        keine Rechtsberatung — bitte vor der Veröffentlichung fachlich prüfen und an Ihren Betrieb anpassen.
      </p>

      <div className="mt-3 space-y-4">
        {LEGAL_FIELDS.map((f) => (
          <div key={f.key}>
            <div className="flex items-center justify-between gap-2">
              <label htmlFor={`legal-${f.key}`} className="text-sm font-medium">{f.label}</label>
              <button
                type="button"
                onClick={() => set(f.key, f.build(templateData))}
                className="rounded border border-(--color-line) px-2 py-1 text-xs hover:border-(--color-accent)">
                Vorlage einfügen
              </button>
            </div>
            <p className="mt-0.5 text-xs text-(--color-ink-muted)">{f.hint}</p>
            <textarea
              id={`legal-${f.key}`}
              value={form[f.key] ?? ''}
              onChange={(e) => set(f.key, e.target.value)}
              rows={8}
              placeholder="Noch kein Text hinterlegt — Vorlage einfügen oder frei schreiben."
              className="mt-1 w-full rounded border border-(--color-line) bg-(--color-surface) px-3 py-2 font-mono text-xs" />
          </div>
        ))}
      </div>

      <div className="mt-4 flex items-center gap-3">
        <button
          disabled={save.isPending || !geaendert}
          onClick={() => save.mutate(form)}
          className="rounded bg-(--color-accent) px-3 py-2 text-sm font-medium text-(--color-accent-ink) disabled:opacity-40">
          {save.isPending ? 'Speichert …' : 'Speichern'}
        </button>
        {save.isSuccess && !save.isPending && (
          <span role="status" className="text-sm text-(--color-ok)">Gespeichert ✓</span>
        )}
        {save.isError && (
          <span role="alert" className="text-sm text-(--color-overdue)">
            {save.error instanceof ApiError ? save.error.message : 'Speichern fehlgeschlagen.'}
          </span>
        )}
      </div>
    </div>
  )
}

// D1 (ADR-0060): Angebots-Vorgaben — MwSt-Satz für neue Angebote und der
// Kleinunternehmer-Schalter (§19 UStG ⇒ keine MwSt). Der Satz wird beim Erstellen
// eines Angebots als Schnappschuss übernommen; spätere Änderungen wirken nur auf
// künftige Angebote.
function AngebotEinstellungen() {
  const { data, isPending } = useQuery({ queryKey: ['org-settings'], queryFn: orgSettingsApi.get })
  const qc = useQueryClient()
  const [form, setForm] = useState<OrgSettings | null>(null)
  useEffect(() => { if (data) setForm(data) }, [data])

  const save = useMutation({
    mutationFn: (s: OrgSettings) => orgSettingsApi.update(s),
    onSuccess: (s) => { setForm(s); qc.setQueryData(['org-settings'], s) },
  })

  if (isPending || !form) {
    return (
      <div className="mt-6 rounded-lg border border-(--color-line) bg-(--color-surface-raised) p-4">
        <h2 className="font-semibold">Angebote</h2>
        <p role="status" className="mt-2 text-sm text-(--color-ink-muted)">Lädt …</p>
      </div>
    )
  }

  const satzUngueltig = !(Number.isInteger(form.quoteTaxRatePercent)
    && form.quoteTaxRatePercent >= 0 && form.quoteTaxRatePercent <= 100)
  const geaendert = !data || form.quoteTaxRatePercent !== data.quoteTaxRatePercent
    || form.smallBusiness !== data.smallBusiness

  return (
    <div className="mt-6 rounded-lg border border-(--color-line) bg-(--color-surface-raised) p-4">
      <h2 className="font-semibold">Angebote</h2>
      <p className="mt-1 text-sm text-(--color-ink-muted)">
        Vorgaben für neue Angebote. Der Satz wird beim Erstellen übernommen — spätere
        Änderungen wirken nur auf künftige Angebote.
      </p>

      <label className="mt-3 flex items-start gap-2 text-sm">
        <input type="checkbox" checked={form.smallBusiness} className="mt-0.5"
          onChange={(e) => setForm({ ...form, smallBusiness: e.target.checked })} />
        <span>
          <span className="font-medium">Kleinunternehmer (§ 19 UStG)</span>
          <span className="block text-(--color-ink-muted)">
            AN: neue Angebote werden ohne Mehrwertsteuer ausgewiesen.
          </span>
        </span>
      </label>

      <label className="mt-3 block text-sm text-(--color-ink-muted)">
        Mehrwertsteuersatz (%)
        <input type="number" min={0} max={100} value={form.quoteTaxRatePercent}
          disabled={form.smallBusiness}
          aria-label="Mehrwertsteuersatz in Prozent für neue Angebote"
          onChange={(e) => setForm({ ...form, quoteTaxRatePercent: Math.trunc(Number(e.target.value)) || 0 })}
          className={`mt-1 block w-32 rounded border px-3 py-2 text-sm bg-(--color-surface) disabled:opacity-60 ${
            satzUngueltig ? 'border-(--color-overdue)' : 'border-(--color-line)'}`} />
        <span className="mt-1 block text-xs text-(--color-ink-muted)">
          Standard in Deutschland: 19 %. Für Kleinunternehmer entfällt die MwSt (Schalter oben).
        </span>
      </label>

      <div className="mt-4 flex items-center gap-3">
        <button
          disabled={satzUngueltig || save.isPending || !geaendert}
          onClick={() => save.mutate(form)}
          className="rounded bg-(--color-accent) px-3 py-2 text-sm font-medium text-(--color-accent-ink) disabled:opacity-40">
          {save.isPending ? 'Speichert …' : 'Speichern'}
        </button>
        {save.isSuccess && !save.isPending && (
          <span role="status" className="text-sm text-(--color-ok)">Gespeichert ✓</span>
        )}
        {save.isError && (
          <span role="alert" className="text-sm text-(--color-overdue)">
            {save.error instanceof ApiError ? save.error.message : 'Speichern fehlgeschlagen.'}
          </span>
        )}
      </div>
    </div>
  )
}

function Benutzerverwaltung() {
  const { me } = useAuth()
  const qc = useQueryClient()
  const usersQ = useQuery({ queryKey: ['users'], queryFn: usersApi.list })
  const { data: users, isPending } = usersQ
  const [anlegen, setAnlegen] = useState(false)
  // Prüfbefund P-05: Der Endpunkt POST /users/{id}/password existierte samt API-Methode, hatte aber
  // KEINE Oberfläche — ein vergessenes Passwort war über die App nicht zurückzusetzen.
  const [pwFuer, setPwFuer] = useState<UserRow | null>(null)
  const invalidate = () => {
    qc.invalidateQueries({ queryKey: ['users'] })
    qc.invalidateQueries({ queryKey: ['technicians'] })   // Techniker-Dropdowns aktualisieren
  }

  const update = useMutation({
    mutationFn: (p: {
      id: string; displayName: string; role: UserRole; isActive: boolean; weeklyCapacity: number | null
    }) => usersApi.update(p.id, {
      displayName: p.displayName, role: p.role, isActive: p.isActive, weeklyCapacity: p.weeklyCapacity,
    }),
    onSuccess: invalidate,
  })

  return (
    <div className="mt-6 rounded-lg border border-(--color-line) bg-(--color-surface-raised) p-4">
      <div className="flex items-center justify-between gap-3">
        <h2 className="font-semibold">Benutzer</h2>
        <button onClick={() => setAnlegen(true)}
          className="rounded bg-(--color-accent) px-3 py-1.5 text-sm font-medium text-(--color-accent-ink)">
          Benutzer anlegen
        </button>
      </div>
      <p className="mt-1 text-sm text-(--color-ink-muted)">
        Techniker erscheinen zur Zuweisung in „Aufgaben" und „Heute". Deaktivierte
        Benutzer können sich nicht mehr anmelden.
      </p>

      {anlegen && <BenutzerAnlegen onClose={() => setAnlegen(false)} onSaved={() => { invalidate(); setAnlegen(false) }} />}

      {pwFuer && <PasswortZuruecksetzen user={pwFuer} onClose={() => setPwFuer(null)} />}

      <div className="mt-3 overflow-x-auto rounded border border-(--color-line)">
        <table className="w-full text-sm">
          <thead>
            <tr className="border-b border-(--color-line) text-left text-(--color-ink-muted)">
              <th className="p-2 font-medium">Name / E-Mail</th>
              <th className="p-2 font-medium">Rolle</th>
              <th className="p-2 font-medium">Kapazität/Woche</th>
              <th className="p-2 font-medium">Aktiv</th>
              <th className="p-2 font-medium">Passwort</th>
            </tr>
          </thead>
          <tbody>
            {isPending && <tr><td className="p-2 text-(--color-ink-muted)" colSpan={5}>Lädt …</td></tr>}
            {usersQ.isError && (
              <tr><td className="p-2 text-(--color-overdue)" colSpan={5} role="alert">
                Benutzer konnten nicht geladen werden.{' '}
                <button type="button" onClick={() => void usersQ.refetch()} className="underline">Erneut versuchen</button>
              </td></tr>
            )}
            {users?.map((u) => {
              const self = u.id === me?.id
              return (
                <tr key={u.id} className="border-b border-(--color-line) last:border-0">
                  <td className="p-2">
                    <span className="font-medium">{u.displayName}</span>
                    {self && <span className="ml-1 text-xs text-(--color-ink-muted)">(du)</span>}
                    <span className="block text-xs text-(--color-ink-muted)">{u.email}</span>
                  </td>
                  <td className="p-2">
                    <select
                      value={u.role} disabled={self || update.isPending}
                      aria-label={`Rolle von ${u.displayName}`}
                      onChange={(e) => update.mutate({
                        id: u.id, displayName: u.displayName,
                        role: e.target.value as UserRole, isActive: u.isActive, weeklyCapacity: u.weeklyCapacity,
                      })}
                      className="rounded border border-(--color-line) bg-(--color-surface) px-2 py-1 text-sm disabled:opacity-60">
                      {ROLLEN.map((r) => <option key={r.value} value={r.value}>{r.label}</option>)}
                    </select>
                  </td>
                  <td className="p-2">
                    <KapazitaetZelle u={u} disabled={update.isPending}
                      onSave={(v) => update.mutate({
                        id: u.id, displayName: u.displayName, role: u.role, isActive: u.isActive, weeklyCapacity: v,
                      })} />
                  </td>
                  <td className="p-2">
                    <input
                      type="checkbox" checked={u.isActive} disabled={self || update.isPending}
                      aria-label={`${u.displayName} aktiv`}
                      onChange={(e) => update.mutate({
                        id: u.id, displayName: u.displayName, role: u.role,
                        isActive: e.target.checked, weeklyCapacity: u.weeklyCapacity,
                      })} />
                  </td>
                  <td className="p-2">
                    <button onClick={() => setPwFuer(u)}
                      aria-label={`Passwort von ${u.displayName} zurücksetzen`}
                      className="rounded border border-(--color-line) px-2.5 py-1 text-sm hover:bg-(--color-surface)">
                      Zurücksetzen
                    </button>
                  </td>
                </tr>
              )
            })}
          </tbody>
        </table>
      </div>
      {update.isError && (
        <p role="alert" className="mt-2 text-sm text-(--color-overdue)">
          {update.error instanceof ApiError ? update.error.message : 'Änderung fehlgeschlagen.'}
        </p>
      )}
    </div>
  )
}

/** C2 (ADR-0057): Kapazität eines Technikers (Termine/Woche); leer ⇒ org-weiter Standard.
 *  Nur für Techniker editierbar; Übernahme bei Verlassen/Enter, ungültig ⇒ zurücksetzen. */
function KapazitaetZelle(
  { u, disabled, onSave }: { u: UserRow; disabled: boolean; onSave: (v: number | null) => void }) {
  const [val, setVal] = useState(u.weeklyCapacity?.toString() ?? '')
  useEffect(() => { setVal(u.weeklyCapacity?.toString() ?? '') }, [u.weeklyCapacity])
  if (u.role !== 'technician') return <span className="text-(--color-ink-muted)">—</span>

  const commit = () => {
    const t = val.trim()
    const next = t === '' ? null : Math.trunc(Number(t))
    const gueltig = next === null || (Number.isFinite(next) && next >= 1 && next <= 200)
    if (!gueltig) { setVal(u.weeklyCapacity?.toString() ?? ''); return }   // ungültig ⇒ zurück
    if (next !== (u.weeklyCapacity ?? null)) onSave(next)
  }
  return (
    <input type="number" min={1} max={200} value={val} disabled={disabled} placeholder="Standard"
      aria-label={`Kapazität von ${u.displayName} in Terminen pro Woche`}
      onChange={(e) => setVal(e.target.value)}
      onBlur={commit}
      onKeyDown={(e) => { if (e.key === 'Enter') (e.target as HTMLInputElement).blur() }}
      className="w-24 rounded border border-(--color-line) bg-(--color-surface) px-2 py-1 text-sm disabled:opacity-60" />
  )
}

/** Prüfbefund P-05: Passwort eines Benutzers neu setzen (admin-only, Endpunkt gab es längst).
 *  Der Server widerruft dabei ALLE offenen Sitzungen dieses Benutzers (P-14) — darauf weist der
 *  Hinweistext hin, damit klar ist, dass der Betroffene sich neu anmelden muss. */
function PasswortZuruecksetzen({ user, onClose }: { user: UserRow; onClose: () => void }) {
  const [pw, setPw] = useState('')
  const [fehler, setFehler] = useState<string | null>(null)
  const [fertig, setFertig] = useState(false)
  const zuKurz = pw.length > 0 && pw.length < 10

  const setzen = useMutation({
    mutationFn: () => usersApi.setPassword(user.id, pw),
    onSuccess: () => { setFertig(true); setPw('') },
    onError: (e) => setFehler(e instanceof ApiError ? e.message : 'Zurücksetzen fehlgeschlagen.'),
  })

  const feld = 'mt-1 w-full rounded border border-(--color-line) bg-(--color-surface) px-3 py-2 text-sm'
  return (
    <div className="mt-3 rounded-lg border border-(--color-accent) bg-(--color-surface-raised) p-3">
      <div className="flex items-center justify-between gap-2">
        <p className="text-sm font-medium">Passwort zurücksetzen — {user.displayName}</p>
        <button onClick={onClose} className="text-sm text-(--color-ink-muted) hover:underline">Schließen</button>
      </div>

      {fertig ? (
        <p role="status" className="mt-2 text-sm">
          Passwort gesetzt. {user.displayName} muss sich neu anmelden — alle offenen Sitzungen
          wurden beendet. Gib das neue Passwort persönlich weiter, nicht per E-Mail.
        </p>
      ) : (
        <>
          <p className="mt-1 text-sm text-(--color-ink-muted)">
            Mindestens 10 Zeichen. Beim Speichern werden alle offenen Sitzungen dieses Benutzers
            beendet.
          </p>
          <label className="mt-2 block text-sm">
            Neues Passwort
            <input type="password" value={pw} autoComplete="new-password" className={feld}
              aria-label={`Neues Passwort für ${user.displayName}`}
              onChange={(e) => { setPw(e.target.value); setFehler(null) }} />
          </label>
          {zuKurz && <p className="mt-1 text-sm text-(--color-ink-muted)">Noch zu kurz (mindestens 10 Zeichen).</p>}
          {fehler && <p role="alert" className="mt-2 text-sm text-(--color-overdue)">{fehler}</p>}
          <button disabled={pw.length < 10 || setzen.isPending} onClick={() => setzen.mutate()}
            className="mt-3 rounded bg-(--color-accent) px-3 py-1.5 text-sm font-medium text-(--color-accent-ink) disabled:opacity-40">
            Passwort setzen
          </button>
        </>
      )}
    </div>
  )
}

function BenutzerAnlegen(props: { onClose: () => void; onSaved: () => void }) {
  const [email, setEmail] = useState('')
  const [displayName, setDisplayName] = useState('')
  const [role, setRole] = useState<UserRole>('technician')
  const [password, setPassword] = useState('')
  const [kapazitaet, setKapazitaet] = useState('')   // C2 (ADR-0057): leer ⇒ org-weiter Standard
  const [customerId, setCustomerId] = useState('')   // Etappe B: nur für Rolle „kunde"
  const [fehler, setFehler] = useState<string | null>(null)

  const kapWert = kapazitaet.trim() === '' ? null : Math.trunc(Number(kapazitaet))
  const kapGueltig = kapWert === null || (Number.isFinite(kapWert) && kapWert >= 1 && kapWert <= 200)

  // Kundenliste nur laden, wenn ein Kundenzugang angelegt wird (Etappe B).
  const kundenQ = useQuery({
    queryKey: ['customers', 'picker'], queryFn: () => customersApi.list('', 1, 200),
    enabled: role === 'kunde',
  })

  const create = useMutation({
    mutationFn: () => usersApi.create({
      email: email.trim(), displayName: displayName.trim(), role, password,
      weeklyCapacity: role === 'technician' ? kapWert : null,
      customerId: role === 'kunde' ? customerId : undefined,
    }),
    onSuccess: props.onSaved,
    onError: (e) => setFehler(e instanceof ApiError ? e.message : 'Anlegen fehlgeschlagen.'),
  })
  const feld = 'mt-1 w-full rounded border border-(--color-line) bg-(--color-surface) px-3 py-2 text-sm'
  const label = 'mt-2 block text-sm text-(--color-ink-muted)'
  const bereit = displayName.trim() !== '' && email.trim() !== '' && password.length >= 10 && kapGueltig
    && (role !== 'kunde' || customerId !== '')

  return (
    <div className="mt-3 rounded border border-(--color-accent) p-3">
      <p className="text-sm font-medium">Benutzer anlegen</p>
      <label className={label}>Name *
        <input className={feld} value={displayName} autoFocus onChange={(e) => setDisplayName(e.target.value)} />
      </label>
      <div className="grid grid-cols-2 gap-2">
        <label className={label}>E-Mail *
          <input className={feld} type="email" value={email} onChange={(e) => setEmail(e.target.value)} />
        </label>
        <label className={label}>Rolle
          <select className={feld} value={role} onChange={(e) => setRole(e.target.value as UserRole)}>
            {ROLLEN.map((r) => <option key={r.value} value={r.value}>{r.label}</option>)}
          </select>
        </label>
      </div>
      <label className={label}>Passwort * (mind. 10 Zeichen)
        <input className={feld} type="password" value={password}
          autoComplete="new-password" onChange={(e) => setPassword(e.target.value)} />
      </label>
      {role === 'technician' && (
        <label className={label}>Kapazität (Termine/Woche, leer = Standard)
          <input className={feld} type="number" min={1} max={200} value={kapazitaet}
            placeholder="Standard" onChange={(e) => setKapazitaet(e.target.value)} />
        </label>
      )}
      {role === 'kunde' && (
        <label className={label}>Kunde * (Zugang wird auf diesen Kunden begrenzt)
          <select className={feld} value={customerId} onChange={(e) => setCustomerId(e.target.value)}>
            <option value="">Bitte wählen …</option>
            {(kundenQ.data?.items ?? []).map((c) => (
              <option key={c.id} value={c.id}>{c.displayName}</option>
            ))}
          </select>
        </label>
      )}
      {fehler && <p role="alert" className="mt-2 text-sm text-(--color-overdue)">{fehler}</p>}
      <div className="mt-3 flex justify-end gap-2">
        <button onClick={props.onClose} className="rounded border border-(--color-line) px-3 py-2 text-sm">Abbrechen</button>
        <button disabled={!bereit || create.isPending} onClick={() => { setFehler(null); create.mutate() }}
          className="rounded bg-(--color-accent) px-3 py-2 text-sm font-medium text-(--color-accent-ink) disabled:opacity-40">
          Anlegen
        </button>
      </div>
    </div>
  )
}

function KalenderAbo() {
  const qc = useQueryClient()
  const { data: url, isPending, isError } = useQuery({
    queryKey: ['feed-url'], queryFn: feedApi.getUrl,
  })
  const [kopiert, setKopiert] = useState(false)
  const rotate = useMutation({
    mutationFn: feedApi.rotate,
    onSuccess: (neu) => { qc.setQueryData(['feed-url'], neu); setKopiert(false) },
  })

  async function kopieren() {
    if (!url) return
    try {
      await navigator.clipboard.writeText(url)
      setKopiert(true)
      setTimeout(() => setKopiert(false), 2000)
    } catch { /* Clipboard verweigert (z. B. ohne HTTPS) — URL bleibt markierbar */ }
  }

  return (
    <div className="mt-4 rounded-lg border border-(--color-line) bg-(--color-surface-raised) p-4">
      <h2 className="font-semibold">Kalender-Abo</h2>
      <p className="mt-1 text-sm text-(--color-ink-muted)">
        Abonniere deine terminierten Wartungen in Google, Outlook oder Apple Kalender.
        Die Adresse ist persönlich — teile sie nicht. Bei Verdacht auf Missbrauch
        „Neue Adresse" erzeugen; die alte wird sofort ungültig.
      </p>

      {isPending && <p role="status" className="mt-3 text-sm text-(--color-ink-muted)">Lädt …</p>}
      {isError && <p className="mt-3 text-sm text-(--color-overdue)">Feed-URL konnte nicht geladen werden.</p>}

      {url && (() => {
        const links = calendarSubscribeLinks(url)
        const knopf = 'flex-1 rounded border border-(--color-line) bg-(--color-surface) '
          + 'px-3 py-2.5 text-sm font-medium text-center hover:border-(--color-accent)'
        return (
          <>
            {/* Ein Klick ⇒ direkt in den Abo-Dialog des jeweiligen Kalenders. Google/Outlook
                öffnen im neuen Tab (App bleibt offen); Apple übergibt ans Betriebssystem. */}
            <div className="mt-3 flex flex-col gap-2 sm:flex-row">
              <a href={links.google} target="_blank" rel="noopener noreferrer" className={knopf}>
                <span aria-hidden="true">📅 </span>Google Kalender
              </a>
              <a href={links.outlook} target="_blank" rel="noopener noreferrer" className={knopf}>
                <span aria-hidden="true">📅 </span>Outlook Kalender
              </a>
              <a href={links.apple} className={knopf}>
                <span aria-hidden="true">📅 </span>Apple Kalender
              </a>
            </div>
            <p className="mt-2 text-xs text-(--color-ink-muted)">
              Ein Klick öffnet deinen Kalender; dort das Abo bestätigen — die Termine
              aktualisieren sich danach automatisch.
            </p>

            {/* Rückfall: rohe Adresse für andere Kalender / Outlook geschäftlich. */}
            <details className="mt-3">
              <summary className="cursor-pointer text-sm text-(--color-ink-muted)">
                Anderer Kalender? Adresse manuell hinzufügen
              </summary>
              <div className="mt-2 flex gap-2">
                <input
                  readOnly value={url} aria-label="Kalender-Abo-URL"
                  onFocus={(e) => e.target.select()}
                  className="w-full rounded border border-(--color-line) bg-(--color-surface) px-3 py-2 font-mono text-xs" />
                <button onClick={kopieren}
                  className="shrink-0 rounded bg-(--color-accent) px-3 py-2 text-sm font-medium text-(--color-accent-ink)">
                  {kopiert ? 'Kopiert ✓' : 'Kopieren'}
                </button>
              </div>
              <p className="mt-1 text-xs text-(--color-ink-muted)">
                Im Kalender „Aus dem Web / per URL abonnieren" wählen und die Adresse einfügen
                (z. B. Outlook mit Microsoft-365-Geschäftskonto).
              </p>
            </details>

            <button
              disabled={rotate.isPending}
              onClick={() => {
                if (window.confirm('Neue Abo-Adresse erzeugen? Bestehende Abos brechen ab und müssen neu eingerichtet werden.'))
                  rotate.mutate()
              }}
              className="mt-3 block text-sm text-(--color-overdue) hover:underline disabled:opacity-40">
              Neue Adresse erzeugen (alte ungültig machen)
            </button>
          </>
        )
      })()}
    </div>
  )
}

// ---------------------------------------------------------------------------------
// Z-25 — Betrieb und Konto löschen.
//
// PFLICHT für beide App-Stores: Apple (Review Guideline 5.1.1(v), seit 30.06.2022) und
// Google (User Data policy, durchgesetzt ab 15.04.2024) verlangen, dass eine App, die
// Kontoerstellung anbietet, die Löschung IN DER APP anbietet. „Deaktivieren" genügt
// ausdrücklich nicht. Google verlangt zusätzlich einen Weg über eine Webseite ohne
// App-Installation — den erfüllt diese Seite, weil die Anwendung im Browser läuft; für
// das Data-Safety-Formular ist der Link „https://DEINE-DOMAIN/einstellungen".
//
// Die Bestätigung ist bewusst KEIN Ja/Nein-Dialog: der Betriebsname muss zeichengenau
// eingetippt werden. Dazu 30 Tage Frist, jederzeit widerrufbar. Beides zusammen schützt
// vor dem Fehlklick UND davor, dass ein übernommenes Konto in derselben Minute
// unwiederbringlich zerstört wird.
// ---------------------------------------------------------------------------------
function BetriebLoeschen() {
  const qc = useQueryClient()
  const q = useQuery({ queryKey: ['org-deletion'], queryFn: () => orgSettingsApi.deletionState() })
  const [eingabe, setEingabe] = useState('')
  const [offen, setOffen] = useState(false)

  const beantragen = useMutation({
    // Getrimmt senden: der Freigabe-Knopf vergleicht `eingabe.trim()` gegen den
    // Betriebsnamen, ein Randleerzeichen käme sonst als abweichender Wert am Server an.
    mutationFn: () => orgSettingsApi.requestDeletion(eingabe.trim()),
    onSuccess: () => { setEingabe(''); setOffen(false); void qc.invalidateQueries({ queryKey: ['org-deletion'] }) },
  })
  const widerrufen = useMutation({
    mutationFn: () => orgSettingsApi.cancelDeletion(),
    onSuccess: () => void qc.invalidateQueries({ queryKey: ['org-deletion'] }),
  })

  const stand = q.data
  const datum = (iso: string | null) => iso
    ? new Date(iso + (iso.length === 10 ? 'T00:00:00' : ''))
        .toLocaleDateString('de-DE', { day: '2-digit', month: '2-digit', year: 'numeric' })
    : ''

  return (
    <div className="mt-4 rounded-lg border border-(--color-overdue) bg-(--color-surface-raised) p-4">
      <h2 className="font-semibold text-(--color-overdue)">Betrieb und Konto löschen</h2>

      {q.isPending && <ListSkeleton rows={2} label="Löschstand wird geladen …" />}
      {q.isError && (
        <LoadError message="Der Löschstand konnte nicht geladen werden."
          onRetry={() => void q.refetch()} />
      )}

      {stand?.pending && (
        <div data-testid="loeschung-laeuft" className="mt-3 rounded border border-(--color-overdue) p-3 text-sm">
          <p className="font-semibold text-(--color-overdue)">
            Löschung beantragt — wirksam am {datum(stand.effectiveOn)}.
          </p>
          <p className="mt-1 text-(--color-ink-muted)">
            Bis dahin arbeitet alles normal weiter. Ab diesem Tag werden Betriebs-, Nutzer- und
            Kundendaten unwiderruflich anonymisiert und niemand kann sich mehr anmelden.
          </p>
          <button type="button" onClick={() => widerrufen.mutate()} disabled={widerrufen.isPending}
            data-testid="loeschung-widerrufen"
            className="mt-3 min-h-11 rounded bg-(--color-accent) px-3 py-2 text-sm font-semibold text-(--color-accent-ink) disabled:opacity-40">
            {widerrufen.isPending ? 'Wird widerrufen …' : 'Löschung widerrufen'}
          </button>
        </div>
      )}

      {stand && !stand.pending && (
        <>
          <p className="mt-1 text-sm text-(--color-ink-muted)">
            Löscht diesen Betrieb mit allen Nutzern und Kundendaten. Rechnungen bleiben in
            anonymisierter Form erhalten — dazu sind wir gesetzlich verpflichtet
            (Aufbewahrungspflicht, üblicherweise 10 Jahre). Alles andere ist danach weg.
          </p>
          {!offen ? (
            <button type="button" onClick={() => setOffen(true)} data-testid="loeschung-oeffnen"
              className="mt-3 min-h-11 rounded border border-(--color-overdue) px-3 py-2 text-sm font-medium text-(--color-overdue)">
              Betrieb und Konto löschen …
            </button>
          ) : (
            <div className="mt-3 rounded border border-(--color-overdue) p-3">
              <p className="text-sm">
                Das lässt sich nach Ablauf der Frist <strong>nicht rückgängig machen</strong>.
                Tippe zur Bestätigung den Betriebsnamen ein:{' '}
                <span className="font-mono font-semibold">{stand.orgName}</span>
              </p>
              <input value={eingabe} onChange={(e) => setEingabe(e.target.value)}
                aria-label="Betriebsname zur Bestätigung" data-testid="loeschung-name"
                className="mt-2 min-h-11 w-full rounded border border-(--color-line) bg-(--color-surface) px-2 py-1.5 text-sm" />
              {beantragen.isError && (
                <p className="mt-2 text-sm text-(--color-overdue)">
                  {beantragen.error instanceof ApiError
                    ? beantragen.error.message
                    : 'Die Löschung konnte nicht beantragt werden.'}
                </p>
              )}
              <div className="mt-3 flex flex-wrap gap-2">
                <button type="button" onClick={() => beantragen.mutate()}
                  disabled={eingabe.trim() !== stand.orgName || beantragen.isPending}
                  data-testid="loeschung-bestaetigen"
                  className="min-h-11 rounded bg-(--color-overdue) px-3 py-2 text-sm font-semibold text-(--color-on-strong) disabled:opacity-40">
                  {beantragen.isPending ? 'Wird beantragt …' : `In ${stand.graceDays} Tagen löschen`}
                </button>
                <button type="button" onClick={() => { setOffen(false); setEingabe('') }}
                  className="min-h-11 rounded border border-(--color-line) px-3 py-2 text-sm">
                  Abbrechen
                </button>
              </div>
            </div>
          )}
        </>
      )}
    </div>
  )
}
