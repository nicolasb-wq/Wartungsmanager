# ADR-0049: Login-loses Termin-Verschieben durch den Kunden (Etappe ②a)

Status: akzeptiert (2026-07-22). Bezug: Migration 029,
`Domain/Maintenance/RescheduleToken.cs`, `Domain/Maintenance/Application/CustomerRescheduleService.cs`
(+ `RescheduleWindow`, `ICustomerReschedulePort`), `Infrastructure/Adapters/CustomerRescheduleEfAdapter.cs`,
`Api/Reschedule/RescheduleEndpoints.cs`, `Api/Program.cs` (DI + IP-Rate-Limit + Route),
`Repositories/TaskQueryRepository.cs` + `Api/Tasks/TaskDtos.cs` (Büro sieht den Wunsch),
Frontend `pages/TerminVerschieben.tsx`, `api/mockReschedule.ts`, `api/http/httpApis.ts`
(`createHttpReschedule`), `main.tsx` (öffentliche Route), `pages/Aufgaben.tsx`,
`deploy/Caddyfile`. Erste Teil-Etappe der Groß-Vision „Kunde verschiebt online".

## Kontext
Kunden bekommen Staffel-Erinnerungen (ADR-0048). Gewünscht: in der Mail ein Link, über
den der Kunde **ohne Anmeldung** einen Wunschtermin nennen kann. Der Betrieb hat keine
Kundenlogins — die Sicherheit muss allein der Link tragen, und der Kunde darf **nur seine
eine** Aufgabe sehen (keine Fremddaten, keine Enumerierbarkeit).

## Entscheidung
Wie der ICS-Feed (ADR/§8, Migration 010): ein **signierter, login-loser Token** plus eine
**RLS-Lookup-Policy**. Der Wunsch ist bewusst nur ein **REQUEST** — das Büro bestätigt ihn
mit den bestehenden Terminierungs-Werkzeugen; kein direktes Umbuchen über den öffentlichen
Pfad (kein Doppelbuchungs-/Konflikt-Risiko an der Kernplanung).

- **Token** (`RescheduleToken`): `{taskId:N}.{sig}`, HMAC-SHA256 über die Task-Id, Hex,
  `FixedTimeEquals`. **Zwei** Teile — unterscheidbar vom Feed-Token (drei Teile), damit ein
  Feed-Link nie als Verschiebe-Link durchgeht. Teilt sich das **Feed-Secret** (beide sind
  öffentliche HMAC-Links, ein Geheimnis weniger zu verwalten).
- **Migration 029:** Spalten `customer_requested_date` / `customer_requested_at` an
  `maintenance_task`; Policy `reschedule_task_lookup` (nur SELECT) gibt GENAU die Aufgabe
  frei, deren Id im transaktionslokalen GUC `app.reschedule_task` steht.
- **Adapter in ZWEI Transaktionen** (`CustomerRescheduleEfAdapter`): (1) Erst-Suche mit
  `app.current_org` = Null-UUID (neutralisiert `tenant_isolation`) + `app.reschedule_task`,
  Aufgabe org-übergreifend lesen → deren Org, `tenant.OrganizationId` setzen. (2) Anzeige/
  Aktualisierung in einer **neuen** Transaktion, in der der `TenantTransactionInterceptor`
  beim Tx-Start `app.current_org` = die gefundene Org setzt — erst dadurch sind die JOIN-
  Tabellen (Plan/Anlage/Objekt/Kunde/Org) unter `tenant_isolation` sichtbar.
