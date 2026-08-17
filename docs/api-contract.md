# API-Vertrag (A3) — Blaupause für Phase B

> **Zweck:** Jeder Endpoint hier ist aus einem bereits existierenden, getesteten
> Application-Service ODER einer Frontend-API-Erwartung abgeleitet. In Phase B
> werden Controller/Minimal-APIs 1:1 gegen dieses Dokument gebaut — kein Ad-hoc-
> Design unter NuGet-Zeitdruck. Zwei Wahrheitsquellen mussten zusammenpassen:
> `backend/src/Wm.Domain/**/Application/*` (Fachlogik) und
> `frontend/src/api/types.ts` (UI-Bedarf). Wo sie divergierten, ist es vermerkt.

## Konventionen (für ALLE Endpoints)
- **Basis-Präfix:** `/api/v1` (Stufe-1-Multi-Plattform). Alle Routen unten sind
  relativ dazu. `/api/*` bleibt als **Übergangs-Alias** bestehen (serverseitige
  Umschreibung → `/api/v1/*`) und wird entfernt, sobald kein Client mehr das
  unversionierte `/api` nutzt. **Unversioniert & stabil:** `/api/version` (Handshake),
  `/health`, `/health/ready`, `/feed/{token}.ics` (externe Kalender-Abos).
- **Versions-Handshake:** `GET /api/version` (anonym) → `{ api: "v1", minClient }`.
  Clients senden `X-Client-Version: <semver>`; liegt sie unter `minClient` (ENV
  `Client__MinVersion`, Default `0.0.0` = sperrt nie), antwortet der Server mit
  **426 Upgrade Required**. `/api/version` und `/health` sind vom Gate ausgenommen.
- **Auth:** JWT im `Authorization: Bearer`-Header, AUSSER explizit als
  „anonym" markiert (nur der ICS-Feed). Der Token trägt `sub` (UserId) und die
  `org`-Claim; ein Middleware-Schritt setzt daraus den PostgreSQL-Session-GUC
  `app.current_org` für RLS. **Kein Endpoint nimmt `organizationId` im Body/Query**
  — die Org kommt IMMER aus dem Token (Port-Vertrag: Ports führen keine org_id).
- **DTOs, nie Entities:** Requests/Responses sind eigene Records. Entities aus
  `Wm.Domain` werden nie direkt serialisiert (verhindert Overposting + Leaks).
- **Fehlerformat:** RFC-7807 `application/problem+json`
  (`{ type, title, status, detail }`). Deutsche `detail`-Texte (Endnutzer sind
  Handwerksbetriebe). Die Domänen-Exceptions tragen die Meldung bereits.
- **Statuscode-Mapping (zentral, ein Exception-Filter):**
  | Domänen-Exception | HTTP |
  |---|---|
  | `InvalidTransitionException`, `InvalidDefectTransitionException` | 409 |
  | Freeze-Trigger-Fehler (PostgreSQL raise) | 409 |
  | `*NotFoundException` (Plan/Task/Protocol/Defect) | 404 |
  | `ProtocolIncompleteException`, Validierungsfehler | 422 |
  | Unique-Constraint (z. B. Dedup) | 409 |
  | sonst unbehandelt | 500 (kein Detail nach außen) |
- **Idempotenz:** Schreib-Endpoints, die Retries erwarten (Protokoll-Start &
  -Complete), akzeptieren `Idempotency-Key`-Header bzw. Client-UUID (s. u.).
- **Pagination:** `?page=1&pageSize=20` (pageSize geklemmt 1–100), Antwort
  `{ items: [...], total, page, pageSize }` (= Frontend `Paged<T>`).
- **Zeit/Datum:** Datumsfelder als ISO-`yyyy-MM-dd`, Zeitstempel als ISO-8601-UTC.
- **Kein Endpoint gibt soft-gelöschte Datensätze zurück** (WHERE deleted_at IS NULL).

---

## 1. Auth & Identity (Phase B5 — noch KEIN Service vorhanden, hier spezifiziert)
> Einziger Bereich ohne fertigen Domänen-Service. Muss in B5 gebaut werden.

