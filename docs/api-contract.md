# API-Vertrag (A3) — Blaupause für Phase B

> **Zweck:** Jeder Endpoint hier ist aus einem bereits existierenden, getesteten
> Application-Service ODER einer Frontend-API-Erwartung abgeleitet. In Phase B
> werden Controller/Minimal-APIs 1:1 gegen dieses Dokument gebaut — kein Ad-hoc-
> Design unter NuGet-Zeitdruck. Zwei Wahrheitsquellen mussten zusammenpassen:
> `backend/src/Wm.Domain/**/Application/*` (Fachlogik) und
> `frontend/src/api/types.ts` (UI-Bedarf). Wo sie divergierten, ist es vermerkt.

## Konventionen (für ALLE Endpoints)
- **Basis-Präfix:** `/api`. Alle Routen unten sind relativ dazu.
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

## 5. Aufgaben & Terminierung — Quelle: `TaskStatusService`, `BulkSchedulingService`
| Methode | Route | Body → Response | Service | Codes |
|---|---|---|---|---|
| GET | `/tasks?status=&month=&postalCode=` | `TaskDto[]` | Repo (gefiltert) | 200 |
| GET | `/technicians` | `TechnicianDto[]` | Repo | 200 |
| POST | `/tasks/{id}/status` | `{target}` → `TaskDto` | `TaskStatusService.ChangeStatusAsync` | 200/404/409 |
| POST | `/tasks/bulk-schedule` | `BulkScheduleRequest` → `BulkReport` | `BulkSchedulingService.ScheduleAsync` | 200 |

`BulkScheduleRequest`: `{ items: [{taskId, technicianId, start, end}],
overrideConflicts? }`. `BulkReport`: `{ items: [{taskId, success, error?,
conflicts: [{existingTaskId, overlapStart, overlapEnd}]}] }`.
**Wichtig (Review-Fix):** Umterminierung einer bereits `scheduled`-Aufgabe ist
erlaubt (Slot-Update). Teilfehler brechen den Batch NIE ab; Persistenz der
Erfolge in EINER Transaktion. Das Frontend `bulkAssign(taskIds, technicianId)`
ist eine vereinfachte Fassung → der HTTP-Client mappt sie auf `bulk-schedule`
mit vom Büro gewähltem Slot ODER es entsteht ein schlankerer `bulk-assign`-
Endpoint. **Offene Design-Frage B6:** `bulkAssign` (nur Techniker, kein Slot)
vs. `bulk-schedule` (mit Slot) — Mock nutzt Ersteres. Klären, EIN Vertrag.

---

## 6. Protokolle — Quelle: `ProtocolCompletionService` + `ProtocolsApi`
| Methode | Route | Body → Response | Service | Codes |
|---|---|---|---|---|
| POST | `/tasks/{taskId}/protocol` | `{clientProtocolId}` → `ProtocolDto` | `start` (idempotent per Client-UUID) | 201/200 |
| GET | `/protocols/{id}` | `ProtocolDto` | Repo | 200/404 |
| GET | `/tasks/{taskId}/protocol-draft` | `ProtocolDto?` | `findDraftByTask` | 200 |
| PATCH | `/protocols/{id}/items/{itemId}` | `ItemPatch` → `ProtocolItemDto` | idempotenter Item-Patch | 200/404/409 |
| POST | `/protocols/{id}/complete` | `CompleteRequest` → `{contentHash, wasAlreadyComplete}` | `ProtocolCompletionService.CompleteAsync` | 200/404/409/422 |

`CompleteRequest`: `{ signerName?, customerAbsent, completedOn }`.
**Idempotenz LESEND (kritisch):** Zweiter `complete`-Aufruf eines fertigen
Protokolls liefert den gespeicherten Hash zurück (200, `wasAlreadyComplete=true`)
— läuft NICHT in den Freeze-Trigger. Ein PATCH nach Abschluss → 409 (Trigger).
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

## Offene Punkte, die Phase B entscheiden muss
1. **§5 bulk-assign vs. bulk-schedule** — ein Vertrag, Mock ggf. anpassen (Parität!).
2. **§1 Refresh-Token-Transport** — Cookie vs. Body.
3. **DTO-Mapping-Ort** — Mapster/AutoMapper vs. Handschrift (Empfehlung: Hand, wenige DTOs).
4. **§4 PUT-Plan-Antwort** erweitert (`{plan, deleted, created}`) — Frontend-Typ nachziehen.
5. Response-Aggregate (§7 Pipeline-Counts) — jetzt liefern oder später additiv.

Jeder Punkt ist lokal und blockiert den Rest nicht — Phase B kann starten.
