# Rollen Etappe B — „Kunde" als datenbegrenzter Zugang (PLAN, noch nicht umgesetzt)

Status: **Plan zur Freigabe.** Kein Produktivcode. Wird erst nach ausdrücklichem Ja gebaut,
weil es eine neue Datenzugriffs-Ebene und damit eine Sicherheitsfläche ist.

## Ziel
Ein Nutzer mit Rolle **Kunde** meldet sich an und sieht ausschließlich die Daten *seines
eigenen* Kunden-Datensatzes — Aufträge, Anlagen, Rechnungen, Dokumente. Niemals
mandantenweit, niemals fremde Kunden. Lesend; keine Büro-/Faktura-/Planungsfunktionen.

## Kernproblem
Die heutige RLS begrenzt auf die **Organisation** (Mandant). Kunde braucht eine **zweite,
engere** Begrenzung auf *einen Kunden-Datensatz innerhalb* der Organisation. Das ist der
sicherheitskritische Teil und bestimmt den ganzen Zuschnitt.

## Empfohlener Ansatz: eigener Portal-Pfad statt Umbau der Haupt-RLS
Nicht die bestehende RLS/Endpunkte aufbohren (Risiko: ein Fehler öffnet fremde Daten für
alle Rollen), sondern ein **getrenntes, schmales Lese-API** `/api/v1/portal/*` — genauso
isoliert, wie die App heute schon den anonymen Termin-Link und den ICS-Feed hält.

1. **User→Kunde-Verknüpfung.** Neue Spalte `customer_id` (nullable) auf `app_user`
   (Migration 058). Nur für Rolle Kunde gesetzt; für alle anderen NULL. FK auf `customer`.
2. **Portal-Policy.** `o.AddPolicy("portal", p => p.RequireRole("kunde"))`. Die Portal-
   Endpunkte tragen ausschließlich diese Policy; die Büro-/Faktura-/Admin-Endpunkte bleiben
   für Kunde unerreichbar (er ist in keiner ihrer Rollenlisten → 403, schon heute so).
3. **Portal-Endpunkte (nur GET, nur eigener Kunde).** Jede Query filtert hart auf die
   `customer_id` aus dem JWT — zusätzlich zur Org-RLS, nicht statt ihr:
   - `GET /portal/me` — eigener Kontakt + Betrieb
   - `GET /portal/orders` — eigene Aufträge/Wartungen
   - `GET /portal/assets` — eigene Anlagen
   - `GET /portal/invoices` — eigene Rechnungen (+ PDF)
   - `GET /portal/documents` — eigene Protokolle/Dokumente
4. **customer_id in den JWT-Claims** (TokenService), damit die Portal-Queries ohne
   Zusatz-Lookup scopen. Bei Nicht-Kunde-Rollen kein Claim.

## Tests (der eigentliche Wert dieser Etappe)
- **Isolation:** Kunde A bekommt bei jedem Portal-Endpunkt 200 mit *nur seinen* Daten;
  ein Zugriff, der Kunde B's Objekt-Id einsetzt, liefert 404/leer — nie fremde Daten.
- **Kein Seitenausgang:** Kunde → alle Büro/Faktura/Admin/Planung-Endpunkte = 403.
- **Mandantenbruch bleibt ausgeschlossen:** Kunde aus Betrieb X sieht nichts aus Betrieb Y
  (Org-RLS + customer_id doppelt geprüft).
- **Anlegen:** Admin legt Kunde-Nutzer NUR mit gültiger `customer_id` an; ohne → 422.

## Frontend
- Rolle Kunde bekommt eine **eigene, schmale Portal-Shell** (Konzept-Nav: Startseite,
  Meine Aufträge, Meine Anlagen, Dokumente, Rechnungen, Kontakt) — nicht die Büro-Shell mit
  Gates, sondern eine reduzierte Oberfläche. Trennung schon im Router anhand der Rolle.
- Den Guard „Kunde noch nicht vergebbar" (Backend 422 + `ASSIGNABLE_ROLES`) entfernen und
  das Anlegen um die Kunden-Auswahl ergänzen.

## Umfang / Reihenfolge
1. Migration 058 (customer_id) + Enum-Verknüpfung + JWT-Claim.
2. Portal-Policy + Portal-Endpunkte + Repository-Filter.
3. Isolations- und Negativtests (zuerst rot, dann grün).
4. Frontend-Portal-Shell + Kunde-Anlegen.
5. Guard entfernen, Durchstich, alles grün, ROLLEN.md fortschreiben.

## Offene Entscheidungen (vor dem Bau)
- **Ein Login = ein Kunde?** Oder darf ein Kunden-Kontakt mehrere Kunden-Datensätze sehen
  (z. B. Hausverwaltung mit mehreren Objekten/Eigentümern)? Bestimmt, ob `customer_id`
  1:1 reicht oder eine Zuordnungstabelle nötig ist.
- **Darf Kunde etwas *tun*** (z. B. Störung melden, Termin bestätigen) oder rein lesen?
  v1-Empfehlung: rein lesen; Aktionen als eigener, kleiner Folgeschritt.
- **Selbstregistrierung** von Kunden, oder legt nur das Büro Kunden-Zugänge an?
  v1-Empfehlung: nur das Büro (kein offener Register-Pfad).