| Methode | Route | Body → Response | Codes | Notiz |
|---|---|---|---|---|
| POST | `/auth/register` | `{orgName, email, password}` → `{token, refreshToken}` | 201/409 | legt Organization + ersten Admin-User an; 409 bei E-Mail-Dublette |
| POST | `/auth/login` | `{email, password}` → `{token, refreshToken}` | 200/401 | |
| POST | `/auth/refresh` | `{refreshToken}` → `{token, refreshToken}` | 200/401 | **Rotation:** alter Refresh-Token wird invalidiert |
| POST | `/auth/logout` | `{refreshToken}` → 204 | 204 | Refresh-Token widerrufen |

Sicherheits-Pflichten B5: Passwort-Hash (Argon2id oder ASP.NET Identity-Default),
Refresh-Token als HttpOnly-Cookie ODER rotierender Body-Token (entscheiden),
Rate-Limit auf `/login` und `/register`.

**Rollen-Autorisierung (ADR-0014).** Drei Ebenen; der Token trägt die Rolle als
`ClaimTypes.Role` (`admin`/`office`/`technician`):
- **admin:** Users-CRUD (`/users*`), Org-Einstellungen (`/org/settings`), Audit (`/audit*`).
- **office (admin+office):** Kunden-Schreiben (`POST/PUT/DELETE /customers*`),
  Objekte (`POST /customers/{id}/properties`, `PUT /properties/{id}`), Planpflege
  (`PUT/DELETE/POST /assets/{id}/plan*`), Bulk-Terminierung (`/tasks/bulk-assign`,
  `/tasks/bulk-schedule`), CSV-Import (`/customers/import`), Verkaufschancen-Status
  (`POST /defects/{id}/status`).
- **alle Rollen (nur angemeldet):** Feldarbeit (`POST /tasks/{id}/status`, alle
  `/protocols*`, **Anlagen** `POST /properties/{id}/assets` + `PUT /assets/{id}`,
  **Räume** `POST /properties/{id}/rooms`) und **sämtliche GET-Lesezugriffe**.

Verletzung ⇒ **403**. Das Frontend spiegelt das (blendet office-only Schreib-
Aktionen für Techniker aus, `useAuth().isOffice`).

---

## 2. Kunden (CRM) — Quelle: Frontend `CustomersApi` + `Customer`-Entity
| Methode | Route | Response | Service/Port | Codes |
|---|---|---|---|---|
| GET | `/customers?search=&page=&pageSize=` | `Paged<CustomerDto>` | (Repo) | 200 |
| GET | `/customers/{id}` | `CustomerDto` | (Repo) | 200/404 |
| POST | `/customers` | `CustomerDto` | (Repo) | 201/422 |
| PUT | `/customers/{id}` | `CustomerDto` | (Repo) | 200/404/422 |
| DELETE | `/customers/{id}` | 204 | Soft-Delete | 204/404 |

`CustomerDto`: `{ id, displayName, email, phone, street, postalCode, city,
emailConsent, notes }`. **`emailConsent`** steuert später Reminder-Versand —
Pflichtfeld im Formular. Validierung: displayName nicht leer; email-Format wenn
gesetzt; postalCode 5-stellig (DE) wenn gesetzt (ADR-0004: FluentValidation).

---

## 3. Objekte, Räume, Anlagen — Quelle: `AssetsApi` (Mock ist Referenz)
| Methode | Route | Response | Codes |
|---|---|---|---|
| GET | `/customers/{customerId}/properties` | `PropertyDto[]` | 200 |
| POST | `/customers/{customerId}/properties` | `PropertyDto` | 201/422 |
| PUT | `/properties/{id}` | `PropertyDto` | 200/404/422 |
| GET | `/properties/{propertyId}/rooms` | `RoomDto[]` | 200 |
| POST | `/properties/{propertyId}/rooms` | `RoomDto` | 201/422 |
| GET | `/properties/{propertyId}/assets` | `AssetDto[]` | 200 |
| POST | `/properties/{propertyId}/assets` | `AssetDto` | 201/422 |
| PUT | `/assets/{id}` | `AssetDto` | 200/404/422 | ← A2: UI existiert jetzt |
| GET | `/asset-categories?search=` | `AssetCategoryDto[]` | 200 | Katalog, Umlaut-tolerant |

`AssetDto`: `{ id, propertyId, roomId?, categoryId?, label, manufacturer?,
model?, serialNumber?, installedOn? }`. `PropertyDto`: `{ id, customerId, label,
street?, postalCode?, city?, accessNotes? }`.
**Katalogsuche** normalisiert Umlaute/ß (Backend `normalizeForSearch` ≡ Mock).

---