- **Fenster-Regeln** (`RescheduleWindow`, rein/unit-getestet): verschiebbar nur bei
  offenen/terminierten Aufgaben; frühestes Datum = morgen, aber nicht vor Fensterbeginn;
  Obergrenze = `DueUntil`; Vorschläge = Werktage im Fenster (Etappe ③ ersetzt sie durch
  „Tage, an denen ein Techniker eh in der Nähe ist").
- **Öffentliche Endpunkte** außerhalb der Auth-Middleware: `GET/POST /reschedule/{token}`
  (nicht unter `/api/v1`), einheitlich **404** bei ungültigem Token (kein Enumerations-
  Signal), **422 mit Grund** bei Datum/Status außerhalb des Fensters. Pro-IP rate-limited
  (wie die Auth-Pfade). Caddy proxyt `/reschedule/*` zum API-Container; die SPA-Seite liegt
  getrennt unter `/termin/*` (History-Fallback → `index.html`).
- **Frontend:** öffentliche Seite `/termin/:token` **vor** dem Auth-Gate (eigene Route in
  `main.tsx`; die App-`<Routes>` werden dadurch Nachfahren-Routen und nutzen relative Pfade).
  Real- und Mock-API paritätisch (`createHttpReschedule` / `createMockReschedule`). Das Büro
  sieht den Wunsch als Badge „📅 Kundenwunsch" in der Aufgabenliste (`TaskDto.customerRequestedDate`).

## Begründung
- **Feed-Muster wiederverwendet.** Login-loser Zugriff + RLS-Lookup ist im Feed bereits
  bewiesen und geprüft; ein zweites Verfahren zu erfinden wäre unnötiges Risiko.
- **Zwei Transaktionen sind Pflicht, nicht Stil.** In EINER Transaktion bliebe
  `app.current_org` die Null-UUID (das Setzen von `tenant.OrganizationId` re-triggert
  `set_config` nicht), und die JOINs kämen fail-closed leer zurück → 404 trotz gültigem
  Token. Genau dieser Bug wurde beim Bau gefunden und mit einem **direkten Adapter-Test**
  (analog `IcsFeedAdapterTests`) isoliert.
- **Request statt Umbuchen.** Der öffentliche Pfad erzeugt keine Termin-/Konfliktänderung
  an der Kernplanung; das Büro entscheidet. So bleibt die eine harte Invariante
  (keine Doppelbuchung, Migration 017) unangetastet.
- **Token trägt die Last, Fehler schweigen.** Ungültig ⇒ 404 ohne Detail; nur fachliche
  Datumsfehler nennen einen Grund. Kein Signal, aus dem sich fremde Aufgaben ableiten ließen.

## Konsequenzen
- Ein Verschiebe-Link ist so stark wie das Feed-Secret. Secret-Rotation (Feed-Rotate-Muster)
  entwertet **alle** offenen Verschiebe-Links — akzeptiert, da die Links kurzlebig (bis zum
  Termin) sind.
- Der Wunsch ist noch **ohne Nähe-Logik** (schlichte Werktags-Vorschläge). Etappe ③ ersetzt
  die Vorschläge durch PLZ-Nähe zu bereits geplanten Technikereinsätzen.
- Der eigentliche **Mail-Link** (Personalisierung je Aufgabe in der Erinnerungsmail) ist
  Etappe ②b und folgt separat; hier steht das Portal + der Contract.

## Test-Nachweis
- Unit (`RescheduleTests`, 7): Token Round-Trip / falsches Secret / Manipulation (inkl.
  „Feed-Token darf nicht durchgehen"), Fenster-Regeln (MinDate, IsAllowed, Vorschläge).
- Integration (`RescheduleEndpointsTests`, 4 + `CustomerRescheduleAdapterTests`, 3):
  gültiger Token zeigt NUR die eigene Aufgabe + Vorschläge; ungültiger ⇒ 404; Wunsch landet
  in der DB und ist danach sichtbar; Datum außerhalb ⇒ 422; Adapter-Direkttest beweist den
  org-übergreifenden Lookup + Scope-Ableitung ohne HTTP.
- Frontend (`reschedule.test.ts`, 4): HTTP-Client trifft `/reschedule/{token}` am Ursprung
  (ohne `/api/v1`, ohne Bearer), 422 mit Server-Grund; Mock-Parität (Werktags-Vorschläge,
  gemerkter Wunsch, Fenster-Abweisung).
- E2E (`reschedule-portal-e2e`): öffentliche Seite ohne Anmeldung, Vorschlag wählen +
  absenden + Bestätigung, keine App-Shell, kein State-Durchsickern in eine frische Sitzung.