## 4. Wartungspläne — Quelle: `MaintenancePlanService` + `PlanOps`
| Methode | Route | Body → Response | Service | Codes |
|---|---|---|---|---|
| GET | `/assets/{assetId}/plan` | `MaintenancePlanDto?` | Repo (aktiver Plan) | 200 (null-Body ok) |
| PUT | `/assets/{assetId}/plan` | `PlanInput` → `MaintenancePlanDto` | `savePlan` → **`RecalculateAfterPlanChangeAsync`** | 200/422 |
| DELETE | `/assets/{assetId}/plan` | 204 | `deactivatePlan` + Regel-6-Löschung | 204 |
| POST | `/assets/{assetId}/plan/generate` | → `{created}` | `GenerateForPlanAsync` | 200 | i. d. R. nur Job, aber manuell nützlich |

**Validierung (= DB-CHECK + TaskGeneration):** `intervalMonths` 1–120,
`preferredMonth` null oder 1–12. **Nach jedem PUT** ruft der Endpoint
`RecalculateAfterPlanChangeAsync` (löscht offene unterminierte Zukunft, erzeugt
neu) und gibt `{deleted, created}` als Hinweis mit zurück — die Antwort erweitert
sich zu `{ plan, deleted, created }`, damit das Büro die Konsequenz sieht.

`PlanInput`: `{ intervalMonths, preferredMonth?, lastCompletedOn? }`.

---

## 4b. Identität / Mapping (CC-1) — Quelle: `PersonMappingRepository`

**Alle Endpunkte admin-only.** Ordnet ein lokales `app_user`-Konto (OBJ-030) einer
kanonischen Venture-OS-Person (OBJ-010) zu — additiv, append-only, opake Referenz
ohne Profildaten.

| Methode | Route | Body → Response | Codes |
|---|---|---|---|
| GET | `/identity/mappings?appUserId=&onlyCurrent=` | `PersonMappingDto[]` | 200/403 |
| GET | `/identity/unmapped` | `UnmappedAccountDto[]` | 200/403 |
| GET | `/identity/mappings/resolve/{appUserId}?at=` | `ResolutionDto` | 200/403 |
| POST | `/identity/mappings` | `CreateMappingRequest` → `PersonMappingDto` | 200/403/404/409/422 |
| POST | `/identity/mappings/{id}/correct` | `CorrectMappingRequest` → `PersonMappingDto` | 200/403/404/422 |

**Was das NICHT tut** (DEC-540/590, ADR-IDENTITY/A1 ACCEPTED): Ein Mapping erzeugt
**keine** ROLE, REL, Berechtigung, Zuweisung oder Organisationsmitgliedschaft — kein
Autorisierungspfad liest es (CI-Wächter `cc1-identity-guard.py`). `app_user` bleibt
das lokale Konto und wird **nicht** zur Person. Es entsteht **keine**
Personendatenbank im Produkt: gespeichert werden nur die opake Referenz und die
Herkunft.

**Es wird nie geraten.** Kein Matching über Name, E-Mail, Telefon oder Ähnlichkeit;
`evidenceKind` kennt deshalb ausschließlich `manual_confirmation`,
`admin_validation`, `verified_user_confirmation`, `import_source`. Ein Konto ohne
Mapping ist ein **gültiger** Zustand — `resolve` antwortet dafür `200` mit
`resolved: false`, ausdrücklich **kein** 404.

**Kardinalität:** Konto → Person **höchstens eine aktive** (physisch erzwungen,
Migration 067); Person → Konten **0..n**. Ein zweites aktives Mapping desselben
Kontos auf eine andere Person ⇒ **409**; Umhängen geht nur über `correct`.

**`resolve` mit `at`** liefert die **damals** gültige Auflösung, ohne `at` die
heutige. Eine Korrektur schließt den alten Stand ab (`validTo`) und legt einen neuen
mit `supersedesId` an — alte Stände werden **nie** überschrieben, damit „damaliger
Wissensstand" und „heutige Auflösung" getrennt bleiben.

**Offener Governance-Restpunkt:** der Transport zum nachgelagerten gemeinsamen
Auflösungsbestand ist in A1 **nicht entschieden** und daher hier **nicht**
implementiert. `maintenance_task.assigned_user_id` bleibt unverändert der lokale
Bearbeiterbezug; eine REL-020-Projektion ist **nicht** Teil von CC-1.

---

## 5. Aufgaben & Terminierung — Quelle: `TaskStatusService`, `BulkSchedulingService`
| Methode | Route | Body → Response | Service | Codes |
|---|---|---|---|---|
| GET | `/tasks?status=&month=&postalCode=&history=` | `TaskDto[]` | Repo (gefiltert, Historienfenster) | 200/422 |
| GET | `/technicians` | `TechnicianDto[]` | Repo | 200 |
| GET | `/technicians/overview` | `TechnicianOverviewDto[]` | Repo (ADR-0051 ④a) | 200/403 **office** |
| GET | `/technicians/{id}/messages` | `TechnicianMessageDto[]` (quittiert) | Repo (ADR-0052 ④b) | 200 **office** |
| POST | `/technicians/{id}/messages` | `{body, relatedTaskId?}` → `TechnicianMessageDto` | Repo | 200/404/422 **office** |
| GET | `/me/messages` | `TechnicianMessageDto[]` (quittiert) | Repo (④b, self) | 200 |
| POST | `/me/messages` | `{body, relatedTaskId?}` → `TechnicianMessageDto` | Repo | 200/422 |
| GET | `/me/messages/unread-count` | `{count}` | Repo | 200 |
| POST | `/tasks/{id}/status` | `{target}` → `TaskDto` | `TaskStatusService.ChangeStatusAsync` | 200/404/409 |
| POST | `/tasks/bulk-assign` | `{taskIds[], technicianId}` → `BulkOutcome[]` | (neuer schlanker Service, s. u.) | 200 |
| POST | `/tasks/bulk-schedule` | `BulkScheduleRequest` → `BulkReport` | `BulkSchedulingService.ScheduleAsync` | 200 |

**Historienfenster der Aufgabenliste.** `GET /tasks` liefert OFFENE Aufgaben immer
vollständig — auch jahrealt überfällige und fehlgeschlagene. Nur `completed` und
`cancelled` (die einzigen Zustände ohne Rückweg) bekommen ein Fenster: Vorgabe
zwölf Monate, gemessen am Fälligkeitsmonat (`due_from`). `history=<Monate>` stellt
es um, `history=0` heißt keine Rückschau (Grenze = heute; was heute oder später
fällig ist, bleibt drin), `history=all` hebt das Fenster auf (Export/Prüfung);
alles andere ⇒ 422. Begrenzt wird nach fachlicher Bedeutung statt
nach Seiten, weil fünf Ansichten und der Offline-Spiegel des Technikers die
VOLLSTÄNDIGE Liste erwarten. Zusätzlich ein hartes Netz bei 5000 Zeilen; greift es,
sagen die Kopfzeilen `X-Wm-Result-Truncated: true` und `X-Wm-Result-Limit` es an —
still abgeschnitten wird nie.

**AUFGELÖST (war offener Punkt 1):** Es sind ZWEI fachlich verschiedene Vorgänge,
nicht eine Doppelung — beide bleiben:

- **`bulk-assign`** (grobe Büro-Disposition): weist mehreren Aufgaben nur einen
  *Techniker* zu, OHNE Zeit-Slot. Setzt `due`/`postponed` → `scheduled` und
  `technician_id`. Kein Konflikt-Check (kein Slot vorhanden). Das ist, was die
  UI heute nutzt (`Aufgaben.tsx` → `bulkAssign(taskIds, technicianId)`).
  **Phase-B-Konsequenz:** Der vorhandene `BulkSchedulingService` deckt das NICHT
  ab (er verlangt Start/End). Für `bulk-assign` wird in B6 ein schlanker
  `BulkAssignService` ergänzt: lädt Stati, prüft je Aufgabe
  `TaskStateMachine.CanTransition(_, Scheduled)` bzw. die Reschedule-Ausnahme,
  setzt Techniker + Status in EINER Transaktion, liefert Teilfehler-Report.
  Semantik = heutiger Frontend-Mock `mockTasks.bulkAssign` (der ist die Referenz).
- **`bulk-schedule`** (Feinplanung mit Kalender): setzt echte Slots
  (`start`/`end` je Aufgabe), volle Konfliktprüfung inkl. Intra-Batch, Override-
  Option. Nutzt den fertigen, getesteten `BulkSchedulingService`. Noch KEIN UI
  dafür — kommt, wenn die Kalender-/Slot-Ansicht gebaut wird (Post-MVP).

`BulkScheduleRequest`: `{ items: [{taskId, technicianId, start, end}],
overrideConflicts? }`. `BulkReport`/`BulkOutcome`: `{ items: [{taskId, success,
error?, conflicts: [{existingTaskId, overlapStart, overlapEnd}]}] }`.
**Review-Fix gilt für beide:** Umterminierung einer bereits `scheduled`-Aufgabe
ist erlaubt (Slot-/Techniker-Update, kein Statusübergang). Teilfehler brechen
den Batch NIE ab; Persistenz der Erfolge in EINER Transaktion.

> Damit ist die Frontend↔Backend-Parität für `bulk-assign` in Phase B eindeutig:
> der neue `BulkAssignService` muss `mockTasks.bulkAssign` 1:1 spiegeln (dieselbe
> ASSIGNABLE-Menge {due, postponed, scheduled}, dieselbe Statusfolge, dieselben
> deutschen Fehlertexte). Ein Vitest-Paritätstest existiert bereits im Mock.

---

## 6. Protokolle — Quelle: `ProtocolCompletionService` + `ProtocolsApi`

**ADR-0053 (⑤) Wartungs-Dokumentationsfotos** (zusätzlich zu den Mangelfotos je Prüfpunkt):
`POST /protocols/{id}/photos` (multipart: `file`, optional `itemId`, `partLabel`) → `{photoId}`
(200/404/409-frozen/413/422) · `GET /protocols/{id}/photos` → `[{id,itemId,itemLabel,partLabel,createdAt}]`
· `GET /protocols/{id}/photos/{photoId}` → Bild · `DELETE …/{photoId}` → 204/404/409. Ein Foto
kann an einen Prüfpunkt (Teil), ein freies `partLabel` ODER an nichts (nur die Wartung) hängen.

| Methode | Route | Body → Response | Service | Codes |
|---|---|---|---|---|
| POST | `/tasks/{taskId}/protocol` | `{clientProtocolId}` → `ProtocolDto` | `start` (idempotent per Client-UUID) | 201/200 |
| GET | `/protocols/{id}` | `ProtocolDto` | Repo | 200/404 |
| GET | `/tasks/{taskId}/protocol-draft` | `ProtocolDto?` | `findDraftByTask` | 200 |
| PATCH | `/protocols/{id}/items/{itemId}` | `ItemPatch` → `ProtocolItemDto` | idempotenter Item-Patch | 200/404/409 |
| POST | `/protocols/{id}/complete` | `CompleteRequest` → `ProtocolDto` | `ProtocolCompletionService.CompleteAsync` | 200/404/409/422 |
| GET | `/protocols/{id}/revision` | `RevisionCheckDto` | `ProtocolVerificationService.VerifyAsync` | 200/404 |

**Revisionsprüfung** `GET /protocols/{id}/revision` → `RevisionCheckDto`
`{ protocolId, verdict, valid, version, storedHash?, computedHash?, message }`.
Rechnet den `contentHash` aus dem GESPEICHERTEN Inhalt neu und vergleicht — immer
nach der am Protokoll hinterlegten Regelfassung (`content_hash_version`, Migration
065), nie nach der aktuellen, sonst gälte jeder Altbestand als manipuliert.
`verdict`: `valid` · `mismatch` (nachträglich verändert) · `notcompleted` (Entwurf) ·
`missinghash` (Dateninkonsistenz) · `unknownversion` (neuere Regelfassung, NICHT
prüfbar) · `anonymized` (DSGVO-Löschung, Migration 066 — rechtmäßig entwertet).
Die drei letzten sind ausdrücklich KEIN Manipulationsbefund.
Fassung 1 = Altbestand (Position, Label, Ergebnis, Messwert, Einheit, Notiz; leeres
Ergebnis wurde als „ok" gehasht). Fassung 2 = alles, was der Abschluss versiegelt:
zusätzlich offener Prüfpunkt als eigener Code, Prüfpunkt-Typ, Mangelentwurf
(Text/Schwere/Reparaturempfehlung), alle Fotos inkl. Bild-Prüfsumme sowie
Unterzeichner, Abwesenheitsvermerk und Unterschriftsbild.

`CompleteRequest`: `{ signerName?, customerAbsent, signatureDataUrl?, completedOn }`.
**Antwort:** das vollständige `ProtocolDto` (Status `completed`, gesetzter
`contentHash`) — NICHT `{contentHash, wasAlreadyComplete}` (Entscheidung B6d:
das Frontend braucht das ganze Protokoll für die Abschlussansicht).
**Idempotenz LESEND (kritisch):** Zweiter `complete`-Aufruf eines fertigen
Protokolls liefert dasselbe abgeschlossene `ProtocolDto` zurück (200) — läuft
NICHT in den Freeze-Trigger. Ein PATCH nach Abschluss → 409 (Trigger).
**Abschlussbedingung:** `customerAbsent==true` ODER `signerName` gesetzt; mind.
1 Item; sonst 422. **Kunde-nicht-anwesend verwirft das Unterschriftsbild.**
`complete` setzt zusätzlich `last_completed_on` am Plan → über
`MaintenancePlanService.OnTaskCompletedAsync` (Folgezyklus rechnet ab Ist-Datum).

---

## 7. Verkaufschancen (Defects) — Quelle: `DefectService` + `defectTransitions`
| Methode | Route | Response | Service | Codes |
|---|---|---|---|---|
| GET | `/defects` | `DefectDto[]` (priorisiert) | `GetOpenPipelineAsync` | 200 |
| POST | `/defects/{id}/status` | `{target}` → `DefectDto` | `ChangeStatusAsync` | 200/404/409 |

`DefectDto`: `{id, protocolId, assetLabel, customerName, description, severity,
repairRecommended, status, hasPhoto}`. `hasPhoto` (ADR-0012) ist nur ein Flag —
das Foto selbst steht im Protokoll/PDF, nicht in der Liste.

**Sortierung (Backend ist Wahrheit):** Schweregrad ↓, dann Reparatur-Empfehlung ↓,
dann Beschreibung (Ordinal). Frontend-Mock spiegelt das exakt (Review-Fix:
Ordinal statt localeCompare). **Übergänge** (DefectStateMachine): open→quoted|
dismissed; quoted→done|dismissed|open; done/dismissed terminal → sonst 409.
Antwort GET kann `{items, highCount, repairRecommendedCount}` liefern (Pipeline-
Aggregat) — Frontend nutzt aktuell nur die Liste, Aggregat ist additiv.

---

## 8. ICS-Feed — Quelle: `IcsFeedService` (SICHERHEITSKRITISCH)
| Methode | Route | Response | Codes | Auth |
|---|---|---|---|---|
| GET | `/feed/{token}.ics` | `text/calendar` | 200/404 | **ANONYM** |

**Läuft AUSSERHALB der Auth-Middleware** (Kalender-Apps können sich nicht
einloggen). Der Service trägt die volle Sicherheitslast: HMAC-Prüfung,
tokenVersion-Widerruf, Tenant-Scope NUR aus validiertem Token-User. **Jeder
Fehlerfall (ungültig/widerrufen/unbekannt) → einheitlich 404**, kein Detail
(keine User-Enumeration). Separater Endpoint (authentifiziert) zum Ausgeben/
Rotieren der Feed-URL des eingeloggten Users:
| POST | `/me/feed-url/rotate` | `{url}` | 200 | zählt tokenVersion hoch → alte URLs tot |
| GET | `/me/feed-url` | `{url}` | 200 | |

---

## 8b. Login-loses Verschieben — Quelle: `CustomerRescheduleService` (SICHERHEITSKRITISCH, ADR-0049)
| Methode | Route | Response | Codes | Auth |
|---|---|---|---|---|
| GET | `/reschedule/{token}` | `RescheduleView` | 200/404 | **ANONYM** |
| POST | `/reschedule/{token}` | `{requestedDate}` | 200/404/422 | **ANONYM** |

**Läuft AUSSERHALB der Auth-Middleware** (Kunde hat kein Login). Nicht unter
`/api/v1` — Ursprung-Pfad `/reschedule/*` (Caddy proxyt ihn; die SPA-Seite liegt
getrennt unter `/termin/*`). Der Service trägt die volle Sicherheitslast:
HMAC-Prüfung (`RescheduleToken`, teilt das Feed-Secret), Tenant-Scope NUR aus der
Org der Token-Aufgabe (RLS-Lookup-Policy, Migration 029). **Ungültiger/abgelaufener
Token → einheitlich 404** (keine Enumeration); Datum außerhalb des Fensters oder
nicht (mehr) verschiebbar → **422 mit Grund** (`detail`). Der Wunsch ist ein
REQUEST (`customer_requested_date`) — das Büro bestätigt ihn mit den bestehenden
Terminierungs-Werkzeugen (kein direktes Umbuchen über den öffentlichen Pfad).
`RescheduleView = {customerName, assetLabel, status, dueFrom, dueUntil,
scheduledStart, orgName, alreadyRequestedDate, suggestions[], minDate, maxDate}`.
`suggestions` = Nähe-Tage (ADR-0050 ③): Tage im Fenster, an denen in der PLZ-Region
der Aufgabe ohnehin ein Techniker-Termin geplant ist — kann leer sein (dann freie
Datumswahl in `[minDate, maxDate]`).
POST-Body: `{date: "YYYY-MM-DD"}`. Der Wunsch erscheint dem Büro zusätzlich als
`TaskDto.customerRequestedDate` (§5).

---

## 8a. Jobs — Quelle: `JobEndpoints` (ADR-0015)
| Methode | Route | Response | Codes | Auth |
|---|---|---|---|---|
| POST | `/jobs/run-reminders` | `{planned, sent, redirected, blocked}` | 200/403 | **admin** |

Fährt Plan→Send für die **eigene Org** (RLS, nicht org-übergreifend wie der
nächtliche Cron). Testmodus greift (Umleitung an die Betriebsadresse). Ergänzt
den Hangfire-Job `send-reminders` (03:00), ersetzt ihn nicht.

---

## 9. CSV Import/Export — Quelle: `CustomerImport`, `CustomerCsvExport`
| Methode | Route | Response | Codes |
|---|---|---|---|
| GET | `/customers/export.csv` | `text/csv` (Streaming, UTF-8-BOM) | 200 |
| POST | `/customers/import` | `multipart` → `{imported, skipped, errors[]}` | 200/422 |

Export: Streaming-Response (nie mehr als 1 Zeile im RAM), Formel-Injection-
Härtung aktiv, `;`+CRLF fürs deutsche Excel. Import: eigener RFC-4180-Reader,
Datenverlust-Warnung bei überzähligen Spalten.

---

## 10. Interne Jobs (Hangfire, KEINE öffentlichen Endpoints — Phase B7)
Nur der Vollständigkeit halber, damit die Verdrahtung sichtbar ist:
- **nächtlich je Org:** `MaintenancePlanService.GenerateForPlanAsync` für alle aktiven Pläne
- **nächtlich je Org (Reihenfolge!):** `ReminderPlanningService.PlanAsync` → dann `ReminderSendService.SendAsync`
- **montags früh je Org:** `WeeklyDigestService.RunAsync`
Alle laufen im Org-Scope (Adapter iteriert Orgs, setzt RLS-GUC je Iteration).

---

## Entschiedene Punkte für Phase B (waren offen, jetzt festgelegt)
1. **§5 bulk-assign vs. bulk-schedule** — ✅ AUFGELÖST: zwei Vorgänge, beide
   bleiben (siehe §5). `bulk-assign` = neuer schlanker Service (Mock ist Referenz),
   `bulk-schedule` = vorhandener `BulkSchedulingService`.
2. **§1 Refresh-Token-Transport** — ✅ ENTSCHIEDEN: Refresh-Token als **HttpOnly-
   Secure-SameSite=Strict-Cookie**, Access-Token im Body/Memory (nicht localStorage).
   Grund: XSS-Schutz fürs langlebige Token; das kurzlebige Access-Token im RAM ist
   akzeptables Restrisiko. `setAuthToken()` im HTTP-Client ist dafür vorbereitet.
3. **DTO-Mapping-Ort** — ✅ ENTSCHIEDEN: **Handschrift** (statische Mapper-Methoden
   je DTO). Wenige DTOs, kein Reflection-Overhead, keine Mapster/AutoMapper-
   Abhängigkeit. Konvention: `CustomerDto.From(Customer)` / `.ToEntity()`.
4. **§4 PUT-Plan-Antwort** `{plan, deleted, created}` — ✅ Frontend-HTTP-Client
   extrahiert bereits `.plan` (A4). Der Recalc-Hinweis (`deleted`/`created`) wird
   später additiv in der UI angezeigt; Typ-Erweiterung dann, kein Blocker.
5. **§7 Pipeline-Aggregat** (`highCount`/`repairRecommendedCount`) — ✅ ENTSCHIEDEN:
   GET `/defects` liefert die flache Liste (Frontend-Erwartung). Aggregat additiv
   später als `/defects/summary`, wenn ein Dashboard-Widget es braucht.

Alle Designfragen sind entschieden — Phase B ist reine Umsetzung gegen diesen Vertrag.
